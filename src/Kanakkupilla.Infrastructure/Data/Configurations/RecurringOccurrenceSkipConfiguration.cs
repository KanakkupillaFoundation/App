using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class RecurringOccurrenceSkipConfiguration : IEntityTypeConfiguration<RecurringOccurrenceSkip>
{
    public void Configure(EntityTypeBuilder<RecurringOccurrenceSkip> builder)
    {
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).ValueGeneratedNever();
        builder.Property(item => item.OccurrenceDate).IsRequired();
        builder.Property(item => item.Reason).HasMaxLength(200).IsRequired();
        builder.Property(item => item.SkippedAtUtc).IsRequired();
        builder.ToTable(table => table.HasCheckConstraint(
            "CK_RecurringOccurrenceSkips_ScheduleShape",
            "(LoanEmiId IS NOT NULL) + (SubscriptionId IS NOT NULL) + " +
            "(RecurringExpenseId IS NOT NULL) + (RecurringInvestmentId IS NOT NULL) + " +
            "(RecurringSavingId IS NOT NULL) = 1"));

        builder.HasIndex(item => new { item.UserId, item.OccurrenceDate });
        builder.HasIndex(item => new { item.LoanEmiId, item.OccurrenceDate })
            .IsUnique()
            .HasFilter("LoanEmiId IS NOT NULL")
            .HasDatabaseName("UX_RecurringOccurrenceSkips_LoanEmi_Date");
        builder.HasIndex(item => new { item.SubscriptionId, item.OccurrenceDate })
            .IsUnique()
            .HasFilter("SubscriptionId IS NOT NULL")
            .HasDatabaseName("UX_RecurringOccurrenceSkips_Subscription_Date");
        builder.HasIndex(item => new { item.RecurringExpenseId, item.OccurrenceDate })
            .IsUnique()
            .HasFilter("RecurringExpenseId IS NOT NULL")
            .HasDatabaseName("UX_RecurringOccurrenceSkips_Expense_Date");
        builder.HasIndex(item => new { item.RecurringInvestmentId, item.OccurrenceDate })
            .IsUnique()
            .HasFilter("RecurringInvestmentId IS NOT NULL")
            .HasDatabaseName("UX_RecurringOccurrenceSkips_Investment_Date");
        builder.HasIndex(item => new { item.RecurringSavingId, item.OccurrenceDate })
            .IsUnique()
            .HasFilter("RecurringSavingId IS NOT NULL")
            .HasDatabaseName("UX_RecurringOccurrenceSkips_Saving_Date");

        builder.HasOne(item => item.User)
            .WithMany()
            .HasForeignKey(item => item.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(item => item.LoanEmi)
            .WithMany(schedule => schedule.SkippedOccurrences)
            .HasForeignKey(item => item.LoanEmiId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(item => item.Subscription)
            .WithMany(schedule => schedule.SkippedOccurrences)
            .HasForeignKey(item => item.SubscriptionId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(item => item.RecurringExpense)
            .WithMany(schedule => schedule.SkippedOccurrences)
            .HasForeignKey(item => item.RecurringExpenseId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(item => item.RecurringInvestment)
            .WithMany(schedule => schedule.SkippedOccurrences)
            .HasForeignKey(item => item.RecurringInvestmentId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(item => item.RecurringSaving)
            .WithMany(schedule => schedule.SkippedOccurrences)
            .HasForeignKey(item => item.RecurringSavingId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
