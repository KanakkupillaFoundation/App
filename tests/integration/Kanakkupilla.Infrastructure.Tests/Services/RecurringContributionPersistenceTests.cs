using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class RecurringContributionPersistenceTests
{
    private const string PreviousMigration = "20260719165607_AddRecurringLifecycleState";

    [Fact]
    public async Task Migration_BackfillsInstrumentMetadataWithoutInventingSavingSource()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var context = new KanakkupillaDbContext(options);
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration);

        var userId = Guid.NewGuid();
        context.Users.Add(new User { Id = userId, DisplayName = "Contribution migration" });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var investmentId = Guid.NewGuid();
        var savingId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        await context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "RecurringInvestments"
                ("Id", "UserId", "Name", "AssetClass", "Amount", "Currency",
                 "EveryNMonths", "IsActive", "IsArchived", "CreatedAtUtc")
            VALUES
                ({investmentId}, {userId}, {"Legacy index plan"}, {"fund"}, {3000m},
                 {"INR"}, {1}, {true}, {false}, {now});

            INSERT INTO "RecurringSavings"
                ("Id", "UserId", "Name", "Amount", "Currency", "EveryNMonths",
                 "IsActive", "IsArchived", "CreatedAtUtc")
            VALUES
                ({savingId}, {userId}, {"Legacy reserve"}, {2000m}, {"INR"}, {1},
                 {true}, {false}, {now});
            """);

        await migrator.MigrateAsync();
        context.ChangeTracker.Clear();

        var investment = await context.RecurringInvestments.SingleAsync(row => row.Id == investmentId);
        var saving = await context.RecurringSavings.SingleAsync(row => row.Id == savingId);
        Assert.Equal("Legacy index plan", investment.InstrumentName);
        Assert.Equal(InvestmentInstrumentType.Other, investment.InstrumentType);
        Assert.Equal(SavingInstrumentType.SavingsAccount, saving.InstrumentType);
        Assert.Null(saving.SourceAccountId);
        Assert.Empty(context.RecurringContributions);

        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"RecurringInvestments\" SET \"ExpectedAnnualReturnPercent\" = {100.01m} WHERE \"Id\" = {investmentId}"));
    }

    [Fact]
    public async Task LatestSchema_EnforcesOneContributionPerScheduleOccurrenceAndTransaction()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var context = new KanakkupillaDbContext(options);
        await context.Database.EnsureCreatedAsync();

        var userId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var investmentId = Guid.NewGuid();
        var transactionId = Guid.NewGuid();
        var date = new DateOnly(2026, 7, 1);
        context.Users.Add(new User { Id = userId, DisplayName = "Contribution checks" });
        context.Accounts.Add(new Account
        {
            Id = accountId,
            UserId = userId,
            Name = "Funding",
            AccountType = AccountType.Savings,
        });
        context.RecurringInvestments.Add(new RecurringInvestment
        {
            Id = investmentId,
            UserId = userId,
            DebitAccountId = accountId,
            Name = "Index plan",
            AssetClass = "fund",
            InstrumentName = "Index fund",
            Amount = 100m,
            StartDate = date,
        });
        context.Transactions.Add(new Transaction
        {
            Id = transactionId,
            AccountId = accountId,
            Amount = 100m,
            TransactionType = TransactionType.Investment,
            Category = "investment-contribution",
            TransactionDate = date,
        });
        context.RecurringContributions.Add(new RecurringContribution
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            RecurringInvestmentId = investmentId,
            TransactionId = transactionId,
            OccurrenceDate = date,
            Amount = 100m,
        });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var secondTransactionId = Guid.NewGuid();
        context.Transactions.Add(new Transaction
        {
            Id = secondTransactionId,
            AccountId = accountId,
            Amount = 100m,
            TransactionType = TransactionType.Investment,
            Category = "investment-contribution",
            TransactionDate = date,
        });
        context.RecurringContributions.Add(new RecurringContribution
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            RecurringInvestmentId = investmentId,
            TransactionId = secondTransactionId,
            OccurrenceDate = date,
            Amount = 100m,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }
}
