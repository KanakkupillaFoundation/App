using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class StatementReviewDecisionConfiguration : IEntityTypeConfiguration<StatementReviewDecision>
{
    public void Configure(EntityTypeBuilder<StatementReviewDecision> builder)
    {
        builder.ToTable("StatementReviewDecisions", table =>
        {
            table.HasCheckConstraint(
                "CK_StatementReviewDecisions_Action",
                "\"Action\" IN ('Applied', 'Dismissed', 'Undone')");
            table.HasCheckConstraint(
                "CK_StatementReviewDecisions_Categories",
                "length(trim(\"PreviousCategory\")) > 0 AND length(trim(\"SelectedCategory\")) > 0");
            table.HasCheckConstraint(
                "CK_StatementReviewDecisions_Reason",
                "length(trim(\"MatchReason\")) > 0");
            table.HasCheckConstraint(
                "CK_StatementReviewDecisions_UndoShape",
                "(\"Action\" = 'Undone' AND \"ReversesDecisionId\" IS NOT NULL) OR " +
                "(\"Action\" <> 'Undone' AND \"ReversesDecisionId\" IS NULL)");
        });

        builder.HasKey(decision => decision.Id);
        builder.Property(decision => decision.Id).ValueGeneratedNever();
        builder.Property(decision => decision.Action).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(decision => decision.PreviousCategory).HasMaxLength(50).IsRequired();
        builder.Property(decision => decision.PreviousLabels).HasMaxLength(500).IsRequired();
        builder.Property(decision => decision.SelectedCategory).HasMaxLength(50).IsRequired();
        builder.Property(decision => decision.SelectedLabels).HasMaxLength(500).IsRequired();
        builder.Property(decision => decision.MatchReason).HasMaxLength(300).IsRequired();
        builder.Property(decision => decision.RecordedAtUtc).IsRequired();

        builder.HasIndex(decision => new { decision.UserId, decision.RecordedAtUtc });
        builder.HasIndex(decision => new { decision.StatementImportRowId, decision.RecordedAtUtc });
        builder.HasIndex(decision => decision.ReversesDecisionId)
            .IsUnique()
            .HasFilter("\"ReversesDecisionId\" IS NOT NULL")
            .HasDatabaseName("UX_StatementReviewDecisions_Reverses");

        builder.HasOne(decision => decision.User)
            .WithMany(user => user.StatementReviewDecisions)
            .HasForeignKey(decision => decision.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(decision => decision.StatementImportRow)
            .WithMany(row => row.ReviewDecisions)
            .HasForeignKey(decision => decision.StatementImportRowId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(decision => decision.Transaction)
            .WithMany(transaction => transaction.StatementReviewDecisions)
            .HasForeignKey(decision => decision.TransactionId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(decision => decision.MerchantAlias)
            .WithMany(alias => alias.ReviewDecisions)
            .HasForeignKey(decision => decision.MerchantAliasId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(decision => decision.ReversesDecision)
            .WithOne(decision => decision.ReversedByDecision)
            .HasForeignKey<StatementReviewDecision>(decision => decision.ReversesDecisionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
