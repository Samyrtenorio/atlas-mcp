using Atlas.Core.Knowledge;
using Atlas.Core.Llm;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Atlas.Core;

public static class ServiceCollectionExtensions
{
    /// <summary>Registra LLM (Fake ou OpenAI-compatible), data source com pgvector e o KnowledgeStore.</summary>
    public static IServiceCollection AddAtlasCore(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<LlmOptions>(config.GetSection("Llm"));
        if ((config["Llm:Provider"] ?? "Fake").Equals("OpenAI", StringComparison.OrdinalIgnoreCase))
            services.AddHttpClient<ILlmClient, OpenAiCompatibleClient>();
        else
            services.AddSingleton<ILlmClient, FakeLlmClient>();

        services.AddSingleton(_ =>
        {
            var builder = new NpgsqlDataSourceBuilder(config.GetConnectionString("Postgres"));
            builder.UseVector(); // ensina o Npgsql a ler/escrever o tipo "vector"
            return builder.Build();
        });
        services.AddSingleton<KnowledgeStore>();
        return services;
    }

    public static int EmbeddingDimensions(this IConfiguration config) =>
        (config["Llm:Provider"] ?? "Fake").Equals("OpenAI", StringComparison.OrdinalIgnoreCase)
            ? int.Parse(config["Llm:EmbeddingDimensions"] ?? "1536")
            : 384;
}
