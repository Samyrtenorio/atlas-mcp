using System.Text.Json;
using Atlas.Core.Knowledge;
using Confluent.Kafka;

namespace Atlas.Api.Documents;

/// <summary>
/// Produtor Kafka do tópico <c>atlas.documents.uploaded</c>.
///
/// Configurações que importam:
///  - <c>Acks.All</c> + <c>EnableIdempotence</c>: o broker só confirma depois de replicar,
///    e reenvios do produtor não duplicam a mensagem na partição.
///  - Chave = DocumentId: todas as mensagens de um documento caem na MESMA partição,
///    então são processadas em ordem.
/// </summary>
public sealed class DocumentPublisher : IDisposable
{
    private readonly IProducer<string, string> _producer;

    public DocumentPublisher(IConfiguration config)
    {
        _producer = new ProducerBuilder<string, string>(new ProducerConfig
        {
            BootstrapServers = config["Kafka:BootstrapServers"] ?? "localhost:9092",
            Acks = Acks.All,
            EnableIdempotence = true,
            LingerMs = 5,
        }).Build();
    }

    public async Task PublishAsync(Guid documentId, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new DocumentUploaded(documentId, DateTimeOffset.UtcNow));
        await _producer.ProduceAsync(Topics.DocumentsUploaded,
            new Message<string, string> { Key = documentId.ToString(), Value = payload }, ct);
    }

    public void Dispose()
    {
        _producer.Flush(TimeSpan.FromSeconds(5));
        _producer.Dispose();
    }
}

/// <summary>
/// Reconciliador: o "plano B" do dual write entre Postgres e Kafka.
///
/// O upload grava o documento (Queued) e DEPOIS publica no Kafka. Se a publicação
/// falhar (Kafka fora, processo caiu), o documento ficaria parado para sempre.
/// Este job varre documentos em Queued há mais de 30s e republica.
///
/// É uma alternativa mais simples ao Transactional Outbox (usado no projeto Aegis):
/// funciona bem quando o próprio registro já tem um status que indica "pendente".
/// Republicar é seguro porque o consumer é idempotente (TryClaimAsync).
/// </summary>
public sealed class StuckDocumentReconciler(
    KnowledgeStore store,
    DocumentPublisher publisher,
    ILogger<StuckDocumentReconciler> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                foreach (var id in await store.FindStuckAsync(TimeSpan.FromSeconds(30), ct))
                {
                    logger.LogWarning("Documento {Id} parado em Queued; republicando", id);
                    await publisher.PublishAsync(id, ct);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Falha no reconciliador");
            }
        }
    }
}
