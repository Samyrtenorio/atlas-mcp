using System.Text.Json;
using System.Text.Json.Nodes;
using Atlas.Core.Llm;
using ModelContextProtocol.Client;

namespace Atlas.Api.Chat;

/// <summary>
/// Ponte entre o agente e o servidor MCP.
///
/// A API NÃO conhece as tools em tempo de compilação: ela pergunta ao servidor
/// MCP quais existem (tools/list), converte o JSON Schema de cada uma para o
/// formato de function calling do LLM e, quando o LLM pede, executa via tools/call.
/// Adicionar uma tool nova no Atlas.Mcp faz ela aparecer aqui sem mudar uma linha.
/// </summary>
public sealed class McpToolGateway(IConfiguration config, ILogger<McpToolGateway> logger) : IAsyncDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IMcpClient? _client;
    private IReadOnlyList<ToolDefinition>? _tools;

    public async Task<IReadOnlyList<ToolDefinition>> GetToolsAsync(CancellationToken ct)
    {
        var client = await GetClientAsync(ct);
        if (_tools is not null) return _tools;

        var tools = await client.ListToolsAsync(cancellationToken: ct);
        _tools = tools.Select(t => new ToolDefinition(
            t.Name,
            t.Description ?? "",
            JsonNode.Parse(t.JsonSchema.GetRawText())!.AsObject())).ToList();

        logger.LogInformation("Tools MCP descobertas: {Tools}", string.Join(", ", _tools.Select(t => t.Name)));
        return _tools;
    }

    public async Task<string> CallAsync(string name, string argumentsJson, CancellationToken ct)
    {
        var client = await GetClientAsync(ct);
        var args = JsonSerializer.Deserialize<Dictionary<string, object?>>(argumentsJson) ?? [];
        var result = await client.CallToolAsync(name, args, cancellationToken: ct);

        // O resultado MCP é uma lista de "content blocks" (texto, imagem, recurso...).
        // Lemos pelo JSON do protocolo para não depender dos nomes de classes do SDK.
        var node = JsonSerializer.SerializeToNode(result);
        var texts = node?["content"]?.AsArray()
            .Select(c => c?["text"]?.GetValue<string>())
            .Where(t => t is not null) ?? [];
        return string.Join("\n", texts);
    }

    private async Task<IMcpClient> GetClientAsync(CancellationToken ct)
    {
        if (_client is not null) return _client;
        await _lock.WaitAsync(ct);
        try
        {
            _client ??= await McpClientFactory.CreateAsync(
                new SseClientTransport(new SseClientTransportOptions
                {
                    Name = "atlas-api",
                    Endpoint = new Uri(config["Mcp:Endpoint"] ?? "http://localhost:8090/mcp"),
                }),
                cancellationToken: ct);
            return _client;
        }
        finally { _lock.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        if (_client is not null) await _client.DisposeAsync();
    }
}
