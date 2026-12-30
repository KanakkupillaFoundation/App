using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Application.Services;

/// <summary>Confirms due investment and saving occurrences into the canonical local ledger.</summary>
public sealed class RecurringContributionService : IRecurringContributionService
{
    private const string InvestmentCategory = "investment-contribution";
    private const string SavingCategory = "saving-contribution";

    private readonly ICurrentUserProvider _currentUser;
    private readonly IRecurringInvestmentRepository _investments;
    private readonly IRecurringSavingRepository _savings;
    private readonly IRecurringContributionRepository _contributions;
    private readonly ITransactionRepository _transactions;
    private readonly IAccountRepository _accounts;
    private readonly IGoalRepository _goals;
    private readonly IExchangeRateRepository _exchangeRates;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;
    private readonly IRecurringOccurrenceSkipRepository? _occurrenceSkips;

    public RecurringContributionService(
        ICurrentUserProvider currentUser,
        IRecurringInvestmentRepository investments,
        IRecurringSavingRepository savings,
        IRecurringContributionRepository contributions,
        ITransactionRepository transactions,
        IAccountRepository accounts,
        IGoalRepository goals,
        IExchangeRateRepository exchangeRates,
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider,
        IRecurringOccurrenceSkipRepository? occurrenceSkips = null)
    {
        _currentUser = currentUser;
        _investments = investments;
        _savings = savings;
        _contributions = contributions;
        _transactions = transactions;
        _accounts = accounts;
        _goals = goals;
        _exchangeRates = exchangeRates;
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
        _occurrenceSkips = occurrenceSkips;
    }

    public async Task<IReadOnlyList<RecurringContributionDto>> GetHistoryAsync(
        Guid? scheduleId = null,
        CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (!userId.HasValue)
            return [];

        return (await _contributions.GetByUserIdAsync(userId.Value, ct))
            .Where(contribution => !scheduleId.HasValue ||
                contribution.RecurringInvestmentId == scheduleId ||
                contribution.RecurringSavingId == scheduleId)
            .Select(Map)
            .ToList();
    }

    public async Task<Guid> RecordInvestmentAsync(
        Guid recurringInvestmentId,
        DateOnly occurrenceDate,
        CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var schedule = (await _investments.GetByUserIdAsync(userId, ct))
            .FirstOrDefault(investment => investment.Id == recurringInvestmentId)
            ?? throw new KeyNotFoundException($"Recurring investment {recurringInvestmentId} not found.");
        EnsureConfirmable(schedule.IsActive, schedule.IsArchived, "investment");
        var source = await GetRequiredOwnedActiveAccountAsync(
            schedule.DebitAccountId,
            userId,
            "investment funding",
            ct);
        if (schedule.Currency != source.Currency)
            throw new InvalidOperationException("Investment currency must match its funding account.");

        var existing = await _contributions.GetByUserIdAsync(userId, ct);
        var resolvedOccurrences = existing.Where(item => item.RecurringInvestmentId == schedule.Id)
            .Select(item => item.OccurrenceDate)
            .ToHashSet();
        resolvedOccurrences.UnionWith(await GetSkippedDatesAsync(
            userId,
            RecurringPlanKind.RecurringInvestment,
            schedule.Id,
            ct));
        ValidateExpectedOccurrence(
            schedule.StartDate ?? DateOnly.FromDateTime(schedule.CreatedAtUtc),
            schedule.EveryNMonths,
            schedule.EndDate,
            resolvedOccurrences,
            occurrenceDate);

        var transaction = CreateTransaction(
            source.Id,
            schedule.Amount,
            schedule.Currency,
            TransactionType.Investment,
            InvestmentCategory,
            occurrenceDate,
            $"{schedule.Name} - {EffectiveInstrumentName(schedule)}");
        var contribution = await CreateContributionAsync(
            userId,
            transaction,
            schedule.Id,
            null,
            schedule.GoalId,
            ct);

        await PersistAsync(
            contribution,
            transaction,
            transactionCt => _contributions.ExistsForInvestmentOccurrenceAsync(schedule.Id, occurrenceDate, transactionCt),
            ct);
        return contribution.Id;
    }

