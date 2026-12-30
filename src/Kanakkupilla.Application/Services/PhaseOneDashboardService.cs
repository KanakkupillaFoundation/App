using System.Collections.Immutable;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Application.Services;

public sealed class PhaseOneDashboardService : IPhaseOneDashboardService
{
    private readonly ICurrentUserProvider _currentUser;
    private readonly IAccountRepository _accounts;
    private readonly IIncomeSourceRepository _incomeSources;
    private readonly ILoanEmiRepository _loanEmis;
    private readonly ISubscriptionRepository _subscriptions;
    private readonly IRecurringExpenseRepository _recurringExpenses;
    private readonly IRecurringInvestmentRepository _recurringInvestments;
    private readonly IRecurringSavingRepository _recurringSavings;
    private readonly IExchangeRateRepository _exchangeRates;
    private readonly IFinancialAlertRepository _alerts;
    private readonly IGoalRepository _goals;
    private readonly IBalanceSheetService _balanceSheet;
    private readonly TimeProvider _timeProvider;
    private readonly IRecurringOccurrenceSkipRepository? _occurrenceSkips;
    private readonly IValuationExchangeRateSource? _valuationExchangeRates;

    public PhaseOneDashboardService(
        ICurrentUserProvider currentUser,
        IAccountRepository accounts,
        IIncomeSourceRepository incomeSources,
        ILoanEmiRepository loanEmis,
        ISubscriptionRepository subscriptions,
        IRecurringExpenseRepository recurringExpenses,
        IRecurringInvestmentRepository recurringInvestments,
        IRecurringSavingRepository recurringSavings,
        IExchangeRateRepository exchangeRates,
        IFinancialAlertRepository alerts,
        IGoalRepository goals,
        IBalanceSheetService balanceSheet,
        TimeProvider timeProvider,
        IRecurringOccurrenceSkipRepository? occurrenceSkips = null,
        IValuationExchangeRateSource? valuationExchangeRates = null)
    {
        _currentUser = currentUser;
        _accounts = accounts;
        _incomeSources = incomeSources;
        _loanEmis = loanEmis;
        _subscriptions = subscriptions;
        _recurringExpenses = recurringExpenses;
        _recurringInvestments = recurringInvestments;
        _recurringSavings = recurringSavings;
        _exchangeRates = exchangeRates;
        _alerts = alerts;
        _goals = goals;
        _balanceSheet = balanceSheet;
        _timeProvider = timeProvider;
        _occurrenceSkips = occurrenceSkips;
        _valuationExchangeRates = valuationExchangeRates;
    }

