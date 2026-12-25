using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Memory.Storage.Migrations;

/// <inheritdoc />
public partial class _20261225140450_SkillAutomation : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "skill_changes",
            schema: "memory",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                project_id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                proposal = table.Column<string>(type: "jsonb", nullable: false),
                mode = table.Column<short>(type: "smallint", nullable: false),
                base_version = table.Column<int>(type: "integer", nullable: false),
                target_id = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                applied_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                undone_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_skill_changes", x => x.id);
                table.ForeignKey(
                    name: "FK_skill_changes_projects_project_id",
                    column: x => x.project_id,
                    principalSchema: "memory",
                    principalTable: "projects",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_skill_changes_users_user_id",
                    column: x => x.user_id,
                    principalSchema: "memory",
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "skill_preferences",
            schema: "memory",
            columns: table => new
            {
                project_id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                mode = table.Column<short>(type: "smallint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_skill_preferences", x => new { x.project_id, x.user_id });
                table.ForeignKey(
                    name: "FK_skill_preferences_projects_project_id",
                    column: x => x.project_id,
                    principalSchema: "memory",
                    principalTable: "projects",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_skill_preferences_users_user_id",
                    column: x => x.user_id,
                    principalSchema: "memory",
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_skill_changes_project_id_user_id_created_at",
            schema: "memory",
            table: "skill_changes",
            columns: new[] { "project_id", "user_id", "created_at" });

        migrationBuilder.CreateIndex(
            name: "IX_skill_changes_user_id",
            schema: "memory",
            table: "skill_changes",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "IX_skill_preferences_user_id",
            schema: "memory",
            table: "skill_preferences",
            column: "user_id");

        migrationBuilder.Sql("""
            ALTER TABLE memory.skill_preferences ENABLE ROW LEVEL SECURITY;
            ALTER TABLE memory.skill_preferences FORCE ROW LEVEL SECURITY;
            CREATE POLICY skill_preferences_owner ON memory.skill_preferences
                USING (project_id = current_setting('app.project_id', true)::uuid
                   AND user_id = current_setting('app.user_id', true)::uuid);

            ALTER TABLE memory.skill_changes ENABLE ROW LEVEL SECURITY;
            ALTER TABLE memory.skill_changes FORCE ROW LEVEL SECURITY;
            CREATE POLICY skill_changes_owner ON memory.skill_changes
                USING (project_id = current_setting('app.project_id', true)::uuid
                   AND user_id = current_setting('app.user_id', true)::uuid);

            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'memory_app') THEN
                    GRANT SELECT, INSERT, UPDATE ON memory.skill_preferences, memory.skill_changes TO memory_app;
                END IF;
            END $$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "skill_changes",
            schema: "memory");

        migrationBuilder.DropTable(
            name: "skill_preferences",
            schema: "memory");
    }
}
