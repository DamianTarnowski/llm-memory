using Memory.Domain;
using Memory.Storage;
using Memory.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Memory.Storage.Tests;

/// <summary>
/// Provisions a clean Postgres database (unique name, AGE setup, migrations and tenant seed)
/// per test session. Shared across all tests in the LivePg collection.
/// </summary>
public sealed class LivePgFixture : IAsyncLifetime
{
    private static readonly string Host = Environment.GetEnvironmentVariable("MEMORY_TEST_PG_HOST") ?? "localhost";
    private static readonly string UserName = Environment.GetEnvironmentVariable("MEMORY_TEST_PG_USER") ?? "postgres";
    private static readonly string? Password = Environment.GetEnvironmentVariable("MEMORY_TEST_PG_PASSWORD");
    private static readonly int Port = int.Parse(Environment.GetEnvironmentVariable("MEMORY_TEST_PG_PORT") ?? "5435");
    private static string Connection(string database, string user, string? password) =>
        new NpgsqlConnectionStringBuilder
        {
            Host = Host, Port = Port, Database = database, Username = user, Password = password,
            Pooling = false,
        }.ConnectionString;
    private static readonly string AdminConnString = Connection("postgres", UserName, Password);
    public static readonly string TestDbName = $"llm_memory_test_{Guid.NewGuid():N}";
    public string ConnectionString => Connection(TestDbName, UserName, Password);
    private bool created;

    // Non-superuser runtime connection (NOBYPASSRLS) so PostgreSQL enforces RLS policies
    // identically to production (superuser postgres always bypasses FORCE ROW LEVEL SECURITY).
    private string _runtimeConnectionString = string.Empty;
    public string AppConnectionString => string.IsNullOrEmpty(_runtimeConnectionString) ? ConnectionString : _runtimeConnectionString;

    public OrganizationId Org { get; } = new(Guid.Parse("a1111111-1111-1111-1111-111111111111"));
    public UserId User { get; } = new(Guid.Parse("a2222222-2222-2222-2222-222222222222"));
    public ProjectId Project { get; } = new(Guid.Parse("a3333333-3333-3333-3333-333333333333"));

    public OrganizationId SecondOrg { get; } = new(Guid.Parse("b1111111-1111-1111-1111-111111111111"));
    public UserId SecondUser { get; } = new(Guid.Parse("b2222222-2222-2222-2222-222222222222"));
    public ProjectId SecondProject { get; } = new(Guid.Parse("b3333333-3333-3333-3333-333333333333"));

    public ServiceProvider Services { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        if (Environment.GetEnvironmentVariable("MEMORY_TEST_PG") != "1") return;
        await CreateDatabaseAsync();
        created = true;
        await BootstrapAgeAndExtensionsAsync();
        await ApplyMigrationsAsAdminAsync();
        await SeedTenantAsync();
        _runtimeConnectionString = await ResolveRuntimeConnectionStringAsync();
        BuildServiceProvider();
    }

    public async Task DisposeAsync()
    {
        if (Services is not null)
        {
            await Services.DisposeAsync();
        }
        if (created)
        {
            await using var conn = new NpgsqlConnection(AdminConnString);
            await conn.OpenAsync();
            await Exec(conn, $"DROP DATABASE {TestDbName};");
        }
    }

    private static async Task CreateDatabaseAsync()
    {
        await using var conn = new NpgsqlConnection(AdminConnString);
        await conn.OpenAsync();
        await Exec(conn, $"CREATE DATABASE {TestDbName};");
    }

