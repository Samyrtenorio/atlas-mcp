using Atlas.Core.Knowledge;

namespace Atlas.Api.Documents;

public sealed record UploadDocumentRequest(string Title, string Content);

public static class DocumentEndpoints
{
    private const int MaxContentLength = 200_000;

    public static IEndpointRouteBuilder MapDocuments(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api").WithTags("Knowledge");

        // Upload assíncrono: responde 202 Accepted na hora; a indexação acontece no worker.
        group.MapPost("/documents", async (UploadDocumentRequest body, KnowledgeStore store,
            DocumentPublisher publisher, ILogger<UploadDocumentRequest> logger, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(body.Title) || string.IsNullOrWhiteSpace(body.Content))
                return Results.Problem("Título e conteúdo são obrigatórios.", statusCode: 400);
            if (body.Content.Length > MaxContentLength)
                return Results.Problem($"Conteúdo acima de {MaxContentLength} caracteres.", statusCode: 413);

            var id = await store.CreateDocumentAsync(body.Title.Trim(), body.Content, ct);
            try
            {
                await publisher.PublishAsync(id, ct);
            }
            catch (Exception ex)
            {
                // O documento já está salvo como Queued: o reconciliador republica depois.
                logger.LogWarning(ex, "Kafka indisponível; documento {Id} será reprocessado pelo reconciliador", id);
            }
            return Results.Accepted($"/api/documents/{id}", new { id, status = "Queued" });
        }).WithSummary("Envia um documento para indexação (assíncrona via Kafka)");

        group.MapGet("/documents", (KnowledgeStore store, CancellationToken ct) => store.ListDocumentsAsync(ct))
            .WithSummary("Lista documentos e status de indexação");

        group.MapGet("/search", async (string q, int? k, KnowledgeStore store, CancellationToken ct) =>
            string.IsNullOrWhiteSpace(q)
                ? Results.Problem("Parâmetro q é obrigatório.", statusCode: 400)
                : Results.Ok(await store.SearchAsync(q, k ?? 5, ct)))
            .WithSummary("Busca semântica direta (playground do RAG, sem LLM)");

        return app;
    }
}

/// <summary>Na primeira subida, envia os documentos de exemplo pelo MESMO pipeline (API → Kafka → worker).</summary>
public sealed class SampleSeeder(KnowledgeStore store, DocumentPublisher publisher, IHostEnvironment env,
    ILogger<SampleSeeder> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if ((await store.ListDocumentsAsync(ct)).Count > 0) return;

        var dir = Path.Combine(env.ContentRootPath, "samples");
        if (!Directory.Exists(dir)) return;

        foreach (var file in Directory.EnumerateFiles(dir, "*.md").Order())
        {
            var content = await File.ReadAllTextAsync(file, ct);
            var title = content.Split('\n').FirstOrDefault(l => l.StartsWith("# "))?[2..].Trim()
                        ?? Path.GetFileNameWithoutExtension(file);
            var id = await store.CreateDocumentAsync(title, content, ct);
            try { await publisher.PublishAsync(id, ct); }
            catch (Exception ex) { logger.LogWarning(ex, "Seed: publicação adiada para {Id}", id); }
        }
        logger.LogInformation("Documentos de exemplo enviados para indexação");
    }
}
