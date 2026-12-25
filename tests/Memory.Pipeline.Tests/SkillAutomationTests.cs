using Memory.Domain;
using Memory.Llm;
using Memory.Pipeline.Skills;
using Memory.Storage;
using Memory.Storage.Tests;
using Memory.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Memory.Pipeline.Tests;

[Collection(nameof(LivePgCollection))]
public sealed class SkillAutomationTests(LivePgFixture fixture)
{
    private ServiceProvider Host(bool enabled = true)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Storage:ConnectionString"] = fixture.AppConnectionString,
            ["Skills:Enabled"] = enabled.ToString(),
            ["Skills:UseEmbeddings"] = "false",
        }).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddMemoryTenancy();
        services.AddMemoryStorage(config);
        services.AddMemoryLlm(config);
        services.AddMemoryPipeline(config);
        return services.BuildServiceProvider();
    }

    private IDisposable Enter(IServiceProvider sp, UserId? user = null) =>
        sp.GetRequiredService<ITenantContext>().BeginScope(new(fixture.Org, user ?? fixture.User, fixture.Project));

    private static SkillChangeSaved Saved(SkillChangeResult result) => result switch
    {
        SkillChangeSaved saved => saved,
        SkillChangeRefused refusal => throw new Xunit.Sdk.XunitException(refusal.Reason),
        null => throw new Xunit.Sdk.XunitException("Missing change result"),
    };

    [LivePgFact]
    public async Task SuggestionsNeverReplaceAnActiveSkillAndUndoPublishesANewSnapshot()
    {
        await using var host = Host();
        await using var scope = host.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        using var tenant = Enter(sp);
        var service = sp.GetRequiredService<SkillAutomation>();
        var library = sp.GetRequiredService<ISkillService>();
        var db = sp.GetRequiredService<MemoryDbContext>();
        await service.SetModeAsync(AiAutomationMode.Suggest, default);
        const string name = "check-ferry";
        var first = new SaveSkillRequest(name, "Check the departure board", "Read the schedule.", Publish: true);
        Assert.True((await library.SaveAsync(first)).Success);
        var basis = await library.GetAsync(name);
        var proposal = first with { Body = "Read the updated schedule.", Publish = false };
        Assert.False((await library.SaveAsync(proposal)).Success);
        var change = Saved(await service.SubmitAsync(proposal, basis, default));
        Assert.Equal("Suggested", change.State);
        Assert.Equal(first.Body, (await library.GetAsync(name))!.Body);

        var applied = Saved(await service.ApplyAsync(change.Id, default));
        Assert.Equal(2, applied.Version);
        Assert.Equal(proposal.Body, (await library.GetAsync(name))!.Body);
        Assert.True(await service.ApplyAsync(change.Id, default) is SkillChangeRefused);
        var restored = Saved(await service.UndoAsync(change.Id, default));
        Assert.Equal(3, restored.Version);
        Assert.Equal(first.Body, (await library.GetAsync(name))!.Body);
        Assert.True(await service.UndoAsync(change.Id, default) is SkillChangeRefused);
        Assert.Equal(3, await db.SkillVersions.CountAsync(v => v.Name == name));
        Assert.Equal(3, await db.Episodes.CountAsync(e => e.Source == "skill_automation" &&
            e.Content.Contains(change.Id.ToString())));
    }

    [LivePgFact]
    public async Task AutoExecuteIsScopedAndMayRetireTheFirstPublication()
    {
        await using var host = Host();
        await using var scope = host.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        using var tenant = Enter(sp);
        var service = sp.GetRequiredService<SkillAutomation>();
        var library = sp.GetRequiredService<ISkillService>();
        await service.SetModeAsync(AiAutomationMode.AutoExecute, default);
        var proposal = new SaveSkillRequest("ticket-check", "Check boarding tickets", "Read the ticket.");
        var change = Saved(await service.SubmitAsync(proposal, null, default));
        Assert.Equal("Applied", change.State);
        Assert.Equal(SkillStatus.Published, (await library.GetAsync(proposal.Name))!.Status);

        using (Enter(sp, fixture.SecondUser))
        {
            var review = await service.ReviewAsync(default);
            Assert.Equal("Suggest", review.Mode);
            Assert.Empty(review.Changes);
            var db = sp.GetRequiredService<MemoryDbContext>();
            Assert.False(await db.SkillChanges.AsNoTracking().AnyAsync(row => row.Id == change.Id));
            Assert.True(await service.UndoAsync(change.Id, default) is SkillChangeRefused);
        }
        Assert.Equal("Undone", Saved(await service.UndoAsync(change.Id, default)).State);
        Assert.Equal(SkillStatus.Deprecated, (await library.GetAsync(proposal.Name))!.Status);

        var untrusted = proposal with { Name = "untrusted-ticket", UntrustedInput = true };
        var held = Saved(await service.SubmitAsync(untrusted, null, default));
        Assert.Equal("Suggested", held.State);
        Assert.Equal("Dismissed", Saved(await service.UndoAsync(held.Id, default)).State);
        Assert.Null(await library.GetAsync(untrusted.Name));
    }

    [LivePgFact]
    public async Task ANewerRevisionSurvivesUndoAndStaleProposals()
    {
        await using var host = Host();
        await using var scope = host.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        using var tenant = Enter(sp);
        var service = sp.GetRequiredService<SkillAutomation>();
        var library = sp.GetRequiredService<ISkillService>();
        await service.SetModeAsync(AiAutomationMode.AutoExecute, default);
        var first = new SaveSkillRequest("publish-map", "Print the map", "Open the map.");
        var change = Saved(await service.SubmitAsync(first, null, default));
        var old = await library.GetAsync(first.Name);
        var newer = first with { Body = "Open the newest map.", Publish = true };
        Assert.True((await library.SaveAsync(newer)).Success);
        Assert.True(await service.UndoAsync(change.Id, default) is SkillChangeRefused);
        var count = (await service.ReviewAsync(default)).Changes.Count;
        Assert.True(await service.SubmitAsync(first, old, default) is SkillChangeRefused);
        Assert.Equal(count, (await service.ReviewAsync(default)).Changes.Count);
        await service.SetModeAsync(AiAutomationMode.Suggest, default);
        Assert.True(await service.SubmitAsync(first, old, default) is SkillChangeRefused);
        Assert.True(await service.SubmitAsync(first with { FrontmatterExtraJson = "{}" }, null, default) is SkillChangeRefused);
        Assert.Equal(count, (await service.ReviewAsync(default)).Changes.Count);
        Assert.Equal(newer.Body, (await library.GetAsync(first.Name))!.Body);
    }

    [LivePgFact]
    public async Task DisabledSynthesisDoesNotClaimSessionsOrWriteProposals()
    {
        await using var host = Host(enabled: false);
        await using var scope = host.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        using var tenant = Enter(sp);
        var service = sp.GetRequiredService<SkillAutomation>();
        var result = await service.SubmitAsync(new("test", "example", "example"), null, default);
        Assert.True(result is SkillChangeRefused);
        var run = await sp.GetRequiredService<Skills.Synthesis.ISkillSynthesizer>().RunOnceAsync();
        Assert.Equal(0, run.SessionsClaimed);
    }
}