    public async Task<Guid> RecordSavingAsync(
        Guid recurringSavingId,
        DateOnly occurrenceDate,
        CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var schedule = (await _savings.GetByUserIdAsync(userId, ct))
            .FirstOrDefault(saving => saving.Id == recurringSavingId)
            ?? throw new KeyNotFoundException($"Recurring saving {recurringSavingId} not found.");
        EnsureConfirmable(schedule.IsActive, schedule.IsArchived, "saving");
        var source = await GetRequiredOwnedActiveAccountAsync(
            schedule.SourceAccountId,
            userId,
            "saving source",
            ct);
        var destination = await GetRequiredOwnedActiveAccountAsync(
            schedule.BankAccountId,
            userId,
            "saving destination",
            ct);
        if (source.Id == destination.Id)
            throw new InvalidOperationException("Saving source and destination accounts must differ.");
        if (source.Currency != destination.Currency || schedule.Currency != source.Currency)
            throw new InvalidOperationException("Saving transfers require matching account and schedule currencies.");

        var existing = await _contributions.GetByUserIdAsync(userId, ct);
        var resolvedOccurrences = existing.Where(item => item.RecurringSavingId == schedule.Id)
            .Select(item => item.OccurrenceDate)
            .ToHashSet();
        resolvedOccurrences.UnionWith(await GetSkippedDatesAsync(
            userId,
            RecurringPlanKind.RecurringSaving,
            schedule.Id,
            ct));
        ValidateExpectedOccurrence(
            schedule.StartDate ?? DateOnly.FromDateTime(schedule.CreatedAtUtc),
            schedule.EveryNMonths,
            schedule.EndDate,
            resolvedOccurrences,
            occurrenceDate);

        var transaction = CreateTransaction(
            source.Id,
            schedule.Amount,
            schedule.Currency,
            TransactionType.Transfer,
            SavingCategory,
            occurrenceDate,
            schedule.Name,
            destination.Id);
        var contribution = await CreateContributionAsync(
            userId,
            transaction,
            null,
            schedule.Id,
            schedule.GoalId,
            ct);

        await PersistAsync(
            contribution,
            transaction,
            transactionCt => _contributions.ExistsForSavingOccurrenceAsync(schedule.Id, occurrenceDate, transactionCt),
            ct);
        return contribution.Id;
    }

    private async Task PersistAsync(
        RecurringContribution contribution,
        Transaction transaction,
        Func<CancellationToken, Task<bool>> alreadyExists,
        CancellationToken ct)
    {
        await _unitOfWork.ExecuteAsync(async transactionCt =>
        {
            if (await alreadyExists(transactionCt))
                throw new InvalidOperationException("This contribution occurrence was already recorded.");

            await _transactions.AddAsync(transaction, transactionCt);
            await _contributions.AddAsync(contribution, transactionCt);
            if (contribution.GoalId.HasValue)
            {
                var goal = await _goals.GetByIdAsync(contribution.GoalId.Value, transactionCt)
                    ?? throw new InvalidOperationException("The linked goal is no longer available.");
                goal.SavedAmount += contribution.GoalAmount!.Value;
                goal.IsCompleted = goal.SavedAmount >= goal.TargetAmount;
                await _goals.UpdateAsync(goal, transactionCt);
            }
        }, ct);
    }

