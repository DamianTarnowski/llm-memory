using Memory.Domain;
using Memory.Llm;
using Memory.Pipeline;
using Memory.Storage;
using Memory.Tenancy;
using Memory.Storage.Tests;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Memory.Pipeline.Tests;

public sealed class LivePipelineFixture : IAsyncLifetime
{
    private readonly LivePgFixture storage = new();
    public ServiceProvider Services { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        if (Environment.GetEnvironmentVariable("MEMORY_LIVE_LLM_TESTS") != "1" ||
            Environment.GetEnvironmentVariable("MEMORY_TEST_PG") != "1" ||
            !LiveLlmCreds.TryLoad(out var credentials)) return;

        await storage.InitializeAsync();
        BuildServiceProvider(credentials);
    }

    public async Task DisposeAsync()
    {
        if (Services is not null) await Services.DisposeAsync();
        await storage.DisposeAsync();
    }

    public IDisposable BeginTestScope()
    {
        var tenant = Services.GetRequiredService<ITenantContext>();
        return tenant.BeginScope(new TenantScope(storage.Org, storage.User, storage.Project));
    }

    private void BuildServiceProvider(LiveLlmCreds creds)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Storage:ConnectionString"] = storage.AppConnectionString,
            ["Storage:GraphName"] = "memory_graph",
            ["Storage:Schema"] = "memory",
            ["Linking:Enabled"] = "false",  // skip A-MEM linker in tests for predictable assertions
            ["ReflectionSchedule:Enabled"] = "false",
        };

        settings["Llm:ChatProvider"] = "AzureOpenAI";
        settings["Llm:ChatModel"] = creds.ChatDeployment;
        settings["Llm:EmbeddingProvider"] = "AzureOpenAI";
        settings["Llm:EmbeddingModel"] = creds.EmbeddingDeployment;
        settings["Llm:EmbeddingDimensions"] = "3072";
        settings["Llm:AzureOpenAi:Endpoint"] = creds.Endpoint;
        settings["Llm:AzureOpenAi:ApiKey"] = creds.ApiKey;
        settings["Llm:AzureOpenAi:ChatDeployment"] = creds.ChatDeployment;
        settings["Llm:AzureOpenAi:EmbeddingDeployment"] = creds.EmbeddingDeployment;

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));
        services.AddMemoryTenancy();
        services.AddMemoryStorage(configuration);
        services.AddMemoryLlm(configuration);
        services.AddMemoryPipeline(configuration);

        Services = services.BuildServiceProvider();
    }

}

[CollectionDefinition(nameof(LivePipelineCollection))]
public sealed class LivePipelineCollection : ICollectionFixture<LivePipelineFixture> { }
