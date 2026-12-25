using Memory.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Memory.Storage.Configurations;

internal sealed class SkillPreferenceConfiguration : IEntityTypeConfiguration<SkillPreference>
{
    public void Configure(EntityTypeBuilder<SkillPreference> b)
    {
        b.ToTable("skill_preferences");
        b.HasKey(x => new { x.Project, x.User });
        b.Property(x => x.Project).HasColumnName("project_id");
        b.Property(x => x.User).HasColumnName("user_id");
        b.Property(x => x.Mode).HasColumnName("mode").HasConversion<short>();
        b.HasOne<Project>().WithMany().HasForeignKey(x => x.Project);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.User);
    }
}

internal sealed class SkillChangeConfiguration : IEntityTypeConfiguration<SkillChange>
{
    public void Configure(EntityTypeBuilder<SkillChange> b)
    {
        b.ToTable("skill_changes");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.Project).HasColumnName("project_id");
        b.Property(x => x.User).HasColumnName("user_id");
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(SkillMarkdown.MaxNameLength);
        b.Property(x => x.ProposalJson).HasColumnName("proposal").HasColumnType("jsonb");
        b.Property(x => x.Mode).HasColumnName("mode").HasConversion<short>();
        b.Property(x => x.BaseVersion).HasColumnName("base_version");
        b.Property(x => x.TargetId).HasColumnName("target_id");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.AppliedAt).HasColumnName("applied_at").IsConcurrencyToken();
        b.Property(x => x.UndoneAt).HasColumnName("undone_at").IsConcurrencyToken();
        b.HasIndex(x => new { x.Project, x.User, x.CreatedAt });
        b.HasOne<Project>().WithMany().HasForeignKey(x => x.Project);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.User);
    }
}
