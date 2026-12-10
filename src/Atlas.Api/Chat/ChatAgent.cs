using System.Diagnostics;
using Atlas.Core.Llm;

namespace Atlas.Api.Chat;

/// <summary>Evento emitido durante o raciocínio do agente (vai para o navegador via SSE).</summary>
public sealed record AgentEvent(string Type, object Data);

/// <summary>
/// Agente de perguntas e respostas sobre a base de conhecimento.
///
/// Loop clássico de agente (ReAct simplificado):
///   pergunta → LLM decide → (chama tool MCP → resultado volta ao LLM)* → resposta final
///
/// Cada etapa é emitida como evento: a UI mostra o "trace" (qual tool, com quais
/// argumentos, quanto tempo levou, o que voltou). Transparência é o que faz um
/// usuário confiar numa resposta de IA — e é ótimo para depurar.
/// </summary>
public sealed class ChatAgent(ILlmClient llm, McpToolGateway mcp, ILogger<ChatAgent> logger)
{
    private const int MaxIterations = 5;

    private const string SystemPrompt = """
        Você é o Atlas, assistente de engenharia de um time de software.
        Responda SOMENTE com base no que as tools retornarem. Se a base não tiver a resposta, diga isso.
        Sempre use search_knowledge antes de responder. Use get_document se precisar do documento inteiro.
        Cite as fontes no formato [titulo#n] logo após cada afirmação. Responda em português, de forma objetiva.
        """;

    public async IAsyncEnumerable<AgentEvent> RunAsync(
        IReadOnlyList<ChatMessage> history,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var tools = await mcp.GetToolsAsync(ct);
        yield return new AgentEvent("tools", tools.Select(t => t.Name));

        var messages = new List<ChatMessage> { ChatMessage.System(SystemPrompt) };
        messages.AddRange(history.TakeLast(10)); // janela de contexto: últimas 10 mensagens

        for (var i = 0; i < MaxIterations; i++)
        {
            var sw = Stopwatch.StartNew();
            var result = await llm.ChatAsync(messages, tools, ct);
            yield return new AgentEvent("llm", new { model = llm.ModelName, round = i + 1, ms = sw.ElapsedMilliseconds, wantsTools = result.WantsTools });

            if (!result.WantsTools)
            {
                yield return new AgentEvent("answer", new { content = result.Content ?? "" });
                yield break;
            }

            messages.Add(new ChatMessage("assistant", result.Content, result.ToolCalls));
            foreach (var call in result.ToolCalls)
            {
                yield return new AgentEvent("tool_call", new { id = call.Id, name = call.Name, arguments = call.ArgumentsJson });

                sw.Restart();
                string output;
                try
                {
                    output = await mcp.CallAsync(call.Name, call.ArgumentsJson, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Erro de tool volta para o LLM como resultado: ele pode tentar outra abordagem.
                    logger.LogWarning(ex, "Tool MCP {Tool} falhou", call.Name);
                    output = $$"""{"error":"{{ex.Message.Replace("\"", "'")}}"}""";
                }

                yield return new AgentEvent("tool_result", new { id = call.Id, name = call.Name, ms = sw.ElapsedMilliseconds, output });
                messages.Add(ChatMessage.Tool(call.Id, output));
            }
        }

        yield return new AgentEvent("answer", new { content = "Não consegui concluir dentro do limite de passos. Tente uma pergunta mais específica." });
    }
}
