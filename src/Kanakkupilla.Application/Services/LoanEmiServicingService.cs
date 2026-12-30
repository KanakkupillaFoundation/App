using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Application.Services;

/// <summary>Records explicit local loan payments and servicing changes without claiming bank automation.</summary>
public sealed class LoanEmiServicingService : ILoanEmiServicingService
{
    private readonly ICurrentUserProvider _currentUser;
    private readonly ILoanEmiRepository _loans;
    private readonly ILoanEmiServicingEventRepository _events;
    private readonly IRecurringOccurrenceSkipRepository _occurrenceSkips;
    private readonly ITransactionRepository _transactions;
    private readonly IAccountRepository _accounts;
    private readonly IFinancialAlertRepository _alerts;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public LoanEmiServicingService(
        ICurrentUserProvider currentUser,
        ILoanEmiRepository loans,
        ILoanEmiServicingEventRepository events,
        IRecurringOccurrenceSkipRepository occurrenceSkips,
        ITransactionRepository transactions,
        IAccountRepository accounts,
        IFinancialAlertRepository alerts,
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider)
    {
        _currentUser = currentUser;
        _loans = loans;
        _events = events;
        _occurrenceSkips = occurrenceSkips;
        _transactions = transactions;
        _accounts = accounts;
        _alerts = alerts;
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    public async Task<IReadOnlyList<LoanEmiServicingEventDto>> GetHistoryAsync(
        Guid? loanEmiId = null,
        CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (!userId.HasValue)
            return [];
        return (await _events.GetByUserIdAsync(userId.Value, ct))
            .Where(item => !loanEmiId.HasValue || item.LoanEmiId == loanEmiId)
            .Select(Map)
            .ToList();
    }

    public async Task<LoanAmortizationDto?> GetAmortizationAsync(
        Guid loanEmiId,
        CancellationToken ct = default)
    {
        var (userId, loan) = await GetRequiredLoanAsync(loanEmiId, ct);
        if (loan.ClosureDate.HasValue || loan.OutstandingAmount <= 0m)
            return null;
        if (loan.RemainingMonths <= 0)
            return new LoanAmortizationDto([], loan.OutstandingAmount, 0m, false,
                "A balance remains after the configured tenure. Record a principal prepayment, change the rate while keeping EMI, or settle externally.");
        var nextDue = GetNextOutstanding(
            loan,
            await GetResolvedScheduledDatesAsync(userId, loan.Id, ct));
        if (!nextDue.HasValue)
            return null;

        try
        {
            var schedule = LoanAmortizationCalculator.BuildSchedule(
                loan.OutstandingAmount,
                loan.AnnualInterestRate,
                loan.EmiAmount,
                loan.RemainingMonths,
                nextDue.Value,
                loan.DueDayOfMonth);
            return new LoanAmortizationDto(
                schedule.Rows.Select(Map).ToList(),
                schedule.RemainingBalance,
                schedule.TotalInterest,
                schedule.IsFullyAmortized,
                schedule.IsFullyAmortized ? null : "A balance remains after the configured tenure.");
        }
        catch (InvalidOperationException exception)
        {
            return new LoanAmortizationDto([], loan.OutstandingAmount, 0m, false, exception.Message);
        }
    }

    public async Task<Guid> RecordScheduledPaymentAsync(
        Guid loanEmiId,
        DateOnly occurrenceDate,
        CancellationToken ct = default)
    {
        var (userId, loan) = await GetRequiredLoanAsync(loanEmiId, ct);
        EnsureOpen(loan);
        EnsureRemainingTenure(loan);
        var account = await GetRequiredDebitAccountAsync(userId, loan, ct);
        var resolved = await GetResolvedScheduledDatesAsync(userId, loan.Id, ct);
        var expected = GetNextOutstanding(loan, resolved);
        if (expected != occurrenceDate)
            throw new InvalidOperationException("The EMI occurrence is stale. Refresh before recording it.");
        await EnsureEffectiveDateAsync(userId, loan, occurrenceDate, "An EMI payment", ct);

        var payment = LoanAmortizationCalculator.CalculatePayment(
            loan.OutstandingAmount,
            loan.AnnualInterestRate,
            loan.EmiAmount);
        var newRemainingMonths = payment.ClosingBalance == 0m
            ? 0
            : Math.Max(0, loan.RemainingMonths - 1);
        return await RecordPaymentAsync(
            userId,
            loan,
            account,
            LoanEmiEventType.ScheduledPayment,
            occurrenceDate,
            payment.PaymentAmount,
            payment.PrincipalComponent,
            payment.InterestComponent,
            payment.ClosingBalance,
            payment.ClosingBalance == 0m ? 0m : loan.EmiAmount,
            newRemainingMonths,
            null,
            $"{loan.Name} EMI payment",
            ct);
    }

    public async Task<Guid> RecordPrepaymentAsync(
        Guid loanEmiId,
        LoanPrepaymentDto prepayment,
        CancellationToken ct = default)
    {
        if (!Enum.IsDefined(prepayment.Strategy))
            throw new ArgumentOutOfRangeException(nameof(prepayment));
        if (prepayment.Amount <= 0m)
            throw new InvalidOperationException("Prepayment amount must be greater than zero.");
        var (userId, loan) = await GetRequiredLoanAsync(loanEmiId, ct);
        EnsureOpen(loan);
        await EnsureEffectiveDateAsync(userId, loan, prepayment.EffectiveDate, "Effective date", ct);
        if (prepayment.Amount > loan.OutstandingAmount)
            throw new InvalidOperationException("Prepayment cannot exceed the outstanding principal.");
        var account = await GetRequiredDebitAccountAsync(userId, loan, ct);
        var newOutstanding = decimal.Round(
            loan.OutstandingAmount - prepayment.Amount,
            2,
            MidpointRounding.AwayFromZero);
        var newEmi = loan.EmiAmount;
        var newMonths = loan.RemainingMonths;
        if (newOutstanding == 0m)
        {
            newEmi = 0m;
            newMonths = 0;
        }
        else if (prepayment.Strategy == LoanPrepaymentStrategy.ReduceTenure)
        {
            newMonths = LoanAmortizationCalculator.CalculateTenureMonths(
                newOutstanding,
                loan.AnnualInterestRate,
                loan.EmiAmount);
        }
        else
        {
            EnsureRemainingTenure(loan);
            newEmi = LoanAmortizationCalculator.CalculateEmi(
                newOutstanding,
                loan.AnnualInterestRate,
                loan.RemainingMonths);
        }

        return await RecordPaymentAsync(
            userId,
            loan,
            account,
            LoanEmiEventType.Prepayment,
            prepayment.EffectiveDate,
            prepayment.Amount,
            prepayment.Amount,
            0m,
            newOutstanding,
            newEmi,
            newMonths,
            prepayment.Strategy,
            NormalizeNote(prepayment.Note, "Principal prepayment recorded by user."),
            ct);
    }

    public async Task<Guid> ChangeRateAsync(
        Guid loanEmiId,
        LoanRateChangeDto rateChange,
        CancellationToken ct = default)
    {
        if (!Enum.IsDefined(rateChange.Strategy))
            throw new ArgumentOutOfRangeException(nameof(rateChange));
        if (rateChange.NewAnnualInterestRate is < 0m or > 100m)
            throw new InvalidOperationException("Annual interest rate must be between 0 and 100 percent.");
        var (userId, loan) = await GetRequiredLoanAsync(loanEmiId, ct);
        EnsureOpen(loan);
        await EnsureEffectiveDateAsync(userId, loan, rateChange.EffectiveDate, "Effective date", ct);
        if (rateChange.NewAnnualInterestRate == loan.AnnualInterestRate)
            throw new InvalidOperationException("Enter an interest rate different from the current rate.");

        var newEmi = loan.EmiAmount;
        var newMonths = loan.RemainingMonths;
        if (rateChange.Strategy == LoanRateChangeStrategy.KeepEmi)
        {
            newMonths = LoanAmortizationCalculator.CalculateTenureMonths(
                loan.OutstandingAmount,
                rateChange.NewAnnualInterestRate,
                loan.EmiAmount);
        }
        else
        {
            EnsureRemainingTenure(loan);
            newEmi = LoanAmortizationCalculator.CalculateEmi(
                loan.OutstandingAmount,
                rateChange.NewAnnualInterestRate,
                loan.RemainingMonths);
        }

        var now = await NextRecordedAtAsync(userId, loan.Id, ct);
        var servicingEvent = CreateEvent(
            userId,
            loan,
            LoanEmiEventType.RateChanged,
            rateChange.EffectiveDate,
            null,
            null,
            null,
            null,
            null,
            rateChange.Strategy,
            loan.OutstandingAmount,
            rateChange.NewAnnualInterestRate,
            newEmi,
            newMonths,
            NormalizeNote(rateChange.Reason, "Interest rate changed by user."),
            now);
        await _unitOfWork.ExecuteAsync(async transactionCt =>
        {
            ApplySnapshot(loan, servicingEvent);
            await _loans.UpdateAsync(loan, transactionCt);
            await _events.AddAsync(servicingEvent, transactionCt);
            await UpdateAlertAsync(userId, loan, transactionCt);
        }, ct);
        return servicingEvent.Id;
    }

    public async Task<Guid> CloseExternallyAsync(
        Guid loanEmiId,
        LoanExternalClosureDto closure,
        CancellationToken ct = default)
    {
        var (userId, loan) = await GetRequiredLoanAsync(loanEmiId, ct);
        EnsureCanCloseExternally(loan);
        await EnsureEffectiveDateAsync(userId, loan, closure.EffectiveDate, "Effective date", ct);
        var now = await NextRecordedAtAsync(userId, loan.Id, ct);
        var servicingEvent = CreateEvent(
            userId,
            loan,
            LoanEmiEventType.ClosedExternally,
            closure.EffectiveDate,
            null,
            null,
            null,
            null,
            null,
            null,
            0m,
            loan.AnnualInterestRate,
            0m,
            0,
            NormalizeNote(closure.Reason, "Loan marked settled outside the app."),
            now,
            newIsActive: false);
        await _unitOfWork.ExecuteAsync(async transactionCt =>
        {
            ApplySnapshot(loan, servicingEvent);
            ApplyClosure(loan, LoanClosureKind.SettledExternally, servicingEvent.EffectiveDate, servicingEvent.Note, now);
            await _loans.UpdateAsync(loan, transactionCt);
            await _events.AddAsync(servicingEvent, transactionCt);
            await _alerts.DismissByRelatedEntityAsync(userId, AlertType.EmiDue, loan.Id, transactionCt);
        }, ct);
        return servicingEvent.Id;
    }

    public async Task<Guid> ReopenExternalClosureAsync(Guid loanEmiId, CancellationToken ct = default)
    {
        var (userId, loan) = await GetRequiredLoanAsync(loanEmiId, ct);
        if (loan.IsArchived)
            throw new InvalidOperationException("The EMI is archived.");
        if (loan.ClosureKind != LoanClosureKind.SettledExternally)
            throw new InvalidOperationException("Only an externally settled loan can be reopened.");
        var history = (await _events.GetByUserIdAsync(userId, ct))
            .Where(item => item.LoanEmiId == loan.Id)
            .OrderBy(item => item.RecordedAtUtc)
            .ThenBy(item => item.Id)
            .ToList();
        var closureEvent = history.LastOrDefault(item => item.EventType == LoanEmiEventType.ClosedExternally)
            ?? throw new InvalidOperationException("The external closure evidence is missing.");
        if (history.Last().Id != closureEvent.Id)
            throw new InvalidOperationException("The latest servicing event is not an external closure.");
        var now = NextRecordedAt(_timeProvider.GetUtcNow().UtcDateTime, history.Select(item => item.RecordedAtUtc));
        var servicingEvent = CreateEvent(
            userId,
            loan,
            LoanEmiEventType.Reopened,
            DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime),
            null,
            null,
            null,
            null,
            null,
            null,
            closureEvent.PreviousOutstandingAmount,
            closureEvent.PreviousAnnualInterestRate,
            closureEvent.PreviousEmiAmount,
            closureEvent.PreviousRemainingMonths,
            "External closure reversed by user.",
            now,
            closureEvent.PreviousIsActive);
        await _unitOfWork.ExecuteAsync(async transactionCt =>
        {
            ApplySnapshot(loan, servicingEvent);
            loan.ClosureDate = null;
            loan.ClosureKind = null;
            loan.ClosureReason = null;
            loan.ClosedAtUtc = null;
            await _loans.UpdateAsync(loan, transactionCt);
            await _events.AddAsync(servicingEvent, transactionCt);
            if (loan.IsActive)
                await UpdateAlertAsync(userId, loan, transactionCt);
        }, ct);
        return servicingEvent.Id;
    }

