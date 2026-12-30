using Kanakkupilla.Application.DTOs;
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

public sealed class TransactionSplitPersistenceTests
{
    private const string PreviousMigration = "20260719213720_EnforceAppendOnlyTransactionTriggers";

    [Fact]
    public async Task Migration_PreservesUnsplitHistoryAndInstallsSplitGuards()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration);
        var (userId, accountId) = await SeedProfileAsync(context);
        var transaction = CreateExpense(accountId, 250m, "food");
        foreach (var posting in LedgerEntryFactory.Create(transaction))
            transaction.LedgerEntries.Add(posting);
        context.Transactions.Add(transaction);
        await context.SaveChangesAsync();

        await migrator.MigrateAsync();
        context.ChangeTracker.Clear();

        Assert.Equal(userId, await context.Accounts.Select(account => account.UserId).SingleAsync());
        Assert.Empty(await context.TransactionSplits.ToListAsync());
        await DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None);

        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "TransactionSplits"
                ("Id", "TransactionId", "Category", "Amount", "SortOrder", "CreatedAtUtc")
            VALUES
                ({Guid.NewGuid()}, {transaction.Id}, {"food"}, 250, 0, {transaction.CreatedAtUtc});
            """));
    }

    [Fact]
    public async Task LatestSchema_AcceptsServiceSplitAndMakesAllocationsImmutable()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        await context.Database.MigrateAsync();
        var (_, accountId) = await SeedProfileAsync(context);
        var service = CreateService(context);

        var transactionId = await service.AddAsync(
            accountId,
            1_000m,
            TransactionType.Expense,
            "split",
            new DateOnly(2026, 7, 1),
            splits:
            [
                new TransactionSplitInput("food", 650m),
                new TransactionSplitInput("transport", 350m),
            ]);
        context.ChangeTracker.Clear();

        await DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None);
        var splits = await context.TransactionSplits
            .Where(split => split.TransactionId == transactionId)
            .OrderBy(split => split.SortOrder)
            .ToListAsync();
        Assert.Equal([650m, 350m], splits.Select(split => split.Amount));
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"TransactionSplits\" SET \"Amount\" = 600 WHERE \"Id\" = {splits[0].Id}"));
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM \"TransactionSplits\" WHERE \"Id\" = {splits[0].Id}"));
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "TransactionSplits"
                ("Id", "TransactionId", "Category", "Amount", "SortOrder", "CreatedAtUtc")
            VALUES
                ({Guid.NewGuid()}, {transactionId}, {"health"}, 1, 2, {splits[0].CreatedAtUtc});
            """));
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Transactions"
                ("Id", "AccountId", "Amount", "Currency", "TransactionType", "Category",
                 "TransactionDate", "CreatedAtUtc", "IsOpeningBalance")
            VALUES
                ({Guid.NewGuid()}, {accountId}, 1, {"INR"}, {"Income"}, {"split"},
                 {new DateOnly(2026, 7, 1)}, {DateTime.UtcNow}, 0);
            """));
    }

    [Fact]
    public async Task RestoreInvariant_RejectsSplitSumThatDoesNotMatchParent()
    {
        await using var context = TestDbContextFactory.Create();
        var (_, accountId) = await SeedProfileAsync(context);
        var transaction = CreateExpense(accountId, 1_000m, "split");
        foreach (var posting in LedgerEntryFactory.Create(transaction))
            transaction.LedgerEntries.Add(posting);
        transaction.Splits.Add(CreateSplit(transaction, "food", 600m, 0));
        transaction.Splits.Add(CreateSplit(transaction, "transport", 300m, 1));
        context.Transactions.Add(transaction);
        await context.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None));

        Assert.Contains("total its amount exactly", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RestoreInvariant_RejectsReversalWithDifferentSplitSnapshot()
    {
        await using var context = TestDbContextFactory.Create();
        var (_, accountId) = await SeedProfileAsync(context);
        var service = CreateService(context);
        var originalId = await service.AddAsync(
            accountId,
            1_000m,
            TransactionType.Expense,
            "split",
            new DateOnly(2026, 7, 1),
            splits:
            [
                new TransactionSplitInput("food", 650m),
                new TransactionSplitInput("transport", 350m),
            ]);
        await service.VoidAsync(originalId, "Duplicate entry");

        var reversal = await context.Transactions
            .Include(transaction => transaction.Splits)
            .SingleAsync(transaction => transaction.ReversalOfTransactionId == originalId);
        reversal.Splits.Single(split => split.Category == "transport").Category = "health";
        await context.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None));

        Assert.Contains("exactly counter", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static TransactionService CreateService(KanakkupillaDbContext context)
        => new(
            new TransactionRepository(context, TimeProvider.System),
            new AccountRepository(context, TimeProvider.System),
            new TagRepository(context),
            new CurrentUserProvider(new UserRepository(context, TimeProvider.System)),
            context.Database.IsRelational() ? new EfUnitOfWork(context) : new InlineUnitOfWork(),
            TimeProvider.System);

    private static async Task<(Guid UserId, Guid AccountId)> SeedProfileAsync(KanakkupillaDbContext context)
    {
        var userId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        context.Users.Add(new User { Id = userId, DisplayName = "Splits" });
        await context.SaveChangesAsync();
        await LegacyMigrationSeeder.InsertAccountAsync(context, userId, accountId, "Main");
        return (userId, accountId);
    }

    private static Transaction CreateExpense(Guid accountId, decimal amount, string category)
        => new()
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            Amount = amount,
            Currency = Currency.INR,
            TransactionType = TransactionType.Expense,
            Category = category,
            TransactionDate = new DateOnly(2026, 7, 1),
        };

    private static TransactionSplit CreateSplit(
        Transaction transaction,
        string category,
        decimal amount,
        int sortOrder)
        => new()
        {
            Id = Guid.NewGuid(),
            TransactionId = transaction.Id,
            Category = category,
            Amount = amount,
            SortOrder = sortOrder,
            CreatedAtUtc = transaction.CreatedAtUtc,
        };

    private static KanakkupillaDbContext CreateContext(SqliteConnection connection)
    {
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite(connection)
            .Options;
        return new KanakkupillaDbContext(options);
    }
}
