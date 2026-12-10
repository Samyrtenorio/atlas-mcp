using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Atlas.Core.Llm;

/// <summary>
/// "LLM" determinístico para rodar sem chave de API (demo, CI, entrevista ao vivo).
///
/// - Embeddings: feature hashing (bag of words → 384 dimensões, normalizado).
/// - Chat: segue o protocolo de tool calling. Na 1ª rodada chama a tool de busca
///   do servidor MCP com a pergunta do usuário; na 2ª monta a resposta a partir
///   dos trechos retornados, citando as fontes.
/// </summary>
public sealed partial class FakeLlmClient : ILlmClient
{
    private const int Dims = 384;
    public string ModelName => "fake-deterministic";
    public int EmbeddingDimensions => Dims;

    public Task<float[]> EmbedAsync(string text, CancellationToken ct)
    {
        var vec = new float[Dims];
        foreach (var token in Tokenize(text))
        {
            var h = StableHash(token);
            vec[(int)(h % Dims)] += (h & 1) == 0 ? 1f : -1f;
        }
        var norm = MathF.Sqrt(vec.Sum(v => v * v));
        if (norm > 0) for (var i = 0; i < Dims; i++) vec[i] /= norm;
        return Task.FromResult(vec);
    }

    public Task<ChatResult> ChatAsync(IReadOnlyList<ChatMessage> messages, IReadOnlyList<ToolDefinition> tools, CancellationToken ct)
    {
        var question = messages.Last(m => m.Role == "user").Content ?? "";
        var toolResults = messages.Where(m => m.Role == "tool").ToList();

        if (toolResults.Count == 0 && tools.Any(t => t.Name == "search_knowledge"))
        {
            return Task.FromResult(new ChatResult(null,
                [new ToolCall("call_1", "search_knowledge", new JsonObject { ["query"] = question, ["topK"] = 4 }.ToJsonString())]));
        }

        // Resposta: as frases dos trechos que mais compartilham palavras com a pergunta.
        var qTokens = Tokenize(question).ToHashSet();
        var hits = toolResults
            .SelectMany(m => (JsonNode.Parse(m.Content ?? "[]") as JsonArray) ?? new JsonArray())
            .Select(n => (Source: n?["source"]?.GetValue<string>() ?? "", Text: n?["text"]?.GetValue<string>() ?? ""))
            .Where(h => h.Text.Length > 0)
            .ToList();

        if (hits.Count == 0)
            return Task.FromResult(new ChatResult("Não encontrei nada na base de conhecimento sobre isso. Tente reformular ou envie um documento relacionado.", []));

        var sentences = hits
            .SelectMany(h => Sentence().Split(h.Text).Select(s => (h.Source, Sentence: s.Trim())))
            .Where(s => s.Sentence.Length > 25 && !s.Sentence.StartsWith('#'))
            .Select(s => (s.Source, s.Sentence, Score: Tokenize(s.Sentence).Count(qTokens.Contains)))
            .Where(s => s.Score > 0)
            .OrderByDescending(s => s.Score)
            .Take(3)
            .ToList();

        var sb = new StringBuilder("Com base na documentação interna:\n\n");
        foreach (var s in sentences) sb.Append("• ").Append(s.Sentence).Append($" [{s.Source}]\n");
        if (sentences.Count == 0) sb.Append("• ").Append(hits[0].Text[..Math.Min(240, hits[0].Text.Length)]).Append($"… [{hits[0].Source}]\n");
        return Task.FromResult(new ChatResult(sb.ToString().TrimEnd(), []));
    }

    private static IEnumerable<string> Tokenize(string text)
    {
        var normalized = new string(text.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray())
            .ToLowerInvariant();
        return Word().Matches(normalized).Select(m => m.Value).Where(w => w.Length > 2 && !StopWords.Contains(w));
    }

    private static readonly HashSet<string> StopWords =
        ["que", "para", "com", "uma", "como", "por", "dos", "das", "nos", "nas", "the", "and", "qual", "quais", "sao", "esta", "isso"];

    private static uint StableHash(string s)
    {
        var h = 2166136261u;
        foreach (var c in s) { h ^= c; h *= 16777619u; }
        return h;
    }

    [GeneratedRegex(@"[a-z0-9]+")] private static partial Regex Word();
    [GeneratedRegex(@"(?<=[.!?])\s+|\n+")] private static partial Regex Sentence();
}
