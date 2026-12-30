using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class SubscriptionRenewalServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 7, 19, 12, 0, 0, TimeSpan.Zero);

    private readonly Data.KanakkupillaDbContext _context;
    private readonly SqliteConnection _connection;
    private readonly SubscriptionRenewalService _service;
    private readonly TransactionService _transactions;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _accountId = Guid.NewGuid();
    private readonly Guid _subscriptionId = Guid.NewGuid();

    public SubscriptionRenewalServiceTests()
    {
        _connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        _connection.Open();
        var options = new DbContextOptionsBuilder<Data.KanakkupillaDbContext>()
            .UseSqlite(_connection)
            .Options;
        _context = new Data.KanakkupillaDbContext(options);
        _context.Database.EnsureCreated();
        var time = new FixedTimeProvider(Now);
        var phase = new PhaseOneRepository(_context, time);
        var renewalRepository = new SubscriptionRenewalRepository(_context);
        var skipRepository = new RecurringOccurrenceSkipRepository(_context);
        var transactionRepository = new TransactionRepository(_context, time);
        var accountRepository = new AccountRepository(_context, time);
        var currentUser = new CurrentUserProvider(new UserRepository(_context, time));
        var unitOfWork = new EfUnitOfWork(_context);
        _service = new SubscriptionRenewalService(
            currentUser,
            phase,
            renewalRepository,
            skipRepository,
            transactionRepository,
            accountRepository,
            phase,
            unitOfWork,
            time);
        _transactions = new TransactionService(
            transactionRepository,
            accountRepository,
            new TagRepository(_context),
            currentUser,
            unitOfWork,
            time);

        _context.Users.Add(new User { Id = _userId, DisplayName = "Renewal test" });
        _context.Accounts.Add(new Account
        {
            Id = _accountId,
            UserId = _userId,
            Name = "Card",
            AccountType = AccountType.CreditCard,
            Currency = Currency.INR,
        });
        _context.Subscriptions.Add(new Subscription
        {
            Id = _subscriptionId,
            UserId = _userId,
            DebitAccountId = _accountId,
            Name = "Cloud storage",
            Category = "subscription",
            Amount = 249m,
            Currency = Currency.INR,
            BillingFrequency = Frequency.Monthly,
            EveryNMonths = 1,
            NextBillingDate = new DateOnly(2026, 6, 15),
            StartDate = new DateOnly(2026, 6, 1),
            IsActive = true,
            CreatedAtUtc = Now.UtcDateTime,
        });
        _context.SaveChanges();
        _context.ChangeTracker.Clear();
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task Record_CreatesImmutableExpenseAndAdvancesAlertFromEvidence()
    {
        var firstId = await _service.RecordAsync(_subscriptionId, new DateOnly(2026, 6, 15));
        await _service.RecordAsync(_subscriptionId, new DateOnly(2026, 7, 15));

        var first = await _context.SubscriptionRenewals
            .Include(renewal => renewal.Transaction)
                .ThenInclude(transaction => transaction.LedgerEntries)
            .SingleAsync(renewal => renewal.Id == firstId);
        Assert.Equal(TransactionType.Expense, first.Transaction.TransactionType);
        Assert.Equal("subscription", first.Transaction.Category);
        Assert.Equal("Cloud storage renewal", first.Transaction.Note);
        var posting = Assert.Single(first.Transaction.LedgerEntries);
        Assert.Equal(LedgerDirection.Debit, posting.Direction);
        Assert.Equal(_accountId, posting.AccountId);

        var alert = await _context.FinancialAlerts.SingleAsync();
        Assert.Equal(new DateOnly(2026, 8, 15), alert.DueDate);
        Assert.False(alert.IsDismissed);
        Assert.Equal(2, (await _service.GetHistoryAsync(_subscriptionId)).Count);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _transactions.CorrectAsync(
                first.TransactionId,
                _accountId,
                1m,
                TransactionType.Expense,
                "changed",
                first.OccurrenceDate,
                "Protected renewal"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _transactions.VoidAsync(first.TransactionId, "Protected renewal"));
    }

    [Fact]
    public async Task Record_RejectsDuplicateStaleFutureAndPausedOccurrences()
    {
        await _service.RecordAsync(_subscriptionId, new DateOnly(2026, 6, 15));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.RecordAsync(_subscriptionId, new DateOnly(2026, 6, 15)));
        var stale = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.RecordAsync(_subscriptionId, new DateOnly(2026, 8, 15)));
        Assert.Contains("stale", stale.Message, StringComparison.OrdinalIgnoreCase);
        await _service.RecordAsync(_subscriptionId, new DateOnly(2026, 7, 15));
        var future = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.RecordAsync(_subscriptionId, new DateOnly(2026, 8, 15)));
        Assert.Contains("future", future.Message, StringComparison.OrdinalIgnoreCase);

        var subscription = await _context.Subscriptions.SingleAsync();
        subscription.IsActive = false;
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.RecordAsync(_subscriptionId, new DateOnly(2026, 9, 15)));
    }

    [Fact]
    public async Task Record_TreatsSkippedRenewalAsResolvedWithoutMovingAnchor()
    {
        _context.RecurringOccurrenceSkips.Add(new RecurringOccurrenceSkip
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            SubscriptionId = _subscriptionId,
            OccurrenceDate = new DateOnly(2026, 6, 15),
            Reason = "Trial extended",
            SkippedAtUtc = Now.UtcDateTime,
        });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var id = await _service.RecordAsync(_subscriptionId, new DateOnly(2026, 7, 15));

        Assert.Equal(
            new DateOnly(2026, 7, 15),
            (await _context.SubscriptionRenewals.SingleAsync(renewal => renewal.Id == id)).OccurrenceDate);
        Assert.Equal(new DateOnly(2026, 8, 15), (await _context.FinancialAlerts.SingleAsync()).DueDate);
    }

    [Fact]
    public async Task Record_RollsBackTransactionWhenRenewalEvidenceWriteFails()
    {
        var time = new FixedTimeProvider(Now);
        var phase = new PhaseOneRepository(_context, time);
        var renewalRepository = new SubscriptionRenewalRepository(_context);
        var transactionRepository = new TransactionRepository(_context, time);
        var accountRepository = new AccountRepository(_context, time);
        var currentUser = new CurrentUserProvider(new UserRepository(_context, time));
        var service = new SubscriptionRenewalService(
            currentUser,
            phase,
            new ThrowingRenewalRepository(renewalRepository),
            new RecurringOccurrenceSkipRepository(_context),
            transactionRepository,
            accountRepository,
            phase,
            new EfUnitOfWork(_context),
            time);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RecordAsync(_subscriptionId, new DateOnly(2026, 6, 15)));

        Assert.Empty(_context.Transactions);
        Assert.Empty(_context.SubscriptionRenewals);
    }

    [Fact]
    public async Task Database_RejectsASecondRenewalForTheSameSubscriptionOccurrence()
    {
        await _service.RecordAsync(_subscriptionId, new DateOnly(2026, 6, 15));
        _context.ChangeTracker.Clear();
        var duplicateTransaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = _accountId,
            Amount = 249m,
            Currency = Currency.INR,
            TransactionType = TransactionType.Expense,
            Category = "subscription",
            TransactionDate = new DateOnly(2026, 6, 15),
            CreatedAtUtc = Now.UtcDateTime,
        };
        foreach (var entry in Kanakkupilla.Domain.Services.LedgerEntryFactory.Create(duplicateTransaction))
            duplicateTransaction.LedgerEntries.Add(entry);
        _context.Transactions.Add(duplicateTransaction);
        _context.SubscriptionRenewals.Add(new SubscriptionRenewal
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            SubscriptionId = _subscriptionId,
            TransactionId = duplicateTransaction.Id,
            OccurrenceDate = duplicateTransaction.TransactionDate,
            Amount = duplicateTransaction.Amount,
            Currency = duplicateTransaction.Currency,
            RecordedAtUtc = Now.UtcDateTime,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => _context.SaveChangesAsync());
    }

    private sealed class ThrowingRenewalRepository(ISubscriptionRenewalRepository inner)
        : ISubscriptionRenewalRepository
    {
        public Task<IReadOnlyList<SubscriptionRenewal>> GetByUserIdAsync(
            Guid userId,
            CancellationToken ct = default)
            => inner.GetByUserIdAsync(userId, ct);

        public Task<bool> ExistsForOccurrenceAsync(
            Guid subscriptionId,
            DateOnly occurrenceDate,
            CancellationToken ct = default)
            => inner.ExistsForOccurrenceAsync(subscriptionId, occurrenceDate, ct);

        public Task<bool> AnyForSubscriptionAsync(Guid subscriptionId, CancellationToken ct = default)
            => inner.AnyForSubscriptionAsync(subscriptionId, ct);

        public Task AddAsync(SubscriptionRenewal renewal, CancellationToken ct = default)
            => throw new InvalidOperationException("Injected renewal write failure.");
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }
}
