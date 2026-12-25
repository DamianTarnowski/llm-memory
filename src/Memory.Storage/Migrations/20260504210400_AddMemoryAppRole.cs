using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Memory.Storage.Migrations
{
    /// <inheritdoc />
    /// <summary>
    /// Creates a non-superuser <c>memory_app</c> postgres role for runtime API/MCP queries.
    ///
    /// Why: postgres superuser bypasses row-level security regardless of FORCE ROW LEVEL
    /// SECURITY on tables. Connecting the API as superuser silently disables tenancy
    /// isolation — RLS policies are present but skipped, so any (or no) tenant header
    /// returns every project's rows.
    ///
    /// Migrations themselves still run as the superuser whose connection string is in
    /// appsettings (needed for CREATE ROLE, EXTENSION, schema DDL).
    /// Set the runtime role's password outside migrations, or use local peer authentication.
    /// </summary>
    public partial class AddMemoryAppRole : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'memory_app')
                       AND EXISTS (SELECT 1 FROM pg_roles WHERE rolname = current_user AND (rolsuper OR rolcreaterole)) THEN
                        CREATE ROLE memory_app LOGIN NOBYPASSRLS;
                    END IF;

                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'memory_app') THEN
                        EXECUTE 'GRANT USAGE ON SCHEMA memory TO memory_app';
                        EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA memory TO memory_app';
                        EXECUTE 'GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA memory TO memory_app';
                        EXECUTE 'ALTER DEFAULT PRIVILEGES IN SCHEMA memory GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO memory_app';
                        EXECUTE 'ALTER DEFAULT PRIVILEGES IN SCHEMA memory GRANT USAGE, SELECT ON SEQUENCES TO memory_app';

                        IF EXISTS (SELECT 1 FROM pg_namespace WHERE nspname = 'ag_catalog') THEN
                            EXECUTE 'GRANT USAGE ON SCHEMA ag_catalog TO memory_app';
                            EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA ag_catalog TO memory_app';
                            EXECUTE 'GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA ag_catalog TO memory_app';
                        END IF;

                        IF EXISTS (SELECT 1 FROM pg_namespace WHERE nspname = 'memory_graph') THEN
                            EXECUTE 'GRANT USAGE, CREATE ON SCHEMA memory_graph TO memory_app';
                            EXECUTE 'GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA memory_graph TO memory_app';
                            EXECUTE 'GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA memory_graph TO memory_app';
                            EXECUTE 'ALTER DEFAULT PRIVILEGES IN SCHEMA memory_graph GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO memory_app';
                            EXECUTE 'ALTER DEFAULT PRIVILEGES IN SCHEMA memory_graph GRANT USAGE, SELECT ON SEQUENCES TO memory_app';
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
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Roles are cluster-wide. Rollback must not drop a pre-existing runtime role.
        }
    }
}
