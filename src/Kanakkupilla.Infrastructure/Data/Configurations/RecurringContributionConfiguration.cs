using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class RecurringContributionConfiguration : IEntityTypeConfiguration<RecurringContribution>
{
    public void Configure(EntityTypeBuilder<RecurringContribution> builder)
    {
        builder.HasKey(contribution => contribution.Id);
        builder.Property(contribution => contribution.Id).ValueGeneratedNever();
        builder.Property(contribution => contribution.Amount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(contribution => contribution.Currency).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(contribution => contribution.GoalName).HasMaxLength(100);
        builder.Property(contribution => contribution.GoalAmount).HasColumnType("decimal(18,2)");
        builder.Property(contribution => contribution.GoalCurrency).HasConversion<string>().HasMaxLength(10);
        builder.Property(contribution => contribution.SourceRateToInr).HasColumnType("decimal(18,6)");
        builder.Property(contribution => contribution.GoalRateToInr).HasColumnType("decimal(18,6)");
        builder.Property(contribution => contribution.OccurrenceDate).IsRequired();
        builder.Property(contribution => contribution.CreatedAtUtc).IsRequired();

        builder.ToTable(table =>
        {
            table.HasCheckConstraint(
                "CK_RecurringContributions_ScheduleShape",
                "(RecurringInvestmentId IS NOT NULL AND RecurringSavingId IS NULL) OR " +
                "(RecurringInvestmentId IS NULL AND RecurringSavingId IS NOT NULL)");
            table.HasCheckConstraint("CK_RecurringContributions_Amount_Positive", "Amount > 0");
            table.HasCheckConstraint(
                "CK_RecurringContributions_GoalShape",
                "(GoalId IS NULL AND GoalName IS NULL AND GoalAmount IS NULL AND GoalCurrency IS NULL " +
                "AND SourceRateToInr IS NULL AND GoalRateToInr IS NULL) OR " +
                "(GoalName IS NOT NULL AND GoalAmount > 0 AND GoalCurrency IS NOT NULL " +
                "AND ((SourceRateToInr IS NULL AND GoalRateToInr IS NULL) " +
                "OR (SourceRateToInr > 0 AND GoalRateToInr > 0)))");
        });

        builder.HasIndex(contribution => contribution.UserId);
        builder.HasIndex(contribution => contribution.TransactionId).IsUnique();
        builder.HasIndex(contribution => new
        {
            contribution.RecurringInvestmentId,
            contribution.OccurrenceDate,
        })
            .IsUnique()
            .HasFilter("RecurringInvestmentId IS NOT NULL")
            .HasDatabaseName("UX_RecurringContributions_Investment_Date");
        builder.HasIndex(contribution => new
        {
            contribution.RecurringSavingId,
            contribution.OccurrenceDate,
        })
            .IsUnique()
            .HasFilter("RecurringSavingId IS NOT NULL")
            .HasDatabaseName("UX_RecurringContributions_Saving_Date");

        builder.HasOne(contribution => contribution.User)
            .WithMany()
            .HasForeignKey(contribution => contribution.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(contribution => contribution.RecurringInvestment)
            .WithMany(investment => investment.Contributions)
            .HasForeignKey(contribution => contribution.RecurringInvestmentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(contribution => contribution.RecurringSaving)
            .WithMany(saving => saving.Contributions)
            .HasForeignKey(contribution => contribution.RecurringSavingId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(contribution => contribution.Transaction)
            .WithOne(transaction => transaction.RecurringContribution)
            .HasForeignKey<RecurringContribution>(contribution => contribution.TransactionId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(contribution => contribution.Goal)
            .WithMany()
            .HasForeignKey(contribution => contribution.GoalId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
