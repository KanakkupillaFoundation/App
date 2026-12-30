using System.Collections.Immutable;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Application.Services;

public sealed class PhaseOnePlanService : IPhaseOnePlanService
{
    private readonly IPhaseOneDashboardService _dashboard;
    private readonly ICurrentUserProvider _currentUser;
    private readonly ILoanEmiRepository _loanEmis;
    private readonly ISubscriptionRepository _subscriptions;
    private readonly IRecurringExpenseRepository _recurringExpenses;
    private readonly IIncomeSourceRepository _incomeSources;
    private readonly IRecurringInvestmentRepository _recurringInvestments;
    private readonly IRecurringSavingRepository _recurringSavings;
    private readonly IExchangeRateRepository _exchangeRates;
    private readonly IFinancialAlertRepository _alerts;
    private readonly IGoalService _goals;
    private readonly IGoalRepository _goalRepository;
    private readonly IAccountRepository _accounts;
    private readonly TimeProvider _timeProvider;
    private readonly IBalanceSheetRepository? _balanceSheet;
    private readonly IRecurringContributionRepository? _contributions;
    private readonly IRecurringOccurrenceSkipRepository? _occurrenceSkips;
    private readonly ISubscriptionHistoryRepository _subscriptionHistory;
    private readonly ISubscriptionRenewalRepository? _subscriptionRenewals;
    private readonly ILoanEmiServicingEventRepository? _loanEmiEvents;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IValuationExchangeRateSource? _valuationExchangeRates;

    public PhaseOnePlanService(
        IPhaseOneDashboardService dashboard,
        ICurrentUserProvider currentUser,
        ILoanEmiRepository loanEmis,
        ISubscriptionRepository subscriptions,
        IRecurringExpenseRepository recurringExpenses,
        IIncomeSourceRepository incomeSources,
        IRecurringInvestmentRepository recurringInvestments,
        IRecurringSavingRepository recurringSavings,
        IExchangeRateRepository exchangeRates,
        IFinancialAlertRepository alerts,
        IGoalService goals,
        IGoalRepository goalRepository,
        IAccountRepository accounts,
        TimeProvider timeProvider,
        ISubscriptionHistoryRepository subscriptionHistory,
        IUnitOfWork unitOfWork,
        IBalanceSheetRepository? balanceSheet = null,
        IRecurringContributionRepository? contributions = null,
        IRecurringOccurrenceSkipRepository? occurrenceSkips = null,
        ISubscriptionRenewalRepository? subscriptionRenewals = null,
        ILoanEmiServicingEventRepository? loanEmiEvents = null,
        IValuationExchangeRateSource? valuationExchangeRates = null)
    {
        _dashboard = dashboard;
        _currentUser = currentUser;
        _loanEmis = loanEmis;
        _subscriptions = subscriptions;
        _recurringExpenses = recurringExpenses;
        _incomeSources = incomeSources;
        _recurringInvestments = recurringInvestments;
        _recurringSavings = recurringSavings;
        _exchangeRates = exchangeRates;
        _alerts = alerts;
        _goals = goals;
        _goalRepository = goalRepository;
        _accounts = accounts;
        _timeProvider = timeProvider;
        _subscriptionHistory = subscriptionHistory;
        _unitOfWork = unitOfWork;
        _balanceSheet = balanceSheet;
        _contributions = contributions;
        _occurrenceSkips = occurrenceSkips;
        _subscriptionRenewals = subscriptionRenewals;
        _loanEmiEvents = loanEmiEvents;
        _valuationExchangeRates = valuationExchangeRates;
    }

    public async Task<PlanSummaryDto> GetPlanSummaryAsync(CancellationToken ct = default)
    {
        var currentUser = await _currentUser.GetSnapshotAsync(ct);
        if (currentUser.UserId is not { } userId)
            return new PlanSummaryDto(0m, 0m, 0m, 0, 0, 0, []);

        var emis = await _loanEmis.GetByUserIdAsync(userId, ct);
        var subscriptions = await _subscriptions.GetByUserIdAsync(userId, ct);
        var recurring = await _recurringExpenses.GetByUserIdAsync(userId, ct);
        var investments = await _recurringInvestments.GetByUserIdAsync(userId, ct);
        var savings = await _recurringSavings.GetByUserIdAsync(userId, ct);
        var rateSnapshot = await GetRateSnapshotAsync(userId, ct);
        var rates = rateSnapshot.RatesToInr;
        var dashboard = await _dashboard.GetSummaryAsync(ct);
        var projection = BuildProjection(dashboard, null);
        var preferredCurrency = currentUser.PreferredCurrency;

        var activeEmis = emis.Where(e => e.IsActive && !e.IsArchived && e.ClosureDate is null &&
            e.OutstandingAmount > 0m && e.RemainingMonths > 0).ToList();
        var activeSubscriptions = subscriptions.Where(s => s.IsActive && !s.IsArchived).ToList();
        var activeRecurring = recurring.Where(e => e.IsActive && !e.IsArchived).ToList();
        var activeInvestments = investments.Where(i => i.IsActive && !i.IsArchived).ToList();
        var activeSavings = savings.Where(s => s.IsActive && !s.IsArchived).ToList();
        var missingRates = PhaseOneFinanceCalculator.GetMissingExchangeRates(
                preferredCurrency,
                rates,
                activeEmis.Select(e => e.Currency)
                    .Concat(activeSubscriptions.Select(s => s.Currency))
                    .Concat(activeRecurring.Select(e => e.Currency))
                    .Concat(activeInvestments.Select(i => i.Currency))
                    .Concat(activeSavings.Select(s => s.Currency)))
            .Concat(dashboard.MissingExchangeRates ?? [])
            .Distinct()
            .OrderBy(currency => currency)
            .ToList();

        return new PlanSummaryDto(
            activeEmis.Sum(e => PhaseOneFinanceCalculator.Convert(e.EmiAmount, e.Currency, preferredCurrency, rates)),
            activeSubscriptions.Sum(s => PhaseOneFinanceCalculator.ToMonthlyAmount(
                PhaseOneFinanceCalculator.Convert(s.Amount, s.Currency, preferredCurrency, rates),
                s.BillingFrequency,
                s.EveryNMonths)),
            activeRecurring.Sum(e => PhaseOneFinanceCalculator.ToMonthlyAmount(
                PhaseOneFinanceCalculator.Convert(e.Amount, e.Currency, preferredCurrency, rates),
                e.Frequency,
                e.EveryNMonths)),
            activeEmis.Count,
            activeSubscriptions.Count,
            activeRecurring.Count,
            missingRates.Count == 0 ? projection : [],
            activeInvestments.Sum(i => PhaseOneFinanceCalculator.ToMonthlyAmount(PhaseOneFinanceCalculator.Convert(i.Amount, i.Currency, preferredCurrency, rates), i.EveryNMonths)),
            activeSavings.Sum(s => PhaseOneFinanceCalculator.ToMonthlyAmount(PhaseOneFinanceCalculator.Convert(s.Amount, s.Currency, preferredCurrency, rates), s.EveryNMonths)),
            missingRates.Count == 0,
            missingRates,
            rateSnapshot.Provenance);
    }

    public async Task<IReadOnlyList<LoanEmiDto>> GetLoanEmisAsync(CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null) return [];

