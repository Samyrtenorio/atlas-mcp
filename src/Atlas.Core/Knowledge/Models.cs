namespace Atlas.Core.Knowledge;

public enum DocumentStatus { Queued, Indexing, Indexed, Failed }

public sealed record DocumentInfo(
    Guid Id,
    string Title,
    string Status,
    int ChunkCount,
    string? Error,
    DateTimeOffset CreatedAt,
    DateTimeOffset? IndexedAt);

public sealed record SearchHit(Guid DocumentId, string Title, int Position, string Text, double Score)
{
    /// <summary>Identificador legível usado como citação: "titulo#posição".</summary>
    public string Source => $"{Title}#{Position}";
}

/// <summary>Mensagem do tópico Kafka <c>atlas.documents.uploaded</c>. Chave da mensagem = DocumentId.</summary>
public sealed record DocumentUploaded(Guid DocumentId, DateTimeOffset UploadedAt);

public static class Topics
{
    public const string DocumentsUploaded = "atlas.documents.uploaded";
    public const string DocumentsDeadLetter = "atlas.documents.uploaded.dlq";
}
