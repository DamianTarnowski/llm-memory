using Memory.LiveTests;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;
using Ziarno;

namespace Memory.Llm.Tests;

public sealed class ZiarnoLiveTests(ITestOutputHelper output)
{
    [LiveZiarnoFact]
    public async Task GatewayRoutesChatAndEmbeddingsAndAccountsForBoth()
    {
        var services = new ServiceCollection();
        var (_, usage) = LiveRoute.Add(services);
        await using var container = services.BuildServiceProvider();
        var gateway = container.GetRequiredService<ILlmGateway>();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        const string note = "The night ferry boards at Pier 12.";
        try
        {
            var response = await gateway.GetChatFor(MemoryOperations.Extract)
                .GetResponseAsync($"{note} Reply with the pier number in digits only.", cancellationToken: limit.Token);
            Assert.Equal("12", response.Text.Trim());
            var vectors = await gateway.GetEmbeddings().GenerateAsync([note], cancellationToken: limit.Token);
            Assert.Equal(3072, Assert.Single(vectors).Vector.Length);
            Assert.Equal(2, usage.Records.Count);
            Assert.Contains(usage.Records, r => r.Task == "memory-extract");
            Assert.Contains(usage.Records, r => r.Task == "embeddings:memory-embed" && r.Operation == "embeddings");
            Assert.All(usage.Records, r =>
            {
                Assert.True(r.Success);
                Assert.Equal(UsageTokenSource.Provider, r.TokenSource);
                Assert.True(r.InputTokens > 0 && r.Cost is > 0);
            });
        }
        finally
        {
            usage.Report(output);
        }
    }
}