    private static async Task Exec(NpgsqlConnection conn, string sql)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    private async Task BootstrapAgeAndExtensionsAsync()
    {
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE EXTENSION IF NOT EXISTS vector;
            CREATE EXTENSION IF NOT EXISTS age;
            LOAD 'age';
            SET search_path = ag_catalog, "$user", public;
            DO $$ BEGIN
              PERFORM ag_catalog.create_graph('memory_graph');
            EXCEPTION WHEN duplicate_schema THEN NULL; WHEN duplicate_object THEN NULL;
            END $$;
            CREATE SCHEMA IF NOT EXISTS memory;
            """;
        await cmd.ExecuteNonQueryAsync();
    }

    private void BuildServiceProvider()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Storage:ConnectionString"] = AppConnectionString,
                ["Storage:GraphName"] = "memory_graph",
                ["Storage:Schema"] = "memory",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddMemoryTenancy();
        services.AddMemoryStorage(configuration);

        Services = services.BuildServiceProvider();
    }

    private async Task ApplyMigrationsAsAdminAsync()
    {
        var adminConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Storage:ConnectionString"] = ConnectionString,
                ["Storage:GraphName"] = "memory_graph",
                ["Storage:Schema"] = "memory",
            })
            .Build();

        var adminServices = new ServiceCollection();
        adminServices.AddSingleton<IConfiguration>(adminConfig);
        adminServices.AddMemoryTenancy();
        adminServices.AddMemoryStorage(adminConfig);
        await using var sp = adminServices.BuildServiceProvider();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MemoryDbContext>();
        await db.Database.MigrateAsync();
    }

    private async Task SeedTenantAsync()
    {
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            SET app.organization_id = '{Org.Value:D}';
            SET app.project_id = '{Project.Value:D}';
            INSERT INTO memory.organizations (id, slug, name, created_at)
                VALUES ('{Org.Value:D}', 'test-org', 'Test Org', now());
            INSERT INTO memory.users (id, email, display_name, created_at)
                VALUES ('{User.Value:D}', 'test@example.com', 'Test User', now());
            INSERT INTO memory.memberships (organization_id, user_id, role, granted_at)
                VALUES ('{Org.Value:D}', '{User.Value:D}', 0, now());
            INSERT INTO memory.projects (id, organization_id, slug, name, embedding_model, created_at)
                VALUES ('{Project.Value:D}', '{Org.Value:D}', 'test-project', 'Test Project', 'text-embedding-3-large', now());

            SET app.organization_id = '{SecondOrg.Value:D}';
            SET app.project_id = '{SecondProject.Value:D}';
            INSERT INTO memory.organizations (id, slug, name, created_at)
                VALUES ('{SecondOrg.Value:D}', 'second-org', 'Second Org', now());
            INSERT INTO memory.users (id, email, display_name, created_at)
                VALUES ('{SecondUser.Value:D}', 'second@example.com', 'Second User', now());
            INSERT INTO memory.memberships (organization_id, user_id, role, granted_at)
                VALUES ('{SecondOrg.Value:D}', '{SecondUser.Value:D}', 0, now());
            INSERT INTO memory.projects (id, organization_id, slug, name, embedding_model, created_at)
                VALUES ('{SecondProject.Value:D}', '{SecondOrg.Value:D}', 'second-project', 'Second Project', 'text-embedding-3-large', now());

            -- Ensure memory_app has full DML grants if role exists
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'memory_app') THEN
                    EXECUTE 'GRANT USAGE ON SCHEMA memory TO memory_app';
                    EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA memory TO memory_app';
                    EXECUTE 'GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA memory TO memory_app';
                    IF EXISTS (SELECT 1 FROM pg_namespace WHERE nspname = 'ag_catalog') THEN
                        EXECUTE 'GRANT USAGE ON SCHEMA ag_catalog TO memory_app';
                        EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA ag_catalog TO memory_app';
                        EXECUTE 'GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA ag_catalog TO memory_app';
                    END IF;
                    IF EXISTS (SELECT 1 FROM pg_namespace WHERE nspname = 'memory_graph') THEN
                        EXECUTE 'GRANT USAGE, CREATE ON SCHEMA memory_graph TO memory_app';
                        EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA memory_graph TO memory_app';
                        EXECUTE 'GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA memory_graph TO memory_app';
                        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = current_user AND rolsuper) THEN
                            EXECUTE 'ALTER SCHEMA memory_graph OWNER TO memory_app';
                            IF EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = 'memory_graph' AND c.relname = '_ag_label_vertex') THEN
                                EXECUTE 'ALTER TABLE memory_graph._ag_label_vertex OWNER TO memory_app';
                            END IF;
                            IF EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = 'memory_graph' AND c.relname = '_ag_label_edge') THEN
                                EXECUTE 'ALTER TABLE memory_graph._ag_label_edge OWNER TO memory_app';
                            END IF;
                        END IF;
                    END IF;
                END IF;
            END $$;
            """;
        await cmd.ExecuteNonQueryAsync();
    }

    private async Task<string> ResolveRuntimeConnectionStringAsync()
    {
        var appUser = Environment.GetEnvironmentVariable("MEMORY_TEST_PG_APP_USER") ?? "memory_app";
        var connectionString = Connection(TestDbName, appUser, Environment.GetEnvironmentVariable("MEMORY_TEST_PG_APP_PASSWORD"));
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT rolsuper OR rolbypassrls FROM pg_roles WHERE rolname = current_user;";
        if (await cmd.ExecuteScalarAsync() is not false)
            throw new InvalidOperationException("The test runtime role must be subject to row-level security.");
        return connectionString;
    }

    public IDisposable BeginTestScope()
    {
        var tenant = Services.GetRequiredService<ITenantContext>();
        return tenant.BeginScope(new TenantScope(Org, User, Project));
    }

    public IDisposable BeginSecondTenantScope()
    {
        var tenant = Services.GetRequiredService<ITenantContext>();
        return tenant.BeginScope(new TenantScope(SecondOrg, SecondUser, SecondProject));
    }
}

[CollectionDefinition(nameof(LivePgCollection))]
public sealed class LivePgCollection : ICollectionFixture<LivePgFixture> { }

public sealed class LivePgFactAttribute : FactAttribute
{
    public LivePgFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("MEMORY_TEST_PG") != "1")
            Skip = "Set MEMORY_TEST_PG=1 on a disposable PostgreSQL 17 test cluster with AGE and pgvector.";
    }
}
