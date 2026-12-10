using System.Text.Json;
using Atlas.Core.Knowledge;
using Confluent.Kafka;

namespace Atlas.Ingestion.Worker;

/// <summary>
/// Consumer Kafka do pipeline de ingestão: documento → chunks → embeddings → pgvector.
///
/// Decisões importantes:
///  1. <b>Commit manual depois de processar</b> (EnableAutoCommit = false). Se o worker cair
///     no meio, o offset não avançou e a mensagem é relida (at-least-once).
///  2. <b>Idempotência</b>: <see cref="KnowledgeStore.TryClaimAsync"/> só aceita documentos
///     ainda não indexados, e <see cref="KnowledgeStore.ReplaceChunksAsync"/> apaga e regrava
///     os trechos na mesma transação. Reprocessar não duplica nada.
///  3. <b>Retry + DLQ</b>: 3 tentativas com backoff; depois a mensagem vai para o tópico
///     <c>.dlq</c>, o documento fica Failed e o consumer segue em frente (uma mensagem
///     ruim não trava a partição inteira — o famoso "poison pill").
///  4. <b>Escala</b>: o tópico tem 3 partições. Até 3 réplicas deste worker no mesmo
///     consumer group dividem o trabalho; a chave (DocumentId) garante ordem por documento.
/// </summary>
public sealed class IngestionConsumer(
    KnowledgeStore store,
    IConfiguration config,
    ILogger<IngestionConsumer> logger) : BackgroundService
{
    private const int MaxAttempts = 3;

    protected override Task ExecuteAsync(CancellationToken ct) =>
        // Consume() do Confluent.Kafka é bloqueante: roda numa thread dedicada
        // para não prender o thread pool.
        Task.Factory.StartNew(() => RunAsync(ct), ct, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();

    private async Task RunAsync(CancellationToken ct)
    {
        var bootstrap = config["Kafka:BootstrapServers"] ?? "localhost:9092";

        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = bootstrap,
            GroupId = "atlas-ingestion",
            EnableAutoCommit = false,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            AllowAutoCreateTopics = true,
        }).Build();

        using var dlqProducer = new ProducerBuilder<string, string>(new ProducerConfig
        {
            BootstrapServers = bootstrap, Acks = Acks.All, EnableIdempotence = true,
        }).Build();

        consumer.Subscribe(Topics.DocumentsUploaded);
        logger.LogInformation("Ingestion worker inscrito em {Topic}", Topics.DocumentsUploaded);

        while (!ct.IsCancellationRequested)
        {
            ConsumeResult<string, string>? msg;
            try
            {
                msg = consumer.Consume(ct);
            }
            catch (OperationCanceledException) { break; }
            catch (ConsumeException ex)
            {
                // Ex.: tópico ainda não existe na primeira subida. Espera e tenta de novo.
                logger.LogWarning("Erro ao consumir: {Reason}", ex.Error.Reason);
                await Task.Delay(2000, ct);
                continue;
            }
            if (msg is null) continue;

            var evt = JsonSerializer.Deserialize<DocumentUploaded>(msg.Message.Value)!;
            var ok = false;
            Exception? lastError = null;

            for (var attempt = 1; attempt <= MaxAttempts && !ok; attempt++)
            {
                try
                {
                    await ProcessAsync(evt.DocumentId, ct);
                    ok = true;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    lastError = ex;
                    logger.LogWarning(ex, "Falha indexando {Id} (tentativa {Attempt}/{Max})", evt.DocumentId, attempt, MaxAttempts);
                    await Task.Delay(TimeSpan.FromMilliseconds(500 * Math.Pow(2, attempt)), ct);
                }
            }

            if (!ok)
            {
                await dlqProducer.ProduceAsync(Topics.DocumentsDeadLetter, new Message<string, string>
                {
                    Key = msg.Message.Key,
                    Value = msg.Message.Value,
                    Headers = new Headers { { "error", System.Text.Encoding.UTF8.GetBytes(lastError?.Message ?? "unknown") } },
                }, ct);
                await store.MarkFailedAsync(evt.DocumentId, lastError?.Message ?? "erro desconhecido", ct);
            }

            consumer.Commit(msg); // só agora o offset avança
        }

        consumer.Close(); // sai do consumer group de forma limpa (rebalance rápido)
    }

    private async Task ProcessAsync(Guid documentId, CancellationToken ct)
    {
        if (!await store.TryClaimAsync(documentId, ct))
        {
            logger.LogInformation("Documento {Id} já indexado ou inexistente; ignorando (mensagem duplicada)", documentId);
            return;
        }

        var doc = await store.GetDocumentAsync(documentId, ct)
                  ?? throw new InvalidOperationException("Documento sumiu entre o claim e a leitura.");

        var chunks = Chunker.Split(doc.Content);
        await store.ReplaceChunksAsync(documentId, chunks, ct);
        logger.LogInformation("Documento \"{Title}\" indexado: {Count} trechos", doc.Title, chunks.Count);
    }
}
