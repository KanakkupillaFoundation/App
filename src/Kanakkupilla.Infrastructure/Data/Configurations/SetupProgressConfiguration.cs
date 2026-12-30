using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class SetupProgressConfiguration : IEntityTypeConfiguration<SetupProgress>
{
    public void Configure(EntityTypeBuilder<SetupProgress> builder)
    {
        builder.HasKey(p => p.UserId);
        builder.Property(p => p.UserId).ValueGeneratedNever();
        builder.Property(p => p.SchemaVersion).IsRequired();
        builder.Property(p => p.State).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(p => p.CompletedSteps).HasConversion<int>().IsRequired();
        builder.Property(p => p.SkippedSteps).HasConversion<int>().IsRequired();
        builder.Property(p => p.QuickStartState).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(p => p.QuickStartCompletedSteps).HasConversion<int>().IsRequired();
        builder.Property(p => p.QuickStartMethod).HasConversion<string>().HasMaxLength(24).IsRequired();
        builder.Property(p => p.IncomeSourceId).IsRequired();
        builder.Property(p => p.AccountId).IsRequired();
        builder.Property(p => p.RecurringExpenseId).IsRequired();
        builder.Property(p => p.LoanEmiId).IsRequired();
        builder.Property(p => p.SubscriptionId).IsRequired();
        builder.Property(p => p.GoalId).IsRequired();
        builder.Property(p => p.LastModifiedAtUtc).IsRequired();

        builder.HasOne(p => p.User)
            .WithOne(u => u.SetupProgress)
            .HasForeignKey<SetupProgress>(p => p.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
