using Atlas.Core.Llm;
using Npgsql;
using Pgvector;

namespace Atlas.Core.Knowledge;

/// <summary>
/// Repositório da base de conhecimento sobre PostgreSQL + pgvector.
///
/// Por que pgvector (e não um banco vetorial separado)?
///  - Documento, status e vetores ficam no MESMO banco: dá para gravar trechos e
///    marcar o documento como "Indexed" numa única transação.
///  - Filtros relacionais (por documento, por data) + busca vetorial na mesma query.
///  - Menos uma peça de infraestrutura para operar.
///
/// SQL escrito à mão (Npgsql puro): as queries vetoriais são o assunto principal
/// deste projeto, então elas ficam explícitas em vez de escondidas num ORM.
/// </summary>
public sealed class KnowledgeStore(NpgsqlDataSource db, ILlmClient llm)
{
    /// <summary>Cria extensão, tabelas e índice HNSW. Idempotente.</summary>
    public static async Task EnsureSchemaAsync(string connectionString, int dimensions, CancellationToken ct = default)
    {
        // Conexão "crua" (sem UseVector) porque o tipo vector ainda pode não existir.
        await using var conn = new NpgsqlConnection(connectionString);
        for (var attempt = 1; ; attempt++)
        {
            try { await conn.OpenAsync(ct); break; }
            catch (NpgsqlException) when (attempt < 15) { await Task.Delay(2000, ct); }
        }

        await using var cmd = new NpgsqlCommand($"""
            CREATE EXTENSION IF NOT EXISTS vector;

            CREATE TABLE IF NOT EXISTS documents (
                id          uuid PRIMARY KEY,
                title       text NOT NULL,
                content     text NOT NULL,
                status      text NOT NULL,
                chunk_count int  NOT NULL DEFAULT 0,
                error       text,
                created_at  timestamptz NOT NULL DEFAULT now(),
                indexed_at  timestamptz
            );

            CREATE TABLE IF NOT EXISTS chunks (
                document_id uuid NOT NULL REFERENCES documents(id) ON DELETE CASCADE,
                position    int  NOT NULL,
                text        text NOT NULL,
                embedding   vector({dimensions}) NOT NULL,
                PRIMARY KEY (document_id, position)
            );

            -- HNSW + cosseno: busca aproximada rápida. Operador correspondente: <=>
            CREATE INDEX IF NOT EXISTS chunks_embedding_hnsw
                ON chunks USING hnsw (embedding vector_cosine_ops);

            CREATE INDEX IF NOT EXISTS documents_status_idx ON documents (status, created_at);
            """, conn);

        // API e servidor MCP sobem juntos e podem rodar isto ao mesmo tempo:
        // um CREATE concorrente pode falhar com violação de unicidade no catálogo. Basta tentar de novo.
        for (var attempt = 1; ; attempt++)
        {
            try { await cmd.ExecuteNonQueryAsync(ct); break; }
            catch (PostgresException) when (attempt < 3) { await Task.Delay(500 * attempt, ct); }
        }
    }

    public async Task<Guid> CreateDocumentAsync(string title, string content, CancellationToken ct)
    {
        var id = Guid.CreateVersion7();
        await using var cmd = db.CreateCommand(
            "INSERT INTO documents (id, title, content, status) VALUES ($1, $2, $3, 'Queued')");
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(title);
        cmd.Parameters.AddWithValue(content);
        await cmd.ExecuteNonQueryAsync(ct);
        return id;
    }

