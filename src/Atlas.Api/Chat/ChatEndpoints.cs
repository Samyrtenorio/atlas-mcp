using System.Text.Json;
using Atlas.Core.Llm;

namespace Atlas.Api.Chat;

public sealed record ChatRequest(IReadOnlyList<ChatTurn> Messages);
public sealed record ChatTurn(string Role, string Content);

public static class ChatEndpoints
{
    public static IEndpointRouteBuilder MapChat(this IEndpointRouteBuilder app)
    {
        // POST + text/event-stream: o navegador lê o corpo como stream (fetch + ReadableStream).
        // EventSource não serve aqui porque só faz GET e não envia corpo.
        app.MapPost("/api/chat", async (ChatRequest request, ChatAgent agent, HttpContext http, CancellationToken ct) =>
        {
            http.Response.Headers.ContentType = "text/event-stream";
            http.Response.Headers.CacheControl = "no-cache";
            http.Response.Headers["X-Accel-Buffering"] = "no";

            var history = request.Messages
                .Where(m => m.Role is "user" or "assistant" && !string.IsNullOrWhiteSpace(m.Content))
                .Select(m => new ChatMessage(m.Role, m.Content))
                .ToList();

            try
            {
                await foreach (var evt in agent.RunAsync(history, ct))
                    await Write(http, evt.Type, evt.Data, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await Write(http, "error", new { message = "Falha ao processar a pergunta.", detail = ex.Message }, ct);
            }
            await Write(http, "done", new { }, ct);
        }).WithTags("Chat").WithSummary("Pergunta ao agente (resposta em Server-Sent Events)");

        return app;
    }

    private static async Task Write(HttpContext http, string type, object data, CancellationToken ct)
    {
        await http.Response.WriteAsync($"event: {type}\ndata: {JsonSerializer.Serialize(data, JsonSerializerOptions.Web)}\n\n", ct);
        await http.Response.Body.FlushAsync(ct);
    }
}
