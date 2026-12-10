using Atlas.Api.Chat;
using Atlas.Api.Documents;
using Atlas.Core;
using Atlas.Core.Knowledge;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddAtlasCore(builder.Configuration);   // LLM + pgvector + KnowledgeStore
builder.Services.AddSingleton<DocumentPublisher>();      // Kafka producer (thread-safe, 1 por processo)
builder.Services.AddSingleton<McpToolGateway>();         // Cliente MCP
builder.Services.AddScoped<ChatAgent>();
builder.Services.AddHostedService<StuckDocumentReconciler>();
builder.Services.AddHostedService<SampleSeeder>();

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:5173"])
    .AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

await KnowledgeStore.EnsureSchemaAsync(
    builder.Configuration.GetConnectionString("Postgres")!, builder.Configuration.EmbeddingDimensions());

app.UseExceptionHandler();
app.UseCors();
app.MapOpenApi();
app.MapScalarApiReference();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapDocuments();
app.MapChat();

app.Run();
