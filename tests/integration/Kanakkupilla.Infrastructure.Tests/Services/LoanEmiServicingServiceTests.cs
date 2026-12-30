using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class LoanEmiServicingServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 7, 19, 12, 0, 0, TimeSpan.Zero);

    private readonly Data.KanakkupillaDbContext _context;
    private readonly SqliteConnection _connection;
    private readonly LoanEmiServicingService _service;
    private readonly TransactionService _transactions;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _accountId = Guid.NewGuid();
    private readonly Guid _loanId = Guid.NewGuid();

    public LoanEmiServicingServiceTests()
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
        var eventRepository = new LoanEmiServicingEventRepository(_context);
        var skipRepository = new RecurringOccurrenceSkipRepository(_context);
        var transactionRepository = new TransactionRepository(_context, time);
        var accountRepository = new AccountRepository(_context, time);
        var currentUser = new CurrentUserProvider(new UserRepository(_context, time));
        var unitOfWork = new EfUnitOfWork(_context);
        _service = new LoanEmiServicingService(
            currentUser,
            phase,
            eventRepository,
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

        _context.Users.Add(new User { Id = _userId, DisplayName = "Loan servicing test" });
        _context.Accounts.Add(new Account
        {
            Id = _accountId,
            UserId = _userId,
            Name = "Loan debit",
            AccountType = AccountType.Savings,
            Currency = Currency.INR,
        });
        _context.LoanEmis.Add(new LoanEmi
        {
            Id = _loanId,
            UserId = _userId,
            DebitAccountId = _accountId,
            Name = "Vehicle loan",
            PrincipalAmount = 100_000m,
            OutstandingAmount = 100_000m,
            EmiAmount = 8_884.88m,
            AnnualInterestRate = 12m,
            OriginalTenureMonths = 12,
            RemainingMonths = 12,
            DueDayOfMonth = 5,
            Currency = Currency.INR,
            StartDate = new DateOnly(2026, 6, 5),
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
    public async Task ScheduledPayment_CreatesImmutableExpenseAndAdvancesAmortizationAndAlert()
    {
        var eventId = await _service.RecordScheduledPaymentAsync(_loanId, new DateOnly(2026, 6, 5));

        var servicingEvent = await _context.LoanEmiServicingEvents
            .Include(item => item.Transaction)
                .ThenInclude(transaction => transaction!.LedgerEntries)
            .SingleAsync(item => item.Id == eventId);
        Assert.Equal(1_000m, servicingEvent.InterestComponent);
        Assert.Equal(7_884.88m, servicingEvent.PrincipalComponent);
        Assert.Equal(92_115.12m, servicingEvent.NewOutstandingAmount);
        Assert.Equal(TransactionType.Expense, servicingEvent.Transaction!.TransactionType);
        Assert.Equal(LedgerDirection.Debit, Assert.Single(servicingEvent.Transaction.LedgerEntries).Direction);
        var loan = await _context.LoanEmis.AsNoTracking().SingleAsync();
        Assert.Equal(92_115.12m, loan.OutstandingAmount);
        Assert.Equal(11, loan.RemainingMonths);
        Assert.Equal(new DateOnly(2026, 7, 5), (await _context.FinancialAlerts.SingleAsync()).DueDate);
        Assert.Equal(11, (await _service.GetAmortizationAsync(_loanId))!.Rows.Count);
        var transactionId = servicingEvent.TransactionId.GetValueOrDefault();
        Assert.NotEqual(Guid.Empty, transactionId);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _transactions.CorrectAsync(
                transactionId,
                _accountId,
                1m,
                TransactionType.Expense,
                "changed",
                servicingEvent.EffectiveDate,
                "Protected loan payment"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _transactions.VoidAsync(transactionId, "Protected loan payment"));
    }

    [Fact]
    public async Task ScheduledPayment_UsesSkipEvidenceAndRejectsStaleDuplicateAndFutureDates()
    {
        _context.RecurringOccurrenceSkips.Add(new RecurringOccurrenceSkip
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            LoanEmiId = _loanId,
            OccurrenceDate = new DateOnly(2026, 6, 5),
            Reason = "Payment holiday",
            SkippedAtUtc = Now.UtcDateTime,
        });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.RecordScheduledPaymentAsync(_loanId, new DateOnly(2026, 6, 5)));
        await _service.RecordScheduledPaymentAsync(_loanId, new DateOnly(2026, 7, 5));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.RecordScheduledPaymentAsync(_loanId, new DateOnly(2026, 7, 5)));
        var future = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.RecordScheduledPaymentAsync(_loanId, new DateOnly(2026, 8, 5)));
        Assert.Contains("future", future.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PrepaymentAndRateChange_RecordFullBeforeAfterEvidence()
    {
        await _service.RecordPrepaymentAsync(
            _loanId,
            new LoanPrepaymentDto(
                20_000m,
                new DateOnly(2026, 7, 19),
                LoanPrepaymentStrategy.ReduceTenure,
                "Annual bonus"));
        var afterPrepayment = await _context.LoanEmis.AsNoTracking().SingleAsync();
        Assert.Equal(80_000m, afterPrepayment.OutstandingAmount);
        Assert.Equal(10, afterPrepayment.RemainingMonths);

        await _service.ChangeRateAsync(
            _loanId,
            new LoanRateChangeDto(
                10m,
                new DateOnly(2026, 7, 19),
                LoanRateChangeStrategy.KeepTenure,
                "Lender reset"));

        var events = await _context.LoanEmiServicingEvents
            .OrderBy(item => item.RecordedAtUtc)
            .ToListAsync();
        Assert.Collection(
            events,
            prepayment =>
            {
                Assert.Equal(LoanEmiEventType.Prepayment, prepayment.EventType);
                Assert.Equal(LoanPrepaymentStrategy.ReduceTenure, prepayment.PrepaymentStrategy);
                Assert.Equal(100_000m, prepayment.PreviousOutstandingAmount);
                Assert.Equal(80_000m, prepayment.NewOutstandingAmount);
            },
            rateChange =>
            {
                Assert.Equal(LoanEmiEventType.RateChanged, rateChange.EventType);
                Assert.Equal(12m, rateChange.PreviousAnnualInterestRate);
                Assert.Equal(10m, rateChange.NewAnnualInterestRate);
                Assert.Equal(LoanRateChangeStrategy.KeepTenure, rateChange.RateChangeStrategy);
                Assert.True(rateChange.NewEmiAmount < rateChange.PreviousEmiAmount);
            });
        Assert.True(events[1].RecordedAtUtc > events[0].RecordedAtUtc);
    }

    [Fact]
    public async Task ExternalClosureAndReopen_PreservePriorLoanStateWithoutCreatingTransaction()
    {
        await _service.CloseExternallyAsync(
            _loanId,
            new LoanExternalClosureDto(new DateOnly(2026, 7, 19), "Settled directly with lender"));
        var closed = await _context.LoanEmis.AsNoTracking().SingleAsync();
        Assert.Equal(LoanClosureKind.SettledExternally, closed.ClosureKind);
        Assert.Equal(0m, closed.OutstandingAmount);
        Assert.False(closed.IsActive);
        Assert.Empty(_context.Transactions);

        await _service.ReopenExternalClosureAsync(_loanId);
        var reopened = await _context.LoanEmis.AsNoTracking().SingleAsync();
        Assert.Null(reopened.ClosureKind);
        Assert.Equal(100_000m, reopened.OutstandingAmount);
        Assert.Equal(12, reopened.RemainingMonths);
        Assert.True(reopened.IsActive);
        Assert.Equal(
            [LoanEmiEventType.ClosedExternally, LoanEmiEventType.Reopened],
            await _context.LoanEmiServicingEvents
                .OrderBy(item => item.RecordedAtUtc)
                .Select(item => item.EventType)
                .ToListAsync());
    }

    [Fact]
    public async Task ExternalClosure_AllowsPausedLoanAndReopenRestoresPausedState()
    {
        var loan = await _context.LoanEmis.SingleAsync();
        loan.IsActive = false;
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        await _service.CloseExternallyAsync(
            _loanId,
            new LoanExternalClosureDto(new DateOnly(2026, 7, 19), "Settled while reminders were paused"));
        await _service.ReopenExternalClosureAsync(_loanId);

        var reopened = await _context.LoanEmis.AsNoTracking().SingleAsync();
        Assert.Null(reopened.ClosureKind);
        Assert.False(reopened.IsActive);
        Assert.Empty(_context.FinancialAlerts);
    }

    [Fact]
    public async Task ServicingActions_RejectEffectiveDatesBeforeLatestEvidence()
    {
        await _service.RecordPrepaymentAsync(
            _loanId,
            new LoanPrepaymentDto(
                5_000m,
                new DateOnly(2026, 7, 19),
                LoanPrepaymentStrategy.ReduceTenure));

        var payment = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.RecordScheduledPaymentAsync(_loanId, new DateOnly(2026, 6, 5)));
        Assert.Contains("latest servicing event", payment.Message, StringComparison.OrdinalIgnoreCase);
        var rate = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.ChangeRateAsync(
                _loanId,
                new LoanRateChangeDto(
                    10m,
                    new DateOnly(2026, 7, 18),
                    LoanRateChangeStrategy.KeepEmi,
                    "Backdated reset")));
        Assert.Contains("latest servicing event", rate.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FullPrincipalPrepayment_ClosesAsPaidOffAndCannotReopen()
    {
        await _service.RecordPrepaymentAsync(
            _loanId,
            new LoanPrepaymentDto(
                100_000m,
                new DateOnly(2026, 7, 19),
                LoanPrepaymentStrategy.ReduceTenure));

        var loan = await _context.LoanEmis.AsNoTracking().SingleAsync();
        Assert.Equal(LoanClosureKind.PaidOff, loan.ClosureKind);
        Assert.Equal(0m, loan.OutstandingAmount);
        Assert.Equal(0m, loan.EmiAmount);
        Assert.Equal(0, loan.RemainingMonths);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.ReopenExternalClosureAsync(_loanId));
    }

    [Fact]
    public async Task Payment_RollsBackTransactionAndLoanSnapshotWhenEvidenceWriteFails()
    {
        var time = new FixedTimeProvider(Now);
        var phase = new PhaseOneRepository(_context, time);
        var eventRepository = new LoanEmiServicingEventRepository(_context);
        var transactionRepository = new TransactionRepository(_context, time);
        var accountRepository = new AccountRepository(_context, time);
        var currentUser = new CurrentUserProvider(new UserRepository(_context, time));
        var service = new LoanEmiServicingService(
            currentUser,
            phase,
            new ThrowingEventRepository(eventRepository),
            new RecurringOccurrenceSkipRepository(_context),
            transactionRepository,
            accountRepository,
            phase,
            new EfUnitOfWork(_context),
            time);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RecordScheduledPaymentAsync(_loanId, new DateOnly(2026, 6, 5)));

        _context.ChangeTracker.Clear();
        Assert.Empty(_context.Transactions);
        Assert.Empty(_context.LoanEmiServicingEvents);
        var loan = await _context.LoanEmis.AsNoTracking().SingleAsync();
        Assert.Equal(100_000m, loan.OutstandingAmount);
        Assert.Equal(12, loan.RemainingMonths);
    }

    private sealed class ThrowingEventRepository(ILoanEmiServicingEventRepository inner)
        : ILoanEmiServicingEventRepository
    {
        public Task<IReadOnlyList<LoanEmiServicingEvent>> GetByUserIdAsync(
            Guid userId,
            CancellationToken ct = default)
            => inner.GetByUserIdAsync(userId, ct);

        public Task<bool> ExistsScheduledPaymentAsync(
            Guid loanEmiId,
            DateOnly occurrenceDate,
            CancellationToken ct = default)
            => inner.ExistsScheduledPaymentAsync(loanEmiId, occurrenceDate, ct);

        public Task<bool> AnyForLoanAsync(Guid loanEmiId, CancellationToken ct = default)
            => inner.AnyForLoanAsync(loanEmiId, ct);

        public Task AddAsync(LoanEmiServicingEvent servicingEvent, CancellationToken ct = default)
            => throw new InvalidOperationException("Injected servicing-event write failure.");
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }
}
