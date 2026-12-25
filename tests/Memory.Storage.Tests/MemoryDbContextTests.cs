using Memory.Domain;
using Memory.Storage;
using Memory.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Memory.Storage.Tests;

[Collection(nameof(LivePgCollection))]
public class MemoryDbContextTests(LivePgFixture fixture)
{
    [LivePgFact]
    public async Task TracksMutableMetadataAndPrimitiveArrays()
    {
        using var tenant = fixture.BeginTestScope();
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MemoryDbContext>();
        var episode = new Episode
        {
            Id = EpisodeId.New(), Project = fixture.Project, Content = "Harbor",
            Source = "field-notes", IngestedAt = DateTimeOffset.UtcNow,
            Metadata = new() { ["dock"] = "4" },
        };
        var note = new Note
        {
            Id = NoteId.New(), Project = fixture.Project, SourceEpisode = episode.Id,
            Content = "Dock change", ContextDescription = "Night ferry",
            CreatedAt = DateTimeOffset.UtcNow, Keywords = ["ferry"], Tags = ["log"],
        };
        db.AddRange(episode, note);
        await db.SaveChangesAsync();
        episode.Metadata["dock"] = "12";
        note.Tags.Add("update");
        note.Keywords.Add("night");
        Assert.Equal(2, await db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        var stored = await db.Notes.SingleAsync(n => n.Id == note.Id && n.Tags.Contains("update"));
        Assert.Contains("night", stored.Keywords);
        Assert.Equal("12", (await db.Episodes.SingleAsync(e => e.Id == episode.Id)).Metadata["dock"]);
    }

    [LivePgFact]
    public async Task Project_IsVisible_WithinTenantScope()
    {
        using var _ = fixture.BeginTestScope();
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MemoryDbContext>();

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == fixture.Project);

        Assert.NotNull(project);
        Assert.Equal("test-project", project!.Slug);
        Assert.Equal("Test Project", project.Name);
    }

    [LivePgFact]
    public async Task Episode_RoundTrip()
    {
        using var _ = fixture.BeginTestScope();
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MemoryDbContext>();

        var episode = new Episode
        {
            Id = EpisodeId.New(),
            Project = fixture.Project,
            Source = "unit-test",
            Content = "Hello world from the unit test",
            IngestedAt = DateTimeOffset.UtcNow,
            Metadata = new Dictionary<string, string> { ["test_key"] = "test_value" },
        };
        db.Episodes.Add(episode);
        await db.SaveChangesAsync();

        await using var scope2 = fixture.Services.CreateAsyncScope();
        var db2 = scope2.ServiceProvider.GetRequiredService<MemoryDbContext>();
        var fetched = await db2.Episodes.FirstOrDefaultAsync(e => e.Id == episode.Id);

        Assert.NotNull(fetched);
        Assert.Equal("unit-test", fetched!.Source);
        Assert.Equal("Hello world from the unit test", fetched.Content);
        Assert.Equal("test_value", fetched.Metadata["test_key"]);
    }

