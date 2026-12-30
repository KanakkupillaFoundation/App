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

public sealed class OpeningBalancePersistenceTests
{
    private const string PreviousMigration = "20260719150852_AddIncomeGrossAndTaxEvidence";

    [Fact]
    public async Task Migration_BackfillsPositiveAndNegativeBalancesIntoCanonicalLedger()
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
        var positive = CreateAccount(userId, "Positive", 12_500m, Currency.USD);
        var negative = CreateAccount(userId, "Negative", -2_750m, Currency.INR);
        var zero = CreateAccount(userId, "Zero", 0m, Currency.INR);
        context.Users.Add(new User { Id = userId, DisplayName = "Opening migration" });
        await context.SaveChangesAsync();
        await LegacyMigrationSeeder.InsertAccountAsync(context, positive);
        await LegacyMigrationSeeder.InsertAccountAsync(context, negative);
        await LegacyMigrationSeeder.InsertAccountAsync(context, zero);

        await migrator.MigrateAsync();
        context.ChangeTracker.Clear();

        var openings = await context.Transactions
            .Include(transaction => transaction.LedgerEntries)
            .Where(transaction => transaction.IsOpeningBalance)
            .ToListAsync();
        Assert.Equal(2, openings.Count);

        var positiveOpening = Assert.Single(openings, transaction => transaction.AccountId == positive.Id);
        Assert.Equal(12_500m, positiveOpening.Amount);
        Assert.Equal(Currency.USD, positiveOpening.Currency);
        Assert.Equal(TransactionType.Income, positiveOpening.TransactionType);
        Assert.Equal(OpeningBalanceTransactionFactory.Category, positiveOpening.Category);
        Assert.Equal(LedgerDirection.Credit, Assert.Single(positiveOpening.LedgerEntries).Direction);

        var negativeOpening = Assert.Single(openings, transaction => transaction.AccountId == negative.Id);
        Assert.Equal(2_750m, negativeOpening.Amount);
        Assert.Equal(TransactionType.Expense, negativeOpening.TransactionType);
        Assert.Equal(LedgerDirection.Debit, Assert.Single(negativeOpening.LedgerEntries).Direction);
        Assert.DoesNotContain(openings, transaction => transaction.AccountId == zero.Id);

