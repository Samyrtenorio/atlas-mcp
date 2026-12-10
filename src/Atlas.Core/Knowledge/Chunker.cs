using System.Text;

namespace Atlas.Core.Knowledge;

/// <summary>
/// Divide um documento em trechos para indexação.
///
/// Estratégia "recursiva" (a mesma ideia do RecursiveCharacterTextSplitter do LangChain):
///   1. tenta quebrar por títulos Markdown (seções inteiras são a melhor unidade de sentido);
///   2. se a seção ainda é grande, quebra por parágrafos;
///   3. em último caso, por janelas de caracteres com sobreposição.
/// Cada trecho carrega o título da seção, para não perder contexto quando é lido sozinho.
/// </summary>
public static class Chunker
{
    public static IReadOnlyList<string> Split(string text, int maxChars = 800, int overlap = 120)
    {
        var chunks = new List<string>();
        foreach (var (heading, body) in Sections(text.Replace("\r\n", "\n")))
        {
            var prefix = string.IsNullOrEmpty(heading) ? "" : heading + "\n";
            var budget = maxChars - prefix.Length;
            var current = new StringBuilder();

            foreach (var paragraph in body.Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (current.Length + paragraph.Length + 2 <= budget)
                {
                    if (current.Length > 0) current.Append("\n\n");
                    current.Append(paragraph);
                    continue;
                }

                if (current.Length > 0) { chunks.Add(prefix + current); current.Clear(); }

                if (paragraph.Length <= budget) { current.Append(paragraph); continue; }

                // Parágrafo gigante: janelas com sobreposição.
                for (var start = 0; start < paragraph.Length; start += budget - overlap)
                {
                    var len = Math.Min(budget, paragraph.Length - start);
                    chunks.Add(prefix + paragraph.Substring(start, len));
                    if (start + len >= paragraph.Length) break;
                }
            }
            if (current.Length > 0) chunks.Add(prefix + current);
        }
        return chunks;
    }

    private static IEnumerable<(string Heading, string Body)> Sections(string text)
    {
        string heading = "";
        var body = new StringBuilder();
        foreach (var line in text.Split('\n'))
        {
            if (line.StartsWith('#'))
            {
                if (body.ToString().Trim().Length > 0) yield return (heading, body.ToString().Trim());
                heading = line.TrimStart('#', ' ');
                body.Clear();
            }
            else body.AppendLine(line);
        }
        if (body.ToString().Trim().Length > 0) yield return (heading, body.ToString().Trim());
    }
}