    public async Task<DashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default)
    {
        var currentUser = await _currentUser.GetSnapshotAsync(ct);
        if (currentUser.UserId is not { } userId)
        {
            var emptySetupStatus = new PhaseOneSetupStatusDto(false, false, 0, 0, 0, 0, 0, 0);
            return new DashboardSummaryDto(
                currentUser.PreferredCurrency, 0m, 0m, 0m, 0m, 0, 0, 0, 0m, 0, 0m, [], emptySetupStatus,
                SelectedMonth: GetSelectedMonth(),
                OutflowBreakdown: [],
                YearlyProjection: [],
                AccountFundingRows: [],
                BalanceSheet: BalanceSheetSnapshotDto.Empty(currentUser.PreferredCurrency));
        }

        var rateSnapshot = await GetRateSnapshotAsync(userId, ct);
        var accounts = await _accounts.GetActiveByUserIdAsync(userId, ct);
        var liquidAccounts = accounts.Where(account =>
            AccountWorkspacePolicy.GetReportRole(account.AccountType) == AccountReportRole.LiquidAsset).ToList();
        var liquidBalances = await _accounts.GetCurrentBalancesAsync(liquidAccounts.Select(account => account.Id), ct);
        var balanceSheet = await _balanceSheet.GetSnapshotAsync(ct);
        var netWorth = balanceSheet.NetWorth;
        var incomes = await _incomeSources.GetByUserIdAsync(userId, ct);
        var emis = await _loanEmis.GetByUserIdAsync(userId, ct);
        var subscriptions = await _subscriptions.GetByUserIdAsync(userId, ct);
        var recurring = await _recurringExpenses.GetByUserIdAsync(userId, ct);
        var investments = await _recurringInvestments.GetByUserIdAsync(userId, ct);
        var savings = await _recurringSavings.GetByUserIdAsync(userId, ct);
        var goals = await _goals.GetByUserIdAsync(userId, ct);
        var alerts = await _alerts.GetActiveByUserIdAsync(userId, ct);
        IReadOnlyList<RecurringOccurrenceSkip> skippedOccurrences = _occurrenceSkips is null
            ? []
            : await _occurrenceSkips.GetByUserIdAsync(userId, ct);

        var setupStatus = new PhaseOneSetupStatusDto(
            true,
            currentUser.HasCompletedSetup,
            incomes.Count(i => i.IsActive),
            accounts.Count,
            emis.Count(e => e.IsActive && !e.IsArchived),
            subscriptions.Count(s => s.IsActive && !s.IsArchived),
            recurring.Count(e => e.IsActive && !e.IsArchived),
            goals.Count(g => !g.IsArchived),
            currentUser.HasCompletedSetup ? SetupState.Completed : SetupState.InProgress);

        var selectedMonth = GetSelectedMonth();
        var rateMap = rateSnapshot.RatesToInr;
        var preferredCurrency = currentUser.PreferredCurrency;
        var activeIncomes = incomes
            .Where(i => i.IsActive && PhaseOneFinanceCalculator.IsActiveForSelectedMonth(i.StartDate, i.EndDate, selectedMonth))
            .ToList();
        var trackedDebt = emis.Where(e => !e.IsArchived && e.OutstandingAmount > 0m).ToList();
        var activeEmis = trackedDebt.Where(e => e.IsActive && e.ClosureDate is null && e.RemainingMonths > 0).ToList();
        var activeSubscriptions = subscriptions.Where(s => s.IsActive && !s.IsArchived).ToList();
        var selectedSubscriptions = activeSubscriptions
            .Where(s => PhaseOneFinanceCalculator.IsActiveForSelectedMonth(s.StartDate, s.EndDate, selectedMonth))
            .ToList();
        var activeRecurring = recurring
            .Where(e => e.IsActive && !e.IsArchived && PhaseOneFinanceCalculator.IsActiveForSelectedMonth(e.StartDate, e.EndDate, selectedMonth))
            .ToList();
        var activeInvestments = investments
            .Where(i => i.IsActive && !i.IsArchived && PhaseOneFinanceCalculator.IsActiveForSelectedMonth(i.StartDate, i.EndDate, selectedMonth))
            .ToList();
        var activeSavings = savings
            .Where(s => s.IsActive && !s.IsArchived && PhaseOneFinanceCalculator.IsActiveForSelectedMonth(s.StartDate, s.EndDate, selectedMonth))
            .ToList();
        var activeGoals = goals.Where(g => !g.IsArchived && !g.IsCompleted).ToList();
        var activeGoalTargets = activeGoals
            .Where(g => g.TargetDate is not null && g.TargetAmount > g.SavedAmount)
            .ToList();
        var requiredObligationMissingRates = PhaseOneFinanceCalculator.GetMissingExchangeRates(
                preferredCurrency,
                rateMap,
                trackedDebt.Select(e => e.Currency)
                    .Concat(selectedSubscriptions.Select(s => s.Currency))
                    .Concat(activeRecurring.Select(e => e.Currency)))
            .ToList();
        var snapshotMissingRates = requiredObligationMissingRates
            .Concat(PhaseOneFinanceCalculator.GetMissingExchangeRates(
                preferredCurrency,
                rateMap,
                activeIncomes.Select(i => i.Currency)))
            .Concat(balanceSheet.MissingExchangeRates)
            .Distinct()
            .OrderBy(currency => currency)
            .ToList();
        var missingRates = snapshotMissingRates
            .Concat(PhaseOneFinanceCalculator.GetMissingExchangeRates(
                preferredCurrency,
                rateMap,
                activeInvestments.Select(i => i.Currency)
                    .Concat(activeSavings.Select(s => s.Currency))
                    .Concat(activeGoalTargets.Select(g => g.Currency))))
            .Distinct()
            .OrderBy(currency => currency)
            .ToList();

        var monthlyIncome = activeIncomes
            .Sum(i => PhaseOneFinanceCalculator.ToMonthlyAmount(
                PhaseOneFinanceCalculator.Convert(i.Amount, i.Currency, preferredCurrency, rateMap),
                i.Frequency,
                i.EveryNMonths));
        var monthlyEmis = activeEmis
            .Sum(e => PhaseOneFinanceCalculator.Convert(e.EmiAmount, e.Currency, preferredCurrency, rateMap));
        var monthlySubscriptions = selectedSubscriptions
            .Sum(s => PhaseOneFinanceCalculator.ToMonthlyAmount(
                PhaseOneFinanceCalculator.Convert(s.Amount, s.Currency, preferredCurrency, rateMap),
                s.BillingFrequency,
                s.EveryNMonths));
        var monthlyRecurring = activeRecurring
            .Sum(e => PhaseOneFinanceCalculator.ToMonthlyAmount(
                PhaseOneFinanceCalculator.Convert(e.Amount, e.Currency, preferredCurrency, rateMap),
                e.Frequency,
                e.EveryNMonths));
        var monthlyInvestments = activeInvestments
            .Sum(i => PhaseOneFinanceCalculator.ToMonthlyAmount(
                PhaseOneFinanceCalculator.Convert(i.Amount, i.Currency, preferredCurrency, rateMap),
                i.EveryNMonths));
        var monthlySavings = activeSavings
            .Sum(s => PhaseOneFinanceCalculator.ToMonthlyAmount(
                PhaseOneFinanceCalculator.Convert(s.Amount, s.Currency, preferredCurrency, rateMap),
                s.EveryNMonths));
        var monthlyRequiredObligations = monthlyEmis + monthlySubscriptions + monthlyRecurring;
        var monthlyCommitted = monthlyRequiredObligations + monthlyInvestments + monthlySavings;
        var monthlyGoalTarget = activeGoalTargets
            .Select(g => PhaseOneFinanceCalculator.Convert(
                    (g.TargetAmount - g.SavedAmount) / 12m,
                    g.Currency,
                    preferredCurrency,
                    rateMap))
            .Sum();
        // A liquid account may be overdrawn. Its debt remains in canonical net worth;
        // usable liquidity is the nonnegative net balance of eligible liquid accounts.
        var usableLiquidity = Math.Max(0m, liquidAccounts.Sum(account =>
            PhaseOneFinanceCalculator.Convert(liquidBalances.GetValueOrDefault(account.Id),
                account.Currency, preferredCurrency, rateMap)));
        var financialSnapshot = MapFinancialSnapshot(FinancialSnapshotCalculator.Calculate(
            new FinancialSnapshotInput(
                netWorth,
                usableLiquidity,
                monthlyIncome,
                monthlyRequiredObligations,
                monthlyEmis,
                activeIncomes.Count > 0,
                liquidAccounts.Count > 0,
                snapshotMissingRates.Count == 0)));

        var alertDtos = alerts
            .OrderByDescending(a => a.Severity)
            .ThenBy(a => a.DueDate)
            .Take(5)
            .Select(a => new FinancialAlertDto(a.Id, a.AlertType, a.Severity, a.Title, a.Message, a.DueDate, a.IsRead))
            .ToList();

        var subscriptionMonthly = monthlySubscriptions;
        var pendingEmiBalance = trackedDebt.Sum(e =>
            PhaseOneFinanceCalculator.Convert(
                e.OutstandingAmount,
                e.Currency,
                preferredCurrency,
                rateMap));
        var totalOutflow = monthlyCommitted;
        var breakdown = new List<OutflowBreakdownDto>
        {
            new("EMIs", monthlyEmis),
            new("Subscriptions", monthlySubscriptions),
            new("Recurring Expenses", monthlyRecurring),
            new("Investments", monthlyInvestments),
            new("Savings", monthlySavings),
        };
        IReadOnlyList<ProjectionPointDto> projection = missingRates.Count == 0
            ? PhaseOneFinanceCalculator
                .ProjectNetWorth(netWorth, monthlyIncome, totalOutflow)
                .Take(12)
                .Select((value, index) => new ProjectionPointDto(index + 1, value))
                .ToList()
            : [];
        var funding = AccountFundingCalculator.Calculate(
            accounts,
            incomes,
            emis,
            subscriptions,
            recurring,
            investments,
            savings,
            selectedMonth,
            rateMap,
            skippedOccurrences)
            .Select(row => row with { ExchangeRateProvenance = rateSnapshot.Provenance })
            .ToList();

        return new DashboardSummaryDto(
            preferredCurrency,
            netWorth,
            monthlyIncome,
            totalOutflow,
            monthlyIncome - totalOutflow,
            financialSnapshot.Score,
            accounts.Count,
            activeEmis.Count,
            monthlyEmis,
            activeSubscriptions.Count,
            subscriptionMonthly,
            alertDtos,
            setupStatus,
            selectedMonth,
            totalOutflow,
            pendingEmiBalance,
            breakdown,
            projection,
            funding,
            balanceSheet,
            missingRates.Count == 0,
            missingRates,
            monthlyGoalTarget,
            financialSnapshot,
            monthlyRequiredObligations,
            requiredObligationMissingRates.Count == 0,
            rateSnapshot.Provenance);
    }

    private static FinancialSnapshotDto MapFinancialSnapshot(FinancialSnapshotResult result)
    {
        var factors = result.Factors.Select(MapFinancialSnapshotFactor).ToList();
        var status = result.IsAvailable
            ? "Calculated from user-recorded planned monthly amounts and current balances. Open the factor details before interpreting it."
            : $"Unavailable until {DescribeMissingSnapshotInputs(result.MissingInputs)}.";
        return new FinancialSnapshotDto(
            result.Version,
            result.Score,
            result.IsAvailable,
            status,
            "This unvalidated product index is not the CFPB Financial Well-Being Scale, a credit score, or personalized financial advice.",
            factors);
    }

    private static FinancialSnapshotFactorDto MapFinancialSnapshotFactor(
        FinancialSnapshotFactorResult factor)
        => factor.Kind switch
        {
            FinancialSnapshotFactorKind.MonthlyObligationRoom => new(
                "monthly-obligation-room",
                "Monthly obligation room",
                factor.Points,
                factor.MaximumPoints,
                $"{factor.ObservedValue:P0} remains after required obligations",
                "max(0, (monthly income - required obligations) / monthly income) x 35",
                "Required obligations include active EMIs, subscriptions, and recurring household expenses; planned saving and investing are shown separately."),
            FinancialSnapshotFactorKind.DebtPaymentRoom => new(
                "debt-payment-room",
                "Debt payment room",
                factor.Points,
                factor.MaximumPoints,
                $"{factor.ObservedValue:P0} of income is recorded for EMI payments",
                "max(0, 1 - monthly EMI / monthly income) x 25",
                "This is arithmetic over recorded EMI payments, not a lending eligibility or affordability decision."),
            FinancialSnapshotFactorKind.LiquidRunway => new(
                "liquid-runway",
                "Liquid runway",
                factor.Points,
                factor.MaximumPoints,
                $"{factor.ObservedValue:0.0} month(s) of required obligations",
                "min(liquid account balance / required obligations, 6) / 6 x 25",
                "The six-month cap is a visible planning reference; account balances are not verified emergency-fund designations."),
            FinancialSnapshotFactorKind.NetPosition => new(
                "net-position",
                "Recorded net position",
                factor.Points,
                factor.MaximumPoints,
                $"{factor.ObservedValue:0.0} x annual recorded income",
                "clamp(net worth / (monthly income x 12), 0, 1) x 15",
                "Net worth is the reconciled balance-sheet value and does not measure subjective financial well-being."),
            _ => throw new ArgumentOutOfRangeException(nameof(factor), factor.Kind, "Unknown snapshot factor."),
        };

    private static string DescribeMissingSnapshotInputs(
        IReadOnlyList<FinancialSnapshotMissingInput> missingInputs)
        => string.Join(
            ", ",
            missingInputs.Select(input => input switch
            {
                FinancialSnapshotMissingInput.Income => "an active positive income is recorded",
                FinancialSnapshotMissingInput.LiquidAccount => "an active liquid account is recorded",
                FinancialSnapshotMissingInput.ExchangeRate => "every required local exchange rate is present",
                _ => throw new ArgumentOutOfRangeException(nameof(missingInputs), input, "Unknown missing input."),
            }));

    private DateOnly GetSelectedMonth()
    {
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        return new DateOnly(today.Year, today.Month, 1);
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
}
