using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class RecurringContributionServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 7, 19, 12, 0, 0, TimeSpan.Zero);

    private readonly Data.KanakkupillaDbContext _context;
    private readonly SqliteConnection _connection;
    private readonly RecurringContributionService _service;
    private readonly TransactionService _transactions;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _sourceId = Guid.NewGuid();
    private readonly Guid _destinationId = Guid.NewGuid();
    private readonly Guid _goalId = Guid.NewGuid();
    private readonly Guid _investmentId = Guid.NewGuid();
    private readonly Guid _savingId = Guid.NewGuid();

    public RecurringContributionServiceTests()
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
        var contributionRepository = new RecurringContributionRepository(_context);
        var occurrenceSkipRepository = new RecurringOccurrenceSkipRepository(_context);
        var transactionRepository = new TransactionRepository(_context, time);
        var accountRepository = new AccountRepository(_context, time);
        var goalRepository = new GoalRepository(_context, time);
        var currentUser = new CurrentUserProvider(new UserRepository(_context, time));
        var unitOfWork = new EfUnitOfWork(_context);
        _service = new RecurringContributionService(
            currentUser,
            phase,
            phase,
            contributionRepository,
            transactionRepository,
            accountRepository,
            goalRepository,
            phase,
            unitOfWork,
            time,
            occurrenceSkipRepository);
        _transactions = new TransactionService(
            transactionRepository,
            accountRepository,
            new TagRepository(_context),
            currentUser,
            unitOfWork,
            time);

        _context.Users.Add(new User { Id = _userId, DisplayName = "Contribution test" });
        _context.Accounts.AddRange(
            new Account
            {
                Id = _sourceId,
                UserId = _userId,
                Name = "Funding",
                AccountType = AccountType.Savings,
                Currency = Currency.INR,
            },
            new Account
            {
                Id = _destinationId,
                UserId = _userId,
                Name = "Reserve",
                AccountType = AccountType.Savings,
                Currency = Currency.INR,
            });
        _context.Goals.Add(new Goal
        {
            Id = _goalId,
            UserId = _userId,
            Name = "Future home",
            TargetAmount = 100_000m,
            SavedAmount = 100m,
            ManualSavedAmount = 100m,
            Currency = Currency.INR,
            StartDate = new DateOnly(2026, 7, 1),
        });
        _context.RecurringInvestments.Add(new RecurringInvestment
        {
            Id = _investmentId,
            UserId = _userId,
            DebitAccountId = _sourceId,
            Name = "Index SIP",
            AssetClass = "equity",
            InstrumentType = InvestmentInstrumentType.MutualFund,
            InstrumentName = "Broad market index fund",
            GoalId = _goalId,
            Amount = 1_000m,
            Currency = Currency.INR,
            EveryNMonths = 1,
            StartDate = new DateOnly(2026, 7, 1),
            CreatedAtUtc = Now.UtcDateTime,
        });
        _context.RecurringSavings.Add(new RecurringSaving
        {
            Id = _savingId,
            UserId = _userId,
            SourceAccountId = _sourceId,
            BankAccountId = _destinationId,
            Name = "Emergency reserve",
            InstrumentType = SavingInstrumentType.SavingsAccount,
            GoalId = _goalId,
            Amount = 500m,
            Currency = Currency.INR,
            EveryNMonths = 1,
            StartDate = new DateOnly(2026, 7, 5),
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
    public async Task RecordInvestment_CreatesImmutableDebitAndUpdatesLinkedGoalAtomically()
    {
        var contributionId = await _service.RecordInvestmentAsync(
            _investmentId,
            new DateOnly(2026, 7, 1));

        var contribution = await _context.RecurringContributions
            .Include(item => item.Transaction)
                .ThenInclude(transaction => transaction.LedgerEntries)
            .SingleAsync(item => item.Id == contributionId);
        Assert.Equal(TransactionType.Investment, contribution.Transaction.TransactionType);
        Assert.Equal("investment-contribution", contribution.Transaction.Category);
        var posting = Assert.Single(contribution.Transaction.LedgerEntries);
        Assert.Equal(LedgerDirection.Debit, posting.Direction);
        Assert.Equal(_sourceId, posting.AccountId);
        Assert.Equal(1_000m, contribution.GoalAmount);
        Assert.Equal(1_100m, (await _context.Goals.SingleAsync()).SavedAmount);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.RecordInvestmentAsync(_investmentId, new DateOnly(2026, 7, 1)));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _transactions.CorrectAsync(
                contribution.TransactionId,
                _sourceId,
                900m,
                TransactionType.Expense,
                "changed",
                contribution.OccurrenceDate,
                "Protected contribution"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _transactions.VoidAsync(contribution.TransactionId, "Protected contribution"));
    }

    [Fact]
    public async Task RecordSaving_CreatesOneBalancedTransferAndAdvancesHistory()
    {
        var firstId = await _service.RecordSavingAsync(_savingId, new DateOnly(2026, 7, 5));

        var first = await _context.RecurringContributions
            .Include(item => item.Transaction)
                .ThenInclude(transaction => transaction.LedgerEntries)
            .SingleAsync(item => item.Id == firstId);
        Assert.Equal(TransactionType.Transfer, first.Transaction.TransactionType);
        Assert.Equal(_sourceId, first.Transaction.AccountId);
        Assert.Equal(_destinationId, first.Transaction.TransferToAccountId);
        Assert.Equal(2, first.Transaction.LedgerEntries.Count);
        Assert.Contains(first.Transaction.LedgerEntries, posting =>
            posting.AccountId == _sourceId && posting.Direction == LedgerDirection.Debit);
        Assert.Contains(first.Transaction.LedgerEntries, posting =>
            posting.AccountId == _destinationId && posting.Direction == LedgerDirection.Credit);

        var history = await _service.GetHistoryAsync(_savingId);
        Assert.Equal(firstId, Assert.Single(history).Id);
        Assert.Equal(600m, (await _context.Goals.SingleAsync()).SavedAmount);
    }

    [Fact]
    public async Task RecordContribution_RejectsFuturePausedAndIncompleteSavingProvenance()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.RecordInvestmentAsync(_investmentId, new DateOnly(2026, 8, 1)));

        var investment = await _context.RecurringInvestments.SingleAsync();
        investment.IsActive = false;
        var saving = await _context.RecurringSavings.SingleAsync();
        saving.SourceAccountId = null;
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.RecordInvestmentAsync(_investmentId, new DateOnly(2026, 7, 1)));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.RecordSavingAsync(_savingId, new DateOnly(2026, 7, 5)));
        Assert.Contains("source", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(_context.RecurringContributions);
        Assert.Empty(_context.Transactions);
    }

    [Fact]
    public async Task RecordContribution_TreatsSkippedOccurrenceAsResolved()
    {
        _context.RecurringOccurrenceSkips.Add(new RecurringOccurrenceSkip
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            RecurringInvestmentId = _investmentId,
            OccurrenceDate = new DateOnly(2026, 7, 1),
            Reason = "Skipped",
            SkippedAtUtc = Now.UtcDateTime,
        });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var stale = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.RecordInvestmentAsync(_investmentId, new DateOnly(2026, 7, 1)));
        var future = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.RecordInvestmentAsync(_investmentId, new DateOnly(2026, 8, 1)));

        Assert.Contains("stale", stale.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("future", future.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(_context.RecurringContributions);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }
}
