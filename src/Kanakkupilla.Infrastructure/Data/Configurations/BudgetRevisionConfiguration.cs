using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class BudgetRevisionConfiguration : IEntityTypeConfiguration<BudgetRevision>
{
    public void Configure(EntityTypeBuilder<BudgetRevision> builder)
    {
        builder.ToTable("BudgetRevisions", table =>
        {
            table.HasCheckConstraint("CK_BudgetRevisions_Sequence", "\"Sequence\" > 0");
            table.HasCheckConstraint("CK_BudgetRevisions_LimitAmount", "\"LimitAmount\" > 0");
            table.HasCheckConstraint("CK_BudgetRevisions_Category", "length(trim(\"Category\")) > 0");
            table.HasCheckConstraint(
                "CK_BudgetRevisions_DateRange",
                "\"EndDate\" IS NULL OR \"EndDate\" >= \"StartDate\"");
        });
        builder.HasKey(revision => revision.Id);
        builder.Property(revision => revision.Id).ValueGeneratedNever();
        builder.Property(revision => revision.RevisionKind).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(revision => revision.Category).HasMaxLength(50).IsRequired();
        builder.Property(revision => revision.LimitAmount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(revision => revision.Currency).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(revision => revision.Frequency).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(revision => revision.StartDate).IsRequired();
        builder.Property(revision => revision.EffectiveFromDate).IsRequired();
        builder.Property(revision => revision.RecordedAtUtc).IsRequired();
        builder.HasIndex(revision => new { revision.BudgetId, revision.Sequence }).IsUnique();
        builder.HasIndex(revision => new { revision.UserId, revision.RecordedAtUtc });

        builder.HasOne(revision => revision.Budget)
            .WithMany(budget => budget.Revisions)
            .HasForeignKey(revision => revision.BudgetId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(revision => revision.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
