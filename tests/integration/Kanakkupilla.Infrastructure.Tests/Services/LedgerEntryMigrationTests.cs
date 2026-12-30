using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class LedgerEntryMigrationTests
{
    private const string PreviousMigration = "20260718041948_ProtectLedgerAccountHistory";

    [Fact]
    public async Task Migration_BackfillsExistingTransactionsIntoBalancedPostings()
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
        var sourceId = Guid.NewGuid();
        var destinationId = Guid.NewGuid();
        await context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Users" (
                "Id",
                "DisplayName",
                "PreferredCurrency",
                "PreferredLanguage",
                "ThemePreference",
                "HasCompletedSetup",
                "IsPinEnabled",
                "IsBiometricEnabled",
                "FontScale",
                "BottomNavigationLayout",
                "FailedPinAttempts",
                "CreatedAtUtc")
            VALUES (
                {userId},
                {"Migration user"},
                {"INR"},
                {"en"},
                {"System"},
                {false},
                {false},
                {false},
                {1.0},
                {string.Empty},
                {0},
                {DateTime.UtcNow})
            """);
        await LegacyMigrationSeeder.InsertAccountAsync(context, userId, sourceId, "Source");
        await LegacyMigrationSeeder.InsertAccountAsync(context, userId, destinationId, "Destination");
        var transactions = new[]
        {
            CreateTransaction(sourceId, 500m, TransactionType.Income, "salary"),
            CreateTransaction(sourceId, 100m, TransactionType.Expense, "food"),
            CreateTransaction(
                sourceId,
                200m,
                TransactionType.Transfer,
                "transfer",
                destinationId),
        };
        foreach (var transaction in transactions)
        {
            await context.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Transactions" (
                    "Id", "AccountId", "Amount", "Currency", "TransactionType", "Category",
                    "Note", "TransactionDate", "CreatedAtUtc", "LastModifiedAtUtc",
                    "TransferToAccountId", "RecurringTransactionId")
                VALUES (
                    {transaction.Id}, {transaction.AccountId}, {transaction.Amount},
                    {transaction.Currency.ToString()}, {transaction.TransactionType.ToString()},
                    {transaction.Category}, {transaction.Note}, {transaction.TransactionDate},
                    {transaction.CreatedAtUtc}, {transaction.LastModifiedAtUtc},
                    {transaction.TransferToAccountId}, {transaction.RecurringTransactionId})
                """);
        }
        context.ChangeTracker.Clear();

        await migrator.MigrateAsync();

        var entries = await context.LedgerEntries.AsNoTracking().ToListAsync();
        Assert.Equal(4, entries.Count);
        Assert.Equal(2, entries.Count(entry => entry.Direction == LedgerDirection.Debit));
        Assert.Equal(2, entries.Count(entry => entry.Direction == LedgerDirection.Credit));

        var transferId = await context.Transactions
            .Where(transaction => transaction.TransactionType == TransactionType.Transfer)
            .Select(transaction => transaction.Id)
            .SingleAsync();
        var transferEntries = entries.Where(entry => entry.TransactionId == transferId).ToList();
        Assert.Equal(2, transferEntries.Count);
        Assert.Equal(
            transferEntries.Single(entry => entry.Direction == LedgerDirection.Debit).Amount,
            transferEntries.Single(entry => entry.Direction == LedgerDirection.Credit).Amount);

        var repository = new AccountRepository(context, TimeProvider.System);
        Assert.Equal(200m, await repository.GetCurrentBalanceAsync(sourceId));
        Assert.Equal(200m, await repository.GetCurrentBalanceAsync(destinationId));
    }

    private static Transaction CreateTransaction(
        Guid accountId,
        decimal amount,
        TransactionType type,
        string category,
        Guid? transferToAccountId = null)
        => new()
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            TransferToAccountId = transferToAccountId,
            Amount = amount,
            Currency = Currency.INR,
            TransactionType = type,
            Category = category,
            TransactionDate = new DateOnly(2026, 7, 18),
        };
}
