using Atlas.Core.Knowledge;
using Atlas.Core.Llm;
using Xunit;

namespace Atlas.Core.Tests;

public class ChunkerTests
{
    [Fact]
    public void Splits_by_markdown_sections_and_keeps_heading_as_context()
    {
        var doc = "# Título\n\n## Contexto\nTexto do contexto.\n\n## Decisão\nUsar pgvector.";

        var chunks = Chunker.Split(doc);

        Assert.Equal(2, chunks.Count);
        Assert.StartsWith("Contexto\n", chunks[0]);
        Assert.StartsWith("Decisão\n", chunks[1]);
    }

    [Fact]
    public void Long_paragraph_becomes_overlapping_windows_within_limit()
    {
        var doc = "## Seção\n" + new string('a', 2000);

        var chunks = Chunker.Split(doc, maxChars: 500, overlap: 100);

        Assert.True(chunks.Count >= 4);
        Assert.All(chunks, c => Assert.True(c.Length <= 500));
    }

    [Fact]
    public void Small_paragraphs_are_grouped_together()
    {
        var doc = "## S\nUm.\n\nDois.\n\nTrês.";
        Assert.Single(Chunker.Split(doc));
    }
}

public class FakeEmbeddingTests
{
    [Fact]
    public async Task Similar_texts_are_closer_than_unrelated_texts()
    {
        var llm = new FakeLlmClient();
        var a = await llm.EmbedAsync("latência alta na API de pagamentos", default);
        var b = await llm.EmbedAsync("o que fazer com latência na API de pagamentos?", default);
        var c = await llm.EmbedAsync("onboarding do time e escala de plantão", default);

        static double Cos(float[] x, float[] y) => x.Zip(y, (p, q) => (double)p * q).Sum();

        Assert.True(Cos(a, b) > Cos(a, c));
    }

    [Fact]
    public async Task Embeddings_are_deterministic_and_normalized()
    {
        var llm = new FakeLlmClient();
        var v1 = await llm.EmbedAsync("idempotência", default);
        var v2 = await llm.EmbedAsync("idempotência", default);

        Assert.Equal(v1, v2);
        Assert.InRange(Math.Sqrt(v1.Sum(x => x * x)), 0.999, 1.001);
    }
}
