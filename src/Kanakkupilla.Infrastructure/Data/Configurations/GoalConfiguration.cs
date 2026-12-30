using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class GoalConfiguration : IEntityTypeConfiguration<Goal>
{
    public void Configure(EntityTypeBuilder<Goal> builder)
    {
        builder.ToTable("Goals", table =>
        {
            table.HasCheckConstraint(
                "CK_Goals_Name",
                "length(trim(\"Name\")) > 0");
            table.HasCheckConstraint(
                "CK_Goals_Amounts",
                "\"TargetAmount\" > 0 AND \"SavedAmount\" >= 0 AND \"ManualSavedAmount\" >= 0 " +
                "AND \"SavedAmount\" >= \"ManualSavedAmount\"");
            table.HasCheckConstraint(
                "CK_Goals_DateRange",
                "\"TargetDate\" IS NULL OR \"TargetDate\" >= \"StartDate\"");
            table.HasCheckConstraint(
                "CK_Goals_Completion",
                "(\"SavedAmount\" >= \"TargetAmount\" AND \"IsCompleted\" = 1) OR " +
                "(\"SavedAmount\" < \"TargetAmount\" AND \"IsCompleted\" = 0)");
        });
        builder.HasKey(g => g.Id);
        builder.Property(g => g.Id).ValueGeneratedNever();

        builder.Property(g => g.Name).HasMaxLength(100).IsRequired();
        builder.Property(g => g.TargetAmount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(g => g.SavedAmount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(g => g.ManualSavedAmount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(g => g.Currency).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(g => g.StartDate).IsRequired();
        builder.Property(g => g.IconKey).HasMaxLength(50);
        builder.Property(g => g.CreatedAtUtc).IsRequired();

        builder.HasIndex(g => g.UserId);
        builder.HasIndex(g => g.IsCompleted);
        builder.HasIndex(g => new { g.UserId, g.IsArchived, g.IsCompleted, g.TargetDate });

    }
}
