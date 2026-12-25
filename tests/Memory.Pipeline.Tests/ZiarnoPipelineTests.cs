using Memory.Domain;
using Memory.LiveTests;
using Memory.Storage;
using Memory.Storage.Tests;
using Memory.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;
using Ziarno;

namespace Memory.Pipeline.Tests;

[Collection(nameof(LivePgCollection))]
public sealed class ZiarnoPipelineTests(LivePgFixture fixture, ITestOutputHelper output)
{
    [LiveZiarnoFact(requiresPostgres: true)]
    public async Task ExtractEmbedRecallAndVerifyWithPublicProvider()
    {
        var services = new ServiceCollection();
        var (config, usage) = LiveRoute.Add(services, fixture.AppConnectionString);
        services.AddMemoryTenancy();
        services.AddMemoryStorage(config);
        services.AddMemoryPipeline(config);
        await using var host = services.BuildServiceProvider();
        using var tenant = host.GetRequiredService<ITenantContext>()
            .BeginScope(new(fixture.Org, fixture.User, fixture.Project));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var ct = timeout.Token;

        try
        {
            await using var writer = host.CreateAsyncScope();
            var ingest = writer.ServiceProvider.GetRequiredService<IIngestionPipeline>();
            var receipt = await ingest.IngestAsync(new("harbor-example",
                "The night ferry boards at Pier 12.", ForceSave: true), ct);
            Assert.NotEmpty(receipt.Notes);

            await using var reader = host.CreateAsyncScope();
            var db = reader.ServiceProvider.GetRequiredService<MemoryDbContext>();
            var first = receipt.Notes[0];
            var embedding = await db.NoteEmbeddings.AsNoTracking().SingleAsync(e => e.NoteId == first, ct);
            Assert.Equal(3072, embedding.Embedding.Length);

            var evidence = reader.ServiceProvider.GetRequiredService<EvidenceService>();
            var recalled = await evidence.RecallAsync(new("night ferry", Mode: "hybrid"), ct);
            var packet = recalled switch
            {
                EvidencePacket success => success,
                InvalidRecall problem => throw new Xunit.Sdk.XunitException(problem.Error),
                null => throw new Xunit.Sdk.XunitException("Missing evidence result."),
            };
            var quote = Assert.Single(packet.Items, item => item.EpisodeId == receipt.EpisodeId?.Value &&
                item.Text.Contains("12", StringComparison.Ordinal));
            Assert.True((await evidence.VerifyAsync(new(quote.NoteId, quote.Start, quote.Text), ct)).Verified);
            Assert.Contains(usage.Records, r => r.Task == "memory-extract");
            Assert.Equal(2, usage.Records.Count(r => r.Operation == "embeddings"));
            Assert.All(usage.Records, r => Assert.Equal(UsageTokenSource.Provider, r.TokenSource));
        }
        finally
        {
            usage.Report(output);
        }
    }
}