    public async Task<(string Title, string Content, string Status)?> GetDocumentAsync(Guid id, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT title, content, status FROM documents WHERE id = $1");
        cmd.Parameters.AddWithValue(id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? (r.GetString(0), r.GetString(1), r.GetString(2)) : null;
    }

    public async Task<IReadOnlyList<DocumentInfo>> ListDocumentsAsync(CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("""
            SELECT id, title, status, chunk_count, error, created_at, indexed_at
            FROM documents ORDER BY created_at DESC LIMIT 200
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<DocumentInfo>();
        while (await r.ReadAsync(ct))
            list.Add(new DocumentInfo(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetInt32(3),
                r.IsDBNull(4) ? null : r.GetString(4), r.GetFieldValue<DateTimeOffset>(5),
                r.IsDBNull(6) ? null : r.GetFieldValue<DateTimeOffset>(6)));
        return list;
    }

    /// <summary>
    /// "Reivindica" o documento para indexação: só passa de Queued/Failed para Indexing.
    /// Se a mesma mensagem do Kafka for entregue duas vezes, a segunda não consegue
    /// reivindicar um documento já Indexed e é descartada (consumer idempotente).
    /// </summary>
    public async Task<bool> TryClaimAsync(Guid id, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("""
            UPDATE documents SET status = 'Indexing', error = NULL
            WHERE id = $1 AND status IN ('Queued', 'Failed', 'Indexing')
            """);
        cmd.Parameters.AddWithValue(id);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    /// <summary>Substitui todos os trechos do documento e marca como Indexed, numa transação.</summary>
    public async Task ReplaceChunksAsync(Guid documentId, IReadOnlyList<string> chunks, CancellationToken ct)
    {
        // Embeddings ANTES de abrir a transação: chamadas de rede não devem segurar locks no banco.
        var vectors = new List<Vector>(chunks.Count);
        foreach (var chunk in chunks)
            vectors.Add(new Vector(await llm.EmbedAsync(chunk, ct)));

        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        await using (var del = new NpgsqlCommand("DELETE FROM chunks WHERE document_id = $1", conn, tx))
        {
            del.Parameters.AddWithValue(documentId);
            await del.ExecuteNonQueryAsync(ct);
        }

        // COPY binário: a forma mais rápida de inserir muitas linhas no Postgres.
        await using (var writer = await conn.BeginBinaryImportAsync(
            "COPY chunks (document_id, position, text, embedding) FROM STDIN (FORMAT BINARY)", ct))
        {
            for (var i = 0; i < chunks.Count; i++)
            {
                await writer.StartRowAsync(ct);
                await writer.WriteAsync(documentId, ct);
                await writer.WriteAsync(i, ct);
                await writer.WriteAsync(chunks[i], ct);
                await writer.WriteAsync(vectors[i], ct);
            }
            await writer.CompleteAsync(ct);
        }

        await using (var upd = new NpgsqlCommand("""
            UPDATE documents SET status = 'Indexed', chunk_count = $2, indexed_at = now() WHERE id = $1
            """, conn, tx))
        {
            upd.Parameters.AddWithValue(documentId);
            upd.Parameters.AddWithValue(chunks.Count);
            await upd.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
    }

    public async Task MarkFailedAsync(Guid id, string error, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("UPDATE documents SET status = 'Failed', error = $2 WHERE id = $1");
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(error);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Busca semântica: top-k trechos por similaridade de cosseno.</summary>
    public async Task<IReadOnlyList<SearchHit>> SearchAsync(string query, int topK, CancellationToken ct)
    {
        var embedding = new Vector(await llm.EmbedAsync(query, ct));
        await using var cmd = db.CreateCommand("""
            SELECT c.document_id, d.title, c.position, c.text, 1 - (c.embedding <=> $1) AS score
            FROM chunks c JOIN documents d ON d.id = c.document_id
            ORDER BY c.embedding <=> $1
            LIMIT $2
            """);
        cmd.Parameters.AddWithValue(embedding);
        cmd.Parameters.AddWithValue(Math.Clamp(topK, 1, 20));

        await using var r = await cmd.ExecuteReaderAsync(ct);
        var hits = new List<SearchHit>();
        while (await r.ReadAsync(ct))
            hits.Add(new SearchHit(r.GetGuid(0), r.GetString(1), r.GetInt32(2), r.GetString(3), Math.Round(r.GetDouble(4), 4)));
        return hits;
    }

    /// <summary>Documentos parados em Queued há muito tempo (a mensagem pode não ter chegado ao Kafka).</summary>
    public async Task<IReadOnlyList<Guid>> FindStuckAsync(TimeSpan olderThan, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("""
            SELECT id FROM documents
            WHERE status = 'Queued' AND created_at < now() - $1
            LIMIT 100
            """);
        cmd.Parameters.AddWithValue(olderThan);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var ids = new List<Guid>();
        while (await r.ReadAsync(ct)) ids.Add(r.GetGuid(0));
        return ids;
    }
}
