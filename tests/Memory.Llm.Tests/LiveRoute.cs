using System.Collections.Concurrent;
using System.Globalization;
using Memory.Llm;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;
using Ziarno;

namespace Memory.LiveTests;

internal sealed class LiveRoute : ILlmUsageSink
{
    internal static (IConfiguration Config, LiveRoute Usage) Add(ServiceCollection services, string? database = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Llm:ChatProvider"] = "Ziarno",
            ["Llm:EmbeddingProvider"] = "Ziarno",
            ["Llm:Ziarno:Tasks:Extract"] = "memory-extract",
            ["Ziarno:Providers:openai:Type"] = "OpenAI",
            ["Ziarno:Providers:openai:ApiKey"] = Environment.GetEnvironmentVariable("MEMORY_TEST_OPENAI_KEY"),
            ["Ziarno:Models:chat:Provider"] = "openai",
            ["Ziarno:Models:chat:Model"] = "gpt-6-luna",
            ["Ziarno:Models:chat:Reasoning"] = "low",
            ["Ziarno:Tasks:memory-chat:Model"] = "chat",
            ["Ziarno:Tasks:memory-extract:Model"] = "chat",
            ["Ziarno:Tasks:memory-extract:MaxOutputTokens"] = database is null ? "256" : "1536",
            ["Storage:ConnectionString"] = database,
            ["Linking:Enabled"] = "false",
            ["GraphRetrieval:Enabled"] = "false",
            ["Ziarno:Retry:MaxRetries"] = "0",
            ["Ziarno:UseKnownPricing"] = "true",
            ["Ziarno:Embeddings:memory-embed:Provider"] = "openai",
            ["Ziarno:Embeddings:memory-embed:Model"] = "text-embedding-3-large",
            ["Ziarno:Embeddings:memory-embed:Dimensions"] = "3072",
        }).Build();

        services.AddMemoryLlm(config);
        if (Environment.GetEnvironmentVariable("MEMORY_TEST_OPENAI_ORG") is { Length: > 0 } organization)
        {
            // This isolated test container has one provider and no fallback.
            services.ConfigureHttpClientDefaults(client => client.ConfigureHttpClient(http =>
                http.DefaultRequestHeaders.Add("OpenAI-Organization", organization)));
        }
        var usage = new LiveRoute();
        services.AddSingleton<ILlmUsageSink>(usage);
        services.AddSingleton<IConfiguration>(config);
        return (config, usage);
    }

    public ConcurrentQueue<LlmUsageRecord> Records { get; } = new();

    public ValueTask RecordAsync(LlmUsageRecord record, CancellationToken cancellationToken)
    {
        Records.Enqueue(record);
        return ValueTask.CompletedTask;
    }

    public void Report(ITestOutputHelper output)
    {
        var index = 0;
        foreach (var record in Records)
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"USAGE {++index} {record.Task} {record.InputTokens} {record.OutputTokens} {record.Cost:0.000000000} {record.Currency} {record.TokenSource}"));
    }
}

public sealed class LiveZiarnoFactAttribute : FactAttribute
{
    public LiveZiarnoFactAttribute(bool requiresPostgres = false)
    {
        if (Environment.GetEnvironmentVariable("RUN_LIVE_TESTS") != "1" ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORY_TEST_OPENAI_KEY")))
            Skip = "Opt in with RUN_LIVE_TESTS=1 and MEMORY_TEST_OPENAI_KEY for paid Ziarno calls.";
        else if (requiresPostgres && Environment.GetEnvironmentVariable("MEMORY_TEST_PG") != "1")
            Skip = "The live pipeline also requires an isolated database (MEMORY_TEST_PG=1).";
    }
}
