using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class TransactionCorrectionPersistenceTests
{
    private const string PreviousMigration = "20260719203210_AddLoanEmiServicingHistory";

    [Fact]
    public async Task Migration_PreservesLegacyTransactionsAndEnablesImmutabilityTriggers()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration);

        var userId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var transactionId = Guid.NewGuid();
        var postingId = Guid.NewGuid();
        context.Users.Add(new User { Id = userId, DisplayName = "Legacy" });
        await context.SaveChangesAsync();
        await LegacyMigrationSeeder.InsertAccountAsync(context, userId, accountId, "Main");
        var createdAt = new DateTime(2026, 7, 1, 8, 0, 0, DateTimeKind.Utc);
        await context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Transactions"
                ("Id", "AccountId", "Amount", "Currency", "TransactionType", "Category",
                 "Note", "TransactionDate", "CreatedAtUtc", "LastModifiedAtUtc",
                 "TransferToAccountId", "RecurringTransactionId", "IsOpeningBalance")
            VALUES
                ({transactionId}, {accountId}, 250, {"INR"}, {"Expense"}, {"food"}, NULL,
                 {new DateOnly(2026, 7, 1)}, {createdAt}, NULL, NULL, NULL, 0);

            INSERT INTO "LedgerEntries"
                ("Id", "TransactionId", "AccountId", "Direction", "Amount", "Currency", "CreatedAtUtc")
            VALUES
                ({postingId}, {transactionId}, {accountId}, {"Debit"}, 250, {"INR"}, {createdAt});
            """);

        await migrator.MigrateAsync();
        context.ChangeTracker.Clear();

        var transaction = await context.Transactions.AsNoTracking().SingleAsync();
        Assert.Null(transaction.ReversalOfTransactionId);
        Assert.Null(transaction.SupersedesTransactionId);
        Assert.Null(transaction.CorrectionReason);
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"Transactions\" SET \"Amount\" = 300 WHERE \"Id\" = {transactionId}"));
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM \"Transactions\" WHERE \"Id\" = {transactionId}"));
        await DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None);
    }

    [Fact]
    public async Task LatestSchema_AcceptsServiceCorrectionAndRejectsMalformedOrDuplicateEvidence()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        await context.Database.MigrateAsync();

        var userId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        context.Users.Add(new User { Id = userId, DisplayName = "Correction" });
        context.Accounts.Add(new Account
        {
            Id = accountId,
            UserId = userId,
            Name = "Main",
            AccountType = AccountType.Savings,
        });
        await context.SaveChangesAsync();
        var service = new TransactionService(
            new TransactionRepository(context, TimeProvider.System),
            new AccountRepository(context, TimeProvider.System),
            new TagRepository(context),
            new CurrentUserProvider(new UserRepository(context, TimeProvider.System)),
            new EfUnitOfWork(context),
            TimeProvider.System);
        var originalId = await service.AddAsync(
            accountId,
            250m,
            TransactionType.Expense,
            "food",
            new DateOnly(2026, 7, 1));

        await service.CorrectAsync(
            originalId,
            accountId,
            275m,
            TransactionType.Expense,
            "food",
            new DateOnly(2026, 7, 1),
            "Receipt total was corrected.");
        context.ChangeTracker.Clear();

        await DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None);
        Assert.Equal(3, await context.Transactions.CountAsync());
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Transactions"
                ("Id", "AccountId", "Amount", "Currency", "TransactionType", "Category",
                 "TransactionDate", "CreatedAtUtc", "IsOpeningBalance", "ReversalOfTransactionId",
                 "CorrectionReason", "CorrectionRecordedAtUtc")
            VALUES
                ({Guid.NewGuid()}, {accountId}, 250, {"INR"}, {"Expense"}, {"food"},
                 {new DateOnly(2026, 7, 1)}, {DateTime.UtcNow}, 0, {originalId},
                 {"Duplicate reversal"}, {DateTime.UtcNow});
            """));
    }

    [Fact]
    public async Task RestoreInvariant_RejectsMismatchedReversalSnapshot()
    {
        await using var context = TestDbContextFactory.Create();
        var userId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        context.Users.Add(new User { Id = userId, DisplayName = "Restore" });
        context.Accounts.Add(new Account
        {
            Id = accountId,
            UserId = userId,
            Name = "Main",
        });
        var original = CreateExpense(accountId, 250m);
        foreach (var posting in LedgerEntryFactory.Create(original))
            original.LedgerEntries.Add(posting);
        var correctedAt = original.CreatedAtUtc.AddMinutes(1);
        var reversal = CreateExpense(accountId, 200m);
        reversal.ReversalOfTransactionId = original.Id;
        reversal.CorrectionReason = "Tampered reversal";
        reversal.CorrectionRecordedAtUtc = correctedAt;
        reversal.CreatedAtUtc = correctedAt;
        reversal.LedgerEntries.Add(new LedgerEntry
        {
            Id = Guid.NewGuid(),
            TransactionId = reversal.Id,
            AccountId = accountId,
            Amount = reversal.Amount,
            Currency = reversal.Currency,
            Direction = LedgerDirection.Credit,
            CreatedAtUtc = correctedAt,
        });
        context.Transactions.AddRange(original, reversal);
        await context.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None));

        Assert.Contains("exactly counter", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RestoreInvariant_RejectsReplacementWithoutMatchingReversal()
    {
        await using var context = TestDbContextFactory.Create();
        var userId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        context.Users.Add(new User { Id = userId, DisplayName = "Restore" });
        context.Accounts.Add(new Account
        {
            Id = accountId,
            UserId = userId,
            Name = "Main",
        });
        var original = CreateExpense(accountId, 250m);
        foreach (var posting in LedgerEntryFactory.Create(original))
            original.LedgerEntries.Add(posting);
        var replacement = CreateExpense(accountId, 275m);
        replacement.SupersedesTransactionId = original.Id;
        replacement.CorrectionReason = "Orphan replacement";
        replacement.CorrectionRecordedAtUtc = original.CreatedAtUtc.AddMinutes(1);
        replacement.CreatedAtUtc = replacement.CorrectionRecordedAtUtc.Value;
        foreach (var posting in LedgerEntryFactory.Create(replacement))
            replacement.LedgerEntries.Add(posting);
        context.Transactions.AddRange(original, replacement);
        await context.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None));

        Assert.Contains("matching reversal", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static Transaction CreateExpense(Guid accountId, decimal amount)
        => new()
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            Amount = amount,
            TransactionType = TransactionType.Expense,
            Category = "food",
            TransactionDate = new DateOnly(2026, 7, 1),
        };

    private static KanakkupillaDbContext CreateContext(SqliteConnection connection)
    {
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite(connection)
            .Options;
        return new KanakkupillaDbContext(options);
    }
}