    private async Task<RecurringContribution> CreateContributionAsync(
        Guid userId,
        Transaction transaction,
        Guid? recurringInvestmentId,
        Guid? recurringSavingId,
        Guid? goalId,
        CancellationToken ct)
    {
        Goal? goal = null;
        decimal? goalAmount = null;
        decimal? sourceRate = null;
        decimal? goalRate = null;
        if (goalId.HasValue)
        {
            goal = await _goals.GetByIdAsync(goalId.Value, ct);
            if (goal is null || goal.UserId != userId || goal.IsArchived)
                throw new InvalidOperationException("Select an active goal owned by the current local profile.");

            if (transaction.Currency == goal.Currency)
            {
                goalAmount = transaction.Amount;
            }
            else
            {
                var rates = (await _exchangeRates.GetByUserIdAsync(userId, ct))
                    .Where(rate => rate.IsActive)
                    .ToDictionary(rate => rate.Currency, rate => rate.RateToInr);
                sourceRate = GetRequiredRate(transaction.Currency, rates);
                goalRate = GetRequiredRate(goal.Currency, rates);
                goalAmount = decimal.Round(
                    transaction.Amount * sourceRate.Value / goalRate.Value,
                    2,
                    MidpointRounding.AwayFromZero);
            }
        }

        return new RecurringContribution
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            RecurringInvestmentId = recurringInvestmentId,
            RecurringSavingId = recurringSavingId,
            TransactionId = transaction.Id,
            OccurrenceDate = transaction.TransactionDate,
            Amount = transaction.Amount,
            Currency = transaction.Currency,
            GoalId = goal?.Id,
            GoalName = goal?.Name,
            GoalAmount = goalAmount,
            GoalCurrency = goal?.Currency,
            SourceRateToInr = sourceRate,
            GoalRateToInr = goalRate,
            CreatedAtUtc = transaction.CreatedAtUtc,
        };
    }

    private static decimal GetRequiredRate(
        Currency currency,
        IReadOnlyDictionary<Currency, decimal> rates)
    {
        if (currency == Currency.INR)
            return 1m;
        if (rates.TryGetValue(currency, out var rate) && rate > 0m)
            return rate;
        throw new InvalidOperationException(
            $"Add a manual {currency} exchange rate before recording this goal contribution.");
    }

    private Transaction CreateTransaction(
        Guid accountId,
        decimal amount,
        Currency currency,
        TransactionType type,
        string category,
        DateOnly occurrenceDate,
        string note,
        Guid? transferToAccountId = null)
    {
        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            Amount = amount,
            Currency = currency,
            TransactionType = type,
            Category = category,
            Note = note,
            TransactionDate = occurrenceDate,
            TransferToAccountId = transferToAccountId,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        };
        foreach (var entry in LedgerEntryFactory.Create(transaction))
            transaction.LedgerEntries.Add(entry);
        return transaction;
    }

    private async Task<Guid> GetRequiredUserIdAsync(CancellationToken ct)
        => await _currentUser.GetUserIdAsync(ct)
            ?? throw new InvalidOperationException("No user profile found. Complete onboarding first.");

    private async Task<Account> GetRequiredOwnedActiveAccountAsync(
        Guid? accountId,
        Guid userId,
        string role,
        CancellationToken ct)
    {
        if (!accountId.HasValue)
            throw new InvalidOperationException($"Select an active {role} account before recording a contribution.");
        var account = await _accounts.GetByIdAsync(accountId.Value, ct);
        if (account is null || account.UserId != userId || account.IsArchived)
            throw new InvalidOperationException($"The {role} account is not active in this local profile.");
        return account;
    }

    private void ValidateExpectedOccurrence(
        DateOnly anchor,
        int everyNMonths,
        DateOnly? endDate,
        IReadOnlySet<DateOnly> recordedOccurrences,
        DateOnly requested)
    {
        var expected = RecurringContributionScheduleCalculator.GetNextOutstanding(
            anchor,
            everyNMonths,
            endDate,
            recordedOccurrences);
        if (!expected.HasValue || expected.Value != requested)
            throw new InvalidOperationException("The contribution occurrence is stale. Refresh before recording it.");
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        if (requested > today)
            throw new InvalidOperationException("A future contribution cannot be recorded yet.");
    }

    private async Task<IReadOnlySet<DateOnly>> GetSkippedDatesAsync(
        Guid userId,
        RecurringPlanKind kind,
        Guid scheduleId,
        CancellationToken ct)
    {
        if (_occurrenceSkips is null)
            return new HashSet<DateOnly>();

        return (await _occurrenceSkips.GetByUserIdAsync(userId, ct))
            .Where(item => kind == RecurringPlanKind.RecurringInvestment
                ? item.RecurringInvestmentId == scheduleId
                : item.RecurringSavingId == scheduleId)
            .Select(item => item.OccurrenceDate)
            .ToHashSet();
    }

    private static void EnsureConfirmable(bool isActive, bool isArchived, string kind)
    {
        if (isArchived)
            throw new InvalidOperationException($"The recurring {kind} is archived.");
        if (!isActive)
            throw new InvalidOperationException($"The recurring {kind} is paused.");
    }

    private static string EffectiveInstrumentName(RecurringInvestment schedule)
        => string.IsNullOrWhiteSpace(schedule.InstrumentName)
            ? schedule.Name
            : schedule.InstrumentName;

    private static RecurringContributionDto Map(RecurringContribution contribution)
        => new(
            contribution.Id,
            contribution.TransactionId,
            contribution.RecurringInvestmentId ?? contribution.RecurringSavingId!.Value,
            contribution.RecurringInvestmentId.HasValue,
            contribution.OccurrenceDate,
            contribution.Amount,
            contribution.Currency,
            contribution.GoalName,
            contribution.GoalAmount,
            contribution.GoalCurrency,
            contribution.CreatedAtUtc);
}
