using Atlas.Core;
using Atlas.Core.Knowledge;

// O mesmo servidor MCP roda em dois "transportes":
//   • HTTP (padrão)  → usado pelo Atlas.Api e por clientes remotos (Cursor, Claude via URL).
//   • stdio (--stdio) → o cliente inicia o processo e conversa por stdin/stdout (Claude Desktop).
// As tools são exatamente as mesmas: o transporte é só um detalhe de infraestrutura.

if (args.Contains("--stdio"))
{
    var host = Host.CreateApplicationBuilder(args);
    // Em stdio, o stdout É o canal do protocolo. Qualquer log lá corrompe o JSON-RPC,
    // então todo log vai para o stderr.
    host.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
    host.Services.AddAtlasCore(host.Configuration);
    host.Services.AddMcpServer().WithStdioServerTransport().WithToolsFromAssembly();
    await host.Build().RunAsync();
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddAtlasCore(builder.Configuration);
builder.Services.AddMcpServer().WithHttpTransport().WithToolsFromAssembly();

var app = builder.Build();

await KnowledgeStore.EnsureSchemaAsync(
    builder.Configuration.GetConnectionString("Postgres")!, builder.Configuration.EmbeddingDimensions());

app.MapGet("/health", () => Results.Ok(new { status = "ok", server = "atlas-mcp" }));
app.MapMcp("/mcp"); // Streamable HTTP em /mcp (e SSE legado em /mcp/sse)

app.Run();