        var items = await _loanEmis.GetByUserIdAsync(userId.Value, ct);
        var accounts = await _accounts.GetActiveByUserIdAsync(userId.Value, ct);
        var accountNames = accounts.ToDictionary(a => a.Id, a => a.Name);
        var occurrenceSkips = await GetOccurrenceSkipsAsync(userId.Value, ct);
        var servicingHistory = (await GetLoanEmiEventsAsync(userId.Value, ct))
            .GroupBy(item => item.LoanEmiId)
            .ToDictionary(group => group.Key, group => group.ToList());
        var rateSnapshot = await GetRateSnapshotAsync(userId.Value, ct);
        var rates = rateSnapshot.RatesToInr;
        return items
            .Where(e => !e.IsArchived)
            .Select(e =>
            {
                var hasMonthlyRate = PhaseOneFinanceCalculator.TryConvertToInr(e.EmiAmount, e.Currency, rates, out var monthlyInr);
                var hasRemainingRate = PhaseOneFinanceCalculator.TryConvertToInr(e.OutstandingAmount, e.Currency, rates, out var remainingInr);
                var scheduleSkips = GetScheduleSkips(occurrenceSkips, RecurringPlanKind.LoanEmi, e.Id);
                servicingHistory.TryGetValue(e.Id, out var servicingEvents);
                var resolvedOccurrences = scheduleSkips
                    .Select(item => item.OccurrenceDate)
                    .ToHashSet();
                if (servicingEvents is not null)
                {
                    resolvedOccurrences.UnionWith(servicingEvents
                        .Where(item => item.EventType == LoanEmiEventType.ScheduledPayment)
                        .Select(item => item.EffectiveDate));
                }
                var nextDue = e.ClosureDate.HasValue || e.RemainingMonths <= 0 || e.OutstandingAmount <= 0m
                    ? null
                    : RecurrenceCalculator.GetNextOutstandingOccurrence(
                        e.StartDate,
                        Frequency.Monthly,
                        resolvedOccurrences,
                        1,
                        e.DueDayOfMonth,
                        e.EndDate);
                return new LoanEmiDto(
                    e.Id,
                    e.Name,
                    e.OutstandingAmount,
                    e.EmiAmount,
                    e.RemainingMonths,
                    e.DueDayOfMonth,
                    e.Currency,
                    e.IsActive,
                    e.DebitAccountId is Guid accountId && accountNames.TryGetValue(accountId, out var name) ? name : null,
                    e.StartDate,
                    e.EndDate,
                    nextDue,
                    monthlyInr,
                    remainingInr,
                    hasMonthlyRate && hasRemainingRate,
                    e.IsArchived,
                    e.AnnualInterestRate,
                    e.DebitAccountId,
                    BuildSkipStatus(scheduleSkips),
                    e.PrincipalAmount,
                    e.OriginalTenureMonths,
                    e.ClosureDate,
                    e.ClosureKind,
                    e.ClosureReason,
                    servicingEvents?.Select(ToDto).ToList() ?? [],
                    BuildAmortizationSummary(e, nextDue),
                    rateSnapshot.Provenance);
            })
            .ToList();
    }

    public async Task<IReadOnlyList<SubscriptionDto>> GetSubscriptionsAsync(CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null) return [];

        var items = await _subscriptions.GetByUserIdAsync(userId.Value, ct);
        var accounts = await _accounts.GetActiveByUserIdAsync(userId.Value, ct);
        var accountNames = accounts.ToDictionary(a => a.Id, a => a.Name);
        var occurrenceSkips = await GetOccurrenceSkipsAsync(userId.Value, ct);
        var priceHistory = (await _subscriptionHistory.GetPriceHistoryByUserIdAsync(userId.Value, ct))
            .GroupBy(item => item.SubscriptionId)
            .ToDictionary(group => group.Key, group => group.ToList());
        var lifecycleHistory = (await _subscriptionHistory.GetLifecycleEventsByUserIdAsync(userId.Value, ct))
            .GroupBy(item => item.SubscriptionId)
            .ToDictionary(group => group.Key, group => group.ToList());
        var renewalHistory = (await GetSubscriptionRenewalsAsync(userId.Value, ct))
            .GroupBy(item => item.SubscriptionId)
            .ToDictionary(group => group.Key, group => group.ToList());
        var rateSnapshot = await GetRateSnapshotAsync(userId.Value, ct);
        var rates = rateSnapshot.RatesToInr;
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        return items
            .Where(s => !s.IsArchived)
            .Select(s =>
            {
                var hasRate = PhaseOneFinanceCalculator.TryConvertToInr(s.Amount, s.Currency, rates, out var inr);
                var effectiveMonths = PhaseOneFinanceCalculator.EffectiveEveryNMonths(s.EveryNMonths, s.BillingFrequency);
                var monthly = PhaseOneFinanceCalculator.ToMonthlyAmount(
                    inr,
                    s.BillingFrequency,
                    s.EveryNMonths);
                var scheduleSkips = GetScheduleSkips(occurrenceSkips, RecurringPlanKind.Subscription, s.Id);
                var scheduleEndDate = SubscriptionLifecycleCalculator.GetLastBillableDate(
                    s.EndDate,
                    s.CancellationEffectiveDate);
                priceHistory.TryGetValue(s.Id, out var subscriptionPrices);
                lifecycleHistory.TryGetValue(s.Id, out var subscriptionEvents);
                renewalHistory.TryGetValue(s.Id, out var subscriptionRenewalRows);
                var resolvedOccurrences = scheduleSkips
                    .Select(item => item.OccurrenceDate)
                    .ToHashSet();
                if (subscriptionRenewalRows is not null)
                {
                    resolvedOccurrences.UnionWith(
                        subscriptionRenewalRows.Select(item => item.OccurrenceDate));
                }
                return new SubscriptionDto(
                    s.Id,
                    s.Name,
                    s.Category,
                    s.Amount,
                    s.Currency,
                    s.BillingFrequency,
                    s.NextBillingDate,
                    s.IsEssential,
                    s.IsActive,
                    s.DebitAccountId is Guid accountId && accountNames.TryGetValue(accountId, out var name) ? name : null,
                    effectiveMonths,
                    s.StartDate,
                    s.EndDate,
                    inr,
                    monthly,
                    monthly * 12m,
                    hasRate,
                    s.IsArchived,
                    RecurrenceCalculator.GetNextOutstandingOccurrence(
                        s.NextBillingDate,
                        s.BillingFrequency,
                        resolvedOccurrences,
                        effectiveMonths,
                        s.NextBillingDate.Day,
                        scheduleEndDate),
                    s.DebitAccountId,
                    BuildSkipStatus(scheduleSkips),
                    s.TrialEndDate,
                    SubscriptionLifecycleCalculator.GetTrialStatus(s.StartDate, s.TrialEndDate, today),
                    s.IsAutoRenewing,
                    s.CancellationEffectiveDate,
                    s.CancellationReason,
                    s.CancellationRequestedAtUtc,
                    subscriptionPrices?.Select(ToDto).ToList() ?? [],
                    subscriptionEvents?.Select(ToDto).ToList() ?? [],
                    subscriptionRenewalRows?.Select(ToDto).ToList() ?? [],
                    rateSnapshot.Provenance);
            })
            .ToList();
    }

    public async Task<IReadOnlyList<RecurringExpenseDto>> GetRecurringExpensesAsync(CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null) return [];

        var items = await _recurringExpenses.GetByUserIdAsync(userId.Value, ct);
        var accounts = await _accounts.GetActiveByUserIdAsync(userId.Value, ct);
        var accountNames = accounts.ToDictionary(a => a.Id, a => a.Name);
        var occurrenceSkips = await GetOccurrenceSkipsAsync(userId.Value, ct);
        var rateSnapshot = await GetRateSnapshotAsync(userId.Value, ct);
        var rates = rateSnapshot.RatesToInr;
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        return items
            .Where(e => !e.IsArchived)
            .Select(e =>
            {
                var hasRate = PhaseOneFinanceCalculator.TryConvertToInr(e.Amount, e.Currency, rates, out var inr);
                var scheduleSkips = GetScheduleSkips(occurrenceSkips, RecurringPlanKind.RecurringExpense, e.Id);
                return new RecurringExpenseDto(
                    e.Id,
                    e.Name,
                    e.Category,
                    e.Amount,
                    e.Currency,
                    e.Frequency,
                    e.DueDayOfMonth,
                    e.IsActive,
                    e.AccountId is Guid accountId && accountNames.TryGetValue(accountId, out var name) ? name : null,
                    PhaseOneFinanceCalculator.EffectiveEveryNMonths(e.EveryNMonths, e.Frequency),
                    e.StartDate,
                    e.EndDate,
                    inr,
                    PhaseOneFinanceCalculator.ToMonthlyAmount(
                        inr,
                        e.Frequency,
                        e.EveryNMonths),
                    hasRate,
                    e.IsArchived,
                    RecurrenceCalculator.GetNextUnskippedOccurrence(
                        e.StartDate,
                        today,
                        e.Frequency,
                        scheduleSkips.Select(item => item.OccurrenceDate).ToHashSet(),
                        PhaseOneFinanceCalculator.EffectiveEveryNMonths(e.EveryNMonths, e.Frequency),
                        e.DueDayOfMonth,
                        e.EndDate),
                    e.AccountId,
                    BuildSkipStatus(scheduleSkips),
                    rateSnapshot.Provenance);
            })
            .ToList();
    }

    public async Task<IReadOnlyList<IncomeSourceDto>> GetIncomeSourcesAsync(CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null) return [];

        var items = await _incomeSources.GetByUserIdAsync(userId.Value, ct);
        var accounts = await _accounts.GetActiveByUserIdAsync(userId.Value, ct);
        var accountNames = accounts.ToDictionary(a => a.Id, a => a.Name);
        var rateSnapshot = await GetRateSnapshotAsync(userId.Value, ct);
        var rates = rateSnapshot.RatesToInr;
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        return items
            .Where(i => i.IsActive)
            .Select(i =>
            {
                var hasRate = PhaseOneFinanceCalculator.TryConvertToInr(i.Amount, i.Currency, rates, out var inr);
                var anchor = i.StartDate ?? DateOnly.FromDateTime(i.CreatedAtUtc);
                var everyNMonths = PhaseOneFinanceCalculator.EffectiveEveryNMonths(i.EveryNMonths, i.Frequency);
                return new IncomeSourceDto(
                    i.Id,
                    i.Name,
                    i.Amount,
                    i.Currency,
                    i.Frequency,
                    i.IsActive,
                    null,
                    i.CreditAccountId is Guid accountId && accountNames.TryGetValue(accountId, out var name) ? name : null,
                    everyNMonths,
                    anchor,
                    i.EndDate,
                    inr,
                    PhaseOneFinanceCalculator.ToMonthlyAmount(
                        inr,
                        i.Frequency,
                        i.EveryNMonths),
                    hasRate,
                    i.OwnerId,
                    i.CreditAccountId,
                    i.ExpectedDayOfMonth,
                    i.GrossAmount,
                    i.TaxWithheldAmount,
                    RecurrenceCalculator.GetNextOccurrence(
                        anchor,
                        today,
                        i.Frequency,
                        everyNMonths,
                        i.ExpectedDayOfMonth,
                        i.EndDate),
                    rateSnapshot.Provenance);
            })
            .ToList();
    }

    public async Task<IReadOnlyList<RecurringInvestmentDto>> GetRecurringInvestmentsAsync(CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null) return [];

        var items = await _recurringInvestments.GetByUserIdAsync(userId.Value, ct);
        var accounts = await _accounts.GetActiveByUserIdAsync(userId.Value, ct);
        var accountNames = accounts.ToDictionary(a => a.Id, a => a.Name);
        var assets = _balanceSheet is null
            ? []
            : await _balanceSheet.GetAssetsByUserIdAsync(userId.Value, ct);
        var assetNames = assets.ToDictionary(asset => asset.Id, asset => asset.Name);
        var goals = await _goalRepository.GetByUserIdAsync(userId.Value, ct);
        var goalNames = goals.ToDictionary(goal => goal.Id, goal => goal.Name);
        var contributions = _contributions is null
            ? []
            : await _contributions.GetByUserIdAsync(userId.Value, ct);
        var occurrenceSkips = await GetOccurrenceSkipsAsync(userId.Value, ct);
        var rateSnapshot = await GetRateSnapshotAsync(userId.Value, ct);
        var rates = rateSnapshot.RatesToInr;
        return items
            .Where(i => !i.IsArchived)
            .Select(i =>
            {
                var hasRate = PhaseOneFinanceCalculator.TryConvertToInr(i.Amount, i.Currency, rates, out var inr);
                var scheduleSkips = GetScheduleSkips(
                    occurrenceSkips,
                    RecurringPlanKind.RecurringInvestment,
                    i.Id);
                var status = BuildContributionStatus(
                    i.StartDate ?? DateOnly.FromDateTime(i.CreatedAtUtc),
                    i.EveryNMonths,
                    i.EndDate,
                    contributions.Where(contribution => contribution.RecurringInvestmentId == i.Id),
                    scheduleSkips.Select(item => item.OccurrenceDate));
                var projection = BuildContributionProjection(
                    i.Amount,
                    i.EveryNMonths,
                    i.ExpectedAnnualReturnPercent,
                    i.StartDate,
                    i.EndDate);
                return new RecurringInvestmentDto(
                    i.Id,
                    i.Name,
                    i.AssetClass,
                    i.Amount,
                    i.Currency,
                    i.EveryNMonths,
                    i.DebitAccountId is Guid accountId && accountNames.TryGetValue(accountId, out var name) ? name : null,
                    i.StartDate,
                    i.EndDate,
                    i.IsActive,
                    inr,
                    PhaseOneFinanceCalculator.ToMonthlyAmount(inr, i.EveryNMonths),
                    hasRate,
                    i.DebitAccountId,
                    i.IsArchived,
                    status.NextOutstandingDate,
                    i.InstrumentType,
                    string.IsNullOrWhiteSpace(i.InstrumentName) ? i.Name : i.InstrumentName,
                    i.AssetId,
                    i.AssetId is Guid assetId && assetNames.TryGetValue(assetId, out var assetName) ? assetName : null,
                    i.GoalId,
                    i.GoalId is Guid goalId && goalNames.TryGetValue(goalId, out var goalName) ? goalName : null,
                    i.ExpectedAnnualReturnPercent,
                    projection,
                    status,
                    BuildSkipStatus(scheduleSkips),
                    rateSnapshot.Provenance);
            })
            .ToList();
    }

    public async Task<IReadOnlyList<RecurringSavingDto>> GetRecurringSavingsAsync(CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null) return [];

        var items = await _recurringSavings.GetByUserIdAsync(userId.Value, ct);
        var accounts = await _accounts.GetActiveByUserIdAsync(userId.Value, ct);
        var accountNames = accounts.ToDictionary(a => a.Id, a => a.Name);
        var goals = await _goalRepository.GetByUserIdAsync(userId.Value, ct);
        var goalNames = goals.ToDictionary(goal => goal.Id, goal => goal.Name);
        var contributions = _contributions is null
            ? []
            : await _contributions.GetByUserIdAsync(userId.Value, ct);
        var occurrenceSkips = await GetOccurrenceSkipsAsync(userId.Value, ct);
        var rateSnapshot = await GetRateSnapshotAsync(userId.Value, ct);
        var rates = rateSnapshot.RatesToInr;
        return items
            .Where(s => !s.IsArchived)
            .Select(s =>
            {
                var hasRate = PhaseOneFinanceCalculator.TryConvertToInr(s.Amount, s.Currency, rates, out var inr);
                var scheduleSkips = GetScheduleSkips(
                    occurrenceSkips,
                    RecurringPlanKind.RecurringSaving,
                    s.Id);
                var status = BuildContributionStatus(
                    s.StartDate ?? DateOnly.FromDateTime(s.CreatedAtUtc),
                    s.EveryNMonths,
                    s.EndDate,
                    contributions.Where(contribution => contribution.RecurringSavingId == s.Id),
                    scheduleSkips.Select(item => item.OccurrenceDate));
                var projection = BuildContributionProjection(
                    s.Amount,
                    s.EveryNMonths,
                    s.ExpectedAnnualReturnPercent,
                    s.StartDate,
                    s.EndDate);
                return new RecurringSavingDto(
                    s.Id,
                    s.Name,
                    s.Amount,
                    s.Currency,
                    s.EveryNMonths,
                    s.BankAccountId is Guid accountId && accountNames.TryGetValue(accountId, out var name) ? name : null,
                    s.StartDate,
                    s.EndDate,
                    s.IsActive,
                    inr,
                    PhaseOneFinanceCalculator.ToMonthlyAmount(inr, s.EveryNMonths),
                    hasRate,
                    s.BankAccountId,
                    s.IsArchived,
                    status.NextOutstandingDate,
                    s.SourceAccountId,
                    s.SourceAccountId is Guid sourceId && accountNames.TryGetValue(sourceId, out var sourceName) ? sourceName : null,
                    s.InstrumentType,
                    s.GoalId,
                    s.GoalId is Guid goalId && goalNames.TryGetValue(goalId, out var goalName) ? goalName : null,
                    s.ExpectedAnnualReturnPercent,
                    projection,
                    status,
                    BuildSkipStatus(scheduleSkips),
                    rateSnapshot.Provenance);
            })
            .ToList();
    }

    public async Task<IReadOnlyList<AccountFundingRowDto>> GetAccountFundingAsync(DateOnly? selectedMonth = null, CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is not { } profileId)
            return [];

        var month = selectedMonth ?? DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        // Keep repository reads sequential: they share a scoped persistence context.
        var accounts = await _accounts.GetActiveByUserIdAsync(profileId, ct);
        var incomes = await _incomeSources.GetByUserIdAsync(profileId, ct);
        var emis = await _loanEmis.GetByUserIdAsync(profileId, ct);
        var subscriptions = await _subscriptions.GetByUserIdAsync(profileId, ct);
        var expenses = await _recurringExpenses.GetByUserIdAsync(profileId, ct);
        var investments = await _recurringInvestments.GetByUserIdAsync(profileId, ct);
        var savings = await _recurringSavings.GetByUserIdAsync(profileId, ct);
        var rateSnapshot = await GetRateSnapshotAsync(profileId, ct);
        var rates = rateSnapshot.RatesToInr;
        var skippedOccurrences = await GetOccurrenceSkipsAsync(profileId, ct);
        return AccountFundingCalculator.Calculate(
            accounts, incomes, emis, subscriptions, expenses, investments, savings, month, rates, skippedOccurrences)
            .Select(row => row with { ExchangeRateProvenance = rateSnapshot.Provenance })
            .ToList();
    }

    public Task<IReadOnlyList<GoalProgressDto>> GetGoalsAsync(CancellationToken ct = default)
        => _goals.GetAllProgressAsync(ct);

    public async Task UpdateIncomeSourceAsync(
        Guid id,
        IncomeSourceSetupDto income,
        CancellationToken ct = default)
    {
        ValidateIncomeSource(income);
        var userId = await GetRequiredUserIdAsync(ct);
        var item = (await _incomeSources.GetByUserIdAsync(userId, ct)).FirstOrDefault(i => i.Id == id)
            ?? throw new KeyNotFoundException($"Income source {id} not found.");
        var accountId = await AccountAssignmentPolicy.ResolveRequiredAsync(
            _accounts,
            userId,
            income.CreditAccountId,
            item.CreditAccountId,
            ct);

        item.Name = income.Name.Trim();
        item.Amount = income.Amount;
        item.GrossAmount = income.GrossAmount;
        item.TaxWithheldAmount = income.TaxWithheldAmount;
        item.Frequency = income.Frequency;
        item.EveryNMonths = PhaseOneFinanceCalculator.EffectiveEveryNMonths(
            income.EveryNMonths ?? PhaseOneFinanceCalculator.ToEveryNMonths(income.Frequency),
            income.Frequency);
        item.ExpectedDayOfMonth = income.ExpectedDayOfMonth;
        item.OwnerId = income.OwnerId;
        item.CreditAccountId = accountId;
        item.Currency = income.Currency ?? item.Currency;
        item.StartDate = income.StartDate
            ?? item.StartDate
            ?? DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        item.EndDate = income.EndDate;
        item.IsActive = true;

        await _incomeSources.UpdateAsync(item, ct);
    }

    public async Task ArchiveIncomeSourceAsync(Guid id, CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var item = (await _incomeSources.GetByUserIdAsync(userId, ct)).FirstOrDefault(i => i.Id == id)
            ?? throw new KeyNotFoundException($"Income source {id} not found.");

        item.IsActive = false;
        await _incomeSources.UpdateAsync(item, ct);
    }

    public async Task DeleteIncomeSourceAsync(Guid id, CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var exists = (await _incomeSources.GetByUserIdAsync(userId, ct)).Any(i => i.Id == id);
        if (!exists)
            throw new KeyNotFoundException($"Income source {id} not found.");

        await _incomeSources.DeleteAsync(id, ct);
    }

    public async Task UpdateLoanEmiAsync(Guid id, LoanEmiSetupDto emi, CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var item = (await _loanEmis.GetByUserIdAsync(userId, ct)).FirstOrDefault(e => e.Id == id)
            ?? throw new KeyNotFoundException($"EMI {id} not found.");
        ValidateLoanEmi(emi, item);
        EnsureNotArchived(item.IsArchived, "EMI");
        if (item.ClosureDate.HasValue)
            throw new InvalidOperationException("A closed loan cannot be edited.");
        var recurrenceShapeChanged =
            item.DueDayOfMonth != emi.DueDayOfMonth ||
            (emi.StartDate.HasValue && item.StartDate != emi.StartDate.Value) ||
            item.EndDate != emi.EndDate;
        await EnsureRecurrenceShapeMutableAsync(
            RecurringPlanKind.LoanEmi,
            id,
            recurrenceShapeChanged,
            ct);
        var financialStateChanged =
            item.OutstandingAmount != emi.OutstandingAmount ||
            item.EmiAmount != emi.EmiAmount ||
            item.AnnualInterestRate != emi.AnnualInterestRate ||
            item.RemainingMonths != emi.RemainingMonths ||
            (emi.Currency.HasValue && item.Currency != emi.Currency.Value);
        if ((recurrenceShapeChanged || financialStateChanged) && _loanEmiEvents is not null &&
            await _loanEmiEvents.AnyForLoanAsync(id, ct))
        {
            throw new InvalidOperationException(
                "Use the EMI payment, prepayment, or rate-change actions after servicing history exists.");
        }
        var accountId = await AccountAssignmentPolicy.ResolveRequiredAsync(
            _accounts,
            userId,
            emi.DebitAccountId,
            item.DebitAccountId,
            ct);

        item.Name = emi.Name.Trim();
        item.OutstandingAmount = emi.OutstandingAmount;
        item.EmiAmount = emi.EmiAmount;
        item.AnnualInterestRate = Math.Max(0m, emi.AnnualInterestRate);
        item.OriginalTenureMonths = Math.Max(item.OriginalTenureMonths, emi.RemainingMonths);
        item.RemainingMonths = emi.RemainingMonths;
        item.DueDayOfMonth = ClampDay(emi.DueDayOfMonth);
        item.DebitAccountId = accountId;
        item.Currency = emi.Currency ?? item.Currency;
        item.StartDate = emi.StartDate ?? item.StartDate;
        item.EndDate = emi.EndDate;
        // Retain the recorded baseline; explicit pre-servicing financial corrections may raise it.
        // Future payments include interest and are not principal evidence.
        if (financialStateChanged)
            item.PrincipalAmount = Math.Max(item.PrincipalAmount, emi.OutstandingAmount);
        await _loanEmis.UpdateAsync(item, ct);
        await UpdateLoanAlertAsync(userId, item, ct);
    }

    public async Task SetLoanEmiActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var item = (await _loanEmis.GetByUserIdAsync(userId, ct)).FirstOrDefault(e => e.Id == id)
            ?? throw new KeyNotFoundException($"EMI {id} not found.");
        EnsureCanSetActive(item.IsArchived, isActive, item.EndDate, "EMI");
        if (isActive && item.ClosureDate.HasValue)
            throw new InvalidOperationException("A closed loan cannot be resumed.");

        item.IsActive = isActive;
        await _loanEmis.UpdateAsync(item, ct);
        if (isActive)
            await UpdateLoanAlertAsync(userId, item, ct, restoreDismissed: true);
        else
            await _alerts.DismissByRelatedEntityAsync(userId, AlertType.EmiDue, id, ct);
    }

    public async Task ArchiveLoanEmiAsync(Guid id, CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var item = (await _loanEmis.GetByUserIdAsync(userId, ct)).FirstOrDefault(e => e.Id == id)
            ?? throw new KeyNotFoundException($"EMI {id} not found.");

        item.IsActive = false;
        item.IsArchived = true;
        await _loanEmis.UpdateAsync(item, ct);
        await _alerts.DismissByRelatedEntityAsync(userId, AlertType.EmiDue, id, ct);
    }

    public async Task DeleteLoanEmiAsync(Guid id, CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var exists = (await _loanEmis.GetByUserIdAsync(userId, ct)).Any(e => e.Id == id);
        if (!exists)
            throw new KeyNotFoundException($"EMI {id} not found.");
        await EnsureNoOccurrenceSkipHistoryAsync(RecurringPlanKind.LoanEmi, id, "EMIs", ct);
        if (_loanEmiEvents is not null && await _loanEmiEvents.AnyForLoanAsync(id, ct))
        {
            throw new InvalidOperationException(
                "Archive EMIs with servicing history instead of deleting them.");
        }

        await _loanEmis.DeleteAsync(id, ct);
        await _alerts.DismissByRelatedEntityAsync(userId, AlertType.EmiDue, id, ct);
    }

    public Task UpdateSubscriptionAsync(Guid id, SubscriptionSetupDto subscription, CancellationToken ct = default)
        => _unitOfWork.ExecuteAsync(
            innerCt => UpdateSubscriptionCoreAsync(id, subscription, innerCt),
            ct);

    private async Task UpdateSubscriptionCoreAsync(
        Guid id,
        SubscriptionSetupDto subscription,
        CancellationToken ct)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var item = (await _subscriptions.GetByUserIdAsync(userId, ct)).FirstOrDefault(s => s.Id == id)
            ?? throw new KeyNotFoundException($"Subscription {id} not found.");
        ValidateSubscription(subscription, item.NextBillingDate == subscription.NextBillingDate);
        EnsureNotArchived(item.IsArchived, "Subscription");
        if (item.CancellationEffectiveDate.HasValue && subscription.IsAutoRenewing)
            throw new InvalidOperationException("Restore the cancellation before enabling automatic renewal.");
        var requestedSubscriptionInterval = PhaseOneFinanceCalculator.NormalizeEveryNMonths(
            subscription.EveryNMonths ?? PhaseOneFinanceCalculator.ToEveryNMonths(subscription.BillingFrequency));
        var recurrenceShapeChanged =
            item.BillingFrequency != subscription.BillingFrequency ||
            item.EveryNMonths != requestedSubscriptionInterval ||
            item.NextBillingDate != subscription.NextBillingDate ||
            item.StartDate != subscription.StartDate ||
            item.EndDate != subscription.EndDate;
        await EnsureRecurrenceShapeMutableAsync(
            RecurringPlanKind.Subscription,
            id,
            recurrenceShapeChanged,
            ct);
        if (recurrenceShapeChanged && _subscriptionRenewals is not null &&
            await _subscriptionRenewals.AnyForSubscriptionAsync(id, ct))
        {
            throw new InvalidOperationException(
                "A subscription with recorded renewals cannot change its cadence or date range.");
        }
        var accountId = await AccountAssignmentPolicy.ResolveRequiredAsync(
            _accounts,
            userId,
            subscription.DebitAccountId,
            item.DebitAccountId,
            ct);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        var previousAmount = item.Amount;
        var previousCurrency = item.Currency;
        var previousTrialEndDate = item.TrialEndDate;
        var priceChanged = subscription.Amount != previousAmount ||
            (subscription.Currency ?? previousCurrency) != previousCurrency;
        if (priceChanged)
            ValidatePriceChangeEvidence(subscription, today);
        var existingPrices = (await _subscriptionHistory.GetPriceHistoryByUserIdAsync(userId, ct))
            .Where(history => history.SubscriptionId == id)
            .ToList();
        if (existingPrices.Count == 0)
        {
            var initialRecordedAt = item.CreatedAtUtc < now
                ? item.CreatedAtUtc
                : now.AddTicks(-1);
            await _subscriptionHistory.AddPriceChangeAsync(
                SubscriptionEvidenceFactory.CreateInitialPrice(item, item.StartDate ?? today, initialRecordedAt),
                ct);
        }
        var priceRecordedAt = SubscriptionEvidenceFactory.NextRecordedAt(
            now,
            existingPrices.Select(history => history.RecordedAtUtc));

        item.Name = subscription.Name.Trim();
        item.Category = string.IsNullOrWhiteSpace(subscription.Category) ? "subscription" : subscription.Category.Trim();
        item.Amount = subscription.Amount;
        item.BillingFrequency = subscription.BillingFrequency;
        item.EveryNMonths = requestedSubscriptionInterval;
        item.NextBillingDate = subscription.NextBillingDate;
        item.DebitAccountId = accountId;
        item.Currency = subscription.Currency ?? item.Currency;
        item.StartDate = subscription.StartDate;
        item.EndDate = subscription.EndDate;
        item.TrialEndDate = subscription.TrialEndDate;
        item.IsEssential = subscription.IsEssential;
        item.IsAutoRenewing = item.CancellationEffectiveDate.HasValue
            ? false
            : subscription.IsAutoRenewing;
        await _subscriptions.UpdateAsync(item, ct);

        if (priceChanged)
        {
            await _subscriptionHistory.AddPriceChangeAsync(
                SubscriptionEvidenceFactory.CreatePriceChange(
                    item,
                    previousAmount,
                    previousCurrency,
                    subscription.PriceChangeEffectiveDate ?? today,
                    subscription.PriceChangeReason,
                    priceRecordedAt),
                ct);
        }

        if (item.TrialEndDate != previousTrialEndDate)
        {
            var existingEvents = (await _subscriptionHistory.GetLifecycleEventsByUserIdAsync(userId, ct))
                .Where(history => history.SubscriptionId == id)
                .ToList();
            var eventRecordedAt = SubscriptionEvidenceFactory.NextRecordedAt(
                now,
                existingEvents.Select(history => history.RecordedAtUtc));
            var eventType = item.TrialEndDate.HasValue
                ? SubscriptionLifecycleEventType.TrialConfigured
                : SubscriptionLifecycleEventType.TrialRemoved;
            await _subscriptionHistory.AddLifecycleEventAsync(
                SubscriptionEvidenceFactory.CreateLifecycleEvent(
                    item,
                    eventType,
                    item.TrialEndDate ?? today,
                    null,
                    eventRecordedAt),
                ct);
        }

        await UpdateSubscriptionAlertAsync(userId, item, ct);
    }

    public async Task SetSubscriptionActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var item = (await _subscriptions.GetByUserIdAsync(userId, ct)).FirstOrDefault(s => s.Id == id)
            ?? throw new KeyNotFoundException($"Subscription {id} not found.");
        EnsureCanSetActive(item.IsArchived, isActive, item.EndDate, "Subscription");
        if (isActive && item.CancellationEffectiveDate.HasValue)
            throw new InvalidOperationException("Restore the recorded cancellation before resuming this subscription.");

        item.IsActive = isActive;
        await _subscriptions.UpdateAsync(item, ct);
        if (isActive)
            await UpdateSubscriptionAlertAsync(userId, item, ct, restoreDismissed: true);
        else
            await _alerts.DismissByRelatedEntityAsync(userId, AlertType.SubscriptionDue, id, ct);
    }

    public Task CancelSubscriptionAsync(
        Guid id,
        SubscriptionCancellationDto cancellation,
        CancellationToken ct = default)
        => _unitOfWork.ExecuteAsync(
            innerCt => CancelSubscriptionCoreAsync(id, cancellation, innerCt),
            ct);

    private async Task CancelSubscriptionCoreAsync(
        Guid id,
        SubscriptionCancellationDto cancellation,
        CancellationToken ct)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var item = (await _subscriptions.GetByUserIdAsync(userId, ct)).FirstOrDefault(s => s.Id == id)
            ?? throw new KeyNotFoundException($"Subscription {id} not found.");
        EnsureNotArchived(item.IsArchived, "Subscription");
        if (item.CancellationEffectiveDate.HasValue)
            throw new InvalidOperationException("This subscription already has a recorded cancellation.");

        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        if (cancellation.EffectiveDate < today)
            throw new InvalidOperationException("Cancellation effective date cannot be in the past.");
        if (item.StartDate is { } startDate && cancellation.EffectiveDate < startDate)
            throw new InvalidOperationException("Cancellation effective date cannot be before the subscription start date.");
        var resolvedOccurrences = (await GetOccurrenceSkipsAsync(userId, ct))
            .Where(skip => skip.SubscriptionId == id)
            .Select(skip => skip.OccurrenceDate)
            .ToHashSet();
        resolvedOccurrences.UnionWith((await GetSubscriptionRenewalsAsync(userId, ct))
            .Where(renewal => renewal.SubscriptionId == id)
            .Select(renewal => renewal.OccurrenceDate));
        var nextRenewal = GetNextSubscriptionOccurrence(item, resolvedOccurrences);
        if (!nextRenewal.HasValue || cancellation.EffectiveDate != nextRenewal.Value)
        {
            throw new InvalidOperationException(
                "Cancellation effective date must match the next outstanding renewal.");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var existingEvents = (await _subscriptionHistory.GetLifecycleEventsByUserIdAsync(userId, ct))
            .Where(history => history.SubscriptionId == id)
            .ToList();
        var eventRecordedAt = SubscriptionEvidenceFactory.NextRecordedAt(
            now,
            existingEvents.Select(history => history.RecordedAtUtc));
        item.CancellationEffectiveDate = cancellation.EffectiveDate;
        item.CancellationReason = SubscriptionEvidenceFactory.NormalizeNote(
            cancellation.Reason,
            "Canceled by user.");
        item.CancellationRequestedAtUtc = now;
        item.WasActiveBeforeCancellation = item.IsActive;
        item.WasAutoRenewingBeforeCancellation = item.IsAutoRenewing;
        item.IsAutoRenewing = false;
        item.IsActive = false;
        await _subscriptions.UpdateAsync(item, ct);
        await _subscriptionHistory.AddLifecycleEventAsync(
            SubscriptionEvidenceFactory.CreateLifecycleEvent(
                item,
                SubscriptionLifecycleEventType.CancellationScheduled,
                cancellation.EffectiveDate,
                item.CancellationReason,
                eventRecordedAt),
            ct);
        await _alerts.DismissByRelatedEntityAsync(userId, AlertType.SubscriptionDue, id, ct);
    }

    public Task UndoSubscriptionCancellationAsync(Guid id, CancellationToken ct = default)
        => _unitOfWork.ExecuteAsync(
            innerCt => UndoSubscriptionCancellationCoreAsync(id, innerCt),
            ct);

    private async Task UndoSubscriptionCancellationCoreAsync(Guid id, CancellationToken ct)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var item = (await _subscriptions.GetByUserIdAsync(userId, ct)).FirstOrDefault(s => s.Id == id)
            ?? throw new KeyNotFoundException($"Subscription {id} not found.");
        EnsureNotArchived(item.IsArchived, "Subscription");
        if (item.CancellationEffectiveDate is not { } cancellationDate)
            throw new InvalidOperationException("This subscription does not have a cancellation to restore.");

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var existingEvents = (await _subscriptionHistory.GetLifecycleEventsByUserIdAsync(userId, ct))
            .Where(history => history.SubscriptionId == id)
            .ToList();
        var eventRecordedAt = SubscriptionEvidenceFactory.NextRecordedAt(
            now,
            existingEvents.Select(history => history.RecordedAtUtc));
        var restoreActive = item.WasActiveBeforeCancellation == true;
        item.CancellationEffectiveDate = null;
        item.CancellationReason = null;
        item.CancellationRequestedAtUtc = null;
        item.WasActiveBeforeCancellation = null;
        item.IsAutoRenewing = item.WasAutoRenewingBeforeCancellation == true;
        item.IsActive = restoreActive;
        item.WasAutoRenewingBeforeCancellation = null;
        await _subscriptions.UpdateAsync(item, ct);
        await _subscriptionHistory.AddLifecycleEventAsync(
            SubscriptionEvidenceFactory.CreateLifecycleEvent(
                item,
                SubscriptionLifecycleEventType.CancellationReversed,
                cancellationDate,
                null,
                eventRecordedAt),
            ct);
        if (restoreActive)
            await UpdateSubscriptionAlertAsync(userId, item, ct, restoreDismissed: true);
    }

    public async Task ArchiveSubscriptionAsync(Guid id, CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var item = (await _subscriptions.GetByUserIdAsync(userId, ct)).FirstOrDefault(s => s.Id == id)
            ?? throw new KeyNotFoundException($"Subscription {id} not found.");

        item.IsActive = false;
        item.IsArchived = true;
        await _subscriptions.UpdateAsync(item, ct);
        await _alerts.DismissByRelatedEntityAsync(userId, AlertType.SubscriptionDue, id, ct);
    }

    public async Task DeleteSubscriptionAsync(Guid id, CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var exists = (await _subscriptions.GetByUserIdAsync(userId, ct)).Any(s => s.Id == id);
        if (!exists)
            throw new KeyNotFoundException($"Subscription {id} not found.");
        await EnsureNoOccurrenceSkipHistoryAsync(RecurringPlanKind.Subscription, id, "subscriptions", ct);
        if (_subscriptionRenewals is not null &&
            await _subscriptionRenewals.AnyForSubscriptionAsync(id, ct))
        {
            throw new InvalidOperationException(
                "Archive subscriptions with recorded renewals instead of deleting them.");
        }

        var hasPriceHistory = (await _subscriptionHistory.GetPriceHistoryByUserIdAsync(userId, ct))
            .Any(history => history.SubscriptionId == id && !history.IsInitial);
        var hasLifecycleHistory = (await _subscriptionHistory.GetLifecycleEventsByUserIdAsync(userId, ct))
            .Any(history => history.SubscriptionId == id && history.EventType is
                SubscriptionLifecycleEventType.CancellationScheduled or
                SubscriptionLifecycleEventType.CancellationReversed or
                SubscriptionLifecycleEventType.TrialRemoved);
        if (hasPriceHistory || hasLifecycleHistory)
            throw new InvalidOperationException("Archive subscriptions with price or lifecycle history instead of deleting them.");

        await _subscriptions.DeleteAsync(id, ct);
        await _alerts.DismissByRelatedEntityAsync(userId, AlertType.SubscriptionDue, id, ct);
    }

    public async Task UpdateRecurringExpenseAsync(Guid id, RecurringExpenseSetupDto expense, CancellationToken ct = default)
    {
        ValidateRecurringExpense(expense);
        var userId = await GetRequiredUserIdAsync(ct);
        var item = (await _recurringExpenses.GetByUserIdAsync(userId, ct)).FirstOrDefault(e => e.Id == id)
            ?? throw new KeyNotFoundException($"Recurring expense {id} not found.");
        EnsureNotArchived(item.IsArchived, "Recurring expense");
        var requestedExpenseInterval = PhaseOneFinanceCalculator.NormalizeEveryNMonths(
            expense.EveryNMonths ?? PhaseOneFinanceCalculator.ToEveryNMonths(expense.Frequency));
        await EnsureRecurrenceShapeMutableAsync(
            RecurringPlanKind.RecurringExpense,
            id,
            item.Frequency != expense.Frequency ||
            item.EveryNMonths != requestedExpenseInterval ||
            item.DueDayOfMonth != expense.DueDayOfMonth ||
            (expense.StartDate.HasValue && item.StartDate != expense.StartDate.Value) ||
            item.EndDate != expense.EndDate,
            ct);
        var accountId = await AccountAssignmentPolicy.ResolveRequiredAsync(
            _accounts,
            userId,
            expense.DebitAccountId,
            item.AccountId,
            ct);
        var category = RecurringExpenseCategoryPolicy.NormalizeForUpdate(
            expense.Category,
            item.Category);

        item.Name = expense.Name.Trim();
        item.Category = category;
        item.Amount = expense.Amount;
        item.Frequency = expense.Frequency;
        item.EveryNMonths = requestedExpenseInterval;
        item.Currency = expense.Currency ?? item.Currency;
        item.AccountId = accountId;
        item.DueDayOfMonth = ClampOptionalDay(expense.DueDayOfMonth);
        item.StartDate = expense.StartDate ?? item.StartDate;
        item.EndDate = expense.EndDate;
        await _recurringExpenses.UpdateAsync(item, ct);
    }

    public async Task SetRecurringExpenseActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var item = (await _recurringExpenses.GetByUserIdAsync(userId, ct)).FirstOrDefault(e => e.Id == id)
            ?? throw new KeyNotFoundException($"Recurring expense {id} not found.");
        EnsureCanSetActive(item.IsArchived, isActive, item.EndDate, "Recurring expense");

        item.IsActive = isActive;
        await _recurringExpenses.UpdateAsync(item, ct);
    }

    public async Task ArchiveRecurringExpenseAsync(Guid id, CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var item = (await _recurringExpenses.GetByUserIdAsync(userId, ct)).FirstOrDefault(e => e.Id == id)
            ?? throw new KeyNotFoundException($"Recurring expense {id} not found.");

        item.IsActive = false;
        item.IsArchived = true;
        await _recurringExpenses.UpdateAsync(item, ct);
    }

    public async Task DeleteRecurringExpenseAsync(Guid id, CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var exists = (await _recurringExpenses.GetByUserIdAsync(userId, ct)).Any(e => e.Id == id);
        if (!exists)
            throw new KeyNotFoundException($"Recurring expense {id} not found.");
        await EnsureNoOccurrenceSkipHistoryAsync(RecurringPlanKind.RecurringExpense, id, "recurring expenses", ct);

        await _recurringExpenses.DeleteAsync(id, ct);
    }

    public async Task AddRecurringInvestmentAsync(RecurringInvestmentSetupDto investment, CancellationToken ct = default)
    {
        ValidateRecurringInvestment(investment);
        var userId = await GetRequiredUserIdAsync(ct);
        await ValidateRecurringLinksAsync(userId, investment.GoalId, investment.AssetId, ct);
        var accountId = await AccountAssignmentPolicy.ResolveRequiredAsync(
            _accounts,
            userId,
            investment.DebitAccountId,
            null,
            ct);
        await _recurringInvestments.AddAsync(new RecurringInvestment
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = investment.Name.Trim(),
            AssetClass = string.IsNullOrWhiteSpace(investment.AssetClass) ? "investment" : investment.AssetClass.Trim(),
            InstrumentType = investment.InstrumentType,
            InstrumentName = NormalizeInstrumentName(investment.InstrumentName, investment.Name),
            AssetId = investment.AssetId,
            GoalId = investment.GoalId,
            ExpectedAnnualReturnPercent = investment.ExpectedAnnualReturnPercent,
            Amount = investment.Amount,
            Currency = investment.Currency,
            EveryNMonths = PhaseOneFinanceCalculator.NormalizeEveryNMonths(investment.EveryNMonths),
            DebitAccountId = accountId,
            StartDate = investment.StartDate ?? DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime),
            EndDate = investment.EndDate,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        }, ct);
    }

    public async Task UpdateRecurringInvestmentAsync(
        Guid id,
        RecurringInvestmentSetupDto investment,
        CancellationToken ct = default)
    {
        ValidateRecurringInvestment(investment);
        var userId = await GetRequiredUserIdAsync(ct);
        var item = (await _recurringInvestments.GetByUserIdAsync(userId, ct)).FirstOrDefault(i => i.Id == id)
            ?? throw new KeyNotFoundException($"Recurring investment {id} not found.");
        EnsureNotArchived(item.IsArchived, "Recurring investment");
        await EnsureRecurrenceShapeMutableAsync(
            RecurringPlanKind.RecurringInvestment,
            id,
            item.EveryNMonths != PhaseOneFinanceCalculator.NormalizeEveryNMonths(investment.EveryNMonths) ||
            (investment.StartDate.HasValue && item.StartDate != investment.StartDate) ||
            item.EndDate != investment.EndDate,
            ct);
        await ValidateRecurringLinksAsync(userId, investment.GoalId, investment.AssetId, ct);
        var accountId = await AccountAssignmentPolicy.ResolveRequiredAsync(
            _accounts,
            userId,
            investment.DebitAccountId,
            item.DebitAccountId,
            ct);

        item.Name = investment.Name.Trim();
        item.AssetClass = string.IsNullOrWhiteSpace(investment.AssetClass)
            ? "investment"
            : investment.AssetClass.Trim();
        item.InstrumentType = investment.InstrumentType;
        item.InstrumentName = NormalizeInstrumentName(investment.InstrumentName, investment.Name);
        item.AssetId = investment.AssetId;
        item.GoalId = investment.GoalId;
        item.ExpectedAnnualReturnPercent = investment.ExpectedAnnualReturnPercent;
        item.Amount = investment.Amount;
        item.Currency = investment.Currency;
        item.EveryNMonths = PhaseOneFinanceCalculator.NormalizeEveryNMonths(investment.EveryNMonths);
        item.DebitAccountId = accountId;
        item.StartDate = investment.StartDate ?? item.StartDate;
        item.EndDate = investment.EndDate;
        await _recurringInvestments.UpdateAsync(item, ct);
    }

    public async Task SetRecurringInvestmentActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var item = (await _recurringInvestments.GetByUserIdAsync(userId, ct)).FirstOrDefault(i => i.Id == id)
            ?? throw new KeyNotFoundException($"Recurring investment {id} not found.");
        EnsureCanSetActive(item.IsArchived, isActive, item.EndDate, "Recurring investment");

        item.IsActive = isActive;
        await _recurringInvestments.UpdateAsync(item, ct);
    }

    public async Task ArchiveRecurringInvestmentAsync(Guid id, CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var item = (await _recurringInvestments.GetByUserIdAsync(userId, ct)).FirstOrDefault(i => i.Id == id)
            ?? throw new KeyNotFoundException($"Recurring investment {id} not found.");
        item.IsActive = false;
        item.IsArchived = true;
        await _recurringInvestments.UpdateAsync(item, ct);
    }

    public async Task DeleteRecurringInvestmentAsync(Guid id, CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var exists = (await _recurringInvestments.GetByUserIdAsync(userId, ct)).Any(i => i.Id == id);
        if (!exists)
            throw new KeyNotFoundException($"Recurring investment {id} not found.");
        await EnsureNoOccurrenceSkipHistoryAsync(
            RecurringPlanKind.RecurringInvestment,
            id,
            "recurring investments",
            ct);
        if (_contributions is not null && await _contributions.AnyForInvestmentAsync(id, ct))
        {
            throw new InvalidOperationException(
                "Archive recurring investments that already have contribution history; their audit evidence cannot be deleted.");
        }
        await _recurringInvestments.DeleteAsync(id, ct);
    }

    public async Task AddRecurringSavingAsync(RecurringSavingSetupDto saving, CancellationToken ct = default)
    {
        ValidateRecurringSaving(saving);
        var userId = await GetRequiredUserIdAsync(ct);
        var accountId = await AccountAssignmentPolicy.ResolveRequiredAsync(
            _accounts,
            userId,
            saving.BankAccountId,
            null,
            ct);
        var destination = await _accounts.GetByIdAsync(accountId, ct)
            ?? throw new InvalidOperationException("The saving destination account is no longer available.");
        var sourceAccountId = await ResolveSavingSourceAccountAsync(
            userId,
            saving.SourceAccountId,
            null,
            destination,
            requireAssignment: true,
            ct);
        await ValidateRecurringLinksAsync(userId, saving.GoalId, null, ct);
        await _recurringSavings.AddAsync(new RecurringSaving
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Name = saving.Name.Trim(),
            Amount = saving.Amount,
            Currency = saving.Currency,
            EveryNMonths = PhaseOneFinanceCalculator.NormalizeEveryNMonths(saving.EveryNMonths),
            SourceAccountId = sourceAccountId,
            BankAccountId = accountId,
            InstrumentType = saving.InstrumentType,
            GoalId = saving.GoalId,
            ExpectedAnnualReturnPercent = saving.ExpectedAnnualReturnPercent,
            StartDate = saving.StartDate ?? DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime),
            EndDate = saving.EndDate,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        }, ct);
    }

    public async Task UpdateRecurringSavingAsync(
        Guid id,
        RecurringSavingSetupDto saving,
        CancellationToken ct = default)
    {
        ValidateRecurringSaving(saving);
        var userId = await GetRequiredUserIdAsync(ct);
        var item = (await _recurringSavings.GetByUserIdAsync(userId, ct)).FirstOrDefault(s => s.Id == id)
            ?? throw new KeyNotFoundException($"Recurring saving {id} not found.");
        EnsureNotArchived(item.IsArchived, "Recurring saving");
        await EnsureRecurrenceShapeMutableAsync(
            RecurringPlanKind.RecurringSaving,
            id,
            item.EveryNMonths != PhaseOneFinanceCalculator.NormalizeEveryNMonths(saving.EveryNMonths) ||
            (saving.StartDate.HasValue && item.StartDate != saving.StartDate) ||
            item.EndDate != saving.EndDate,
            ct);
        var accountId = await AccountAssignmentPolicy.ResolveRequiredAsync(
            _accounts,
            userId,
            saving.BankAccountId,
            item.BankAccountId,
            ct);
        var destination = await _accounts.GetByIdAsync(accountId, ct)
            ?? throw new InvalidOperationException("The saving destination account is no longer available.");
        var sourceAccountId = await ResolveSavingSourceAccountAsync(
            userId,
            saving.SourceAccountId,
            item.SourceAccountId,
            destination,
            requireAssignment: false,
            ct);
        await ValidateRecurringLinksAsync(userId, saving.GoalId, null, ct);

        item.Name = saving.Name.Trim();
        item.Amount = saving.Amount;
        item.Currency = saving.Currency;
        item.EveryNMonths = PhaseOneFinanceCalculator.NormalizeEveryNMonths(saving.EveryNMonths);
        item.SourceAccountId = sourceAccountId;
        item.BankAccountId = accountId;
        item.InstrumentType = saving.InstrumentType;
        item.GoalId = saving.GoalId;
        item.ExpectedAnnualReturnPercent = saving.ExpectedAnnualReturnPercent;
        item.StartDate = saving.StartDate ?? item.StartDate;
        item.EndDate = saving.EndDate;
        await _recurringSavings.UpdateAsync(item, ct);
    }

    public async Task SetRecurringSavingActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var item = (await _recurringSavings.GetByUserIdAsync(userId, ct)).FirstOrDefault(s => s.Id == id)
            ?? throw new KeyNotFoundException($"Recurring saving {id} not found.");
        EnsureCanSetActive(item.IsArchived, isActive, item.EndDate, "Recurring saving");

        item.IsActive = isActive;
        await _recurringSavings.UpdateAsync(item, ct);
    }

    public async Task ArchiveRecurringSavingAsync(Guid id, CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var item = (await _recurringSavings.GetByUserIdAsync(userId, ct)).FirstOrDefault(s => s.Id == id)
            ?? throw new KeyNotFoundException($"Recurring saving {id} not found.");
        item.IsActive = false;
        item.IsArchived = true;
        await _recurringSavings.UpdateAsync(item, ct);
    }

    public async Task DeleteRecurringSavingAsync(Guid id, CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var exists = (await _recurringSavings.GetByUserIdAsync(userId, ct)).Any(s => s.Id == id);
        if (!exists)
            throw new KeyNotFoundException($"Recurring saving {id} not found.");
        await EnsureNoOccurrenceSkipHistoryAsync(
            RecurringPlanKind.RecurringSaving,
            id,
            "recurring savings",
            ct);
        if (_contributions is not null && await _contributions.AnyForSavingAsync(id, ct))
        {
            throw new InvalidOperationException(
                "Archive recurring savings that already have contribution history; their audit evidence cannot be deleted.");
        }
        await _recurringSavings.DeleteAsync(id, ct);
    }

    public async Task SkipNextOccurrenceAsync(
        RecurringPlanKind kind,
        Guid scheduleId,
        string? reason = null,
        CancellationToken ct = default)
    {
        if (_occurrenceSkips is null)
            throw new InvalidOperationException("Recurring occurrence history is unavailable.");
        if (!Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(kind));

        var userId = await GetRequiredUserIdAsync(ct);
        var allSkips = await _occurrenceSkips.GetByUserIdAsync(userId, ct);
        var occurrenceDate = await GetNextOccurrenceForScheduleAsync(
            kind,
            scheduleId,
            userId,
            allSkips,
            ct) ?? throw new InvalidOperationException("This schedule has no occurrence available to skip.");
        var normalizedReason = string.IsNullOrWhiteSpace(reason) ? "Skipped by user" : reason.Trim();
        if (normalizedReason.Length > 200)
            throw new ArgumentException("Skip reason must be 200 characters or fewer.", nameof(reason));

        var occurrenceSkip = new RecurringOccurrenceSkip
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            OccurrenceDate = occurrenceDate,
            Reason = normalizedReason,
            SkippedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        };
        AssignSchedule(occurrenceSkip, kind, scheduleId);
        await _occurrenceSkips.AddAsync(occurrenceSkip, ct);
        await RefreshScheduleAlertAsync(kind, scheduleId, userId, ct);
    }

    public async Task UndoLatestSkippedOccurrenceAsync(
        RecurringPlanKind kind,
        Guid scheduleId,
        CancellationToken ct = default)
    {
        if (_occurrenceSkips is null)
            throw new InvalidOperationException("Recurring occurrence history is unavailable.");
        if (!Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(kind));

        var userId = await GetRequiredUserIdAsync(ct);
        var latest = GetScheduleSkips(
                await _occurrenceSkips.GetByUserIdAsync(userId, ct),
                kind,
                scheduleId)
            .OrderByDescending(item => item.SkippedAtUtc)
            .ThenByDescending(item => item.OccurrenceDate)
            .FirstOrDefault()
            ?? throw new InvalidOperationException("This schedule has no skipped occurrence to restore.");
        await _occurrenceSkips.DeleteAsync(latest.Id, ct);
        await RefreshScheduleAlertAsync(kind, scheduleId, userId, ct);
    }

    public async Task UpdateGoalAsync(Guid id, GoalSetupDto goal, CancellationToken ct = default)
    {
        ValidateGoal(goal);
        var existing = await _goals.GetProgressByIdAsync(id, ct);
        if (existing is null)
            throw new KeyNotFoundException($"Goal {id} not found.");
        await _goals.UpdateAsync(
            id,
            goal.Name,
            goal.TargetAmount,
            goal.TargetDate,
            existing.IconKey,
            goal.SavedAmount,
            ct);
    }

    public Task ArchiveGoalAsync(Guid id, CancellationToken ct = default)
        => _goals.ArchiveAsync(id, ct);

    public async Task<IReadOnlyList<ProjectionPointDto>> RunProjectionAsync(
        WhatIfScenarioDto? scenario = null,
        CancellationToken ct = default)
    {
        var summary = await _dashboard.GetSummaryAsync(ct);
        return summary.IsCurrencyComplete ? BuildProjection(summary, scenario) : [];
    }

    private static IReadOnlyList<ProjectionPointDto> BuildProjection(
        DashboardSummaryDto summary,
        WhatIfScenarioDto? scenario)
    {
        var domainScenario = scenario is null
            ? null
            : new WhatIfScenario
            {
                Name = scenario.Name,
                MonthlyIncomeChange = scenario.MonthlyIncomeChange,
                MonthlyExpenseChange = scenario.MonthlyExpenseChange,
                OneTimeExpense = scenario.OneTimeExpense,
                ExtraEmiPayment = scenario.ExtraEmiPayment,
                ExtraSavings = scenario.ExtraSavings,
                ProjectionMonths = scenario.ProjectionMonths,
            };

        return PhaseOneFinanceCalculator
            .ProjectNetWorth(summary.NetWorth, summary.MonthlyIncome, summary.MonthlyCommittedExpense, domainScenario)
            .Select((value, index) => new ProjectionPointDto(index + 1, value))
            .ToList();
    }

    private async Task<ValuationExchangeRateSnapshotDto> GetRateSnapshotAsync(Guid userId, CancellationToken ct)
    {
        if (_valuationExchangeRates is not null)
            return await _valuationExchangeRates.GetSnapshotAsync(userId, ct);

        var rates = (await _exchangeRates.GetByUserIdAsync(userId, ct))
            .Where(rate => rate.IsActive && rate.RateToInr > 0m)
            .GroupBy(rate => rate.Currency)
            .ToImmutableDictionary(group => group.Key, group => group.First().RateToInr)
            .SetItem(Currency.INR, 1m);
        return new ValuationExchangeRateSnapshotDto(rates, ValuationExchangeRateProvenanceDto.Manual);
    }

    private async Task<Guid> GetRequiredUserIdAsync(CancellationToken ct)
        => await _currentUser.GetUserIdAsync(ct)
            ?? throw new InvalidOperationException("No local profile found.");

    private static void ValidateLoanEmi(LoanEmiSetupDto emi, LoanEmi? existing = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(emi.Name);
        ArgumentOutOfRangeException.ThrowIfNegative(emi.OutstandingAmount);
        if (emi.OutstandingAmount == 0m && existing?.OutstandingAmount != emi.OutstandingAmount)
            throw new InvalidOperationException("Record explicit positive outstanding principal, or settle an existing loan with a servicing action.");
        ArgumentOutOfRangeException.ThrowIfNegative(emi.EmiAmount);
        if (emi.EmiAmount == 0m && existing?.EmiAmount != emi.EmiAmount)
            throw new InvalidOperationException("EMI amount must be greater than zero.");
        ArgumentOutOfRangeException.ThrowIfNegative(emi.RemainingMonths);
        if (emi.RemainingMonths == 0 && existing?.RemainingMonths != emi.RemainingMonths)
            throw new InvalidOperationException("Remaining months must be greater than zero.");
        if (emi.RemainingMonths > 1200)
            throw new ArgumentOutOfRangeException(nameof(emi), "Remaining months cannot exceed 1200.");
        if (emi.DueDayOfMonth is < 1 or > 31)
            throw new ArgumentOutOfRangeException(nameof(emi), "Due day must be between 1 and 31.");
        if (emi.AnnualInterestRate is < 0m or > 100m)
            throw new ArgumentOutOfRangeException(nameof(emi), "Annual interest rate must be between 0 and 100 percent.");
        if (emi.Currency.HasValue && !Enum.IsDefined(emi.Currency.Value))
            throw new ArgumentOutOfRangeException(nameof(emi), "Select a supported currency.");
        ValidateDateRange(emi.StartDate, emi.EndDate, nameof(emi));
    }

    private static void ValidateIncomeSource(IncomeSourceSetupDto income)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(income.Name);
        IncomeAmountPolicy.Validate(income.Amount, income.GrossAmount, income.TaxWithheldAmount);
        if (!Enum.IsDefined(income.Frequency))
            throw new ArgumentOutOfRangeException(nameof(income), "Select a supported income frequency.");
        if (income.ExpectedDayOfMonth is < 1 or > 31)
            throw new ArgumentOutOfRangeException(nameof(income), "Expected day must be between 1 and 31.");
        if (income.EveryNMonths is <= 0 && income.Frequency is not Frequency.OneTime)
            throw new ArgumentOutOfRangeException(nameof(income), "Recurring month interval must be positive.");
        if (income.Frequency == Frequency.OneTime && income.EveryNMonths is not null and not 0)
            throw new ArgumentOutOfRangeException(nameof(income), "A one-time income cannot have a recurrence interval.");
        ValidateDateRange(income.StartDate, income.EndDate, nameof(income));
    }

    private void ValidateSubscription(SubscriptionSetupDto subscription, bool preservesBillingAnchor = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subscription.Name);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(subscription.Amount);
        if (!Enum.IsDefined(subscription.BillingFrequency) || subscription.BillingFrequency == Frequency.OneTime)
            throw new ArgumentOutOfRangeException(nameof(subscription), "Select a recurring billing frequency.");
        if (subscription.Currency.HasValue && !Enum.IsDefined(subscription.Currency.Value))
            throw new ArgumentOutOfRangeException(nameof(subscription), "Select a supported currency.");
        if (subscription.EveryNMonths is <= 0)
            throw new ArgumentOutOfRangeException(nameof(subscription), "Recurring month interval must be positive.");
        ValidateDateRange(subscription.StartDate, subscription.EndDate, nameof(subscription));
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        if (!preservesBillingAnchor && subscription.NextBillingDate < today)
            throw new InvalidOperationException("Next billing date cannot be in the past.");
        if (subscription.StartDate is { } startDate && subscription.NextBillingDate < startDate)
            throw new InvalidOperationException("Next billing date cannot be before the subscription start date.");
        if (subscription.EndDate is { } endDate && subscription.NextBillingDate > endDate)
            throw new InvalidOperationException("Next billing date cannot be after the subscription end date.");
        if (subscription.TrialEndDate is { } trialEndDate)
        {
            if (subscription.StartDate is { } trialStartDate && trialEndDate < trialStartDate)
                throw new InvalidOperationException("Trial end date cannot be before the subscription start date.");
            if (trialEndDate > subscription.NextBillingDate)
                throw new InvalidOperationException("Trial end date cannot be after the next billing date.");
        }
        if (subscription.PriceChangeReason?.Length > SubscriptionEvidenceFactory.MaximumNoteLength)
            throw new ArgumentOutOfRangeException(nameof(subscription), "Price-change reason cannot exceed 300 characters.");
    }

    private static void ValidatePriceChangeEvidence(SubscriptionSetupDto subscription, DateOnly today)
    {
        if (subscription.PriceChangeEffectiveDate is not { } priceEffectiveDate)
            return;
        if (priceEffectiveDate > today)
            throw new InvalidOperationException("A current price change cannot be future-dated.");
        if (subscription.StartDate is { } priceStartDate && priceEffectiveDate < priceStartDate)
            throw new InvalidOperationException("Price change date cannot be before the subscription start date.");
    }

    private static void ValidateRecurringExpense(RecurringExpenseSetupDto expense)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expense.Name);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(expense.Amount);
        if (!Enum.IsDefined(expense.Frequency) || expense.Frequency == Frequency.OneTime)
            throw new ArgumentOutOfRangeException(nameof(expense), "Select a recurring expense frequency.");
        if (expense.Currency.HasValue && !Enum.IsDefined(expense.Currency.Value))
            throw new ArgumentOutOfRangeException(nameof(expense), "Select a supported currency.");
        if (expense.EveryNMonths is <= 0)
            throw new ArgumentOutOfRangeException(nameof(expense), "Recurring month interval must be positive.");
        if (expense.DueDayOfMonth is < 1 or > 31)
            throw new ArgumentOutOfRangeException(nameof(expense), "Due day must be between 1 and 31.");
        ValidateDateRange(expense.StartDate, expense.EndDate, nameof(expense));
    }

    private static void ValidateRecurringInvestment(RecurringInvestmentSetupDto investment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(investment.Name);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(investment.Amount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(investment.EveryNMonths);
        if (!Enum.IsDefined(investment.Currency))
            throw new ArgumentOutOfRangeException(nameof(investment), "Select a supported currency.");
        if (!Enum.IsDefined(investment.InstrumentType))
            throw new ArgumentOutOfRangeException(nameof(investment), "Select a supported investment instrument.");
        ValidateExpectedReturn(investment.ExpectedAnnualReturnPercent, nameof(investment));
        ValidateDateRange(investment.StartDate, investment.EndDate, nameof(investment));
    }

    private static void ValidateRecurringSaving(RecurringSavingSetupDto saving)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(saving.Name);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(saving.Amount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(saving.EveryNMonths);
        if (!Enum.IsDefined(saving.Currency))
            throw new ArgumentOutOfRangeException(nameof(saving), "Select a supported currency.");
        if (!Enum.IsDefined(saving.InstrumentType))
            throw new ArgumentOutOfRangeException(nameof(saving), "Select a supported saving instrument.");
        ValidateExpectedReturn(saving.ExpectedAnnualReturnPercent, nameof(saving));
        ValidateDateRange(saving.StartDate, saving.EndDate, nameof(saving));
    }

    private async Task ValidateRecurringLinksAsync(
        Guid userId,
        Guid? goalId,
        Guid? assetId,
        CancellationToken ct)
    {
        if (goalId.HasValue)
        {
            var goal = await _goalRepository.GetByIdAsync(goalId.Value, ct);
            if (goal is null || goal.UserId != userId || goal.IsArchived)
                throw new InvalidOperationException("Select an active goal owned by the current local profile.");
        }

        if (assetId.HasValue)
        {
            if (_balanceSheet is null)
                throw new InvalidOperationException("The balance-sheet link service is unavailable.");
            var asset = await _balanceSheet.GetAssetByIdAsync(userId, assetId.Value, ct);
            if (asset is null || asset.IsArchived ||
                asset.Category is not (AssetCategory.Investment or AssetCategory.Retirement))
            {
                throw new InvalidOperationException(
                    "Select an active investment or retirement asset owned by the current local profile.");
            }
        }
    }

    private async Task<Guid?> ResolveSavingSourceAccountAsync(
        Guid userId,
        Guid? requestedAccountId,
        Guid? existingAccountId,
        Account destination,
        bool requireAssignment,
        CancellationToken ct)
    {
        var candidateId = requestedAccountId ?? existingAccountId;
        if (candidateId.HasValue)
        {
            var candidate = await _accounts.GetByIdAsync(candidateId.Value, ct);
            if (candidate is not null && candidate.UserId == userId && !candidate.IsArchived &&
                candidate.Id != destination.Id && candidate.Currency == destination.Currency)
            {
                return candidate.Id;
            }

            if (requestedAccountId.HasValue)
            {
                throw new InvalidOperationException(
                    "Select a different active source account with the same currency as the saving destination.");
            }
        }

        if (!requireAssignment)
            return null;

        var fallback = (await _accounts.GetActiveByUserIdAsync(userId, ct))
            .FirstOrDefault(account => account.Id != destination.Id && account.Currency == destination.Currency);
        return fallback?.Id
            ?? throw new InvalidOperationException(
                "Create or select a different active source account in the saving destination currency.");
    }

    private static RecurringContributionStatusDto BuildContributionStatus(
        DateOnly anchor,
        int everyNMonths,
        DateOnly? endDate,
        IEnumerable<RecurringContribution> contributions,
        IEnumerable<DateOnly>? skippedOccurrences = null)
    {
        var rows = contributions.ToList();
        var recordedDates = rows.Select(contribution => contribution.OccurrenceDate).ToHashSet();
        if (skippedOccurrences is not null)
            recordedDates.UnionWith(skippedOccurrences);
        return new RecurringContributionStatusDto(
            rows.Count,
            rows.Sum(contribution => contribution.Amount),
            rows.Count == 0 ? null : rows.Max(contribution => contribution.OccurrenceDate),
            RecurringContributionScheduleCalculator.GetNextOutstanding(
                anchor,
                everyNMonths,
                endDate,
                recordedDates),
            rows.Select(contribution => contribution.OccurrenceDate)
                .Distinct()
                .OrderBy(date => date)
                .ToList());
    }

    private static SubscriptionPriceChangeDto ToDto(SubscriptionPriceChange item)
        => new(
            item.Id,
            item.PreviousAmount,
            item.PreviousCurrency,
            item.NewAmount,
            item.NewCurrency,
            item.EffectiveDate,
            item.Reason,
            item.IsInitial,
            item.RecordedAtUtc);

    private static SubscriptionLifecycleEventDto ToDto(SubscriptionLifecycleEvent item)
        => new(
            item.Id,
            item.EventType,
            item.EffectiveDate,
            item.Note,
            item.RecordedAtUtc);

    private static SubscriptionRenewalDto ToDto(SubscriptionRenewal item)
        => new(
            item.Id,
            item.TransactionId,
            item.SubscriptionId,
            item.OccurrenceDate,
            item.Amount,
            item.Currency,
            item.RecordedAtUtc);

    private static LoanEmiServicingEventDto ToDto(LoanEmiServicingEvent item)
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

    private static LoanAmortizationSummaryDto? BuildAmortizationSummary(
        LoanEmi loan,
        DateOnly? nextDue)
    {
        if (!nextDue.HasValue || loan.ClosureDate.HasValue || loan.OutstandingAmount <= 0m ||
            loan.RemainingMonths <= 0 || loan.EmiAmount <= 0m)
        {
            return null;
        }

        try
        {
            var schedule = LoanAmortizationCalculator.BuildSchedule(
                loan.OutstandingAmount,
                loan.AnnualInterestRate,
                loan.EmiAmount,
                loan.RemainingMonths,
                nextDue.Value,
                loan.DueDayOfMonth);
            return new LoanAmortizationSummaryDto(
                schedule.Rows.Count,
                schedule.TotalInterest,
                schedule.RemainingBalance,
                schedule.IsFullyAmortized,
                schedule.IsFullyAmortized ? schedule.Rows.LastOrDefault()?.DueDate : null,
                schedule.IsFullyAmortized ? null : "A balance remains after the configured tenure.");
        }
        catch (InvalidOperationException exception)
        {
            return new LoanAmortizationSummaryDto(
                0,
                0m,
                loan.OutstandingAmount,
                false,
                null,
                exception.Message);
        }
    }

    private Task<IReadOnlyList<RecurringOccurrenceSkip>> GetOccurrenceSkipsAsync(
        Guid userId,
        CancellationToken ct)
        => _occurrenceSkips is null
            ? Task.FromResult<IReadOnlyList<RecurringOccurrenceSkip>>([])
            : _occurrenceSkips.GetByUserIdAsync(userId, ct);

    private Task<IReadOnlyList<SubscriptionRenewal>> GetSubscriptionRenewalsAsync(
        Guid userId,
        CancellationToken ct)
        => _subscriptionRenewals is null
            ? Task.FromResult<IReadOnlyList<SubscriptionRenewal>>([])
            : _subscriptionRenewals.GetByUserIdAsync(userId, ct);

    private Task<IReadOnlyList<LoanEmiServicingEvent>> GetLoanEmiEventsAsync(
        Guid userId,
        CancellationToken ct)
        => _loanEmiEvents is null
            ? Task.FromResult<IReadOnlyList<LoanEmiServicingEvent>>([])
            : _loanEmiEvents.GetByUserIdAsync(userId, ct);

    private static DateOnly? GetNextSubscriptionOccurrence(
        Subscription subscription,
        IReadOnlySet<DateOnly> resolvedOccurrences)
        => RecurrenceCalculator.GetNextOutstandingOccurrence(
            subscription.NextBillingDate,
            subscription.BillingFrequency,
            resolvedOccurrences,
            PhaseOneFinanceCalculator.EffectiveEveryNMonths(
                subscription.EveryNMonths,
                subscription.BillingFrequency),
            subscription.NextBillingDate.Day,
            SubscriptionLifecycleCalculator.GetLastBillableDate(
                subscription.EndDate,
                subscription.CancellationEffectiveDate));

    private static IReadOnlyList<RecurringOccurrenceSkip> GetScheduleSkips(
        IEnumerable<RecurringOccurrenceSkip> occurrenceSkips,
        RecurringPlanKind kind,
        Guid scheduleId)
        => occurrenceSkips.Where(item => GetScheduleId(item, kind) == scheduleId).ToList();

    private static RecurringOccurrenceSkipStatusDto BuildSkipStatus(
        IReadOnlyCollection<RecurringOccurrenceSkip> occurrenceSkips)
        => new(
            occurrenceSkips.Count,
            occurrenceSkips.Count == 0
                ? null
                : occurrenceSkips.Max(item => item.OccurrenceDate),
            occurrenceSkips
                .Select(item => item.OccurrenceDate)
                .Distinct()
                .OrderBy(date => date)
                .ToList());

    private static Guid? GetScheduleId(RecurringOccurrenceSkip item, RecurringPlanKind kind)
        => kind switch
        {
            RecurringPlanKind.LoanEmi => item.LoanEmiId,
            RecurringPlanKind.Subscription => item.SubscriptionId,
            RecurringPlanKind.RecurringExpense => item.RecurringExpenseId,
            RecurringPlanKind.RecurringInvestment => item.RecurringInvestmentId,
            RecurringPlanKind.RecurringSaving => item.RecurringSavingId,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

    private async Task<DateOnly?> GetNextOccurrenceForScheduleAsync(
        RecurringPlanKind kind,
        Guid scheduleId,
        Guid userId,
        IReadOnlyList<RecurringOccurrenceSkip> allSkips,
        CancellationToken ct)
    {
        var skippedDates = GetScheduleSkips(allSkips, kind, scheduleId)
            .Select(item => item.OccurrenceDate)
            .ToHashSet();
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        switch (kind)
        {
            case RecurringPlanKind.LoanEmi:
                {
                    var item = (await _loanEmis.GetByUserIdAsync(userId, ct)).FirstOrDefault(row => row.Id == scheduleId)
                        ?? throw new KeyNotFoundException($"EMI {scheduleId} not found.");
                    EnsureSkippable(item.IsActive, item.IsArchived, "EMI");
                    if (item.ClosureDate.HasValue)
                        throw new InvalidOperationException("The loan is closed.");
                    if (item.OutstandingAmount <= 0m || item.RemainingMonths <= 0 || item.EmiAmount <= 0m)
                        return null;
                    skippedDates.UnionWith((await GetLoanEmiEventsAsync(userId, ct))
                        .Where(servicingEvent => servicingEvent.LoanEmiId == scheduleId &&
                            servicingEvent.EventType == LoanEmiEventType.ScheduledPayment)
                        .Select(servicingEvent => servicingEvent.EffectiveDate));
                    return RecurrenceCalculator.GetNextOutstandingOccurrence(
                        item.StartDate,
                        Frequency.Monthly,
                        skippedDates,
                        1,
                        item.DueDayOfMonth,
                        item.EndDate);
                }
            case RecurringPlanKind.Subscription:
                {
                    var item = (await _subscriptions.GetByUserIdAsync(userId, ct)).FirstOrDefault(row => row.Id == scheduleId)
                        ?? throw new KeyNotFoundException($"Subscription {scheduleId} not found.");
                    EnsureSkippable(item.IsActive, item.IsArchived, "Subscription");
                    skippedDates.UnionWith((await GetSubscriptionRenewalsAsync(userId, ct))
                        .Where(renewal => renewal.SubscriptionId == scheduleId)
                        .Select(renewal => renewal.OccurrenceDate));
                    return GetNextSubscriptionOccurrence(item, skippedDates);
                }
            case RecurringPlanKind.RecurringExpense:
                {
                    var item = (await _recurringExpenses.GetByUserIdAsync(userId, ct)).FirstOrDefault(row => row.Id == scheduleId)
                        ?? throw new KeyNotFoundException($"Recurring expense {scheduleId} not found.");
                    EnsureSkippable(item.IsActive, item.IsArchived, "Recurring expense");
                    return RecurrenceCalculator.GetNextUnskippedOccurrence(
                        item.StartDate,
                        today,
                        item.Frequency,
                        skippedDates,
                        PhaseOneFinanceCalculator.EffectiveEveryNMonths(item.EveryNMonths, item.Frequency),
                        item.DueDayOfMonth,
                        item.EndDate);
                }
            case RecurringPlanKind.RecurringInvestment:
                {
                    var item = (await _recurringInvestments.GetByUserIdAsync(userId, ct)).FirstOrDefault(row => row.Id == scheduleId)
                        ?? throw new KeyNotFoundException($"Recurring investment {scheduleId} not found.");
                    EnsureSkippable(item.IsActive, item.IsArchived, "Recurring investment");
                    if (_contributions is not null)
                    {
                        skippedDates.UnionWith((await _contributions.GetByUserIdAsync(userId, ct))
                            .Where(row => row.RecurringInvestmentId == scheduleId)
                            .Select(row => row.OccurrenceDate));
                    }
                    return RecurringContributionScheduleCalculator.GetNextOutstanding(
                        item.StartDate ?? DateOnly.FromDateTime(item.CreatedAtUtc),
                        item.EveryNMonths,
                        item.EndDate,
                        skippedDates);
                }
            case RecurringPlanKind.RecurringSaving:
                {
                    var item = (await _recurringSavings.GetByUserIdAsync(userId, ct)).FirstOrDefault(row => row.Id == scheduleId)
                        ?? throw new KeyNotFoundException($"Recurring saving {scheduleId} not found.");
                    EnsureSkippable(item.IsActive, item.IsArchived, "Recurring saving");
                    if (_contributions is not null)
                    {
                        skippedDates.UnionWith((await _contributions.GetByUserIdAsync(userId, ct))
                            .Where(row => row.RecurringSavingId == scheduleId)
                            .Select(row => row.OccurrenceDate));
                    }
                    return RecurringContributionScheduleCalculator.GetNextOutstanding(
                        item.StartDate ?? DateOnly.FromDateTime(item.CreatedAtUtc),
                        item.EveryNMonths,
                        item.EndDate,
                        skippedDates);
                }
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    private static void AssignSchedule(
        RecurringOccurrenceSkip occurrenceSkip,
        RecurringPlanKind kind,
        Guid scheduleId)
    {
        switch (kind)
        {
            case RecurringPlanKind.LoanEmi:
                occurrenceSkip.LoanEmiId = scheduleId;
                break;
            case RecurringPlanKind.Subscription:
                occurrenceSkip.SubscriptionId = scheduleId;
                break;
            case RecurringPlanKind.RecurringExpense:
                occurrenceSkip.RecurringExpenseId = scheduleId;
                break;
            case RecurringPlanKind.RecurringInvestment:
                occurrenceSkip.RecurringInvestmentId = scheduleId;
                break;
            case RecurringPlanKind.RecurringSaving:
                occurrenceSkip.RecurringSavingId = scheduleId;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    private async Task RefreshScheduleAlertAsync(
        RecurringPlanKind kind,
        Guid scheduleId,
        Guid userId,
        CancellationToken ct)
    {
        if (kind == RecurringPlanKind.LoanEmi)
        {
            var item = (await _loanEmis.GetByUserIdAsync(userId, ct)).First(row => row.Id == scheduleId);
            await UpdateLoanAlertAsync(userId, item, ct, restoreDismissed: true);
        }
        else if (kind == RecurringPlanKind.Subscription)
        {
            var item = (await _subscriptions.GetByUserIdAsync(userId, ct)).First(row => row.Id == scheduleId);
            await UpdateSubscriptionAlertAsync(userId, item, ct, restoreDismissed: true);
        }
    }

    private static void EnsureSkippable(bool isActive, bool isArchived, string itemType)
    {
        EnsureNotArchived(isArchived, itemType);
        if (!isActive)
            throw new InvalidOperationException($"Resume the {itemType.ToLowerInvariant()} before skipping an occurrence.");
    }

    private async Task EnsureNoOccurrenceSkipHistoryAsync(
        RecurringPlanKind kind,
        Guid scheduleId,
        string itemType,
        CancellationToken ct)
    {
        if (_occurrenceSkips is not null &&
            await _occurrenceSkips.AnyForScheduleAsync(kind, scheduleId, ct))
        {
            throw new InvalidOperationException(
                $"Archive {itemType} that have skipped-occurrence history; their audit evidence cannot be deleted.");
        }
    }

    private async Task EnsureRecurrenceShapeMutableAsync(
        RecurringPlanKind kind,
        Guid scheduleId,
        bool recurrenceShapeChanged,
        CancellationToken ct)
    {
        if (recurrenceShapeChanged && _occurrenceSkips is not null &&
            await _occurrenceSkips.AnyForScheduleAsync(kind, scheduleId, ct))
        {
            throw new InvalidOperationException(
                "Restore skipped occurrences before changing this schedule's cadence or date range.");
        }
    }

    private static ContributionProjectionDto BuildContributionProjection(
        decimal amount,
        int everyNMonths,
        decimal? expectedAnnualReturnPercent,
        DateOnly? startDate,
        DateOnly? endDate)
    {
        var horizonMonths = RecurringContributionProjectionCalculator.DefaultHorizonMonths;
        if (startDate.HasValue && endDate.HasValue)
        {
            var configuredMonths = ((endDate.Value.Year - startDate.Value.Year) * 12) +
                endDate.Value.Month - startDate.Value.Month + 1;
            horizonMonths = Math.Clamp(configuredMonths, 1, horizonMonths);
        }

        var result = RecurringContributionProjectionCalculator.Project(
            amount,
            everyNMonths,
            expectedAnnualReturnPercent,
            horizonMonths);
        return new ContributionProjectionDto(
            result.PlannedContributions,
            result.ProjectedValue,
            result.HorizonMonths,
            result.MethodVersion);
    }

    private static string NormalizeInstrumentName(string? instrumentName, string scheduleName)
    {
        var value = string.IsNullOrWhiteSpace(instrumentName) ? scheduleName.Trim() : instrumentName.Trim();
        if (value.Length > 100)
            throw new ArgumentException("Instrument name must be 100 characters or fewer.", nameof(instrumentName));
        return value;
    }

    private static void ValidateExpectedReturn(decimal? expectedReturn, string parameterName)
    {
        if (expectedReturn is < 0m or > 100m)
            throw new ArgumentOutOfRangeException(parameterName, "Expected annual return must be between 0 and 100 percent.");
    }

    private static void ValidateDateRange(DateOnly? startDate, DateOnly? endDate, string parameterName)
    {
        if (startDate is not null && endDate is not null && endDate < startDate)
            throw new ArgumentException("End date cannot be before start date.", parameterName);
    }

    private static void ValidateGoal(GoalSetupDto goal)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(goal.Name);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(goal.TargetAmount);
        ArgumentOutOfRangeException.ThrowIfNegative(goal.SavedAmount);
    }

    private async Task UpdateLoanAlertAsync(
        Guid userId,
        LoanEmi item,
        CancellationToken ct,
        bool restoreDismissed = false)
    {
        if (!item.IsActive || item.IsArchived || item.ClosureDate.HasValue ||
            item.OutstandingAmount <= 0m || item.RemainingMonths <= 0 || item.EmiAmount <= 0m)
        {
            await _alerts.DismissByRelatedEntityAsync(userId, AlertType.EmiDue, item.Id, ct);
            return;
        }

        var alert = await _alerts.GetByRelatedEntityAsync(userId, AlertType.EmiDue, item.Id, ct);
        var isNew = alert is null;
        if (alert is null)
        {
            alert = new FinancialAlert
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                AlertType = AlertType.EmiDue,
                RelatedEntityId = item.Id,
                CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
            };
        }

        var resolvedOccurrences = GetScheduleSkips(
                await GetOccurrenceSkipsAsync(userId, ct),
                RecurringPlanKind.LoanEmi,
                item.Id)
            .Select(row => row.OccurrenceDate)
            .ToHashSet();
        resolvedOccurrences.UnionWith((await GetLoanEmiEventsAsync(userId, ct))
            .Where(servicingEvent => servicingEvent.LoanEmiId == item.Id &&
                servicingEvent.EventType == LoanEmiEventType.ScheduledPayment)
            .Select(servicingEvent => servicingEvent.EffectiveDate));
        alert.Severity = AlertSeverity.Warning;
        alert.Title = $"{item.Name} EMI due";
        alert.DueDate = item.ClosureDate.HasValue || item.RemainingMonths <= 0 || item.OutstandingAmount <= 0m
            ? null
            : RecurrenceCalculator.GetNextOutstandingOccurrence(
                item.StartDate,
                Frequency.Monthly,
                resolvedOccurrences,
                1,
                item.DueDayOfMonth,
                item.EndDate);
        alert.Message = alert.DueDate.HasValue
            ? $"EMI {item.EmiAmount:N0} is due on {alert.DueDate:dd MMM yyyy}."
            : "No future EMI remains in the configured date range.";
        alert.IsRead = false;
        if (restoreDismissed)
            alert.IsDismissed = false;
        if (isNew)
            await _alerts.AddAsync(alert, ct);
        else
            await _alerts.UpdateAsync(alert, ct);
    }

    private async Task UpdateSubscriptionAlertAsync(
        Guid userId,
        Subscription item,
        CancellationToken ct,
        bool restoreDismissed = false)
    {
        if (!item.IsActive)
        {
            await _alerts.DismissByRelatedEntityAsync(userId, AlertType.SubscriptionDue, item.Id, ct);
            return;
        }

        var alert = await _alerts.GetByRelatedEntityAsync(userId, AlertType.SubscriptionDue, item.Id, ct);
        var isNew = alert is null;
        if (alert is null)
        {
            alert = new FinancialAlert
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                AlertType = AlertType.SubscriptionDue,
                RelatedEntityId = item.Id,
                CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
            };
        }

        alert.Severity = item.IsEssential ? AlertSeverity.Info : AlertSeverity.Warning;
        alert.Title = $"{item.Name} renews soon";
        var resolvedOccurrences = GetScheduleSkips(
                await GetOccurrenceSkipsAsync(userId, ct),
                RecurringPlanKind.Subscription,
                item.Id)
            .Select(row => row.OccurrenceDate)
            .ToHashSet();
        resolvedOccurrences.UnionWith((await GetSubscriptionRenewalsAsync(userId, ct))
            .Where(renewal => renewal.SubscriptionId == item.Id)
            .Select(renewal => renewal.OccurrenceDate));
        var nextOccurrence = GetNextSubscriptionOccurrence(item, resolvedOccurrences);
        alert.Message = nextOccurrence is null
            ? $"{item.Category} subscription has no future renewal in its configured date range."
            : $"{item.Category} subscription renewal is {item.Amount:N0} on {nextOccurrence:dd MMM yyyy}.";
        alert.DueDate = nextOccurrence;
        alert.IsRead = false;
        if (restoreDismissed)
            alert.IsDismissed = false;
        if (isNew)
            await _alerts.AddAsync(alert, ct);
        else
            await _alerts.UpdateAsync(alert, ct);
    }

    private void EnsureCanSetActive(
        bool isArchived,
        bool isActive,
        DateOnly? endDate,
        string itemType)
    {
        EnsureNotArchived(isArchived, itemType);
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        if (isActive && endDate is not null && endDate < today)
            throw new InvalidOperationException($"{itemType} ended on {endDate:yyyy-MM-dd} and cannot be resumed.");
    }

    private static void EnsureNotArchived(bool isArchived, string itemType)
    {
        if (isArchived)
            throw new InvalidOperationException($"Archived {itemType.ToLowerInvariant()} records cannot be changed.");
    }

    private static int ClampDay(int day) => Math.Clamp(day, 1, 31);

    private static int? ClampOptionalDay(int? day) => day is null ? null : ClampDay(day.Value);
}