    private async Task<Guid> RecordPaymentAsync(
        Guid userId,
        LoanEmi loan,
        Account account,
        LoanEmiEventType eventType,
        DateOnly effectiveDate,
        decimal paymentAmount,
        decimal principalComponent,
        decimal interestComponent,
        decimal newOutstanding,
        decimal newEmi,
        int newMonths,
        LoanPrepaymentStrategy? prepaymentStrategy,
        string note,
        CancellationToken ct)
    {
        var now = await NextRecordedAtAsync(userId, loan.Id, ct);
        var transaction = CreateTransaction(account, paymentAmount, effectiveDate, loan.Name, eventType, now);
        var servicingEvent = CreateEvent(
            userId,
            loan,
            eventType,
            effectiveDate,
            transaction.Id,
            paymentAmount,
            principalComponent,
            interestComponent,
            prepaymentStrategy,
            null,
            newOutstanding,
            loan.AnnualInterestRate,
            newEmi,
            newMonths,
            note,
            now,
            newOutstanding == 0m ? false : loan.IsActive);
        await _unitOfWork.ExecuteAsync(async transactionCt =>
        {
            if (eventType == LoanEmiEventType.ScheduledPayment &&
                await _events.ExistsScheduledPaymentAsync(loan.Id, effectiveDate, transactionCt))
            {
                throw new InvalidOperationException("This EMI occurrence was already recorded.");
            }

            await _transactions.AddAsync(transaction, transactionCt);
            ApplySnapshot(loan, servicingEvent);
            if (newOutstanding == 0m)
                ApplyClosure(loan, LoanClosureKind.PaidOff, effectiveDate, "Loan paid off by recorded payment.", now);
            await _loans.UpdateAsync(loan, transactionCt);
            await _events.AddAsync(servicingEvent, transactionCt);
            if (newOutstanding == 0m)
                await _alerts.DismissByRelatedEntityAsync(userId, AlertType.EmiDue, loan.Id, transactionCt);
            else
                await UpdateAlertAsync(userId, loan, transactionCt);
        }, ct);
        return servicingEvent.Id;
    }

