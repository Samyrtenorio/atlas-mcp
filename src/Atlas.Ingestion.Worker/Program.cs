using Atlas.Core;
using Atlas.Core.Knowledge;
using Atlas.Ingestion.Worker;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddAtlasCore(builder.Configuration);
builder.Services.AddHostedService<IngestionConsumer>();

var host = builder.Build();
await KnowledgeStore.EnsureSchemaAsync(
    builder.Configuration.GetConnectionString("Postgres")!, builder.Configuration.EmbeddingDimensions());
await host.RunAsync();