        var repository = new AccountRepository(context, TimeProvider.System);
        Assert.Equal(12_500m, await repository.GetCurrentBalanceAsync(positive.Id));
        Assert.Equal(-2_750m, await repository.GetCurrentBalanceAsync(negative.Id));
        Assert.Equal(0m, await repository.GetCurrentBalanceAsync(zero.Id));
        await DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None);
    }

    [Fact]
    public async Task LatestSchema_RejectsDuplicateAndMalformedOpeningTransactions()
    {
        await using var duplicateFixture = await SqliteFixture.CreateAsync();
        var account = CreateAccount(duplicateFixture.UserId, "Duplicate", 1_000m, Currency.INR);
        var repository = new AccountRepository(duplicateFixture.Context, TimeProvider.System);
        await repository.AddAsync(account);
        duplicateFixture.Context.ChangeTracker.Clear();

        duplicateFixture.Context.Transactions.Add(OpeningBalanceTransactionFactory.Create(
            account,
            new DateOnly(2026, 7, 19),
            account.CreatedAtUtc));
        await Assert.ThrowsAsync<DbUpdateException>(() =>
            duplicateFixture.Context.SaveChangesAsync());

        await using var malformedFixture = await SqliteFixture.CreateAsync();
        var zeroAccount = CreateAccount(malformedFixture.UserId, "Malformed", 0m, Currency.INR);
        await new AccountRepository(malformedFixture.Context, TimeProvider.System)
            .AddAsync(zeroAccount);
        malformedFixture.Context.Transactions.Add(new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = zeroAccount.Id,
            Amount = 100m,
            Currency = Currency.INR,
            TransactionType = TransactionType.Income,
            Category = "manual-opening",
            TransactionDate = new DateOnly(2026, 7, 19),
            IsOpeningBalance = true,
        });
        await Assert.ThrowsAsync<DbUpdateException>(() =>
            malformedFixture.Context.SaveChangesAsync());
    }

    [Fact]
    public async Task LatestSchema_RepositoryReplacesPostingAndRemovesZeroOpeningAtomically()
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        var account = CreateAccount(fixture.UserId, "Mutable metadata", 4_000m, Currency.INR);
        var repository = new AccountRepository(fixture.Context, TimeProvider.System);
        await repository.AddAsync(account);
        var openingId = await fixture.Context.Transactions
            .Where(transaction => transaction.IsOpeningBalance)
            .Select(transaction => transaction.Id)
            .SingleAsync();
        fixture.Context.ChangeTracker.Clear();

        account.InitialBalance = -1_250m;
        await repository.UpdateAsync(account);
        fixture.Context.ChangeTracker.Clear();

        var changed = await fixture.Context.Transactions
            .Include(transaction => transaction.LedgerEntries)
            .SingleAsync(transaction => transaction.IsOpeningBalance);
        Assert.Equal(openingId, changed.Id);
        Assert.Equal(TransactionType.Expense, changed.TransactionType);
        Assert.Equal(1_250m, changed.Amount);
        Assert.Equal(LedgerDirection.Debit, Assert.Single(changed.LedgerEntries).Direction);
        Assert.Equal(-1_250m, await repository.GetCurrentBalanceAsync(account.Id));
        await DatabaseInvariantValidator.ValidateAsync(fixture.Context, CancellationToken.None);

        fixture.Context.ChangeTracker.Clear();
        account.InitialBalance = 0m;
        await repository.UpdateAsync(account);
        fixture.Context.ChangeTracker.Clear();

        Assert.Empty(await fixture.Context.Transactions.Where(
            transaction => transaction.AccountId == account.Id).ToListAsync());
        Assert.Empty(await fixture.Context.LedgerEntries.Where(
            entry => entry.AccountId == account.Id).ToListAsync());
        Assert.Equal(0m, await repository.GetCurrentBalanceAsync(account.Id));
        await DatabaseInvariantValidator.ValidateAsync(fixture.Context, CancellationToken.None);
    }

    [Fact]
    public async Task RestoreInvariant_RejectsDeclaredBalanceWithoutCanonicalTransaction()
    {
        await using var context = TestDbContextFactory.Create();
        context.Accounts.Add(CreateAccount(Guid.NewGuid(), "Corrupt restore", 500m, Currency.INR));
        await context.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None));

        Assert.Contains("matching canonical transaction", error.Message, StringComparison.Ordinal);
    }

    private static Account CreateAccount(
        Guid userId,
        string name,
        decimal initialBalance,
        Currency currency)
        => new()
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = name,
            AccountType = AccountType.Savings,
            Currency = currency,
            InitialBalance = initialBalance,
            CreatedAtUtc = new DateTime(2026, 7, 19, 8, 30, 0, DateTimeKind.Utc),
        };

    private sealed class SqliteFixture : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;

        private SqliteFixture(
            SqliteConnection connection,
            KanakkupillaDbContext context,
            Guid userId)
        {
            _connection = connection;
            Context = context;
            UserId = userId;
        }

        public KanakkupillaDbContext Context { get; }
        public Guid UserId { get; }

        public static async Task<SqliteFixture> CreateAsync()
        {
            var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
                .UseSqlite(connection)
                .Options;
            var context = new KanakkupillaDbContext(options);
            await context.Database.EnsureCreatedAsync();
            var userId = Guid.NewGuid();
            context.Users.Add(new User { Id = userId, DisplayName = "Opening persistence" });
            await context.SaveChangesAsync();
            return new SqliteFixture(connection, context, userId);
        }

        public async ValueTask DisposeAsync()
        {
            await Context.DisposeAsync();
            await _connection.DisposeAsync();
        }
    }
}
