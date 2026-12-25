using Memory.Llm.Providers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Memory.Llm;

public static class LlmServiceCollectionExtensions
{
    public static IServiceCollection AddMemoryLlm(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<LlmOptions>()
            .Bind(configuration.GetSection(LlmOptions.SectionName))
            .Validate(o => o.ChatProvider != LlmProviderKind.Ziarno ||
                o.Ziarno.Tasks.All(t => MemoryOperations.All.Contains(t.Key) && !string.IsNullOrWhiteSpace(t.Value)
                    && configuration.GetSection($"Ziarno:Tasks:{t.Value}").Exists()),
                "Llm:Ziarno:Tasks must map known operations to configured Ziarno tasks.")
            .ValidateOnStart();

        var useZiarno = string.Equals(configuration["Llm:ChatProvider"], "Ziarno", StringComparison.OrdinalIgnoreCase)
            || string.Equals(configuration["Llm:EmbeddingProvider"], "Ziarno", StringComparison.OrdinalIgnoreCase);
        services.AddZiarno(configuration, validateOnStart: useZiarno)
            .AddOpenAI()
            .AddGoogle()
            .AddAnthropic()
            .AddOllama();

        services.AddSingleton<ILlmGateway, LlmGateway>();
        services.AddScoped<IImageDescriber, LlmImageDescriber>();

        services.AddSingleton<ImageEmbedderHolder>(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<LlmOptions>>().Value;
            var v = opts.GoogleVertex;
            if (!v.ImageEmbeddingEnabled
                || string.IsNullOrWhiteSpace(v.ProjectId)
                || string.IsNullOrWhiteSpace(v.AdcCredentialsPath))
            {
                return new ImageEmbedderHolder(null);
            }
            var tokens = new VertexAccessTokenProvider(v.AdcCredentialsPath);
            return new ImageEmbedderHolder(new VertexImageEmbedder(tokens, v.ProjectId, v.ImageEmbeddingRegion));
        });

        return services;
    }
}