    private async Task UpdateAlertAsync(Guid userId, LoanEmi loan, CancellationToken ct)
    {
        if (!loan.IsActive || loan.ClosureDate.HasValue)
        {
            await _alerts.DismissByRelatedEntityAsync(userId, AlertType.EmiDue, loan.Id, ct);
            return;
        }
        var nextDue = GetNextOutstanding(
            loan,
            await GetResolvedScheduledDatesAsync(userId, loan.Id, ct));
        var alert = await _alerts.GetByRelatedEntityAsync(userId, AlertType.EmiDue, loan.Id, ct);
        var isNew = alert is null;
        alert ??= new FinancialAlert
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            AlertType = AlertType.EmiDue,
            RelatedEntityId = loan.Id,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        };
        alert.Severity = AlertSeverity.Warning;
        alert.Title = $"{loan.Name} EMI due";
        alert.Message = nextDue.HasValue
            ? $"EMI {loan.EmiAmount:N0} is due on {nextDue:dd MMM yyyy}."
            : "No future EMI remains in the configured date range.";
        alert.DueDate = nextDue;
        alert.IsRead = false;
        alert.IsDismissed = !nextDue.HasValue;
        if (isNew)
            await _alerts.AddAsync(alert, ct);
        else
            await _alerts.UpdateAsync(alert, ct);
    }

    private async Task<(Guid UserId, LoanEmi Loan)> GetRequiredLoanAsync(Guid loanEmiId, CancellationToken ct)
    {
        var userId = await _currentUser.GetUserIdAsync(ct)
            ?? throw new InvalidOperationException("No user profile found. Complete onboarding first.");
        var loan = (await _loans.GetByUserIdAsync(userId, ct)).FirstOrDefault(item => item.Id == loanEmiId)
            ?? throw new KeyNotFoundException($"EMI {loanEmiId} not found.");
        return (userId, loan);
    }

    private async Task<Account> GetRequiredDebitAccountAsync(Guid userId, LoanEmi loan, CancellationToken ct)
    {
        var account = loan.DebitAccountId is { } accountId
            ? await _accounts.GetByIdAsync(accountId, ct)
            : null;
        if (account is null || account.UserId != userId || account.IsArchived)
            throw new InvalidOperationException("Select an active EMI debit account before recording a payment.");
        if (account.Currency != loan.Currency)
            throw new InvalidOperationException("EMI currency must match its debit account.");
        return account;
    }

    private async Task<HashSet<DateOnly>> GetResolvedScheduledDatesAsync(
        Guid userId,
        Guid loanEmiId,
        CancellationToken ct)
    {
        var resolved = (await _events.GetByUserIdAsync(userId, ct))
            .Where(item => item.LoanEmiId == loanEmiId &&
                item.EventType == LoanEmiEventType.ScheduledPayment)
            .Select(item => item.EffectiveDate)
            .ToHashSet();
        resolved.UnionWith((await _occurrenceSkips.GetByUserIdAsync(userId, ct))
            .Where(item => item.LoanEmiId == loanEmiId)
            .Select(item => item.OccurrenceDate));
        return resolved;
    }

    private static DateOnly? GetNextOutstanding(LoanEmi loan, IReadOnlySet<DateOnly> resolved)
        => loan.ClosureDate.HasValue || loan.RemainingMonths <= 0 || loan.OutstandingAmount <= 0m
            ? null
            : RecurrenceCalculator.GetNextOutstandingOccurrence(
                loan.StartDate,
                Frequency.Monthly,
                resolved,
                1,
                loan.DueDayOfMonth,
                loan.EndDate);

    private async Task EnsureEffectiveDateAsync(
        Guid userId,
        LoanEmi loan,
        DateOnly effectiveDate,
        string label,
        CancellationToken ct)
    {
        EnsureNotFuture(effectiveDate, label);
        if (effectiveDate < loan.StartDate)
            throw new InvalidOperationException("Effective date cannot be before the loan start date.");
        var latestEffectiveDate = (await _events.GetByUserIdAsync(userId, ct))
            .Where(item => item.LoanEmiId == loan.Id)
            .Select(item => (DateOnly?)item.EffectiveDate)
            .Max();
        if (latestEffectiveDate.HasValue && effectiveDate < latestEffectiveDate.Value)
            throw new InvalidOperationException("Effective date cannot be before the latest servicing event.");
    }

    private void EnsureNotFuture(DateOnly date, string label)
    {
        if (date > DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime))
            throw new InvalidOperationException($"{label} cannot be recorded in the future.");
    }

    private static void EnsureOpen(LoanEmi loan)
    {
        if (loan.IsArchived)
            throw new InvalidOperationException("The EMI is archived.");
        if (loan.ClosureDate.HasValue)
            throw new InvalidOperationException("The loan is closed.");
        if (!loan.IsActive)
            throw new InvalidOperationException("The EMI is paused.");
        if (loan.OutstandingAmount <= 0m)
            throw new InvalidOperationException("The loan has no outstanding principal.");
    }

    private static void EnsureRemainingTenure(LoanEmi loan)
    {
        if (loan.RemainingMonths <= 0)
            throw new InvalidOperationException("The configured tenure has ended. Settle the residual principal or choose a strategy that recalculates tenure.");
    }

    private static void EnsureCanCloseExternally(LoanEmi loan)
    {
        if (loan.IsArchived)
            throw new InvalidOperationException("The EMI is archived.");
        if (loan.ClosureDate.HasValue)
            throw new InvalidOperationException("The loan is closed.");
        if (loan.OutstandingAmount <= 0m)
            throw new InvalidOperationException("The loan has no outstanding balance to settle.");
    }

    private async Task<DateTime> NextRecordedAtAsync(Guid userId, Guid loanEmiId, CancellationToken ct)
        => NextRecordedAt(
            _timeProvider.GetUtcNow().UtcDateTime,
            (await _events.GetByUserIdAsync(userId, ct))
                .Where(item => item.LoanEmiId == loanEmiId)
                .Select(item => item.RecordedAtUtc));

    private static DateTime NextRecordedAt(DateTime now, IEnumerable<DateTime> existing)
    {
        var latest = existing.DefaultIfEmpty(DateTime.MinValue).Max();
        return now > latest ? now : latest.AddTicks(1);
    }

    private static Transaction CreateTransaction(
        Account account,
        decimal amount,
        DateOnly date,
        string loanName,
        LoanEmiEventType eventType,
        DateTime now)
    {
        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            Amount = amount,
            Currency = account.Currency,
            TransactionType = TransactionType.Expense,
            Category = "loan-emi",
            Note = eventType == LoanEmiEventType.Prepayment
                ? $"{loanName} principal prepayment"
                : $"{loanName} EMI payment",
            TransactionDate = date,
            CreatedAtUtc = now,
        };
        foreach (var entry in LedgerEntryFactory.Create(transaction))
            transaction.LedgerEntries.Add(entry);
        return transaction;
    }

    private static LoanEmiServicingEvent CreateEvent(
        Guid userId,
        LoanEmi loan,
        LoanEmiEventType eventType,
        DateOnly effectiveDate,
        Guid? transactionId,
        decimal? paymentAmount,
        decimal? principalComponent,
        decimal? interestComponent,
        LoanPrepaymentStrategy? prepaymentStrategy,
        LoanRateChangeStrategy? rateChangeStrategy,
        decimal newOutstanding,
        decimal newRate,
        decimal newEmi,
        int newMonths,
        string note,
        DateTime recordedAtUtc,
        bool? newIsActive = null)
        => new()
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            LoanEmiId = loan.Id,
            TransactionId = transactionId,
            EventType = eventType,
            EffectiveDate = effectiveDate,
            PaymentAmount = paymentAmount,
            PrincipalComponent = principalComponent,
            InterestComponent = interestComponent,
            PrepaymentStrategy = prepaymentStrategy,
            RateChangeStrategy = rateChangeStrategy,
            PreviousOutstandingAmount = loan.OutstandingAmount,
            NewOutstandingAmount = newOutstanding,
            PreviousAnnualInterestRate = loan.AnnualInterestRate,
            NewAnnualInterestRate = newRate,
            PreviousEmiAmount = loan.EmiAmount,
            NewEmiAmount = newEmi,
            PreviousRemainingMonths = loan.RemainingMonths,
            NewRemainingMonths = newMonths,
            PreviousIsActive = loan.IsActive,
            NewIsActive = newIsActive ?? loan.IsActive,
            Note = note,
            RecordedAtUtc = recordedAtUtc,
        };

    private static void ApplySnapshot(LoanEmi loan, LoanEmiServicingEvent servicingEvent)
    {
        loan.OutstandingAmount = servicingEvent.NewOutstandingAmount;
        loan.AnnualInterestRate = servicingEvent.NewAnnualInterestRate;
        loan.EmiAmount = servicingEvent.NewEmiAmount;
        loan.RemainingMonths = servicingEvent.NewRemainingMonths;
        loan.IsActive = servicingEvent.NewIsActive;
    }

    private static void ApplyClosure(
        LoanEmi loan,
        LoanClosureKind kind,
        DateOnly date,
        string reason,
        DateTime now)
    {
        loan.ClosureDate = date;
        loan.ClosureKind = kind;
        loan.ClosureReason = reason;
        loan.ClosedAtUtc = now;
        loan.IsActive = false;
    }

    private static string NormalizeNote(string? value, string fallback)
    {
        var normalized = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        if (normalized.Length > 300)
            throw new InvalidOperationException("Servicing note cannot exceed 300 characters.");
        return normalized;
    }

    private static LoanEmiServicingEventDto Map(LoanEmiServicingEvent item)
        => new(
            item.Id,
            item.TransactionId,
            item.EventType,
            item.EffectiveDate,
            item.PaymentAmount,
            item.PrincipalComponent,
            item.InterestComponent,
            item.PrepaymentStrategy,
            item.RateChangeStrategy,
            item.PreviousOutstandingAmount,
            item.NewOutstandingAmount,
            item.PreviousAnnualInterestRate,
            item.NewAnnualInterestRate,
            item.PreviousEmiAmount,
            item.NewEmiAmount,
            item.PreviousRemainingMonths,
            item.NewRemainingMonths,
            item.Note,
            item.RecordedAtUtc);

    private static LoanAmortizationRowDto Map(LoanAmortizationRow item)
        => new(
            item.InstallmentNumber,
            item.DueDate,
            item.OpeningBalance,
            item.PaymentAmount,
            item.PrincipalComponent,
            item.InterestComponent,
            item.ClosingBalance,
            item.CumulativeInterest);
}
