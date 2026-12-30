using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class LedgerIntegrityTests
{
    [Fact]
    public async Task TransactionWrite_WhenIntermediateTagSaveFails_RollsBackEverything()
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        var realTagRepository = new TagRepository(fixture.Context);
        var service = new TransactionService(
            new TransactionRepository(fixture.Context, TimeProvider.System),
            new AccountRepository(fixture.Context, TimeProvider.System),
            new FailingAfterSaveTagRepository(realTagRepository),
            new CurrentUserProvider(new UserRepository(fixture.Context, TimeProvider.System)),
            new EfUnitOfWork(fixture.Context),
            TimeProvider.System);

        await Assert.ThrowsAsync<InjectedLedgerFailureException>(() => service.AddAsync(
            fixture.AccountId,
            100m,
            TransactionType.Expense,
            "food",
            new DateOnly(2025, 1, 1),
            tagNames: ["rollback"]));

        Assert.Empty(fixture.Context.ChangeTracker.Entries());
        Assert.Equal(0, await fixture.Context.Tags.CountAsync());
        Assert.Equal(0, await fixture.Context.Transactions.CountAsync());
        Assert.Equal(0, await fixture.Context.LedgerEntries.CountAsync());
    }

    [Fact]
    public async Task TransactionCorrection_WhenReplacementSaveFails_RollsBackReversalAndReplacement()
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        var transactionRepository = new TransactionRepository(fixture.Context, TimeProvider.System);
        var accountRepository = new AccountRepository(fixture.Context, TimeProvider.System);
        var currentUser = new CurrentUserProvider(
            new UserRepository(fixture.Context, TimeProvider.System));
        var unitOfWork = new EfUnitOfWork(fixture.Context);
        var ordinaryService = new TransactionService(
            transactionRepository,
            accountRepository,
            new TagRepository(fixture.Context),
            currentUser,
            unitOfWork,
            TimeProvider.System);
        var transactionId = await ordinaryService.AddAsync(
            fixture.AccountId,
            100m,
            TransactionType.Expense,
            "food",
            new DateOnly(2025, 1, 1));
        fixture.Context.ChangeTracker.Clear();
        var failingService = new TransactionService(
            new FailingAfterSecondAddTransactionRepository(transactionRepository),
            accountRepository,
            new TagRepository(fixture.Context),
            currentUser,
            unitOfWork,
            TimeProvider.System);

        await Assert.ThrowsAsync<InjectedLedgerFailureException>(() => failingService.CorrectAsync(
            transactionId,
            fixture.AccountId,
            125m,
            TransactionType.Expense,
            "food",
            new DateOnly(2025, 1, 1),
            "Corrected receipt."));

        Assert.Empty(fixture.Context.ChangeTracker.Entries());
        Assert.Equal(1, await fixture.Context.Transactions.CountAsync());
        Assert.Equal(1, await fixture.Context.LedgerEntries.CountAsync());
        var original = await fixture.Context.Transactions.AsNoTracking().SingleAsync();
        Assert.Null(original.ReversalOfTransactionId);
        Assert.Null(original.SupersedesTransactionId);
    }

    [Fact]
    public async Task SqliteConstraints_RejectInvalidTransactionShape()
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        fixture.Context.Transactions.Add(new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = fixture.AccountId,
            Amount = 0m,
            TransactionType = TransactionType.Expense,
            Category = "food",
            TransactionDate = new DateOnly(2025, 1, 1),
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => fixture.Context.SaveChangesAsync());
        fixture.Context.ChangeTracker.Clear();

        fixture.Context.Transactions.Add(new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = fixture.AccountId,
            Amount = 100m,
            TransactionType = TransactionType.Transfer,
            Category = "transfer",
            TransactionDate = new DateOnly(2025, 1, 1),
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => fixture.Context.SaveChangesAsync());
        Assert.Equal(0, await fixture.Context.Transactions.CountAsync());
    }

    [Fact]
    public async Task SqliteConstraints_RejectDuplicateRecurringOccurrence()
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        var ruleId = Guid.NewGuid();
        fixture.Context.RecurringTransactions.Add(new RecurringTransaction
        {
            Id = ruleId,
            AccountId = fixture.AccountId,
            Amount = 100m,
            TransactionType = TransactionType.Expense,
            Category = "food",
            Frequency = Frequency.Monthly,
            StartDate = new DateOnly(2025, 1, 1),
        });
        fixture.Context.Transactions.Add(CreateOccurrence(fixture.AccountId, ruleId));
        await fixture.Context.SaveChangesAsync();
        fixture.Context.ChangeTracker.Clear();

        fixture.Context.Transactions.Add(CreateOccurrence(fixture.AccountId, ruleId));

        await Assert.ThrowsAsync<DbUpdateException>(() => fixture.Context.SaveChangesAsync());
        Assert.Equal(1, await fixture.Context.Transactions.CountAsync());
    }

    [Fact]
    public async Task SqliteConstraints_RejectInvalidAndDuplicatePostingDirections()
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        var transaction = CreateOccurrence(fixture.AccountId, Guid.NewGuid());
        transaction.RecurringTransactionId = null;
        fixture.Context.Transactions.Add(transaction);
        fixture.Context.LedgerEntries.Add(new LedgerEntry
        {
            Id = Guid.NewGuid(),
            TransactionId = transaction.Id,
            AccountId = fixture.AccountId,
            Amount = 0m,
            Direction = LedgerDirection.Debit,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => fixture.Context.SaveChangesAsync());
        fixture.Context.ChangeTracker.Clear();

        fixture.Context.Transactions.Add(transaction);
        fixture.Context.LedgerEntries.AddRange(
            new LedgerEntry
            {
                Id = Guid.NewGuid(),
                TransactionId = transaction.Id,
                AccountId = fixture.AccountId,
                Amount = transaction.Amount,
                Direction = LedgerDirection.Debit,
            },
            new LedgerEntry
            {
                Id = Guid.NewGuid(),
                TransactionId = transaction.Id,
                AccountId = fixture.AccountId,
                Amount = transaction.Amount,
                Direction = LedgerDirection.Debit,
            });

        await Assert.ThrowsAsync<DbUpdateException>(() => fixture.Context.SaveChangesAsync());
    }

    [Fact]
    public async Task InvariantValidation_RejectsTransactionWithoutCanonicalPosting()
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        fixture.Context.Transactions.Add(CreateOccurrence(fixture.AccountId, Guid.NewGuid()));
        fixture.Context.Entry(fixture.Context.Transactions.Local.Single())
            .Property(transaction => transaction.RecurringTransactionId).CurrentValue = null;
        await fixture.Context.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DatabaseInvariantValidator.ValidateAsync(fixture.Context, CancellationToken.None));

        Assert.Contains("debit posting", error.Message);
    }

    [Fact]
    public async Task InvariantValidation_RejectsUnbalancedTransferPostingSet()
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        var destinationId = Guid.NewGuid();
        fixture.Context.Accounts.Add(new Account
        {
            Id = destinationId,
            UserId = fixture.UserId,
            Name = "Destination",
            AccountType = AccountType.Savings,
        });
        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = fixture.AccountId,
            TransferToAccountId = destinationId,
            Amount = 100m,
            TransactionType = TransactionType.Transfer,
            Category = "transfer",
            TransactionDate = new DateOnly(2025, 1, 1),
        };
        transaction.LedgerEntries.Add(new LedgerEntry
        {
            Id = Guid.NewGuid(),
            TransactionId = transaction.Id,
            AccountId = fixture.AccountId,
            Amount = transaction.Amount,
            Direction = LedgerDirection.Debit,
        });
        fixture.Context.Transactions.Add(transaction);
        await fixture.Context.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DatabaseInvariantValidator.ValidateAsync(fixture.Context, CancellationToken.None));

        Assert.Contains("source debit and one destination credit", error.Message);
    }

    private static Transaction CreateOccurrence(Guid accountId, Guid ruleId) => new()
    {
        Id = Guid.NewGuid(),
        AccountId = accountId,
        Amount = 100m,
        TransactionType = TransactionType.Expense,
        Category = "food",
        TransactionDate = new DateOnly(2025, 1, 1),
        RecurringTransactionId = ruleId,
    };

    private sealed class FailingAfterSaveTagRepository(ITagRepository inner) : ITagRepository
    {
        public Task<Tag?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => inner.GetByIdAsync(id, ct);

        public Task<IReadOnlyList<Tag>> GetByIdsAsync(
            IEnumerable<Guid> ids,
            CancellationToken ct = default)
            => inner.GetByIdsAsync(ids, ct);

        public Task<IReadOnlyList<Tag>> GetAllAsync(CancellationToken ct = default)
            => inner.GetAllAsync(ct);

        public Task<Tag?> GetByNameAsync(string name, CancellationToken ct = default)
            => inner.GetByNameAsync(name, ct);

        public async Task AddAsync(Tag tag, CancellationToken ct = default)
        {
            await inner.AddAsync(tag, ct);
            throw new InjectedLedgerFailureException();
        }

        public Task UpdateAsync(Tag tag, CancellationToken ct = default)
            => inner.UpdateAsync(tag, ct);

        public Task DeleteAsync(Guid id, CancellationToken ct = default)
            => inner.DeleteAsync(id, ct);
    }

    private sealed class FailingAfterSecondAddTransactionRepository(ITransactionRepository inner)
        : ITransactionRepository
    {
        private int _addCount;

        public Task<Transaction?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => inner.GetByIdAsync(id, ct);

        public Task<Transaction?> GetForUpdateAsync(Guid id, CancellationToken ct = default)
            => inner.GetForUpdateAsync(id, ct);

        public Task<IReadOnlyList<Transaction>> GetByAccountIdAsync(
            Guid accountId,
            CancellationToken ct = default)
            => inner.GetByAccountIdAsync(accountId, ct);

        public Task<IReadOnlyList<Transaction>> GetByDateRangeAsync(
            Guid userId,
            DateOnly from,
            DateOnly to,
            Guid? accountId = null,
            TransactionType? type = null,
            string? category = null,
            string? searchText = null,
            CancellationToken ct = default)
            => inner.GetByDateRangeAsync(
                userId,
                from,
                to,
                accountId,
                type,
                category,
                searchText,
                ct);

        public Task<IReadOnlyList<Transaction>> GetExpensesByCategoryAsync(
            Guid userId,
            string category,
            DateOnly from,
            DateOnly to,
            CancellationToken ct = default)
            => inner.GetExpensesByCategoryAsync(userId, category, from, to, ct);

        public Task<bool> ExistsForRecurringOccurrenceAsync(
            Guid recurringTransactionId,
            DateOnly transactionDate,
            CancellationToken ct = default)
            => inner.ExistsForRecurringOccurrenceAsync(recurringTransactionId, transactionDate, ct);

        public Task<Transaction?> GetLatestForRecurringRuleAsync(
            Guid recurringTransactionId,
            CancellationToken ct = default)
            => inner.GetLatestForRecurringRuleAsync(recurringTransactionId, ct);

        public Task<IReadOnlyList<Transaction>> GetRecurringByUserCreatedSinceAsync(
            Guid userId,
            DateTime sinceUtc,
            CancellationToken ct = default)
            => inner.GetRecurringByUserCreatedSinceAsync(userId, sinceUtc, ct);

        public async Task AddAsync(Transaction transaction, CancellationToken ct = default)
        {
            await inner.AddAsync(transaction, ct);
            _addCount++;
            if (_addCount == 2)
                throw new InjectedLedgerFailureException();
        }

        public Task DeleteAsync(Guid id, CancellationToken ct = default)
            => inner.DeleteAsync(id, ct);

        public Task<IReadOnlyList<(string Category, decimal Total)>> GetSpendingByCategoryAsync(
            Guid userId,
            DateOnly from,
            DateOnly to,
            CancellationToken ct = default)
            => inner.GetSpendingByCategoryAsync(userId, from, to, ct);
    }

    private sealed class InjectedLedgerFailureException : Exception;

    private sealed class SqliteFixture : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;

        private SqliteFixture(
            SqliteConnection connection,
            KanakkupillaDbContext context,
            Guid accountId,
            Guid userId)
        {
            _connection = connection;
            Context = context;
            AccountId = accountId;
            UserId = userId;
        }

        public KanakkupillaDbContext Context { get; }
        public Guid AccountId { get; }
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
            var accountId = Guid.NewGuid();
            context.Users.Add(new User { Id = userId, DisplayName = "Ledger test" });
            context.Accounts.Add(new Account
            {
                Id = accountId,
                UserId = userId,
                Name = "Main",
                AccountType = AccountType.Savings,
            });
            await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            return new SqliteFixture(connection, context, accountId, userId);
        }

        public async ValueTask DisposeAsync()
        {
            await Context.DisposeAsync();
            await _connection.DisposeAsync();
        }
    }
}
