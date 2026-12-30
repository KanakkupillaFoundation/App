using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class GoalRevisionConfiguration : IEntityTypeConfiguration<GoalRevision>
{
    public void Configure(EntityTypeBuilder<GoalRevision> builder)
    {
        builder.ToTable("GoalRevisions", table =>
        {
            table.HasCheckConstraint("CK_GoalRevisions_Sequence", "\"Sequence\" > 0");
            table.HasCheckConstraint("CK_GoalRevisions_Name", "length(trim(\"Name\")) > 0");
            table.HasCheckConstraint(
                "CK_GoalRevisions_Amounts",
                "\"TargetAmount\" > 0 AND \"ManualSavedAmount\" >= 0");
            table.HasCheckConstraint(
                "CK_GoalRevisions_DateRange",
                "\"TargetDate\" IS NULL OR \"TargetDate\" >= \"StartDate\"");
        });
        builder.HasKey(revision => revision.Id);
        builder.Property(revision => revision.Id).ValueGeneratedNever();
        builder.Property(revision => revision.RevisionKind).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(revision => revision.Name).HasMaxLength(100).IsRequired();
        builder.Property(revision => revision.TargetAmount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(revision => revision.ManualSavedAmount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(revision => revision.Currency).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(revision => revision.StartDate).IsRequired();
        builder.Property(revision => revision.IconKey).HasMaxLength(50);
        builder.Property(revision => revision.EffectiveFromDate).IsRequired();
        builder.Property(revision => revision.RecordedAtUtc).IsRequired();
        builder.HasIndex(revision => new { revision.GoalId, revision.Sequence }).IsUnique();
        builder.HasIndex(revision => new { revision.UserId, revision.RecordedAtUtc });

        builder.HasOne(revision => revision.Goal)
            .WithMany(goal => goal.Revisions)
            .HasForeignKey(revision => revision.GoalId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(revision => revision.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