    [LivePgFact]
    public async Task Note_RoundTrip_WithKeywordsAndTags()
    {
        using var _ = fixture.BeginTestScope();
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MemoryDbContext>();

        var episode = new Episode
        {
            Id = EpisodeId.New(),
            Project = fixture.Project,
            Source = "test",
            Content = "Source episode",
            IngestedAt = DateTimeOffset.UtcNow,
        };
        db.Episodes.Add(episode);

        var note = new Note
        {
            Id = NoteId.New(),
            Project = fixture.Project,
            SourceEpisode = episode.Id,
            Content = "An atomic insight from the source.",
            ContextDescription = "test note",
            Keywords = new() { "alpha", "beta", "gamma" },
            Tags = new() { "category-a" },
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Notes.Add(note);
        await db.SaveChangesAsync();

        await using var scope2 = fixture.Services.CreateAsyncScope();
        var db2 = scope2.ServiceProvider.GetRequiredService<MemoryDbContext>();
        var fetched = await db2.Notes.FirstOrDefaultAsync(n => n.Id == note.Id);

        Assert.NotNull(fetched);
        Assert.Equal(3, fetched!.Keywords.Count);
        Assert.Contains("beta", fetched.Keywords);
        Assert.Contains("category-a", fetched.Tags);
    }

    [LivePgFact]
    public async Task Rls_HidesData_WhenNoTenantScopeActive()
    {
        // First write data with tenant scope active (running as non-superuser memory_app)
        using (var _ = fixture.BeginTestScope())
        {
            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<MemoryDbContext>();
            db.Episodes.Add(new Episode
            {
                Id = EpisodeId.New(),
                Project = fixture.Project,
                Source = "rls-check",
                Content = "should be invisible without tenant scope",
                IngestedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        // Now query WITHOUT tenant scope — PostgreSQL RLS MUST hide all rows
        await using var scope2 = fixture.Services.CreateAsyncScope();
        var db2 = scope2.ServiceProvider.GetRequiredService<MemoryDbContext>();
        var visible = await db2.Episodes.Where(e => e.Source == "rls-check").AnyAsync();

        Assert.False(visible, "RLS policy should hide rows when no tenant scope GUC is set.");
    }

    [LivePgFact]
    public async Task Rls_IsolatesRows_BetweenDifferentTenants()
    {
        var epId = EpisodeId.New();
        using (var _ = fixture.BeginTestScope())
        {
            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<MemoryDbContext>();
            db.Episodes.Add(new Episode
            {
                Id = epId,
                Project = fixture.Project,
                Source = "rls-tenant-isolation",
                Content = "tenant A private memory",
                IngestedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        // Tenant B MUST NOT see Tenant A's episode
        using (var _ = fixture.BeginSecondTenantScope())
        {
            await using var scopeB = fixture.Services.CreateAsyncScope();
            var dbB = scopeB.ServiceProvider.GetRequiredService<MemoryDbContext>();
            var visibleToB = await dbB.Episodes.AnyAsync(e => e.Id == epId);
            Assert.False(visibleToB, "Tenant B must not see Tenant A's rows under PostgreSQL RLS.");
        }

        // Tenant A MUST still see its own episode
        using (var _ = fixture.BeginTestScope())
        {
            await using var scopeA = fixture.Services.CreateAsyncScope();
            var dbA = scopeA.ServiceProvider.GetRequiredService<MemoryDbContext>();
            var visibleToA = await dbA.Episodes.AnyAsync(e => e.Id == epId);
            Assert.True(visibleToA, "Tenant A must still see its own rows.");
        }
    }

    [LivePgFact]
    public async Task Rls_IsolatesNotesAndSkills_BetweenDifferentTenants()
    {
        var noteId = NoteId.New();
        var skillId = SkillId.New();
        var now = DateTimeOffset.UtcNow;

        using (var _ = fixture.BeginTestScope())
        {
            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<MemoryDbContext>();
            db.Notes.Add(new Note
            {
                Id = noteId,
                Project = fixture.Project,
                Content = "Tenant A confidential note",
                ContextDescription = "rls-note",
                CreatedAt = now,
            });
            db.Skills.Add(new Skill
            {
                Id = skillId,
                Project = fixture.Project,
                Name = $"rls-skill-{Guid.NewGuid():N}"[..24],
                Description = "Tenant A private procedural skill",
                Body = "# Private skill body",
                Status = SkillStatus.Published,
                CreatedAt = now,
                UpdatedAt = now,
            });
            await db.SaveChangesAsync();
        }

        // Tenant B MUST NOT see Tenant A's note or skill
        using (var _ = fixture.BeginSecondTenantScope())
        {
            await using var scopeB = fixture.Services.CreateAsyncScope();
            var dbB = scopeB.ServiceProvider.GetRequiredService<MemoryDbContext>();
            Assert.False(await dbB.Notes.AnyAsync(n => n.Id == noteId), "Tenant B must not see Tenant A's notes.");
            Assert.False(await dbB.Skills.AnyAsync(s => s.Id == skillId), "Tenant B must not see Tenant A's skills.");
        }

        // Tenant A MUST see both its own note and its own skill
        using (var _ = fixture.BeginTestScope())
        {
            await using var scopeA = fixture.Services.CreateAsyncScope();
            var dbA = scopeA.ServiceProvider.GetRequiredService<MemoryDbContext>();
            Assert.True(await dbA.Notes.AnyAsync(n => n.Id == noteId), "Tenant A must see its own note.");
            Assert.True(await dbA.Skills.AnyAsync(s => s.Id == skillId), "Tenant A must see its own skill.");
        }
    }

    [LivePgFact]
    public async Task Rls_Enforces_TenantIsolation_For_StaleNotes_And_ActiveStats_Queries()
    {
        var now = DateTimeOffset.UtcNow;
        var staleId = NoteId.New();
        var freshId = NoteId.New();
        var supersededId = NoteId.New();

        using (var _ = fixture.BeginTestScope())
        {
            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<MemoryDbContext>();
            db.Notes.AddRange(
                new Note
                {
                    Id = staleId,
                    Project = fixture.Project,
                    Content = "Stale architectural decision older than 90 days",
                    ContextDescription = "rls-stats-stale",
                    Kind = NoteKind.Decision,
                    MemoryType = MemoryType.Semantic,
                    CreatedAt = now.AddDays(-120),
                },
                new Note
                {
                    Id = freshId,
                    Project = fixture.Project,
                    Content = "Fresh operational preference",
                    ContextDescription = "rls-stats-fresh",
                    Kind = NoteKind.Pattern,
                    MemoryType = MemoryType.Preference,
                    CreatedAt = now.AddDays(-2),
                },
                new Note
                {
                    Id = supersededId,
                    Project = fixture.Project,
                    Content = "Old superseded fact",
                    ContextDescription = "rls-stats-superseded",
                    Kind = NoteKind.Observation,
                    MemoryType = MemoryType.Episodic,
                    CreatedAt = now.AddDays(-200),
                    SupersededAt = now.AddDays(-10),
                });
            await db.SaveChangesAsync();
        }

        var cutoff = now.AddDays(-90);
        // Tenant A sees exact active, stale (>90d), and superseded notes under memory_app RLS
        using (var _ = fixture.BeginTestScope())
        {
            await using var scopeA = fixture.Services.CreateAsyncScope();
            var dbA = scopeA.ServiceProvider.GetRequiredService<MemoryDbContext>();
            var activeA = await dbA.Notes.Where(n => n.SupersededAt == null && (n.Id == staleId || n.Id == freshId || n.Id == supersededId)).ToListAsync();
            Assert.Equal(2, activeA.Count);
            Assert.Contains(activeA, n => n.Id == staleId && n.CreatedAt < cutoff);
            Assert.Contains(activeA, n => n.Id == freshId && n.MemoryType == MemoryType.Preference);
            var supersededA = await dbA.Notes.CountAsync(n => n.SupersededAt != null && n.Id == supersededId);
            Assert.Equal(1, supersededA);
        }

        // Tenant B MUST see 0 of Tenant A's active, stale, or superseded notes under memory_app RLS
        using (var _ = fixture.BeginSecondTenantScope())
        {
            await using var scopeB = fixture.Services.CreateAsyncScope();
            var dbB = scopeB.ServiceProvider.GetRequiredService<MemoryDbContext>();
            var leaked = await dbB.Notes.CountAsync(n => n.Id == staleId || n.Id == freshId || n.Id == supersededId);
            Assert.Equal(0, leaked);
        }
    }

    [LivePgFact]
    public async Task Rls_Allows_CloudAutoProvisioning_OwnTenant_And_Isolates_ImportedNotes()
    {
        var cloudOrg = OrganizationId.New();
        var cloudUser = UserId.New();
        var cloudProj = new ProjectId(cloudOrg.Value);
        var importedId = NoteId.New();
        var now = DateTimeOffset.UtcNow;

        // Even under non-superuser memory_app (NOBYPASSRLS), a brand-new Cloud tenant scope can idempotently
        // auto-provision its OWN organization + project rows and persist imported notes.
        var tenantCtx = fixture.Services.GetRequiredService<ITenantContext>();
        using (tenantCtx.BeginScope(new TenantScope(cloudOrg, cloudUser, cloudProj)))
        {
            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<MemoryDbContext>();

            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO memory.organizations (id, slug, name, created_at)
                VALUES ({0}, {1}, {2}, {3})
                ON CONFLICT (id) DO NOTHING;
                """,
                [cloudOrg.Value, $"cloud-{cloudOrg.Value:N}"[..38], "Cloud Auto Tenant", now]);

            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO memory.projects (id, organization_id, slug, name, embedding_model, created_at)
                VALUES ({0}, {1}, {2}, {3}, {4}, {5})
                ON CONFLICT (id) DO NOTHING;
                """,
                [cloudProj.Value, cloudOrg.Value, "default", "Default Project", "text-embedding-3-large", now]);

            db.Notes.Add(new Note
            {
                Id = importedId,
                Project = cloudProj,
                Content = "Portable JSON imported note for new cloud tenant.",
                ContextDescription = "Imported via portable JSON snapshot",
                Kind = NoteKind.Decision,
                MemoryType = MemoryType.Semantic,
                CreatedAt = now,
            });
            await db.SaveChangesAsync();

            Assert.Equal(1, await db.Notes.CountAsync(n => n.Id == importedId));
        }

        // Another tenant MUST NOT see the auto-provisioned cloud tenant's imported note under memory_app RLS
        using (var _ = fixture.BeginTestScope())
        {
            await using var scopeOther = fixture.Services.CreateAsyncScope();
            var dbOther = scopeOther.ServiceProvider.GetRequiredService<MemoryDbContext>();
            Assert.Equal(0, await dbOther.Notes.CountAsync(n => n.Id == importedId));
        }
    }
}
