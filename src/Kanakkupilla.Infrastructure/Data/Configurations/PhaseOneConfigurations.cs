using Kanakkupilla.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Kanakkupilla.Infrastructure.Data.Configurations;

public sealed class IncomeSourceConfiguration : IEntityTypeConfiguration<IncomeSource>
{
    public void Configure(EntityTypeBuilder<IncomeSource> builder)
    {
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).ValueGeneratedNever();
        builder.Property(i => i.Name).HasMaxLength(100).IsRequired();
        builder.Property(i => i.Amount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(i => i.GrossAmount).HasColumnType("decimal(18,2)");
        builder.Property(i => i.TaxWithheldAmount).HasColumnType("decimal(18,2)");
        builder.Property(i => i.Currency).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(i => i.Frequency).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(i => i.EveryNMonths).IsRequired();
        builder.Property(i => i.CreatedAtUtc).IsRequired();
        builder.HasIndex(i => i.UserId);
        builder.HasIndex(i => i.OwnerId);
        builder.HasIndex(i => i.CreditAccountId);
        builder.HasIndex(i => i.IsActive);

        builder.ToTable(table =>
        {
            table.HasCheckConstraint("CK_IncomeSources_Amount_Positive", "\"Amount\" > 0");
            table.HasCheckConstraint(
                "CK_IncomeSources_GrossAmount",
                "\"GrossAmount\" IS NULL OR (\"GrossAmount\" > 0 AND \"GrossAmount\" >= \"Amount\")");
            table.HasCheckConstraint(
                "CK_IncomeSources_TaxWithheldAmount",
                "\"TaxWithheldAmount\" IS NULL OR (\"GrossAmount\" IS NOT NULL AND \"TaxWithheldAmount\" >= 0 AND \"Amount\" + \"TaxWithheldAmount\" <= \"GrossAmount\")");
        });

        builder.HasOne(i => i.Owner)
            .WithMany()
            .HasForeignKey(i => i.OwnerId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(i => i.CreditAccount)
            .WithMany()
            .HasForeignKey(i => i.CreditAccountId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class LoanEmiConfiguration : IEntityTypeConfiguration<LoanEmi>
{
    public void Configure(EntityTypeBuilder<LoanEmi> builder)
    {
        builder.ToTable("LoanEmis");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Name).HasMaxLength(100).IsRequired();
        builder.Property(e => e.PrincipalAmount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(e => e.OutstandingAmount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(e => e.EmiAmount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(e => e.AnnualInterestRate).HasColumnType("decimal(9,4)").IsRequired();
        builder.Property(e => e.Currency).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(e => e.ClosureKind).HasConversion<string>().HasMaxLength(30);
        builder.Property(e => e.ClosureReason).HasMaxLength(300);
        builder.Property(e => e.CreatedAtUtc).IsRequired();
        builder.HasIndex(e => e.UserId);
        builder.HasIndex(e => e.DebitAccountId);
        builder.HasIndex(e => e.IsActive);
        builder.HasIndex(e => e.DueDayOfMonth);
        builder.HasIndex(e => e.ClosureDate);

        builder.HasOne(e => e.DebitAccount)
            .WithMany()
            .HasForeignKey(e => e.DebitAccountId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class SubscriptionConfiguration : IEntityTypeConfiguration<Subscription>
{
    public void Configure(EntityTypeBuilder<Subscription> builder)
    {
        builder.ToTable("Subscriptions", table =>
        {
            table.HasCheckConstraint("CK_Subscriptions_ArchivedInactive", "NOT (IsArchived = 1 AND IsActive = 1)");
            table.HasCheckConstraint(
                "CK_Subscriptions_CancellationShape",
                "(CancellationEffectiveDate IS NULL AND CancellationReason IS NULL AND " +
                "CancellationRequestedAtUtc IS NULL AND WasActiveBeforeCancellation IS NULL AND " +
                "WasAutoRenewingBeforeCancellation IS NULL) OR " +
                "(CancellationEffectiveDate IS NOT NULL AND CancellationReason IS NOT NULL AND " +
                "CancellationRequestedAtUtc IS NOT NULL AND WasActiveBeforeCancellation IS NOT NULL AND " +
                "WasAutoRenewingBeforeCancellation IS NOT NULL AND " +
                "IsAutoRenewing = 0 AND IsActive = 0)");
        });
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Name).HasMaxLength(100).IsRequired();
        builder.Property(s => s.Category).HasMaxLength(50).IsRequired();
        builder.Property(s => s.Amount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(s => s.Currency).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(s => s.BillingFrequency).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(s => s.EveryNMonths).IsRequired();
        builder.Property(s => s.NextBillingDate).IsRequired();
        builder.Property(s => s.CancellationReason).HasMaxLength(300);
        builder.Property(s => s.CreatedAtUtc).IsRequired();
        builder.HasIndex(s => s.UserId);
        builder.HasIndex(s => s.DebitAccountId);
        builder.HasIndex(s => new { s.UserId, s.IsArchived, s.IsActive });
        builder.HasIndex(s => s.NextBillingDate);
        builder.HasIndex(s => s.CancellationEffectiveDate);

        builder.HasOne(s => s.DebitAccount)
            .WithMany()
            .HasForeignKey(s => s.DebitAccountId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class RecurringExpenseConfiguration : IEntityTypeConfiguration<RecurringExpense>
{
    public void Configure(EntityTypeBuilder<RecurringExpense> builder)
    {
        builder.ToTable("RecurringExpenses", table =>
            table.HasCheckConstraint("CK_RecurringExpenses_ArchivedInactive", "NOT (IsArchived = 1 AND IsActive = 1)"));
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Name).HasMaxLength(100).IsRequired();
        builder.Property(e => e.Category).HasMaxLength(50).IsRequired();
        builder.Property(e => e.Amount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(e => e.Currency).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(e => e.Frequency).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(e => e.EveryNMonths).IsRequired();
        builder.Property(e => e.CreatedAtUtc).IsRequired();
        builder.HasIndex(e => e.UserId);
        builder.HasIndex(e => new { e.UserId, e.IsArchived, e.IsActive });

        builder.HasOne(e => e.Account)
            .WithMany()
            .HasForeignKey(e => e.AccountId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class FinancialAlertConfiguration : IEntityTypeConfiguration<FinancialAlert>
{
    public void Configure(EntityTypeBuilder<FinancialAlert> builder)
    {
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.AlertType).HasConversion<string>().HasMaxLength(30).IsRequired();
        builder.Property(a => a.Severity).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(a => a.Title).HasMaxLength(120).IsRequired();
        builder.Property(a => a.Message).HasMaxLength(500).IsRequired();
        builder.Property(a => a.CreatedAtUtc).IsRequired();
        builder.HasIndex(a => a.UserId);
        builder.HasIndex(a => new { a.UserId, a.IsDismissed });
        builder.HasIndex(a => a.DueDate);
    }
}

public sealed class HouseholdMemberConfiguration : IEntityTypeConfiguration<HouseholdMember>
{
    public void Configure(EntityTypeBuilder<HouseholdMember> builder)
    {
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Property(m => m.Name).HasMaxLength(100).IsRequired();
        builder.Property(m => m.CreatedAtUtc).IsRequired();
        builder.HasIndex(m => m.UserId);
        builder.HasIndex(m => new { m.UserId, m.IsArchived, m.SortOrder });
    }
}

public sealed class ExchangeRateConfiguration : IEntityTypeConfiguration<ExchangeRate>
{
    public void Configure(EntityTypeBuilder<ExchangeRate> builder)
    {
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Currency).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(r => r.RateToInr).HasColumnType("decimal(18,6)").IsRequired();
        builder.Property(r => r.Notes).HasMaxLength(200).IsRequired();
        builder.Property(r => r.CreatedAtUtc).IsRequired();
        builder.Property(r => r.UpdatedAtUtc).IsRequired();
        builder.HasIndex(r => r.UserId);
        builder.HasIndex(r => new { r.UserId, r.Currency }).IsUnique();
    }
}

public sealed class RecurringInvestmentConfiguration : IEntityTypeConfiguration<RecurringInvestment>
{
    public void Configure(EntityTypeBuilder<RecurringInvestment> builder)
    {
        builder.ToTable("RecurringInvestments", table =>
        {
            table.HasCheckConstraint("CK_RecurringInvestments_ArchivedInactive", "NOT (IsArchived = 1 AND IsActive = 1)");
            table.HasCheckConstraint(
                "CK_RecurringInvestments_ExpectedReturn",
                "ExpectedAnnualReturnPercent IS NULL OR (ExpectedAnnualReturnPercent >= 0 AND ExpectedAnnualReturnPercent <= 100)");
        });
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).ValueGeneratedNever();
        builder.Property(i => i.Name).HasMaxLength(100).IsRequired();
        builder.Property(i => i.AssetClass).HasMaxLength(60).IsRequired();
        builder.Property(i => i.InstrumentType).HasConversion<string>().HasMaxLength(40).IsRequired();
        builder.Property(i => i.InstrumentName).HasMaxLength(100).IsRequired();
        builder.Property(i => i.ExpectedAnnualReturnPercent).HasColumnType("decimal(9,4)");
        builder.Property(i => i.Amount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(i => i.Currency).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(i => i.EveryNMonths).IsRequired();
        builder.Property(i => i.CreatedAtUtc).IsRequired();
        builder.HasIndex(i => i.UserId);
        builder.HasIndex(i => i.DebitAccountId);
        builder.HasIndex(i => i.AssetId);
        builder.HasIndex(i => i.GoalId);
        builder.HasIndex(i => new { i.UserId, i.IsArchived, i.IsActive });

        builder.HasOne(i => i.DebitAccount)
            .WithMany()
            .HasForeignKey(i => i.DebitAccountId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.HasOne(i => i.Asset)
            .WithMany()
            .HasForeignKey(i => i.AssetId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.HasOne(i => i.Goal)
            .WithMany()
            .HasForeignKey(i => i.GoalId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class RecurringSavingConfiguration : IEntityTypeConfiguration<RecurringSaving>
{
    public void Configure(EntityTypeBuilder<RecurringSaving> builder)
    {
        builder.ToTable("RecurringSavings", table =>
        {
            table.HasCheckConstraint("CK_RecurringSavings_ArchivedInactive", "NOT (IsArchived = 1 AND IsActive = 1)");
            table.HasCheckConstraint(
                "CK_RecurringSavings_ExpectedReturn",
                "ExpectedAnnualReturnPercent IS NULL OR (ExpectedAnnualReturnPercent >= 0 AND ExpectedAnnualReturnPercent <= 100)");
            table.HasCheckConstraint(
                "CK_RecurringSavings_DistinctAccounts",
                "SourceAccountId IS NULL OR BankAccountId IS NULL OR SourceAccountId <> BankAccountId");
        });
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Name).HasMaxLength(100).IsRequired();
        builder.Property(s => s.InstrumentType).HasConversion<string>().HasMaxLength(40).IsRequired();
        builder.Property(s => s.ExpectedAnnualReturnPercent).HasColumnType("decimal(9,4)");
        builder.Property(s => s.Amount).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(s => s.Currency).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(s => s.EveryNMonths).IsRequired();
        builder.Property(s => s.CreatedAtUtc).IsRequired();
        builder.HasIndex(s => s.UserId);
        builder.HasIndex(s => s.BankAccountId);
        builder.HasIndex(s => s.SourceAccountId);
        builder.HasIndex(s => s.GoalId);
        builder.HasIndex(s => new { s.UserId, s.IsArchived, s.IsActive });

        builder.HasOne(s => s.BankAccount)
            .WithMany()
            .HasForeignKey(s => s.BankAccountId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.HasOne(s => s.SourceAccount)
            .WithMany()
            .HasForeignKey(s => s.SourceAccountId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.HasOne(s => s.Goal)
            .WithMany()
            .HasForeignKey(s => s.GoalId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class WhatIfScenarioConfiguration : IEntityTypeConfiguration<WhatIfScenario>
{
    public void Configure(EntityTypeBuilder<WhatIfScenario> builder)
    {
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Name).HasMaxLength(100).IsRequired();
        builder.Property(s => s.MonthlyIncomeChange).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(s => s.MonthlyExpenseChange).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(s => s.OneTimeExpense).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(s => s.ExtraEmiPayment).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(s => s.ExtraSavings).HasColumnType("decimal(18,2)").IsRequired();
        builder.Property(s => s.CreatedAtUtc).IsRequired();
        builder.HasIndex(s => s.UserId);
    }
}

public sealed class AuditLogEntryConfiguration : IEntityTypeConfiguration<AuditLogEntry>
{
    public void Configure(EntityTypeBuilder<AuditLogEntry> builder)
    {
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Action).HasMaxLength(80).IsRequired();
        builder.Property(a => a.EntityType).HasMaxLength(80).IsRequired();
        builder.Property(a => a.Summary).HasMaxLength(500).IsRequired();
        builder.Property(a => a.CreatedAtUtc).IsRequired();
        builder.HasIndex(a => a.UserId);
        builder.HasIndex(a => a.CreatedAtUtc);
    }
}
