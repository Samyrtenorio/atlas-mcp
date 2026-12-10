using System.ComponentModel;
using System.Text.Json;
using Atlas.Core.Knowledge;
using ModelContextProtocol.Server;

namespace Atlas.Mcp.Tools;

/// <summary>
/// Tools expostas pelo servidor MCP.
///
/// O que é MCP: um protocolo aberto (JSON-RPC) para conectar LLMs a ferramentas e
/// dados. Em vez de cada app de IA criar sua própria integração com a nossa base
/// de conhecimento, expomos UMA vez via MCP e qualquer cliente compatível usa:
/// Claude Desktop, Cursor, VS Code, ou o próprio Atlas.Api.
///
/// Como funciona aqui:
///  - [McpServerToolType] marca a classe; [McpServerTool] marca cada tool.
///  - O SDK gera o JSON Schema dos parâmetros a partir da assinatura do método
///    e das [Description] — é isso que o LLM lê para decidir quando e como chamar.
///  - Parâmetros que são serviços (KnowledgeStore) vêm da injeção de dependência
///    e NÃO aparecem no schema.
/// </summary>
[McpServerToolType]
public static class KnowledgeTools
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [McpServerTool(Name = "search_knowledge")]
    [Description("Busca semântica na base de conhecimento de engenharia (ADRs, runbooks, guias). " +
                 "Use para responder perguntas sobre arquitetura, decisões técnicas, incidentes e processos. " +
                 "Retorna os trechos mais relevantes com fonte e score de similaridade.")]
    public static async Task<string> SearchKnowledge(
        KnowledgeStore store,
        [Description("Pergunta ou termos de busca em linguagem natural")] string query,
        [Description("Quantos trechos retornar (1 a 10)")] int topK = 4,
        CancellationToken cancellationToken = default)
    {
        var hits = await store.SearchAsync(query, Math.Clamp(topK, 1, 10), cancellationToken);
        return JsonSerializer.Serialize(hits.Select(h => new
        {
            source = h.Source,
            documentId = h.DocumentId,
            score = h.Score,
            text = h.Text,
        }), Json);
    }

    [McpServerTool(Name = "list_documents")]
    [Description("Lista os documentos da base de conhecimento com título, status de indexação e quantidade de trechos.")]
    public static async Task<string> ListDocuments(KnowledgeStore store, CancellationToken cancellationToken = default)
    {
        var docs = await store.ListDocumentsAsync(cancellationToken);
        return JsonSerializer.Serialize(docs.Select(d => new { d.Id, d.Title, d.Status, d.ChunkCount }), Json);
    }

    [McpServerTool(Name = "get_document")]
    [Description("Retorna o conteúdo completo de um documento pelo id. Use depois de search_knowledge " +
                 "quando precisar do contexto inteiro, não só do trecho.")]
    public static async Task<string> GetDocument(
        KnowledgeStore store,
        [Description("Id (UUID) do documento, como retornado por search_knowledge ou list_documents")] string documentId,
        CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(documentId, out var id))
            return """{"error":"documentId inválido: informe um UUID"}""";

        var doc = await store.GetDocumentAsync(id, cancellationToken);
        return doc is null
            ? """{"error":"documento não encontrado"}"""
            : JsonSerializer.Serialize(new { id, title = doc.Value.Title, status = doc.Value.Status, content = doc.Value.Content }, Json);
    }
}
