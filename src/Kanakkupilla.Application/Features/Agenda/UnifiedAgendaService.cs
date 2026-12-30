using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Application.Services;

public sealed class UnifiedAgendaService : IUnifiedAgendaService
{
    public const int MaximumItems = 512;

    private readonly IPhaseOnePlanService _plans;
    private readonly TimeProvider _timeProvider;

    public UnifiedAgendaService(IPhaseOnePlanService plans, TimeProvider timeProvider)
    {
        _plans = plans;
        _timeProvider = timeProvider;
    }

    public async Task<UnifiedAgendaDto> GetAsync(
        DateOnly anchorDate,
        AgendaPeriod period,
        CancellationToken ct = default)
    {
        var range = AgendaDateRangeCalculator.GetRange(anchorDate, period);
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);

        // The scoped plan service owns one EF context, so keep these reads sequential.
        var income = await _plans.GetIncomeSourcesAsync(ct);
        var expenses = await _plans.GetRecurringExpensesAsync(ct);
        var loans = await _plans.GetLoanEmisAsync(ct);
        var subscriptions = await _plans.GetSubscriptionsAsync(ct);
        var savings = await _plans.GetRecurringSavingsAsync(ct);
        var investments = await _plans.GetRecurringInvestmentsAsync(ct);
        var goals = await _plans.GetGoalsAsync(ct);

        var items = new List<UnifiedAgendaItemDto>();
        var isTruncated = false;

        foreach (var item in income.Where(item => item.IsActive))
        {
            if (item.StartDate is not { } startDate)
                continue;

            ProjectSchedule(
                items,
                ref isTruncated,
                range,
                today,
                item.Id,
                AgendaItemKind.Income,
                item.Name,
                item.Amount,
                item.Currency,
                AgendaAmountDirection.Inflow,
                AgendaAction.None,
                Context(item.CreditAccountName, "Planned income"),
                startDate,
                item.Frequency,
                item.EveryNMonths,
                item.ExpectedDayOfMonth,
                item.EndDate,
                new HashSet<DateOnly>(),
                canonicalNext: null,
                carriesOverdue: false);
        }

        foreach (var item in expenses.Where(item => item.IsActive && !item.IsArchived))
        {
            if (item.StartDate is not { } startDate)
                continue;

            ProjectSchedule(
                items,
                ref isTruncated,
                range,
                today,
                item.Id,
                AgendaItemKind.RecurringExpense,
                item.Name,
                item.Amount,
                item.Currency,
                AgendaAmountDirection.Outflow,
                AgendaAction.None,
                Context(item.DebitAccountName, item.Category),
                startDate,
                item.Frequency,
                item.EveryNMonths,
                item.DueDayOfMonth,
                item.EndDate,
                Dates(item.SkipStatus?.SkippedOccurrenceDates),
                canonicalNext: null,
                carriesOverdue: false);
        }

        foreach (var item in loans.Where(item => item.IsActive && !item.IsArchived && item.ClosureDate is null))
        {
            if (item.StartDate is not { } startDate || item.NextDueDate is not { } nextDate)
                continue;

            var resolved = Dates(item.SkipStatus?.SkippedOccurrenceDates);
            resolved.UnionWith((item.ServicingHistory ?? [])
                .Where(row => row.EventType == LoanEmiEventType.ScheduledPayment)
                .Select(row => row.EffectiveDate));
            ProjectSchedule(
                items,
                ref isTruncated,
                range,
                today,
                item.Id,
                AgendaItemKind.LoanEmi,
                item.Name,
                item.EmiAmount,
                item.Currency,
                AgendaAmountDirection.Outflow,
                AgendaAction.RecordLoanPayment,
                Context(item.DebitAccountName, "Loan instalment"),
                startDate,
                Frequency.Monthly,
                1,
                item.DueDayOfMonth,
                item.EndDate,
                resolved,
                nextDate,
                carriesOverdue: true);
        }

        foreach (var item in subscriptions.Where(item => item.IsActive && !item.IsArchived))
        {
            if (item.NextOccurrenceDate is not { } nextDate)
                continue;

            var resolved = Dates(item.SkipStatus?.SkippedOccurrenceDates);
            resolved.UnionWith((item.RenewalHistory ?? []).Select(row => row.OccurrenceDate));
            ProjectSchedule(
                items,
                ref isTruncated,
                range,
                today,
                item.Id,
                AgendaItemKind.Subscription,
                item.Name,
                item.Amount,
                item.Currency,
                AgendaAmountDirection.Outflow,
                AgendaAction.RecordSubscriptionRenewal,
                Context(item.DebitAccountName, item.Category),
                item.NextBillingDate,
                item.BillingFrequency,
                item.EveryNMonths,
                item.NextBillingDate.Day,
                SubscriptionLifecycleCalculator.GetLastBillableDate(item.EndDate, item.CancellationEffectiveDate),
                resolved,
                nextDate,
                carriesOverdue: true);
        }

        foreach (var item in savings.Where(item => item.IsActive && !item.IsArchived))
        {
            if (item.StartDate is not { } startDate || item.NextOccurrenceDate is not { } nextDate)
                continue;

            var resolved = Dates(item.SkipStatus?.SkippedOccurrenceDates);
            resolved.UnionWith(item.ContributionStatus?.RecordedOccurrenceDates ?? []);
            ProjectSchedule(
                items,
                ref isTruncated,
                range,
                today,
                item.Id,
                AgendaItemKind.RecurringSaving,
                item.Name,
                item.Amount,
                item.Currency,
                AgendaAmountDirection.Allocation,
                AgendaAction.RecordSavingContribution,
                Context(item.BankAccountName, item.GoalName ?? "Savings allocation"),
                startDate,
                Frequency.Monthly,
                item.EveryNMonths,
                startDate.Day,
                item.EndDate,
                resolved,
                nextDate,
                carriesOverdue: true);
        }

        foreach (var item in investments.Where(item => item.IsActive && !item.IsArchived))
        {
            if (item.StartDate is not { } startDate || item.NextOccurrenceDate is not { } nextDate)
                continue;

            var resolved = Dates(item.SkipStatus?.SkippedOccurrenceDates);
            resolved.UnionWith(item.ContributionStatus?.RecordedOccurrenceDates ?? []);
            ProjectSchedule(
                items,
                ref isTruncated,
                range,
                today,
                item.Id,
                AgendaItemKind.RecurringInvestment,
                item.Name,
                item.Amount,
                item.Currency,
                AgendaAmountDirection.Allocation,
                AgendaAction.RecordInvestmentContribution,
                Context(item.DebitAccountName, item.GoalName ?? item.AssetClass),
                startDate,
                Frequency.Monthly,
                item.EveryNMonths,
                startDate.Day,
                item.EndDate,
                resolved,
                nextDate,
                carriesOverdue: true);
        }

        foreach (var goal in goals.Where(goal => !goal.IsCompleted && goal.TargetDate.HasValue))
        {
            var date = goal.TargetDate!.Value;
            var carriesIntoCurrentPeriod = Contains(range, today) && date < range.StartDate;
            if (!Contains(range, date) && !carriesIntoCurrentPeriod)
                continue;

            if (!TryAdd(
                    items,
                    ref isTruncated,
                    CreateItem(
                        AgendaItemKind.GoalReview,
                        goal.Id,
                        goal.Name,
                        date,
                        goal.RemainingAmount,
                        goal.Currency,
                        AgendaAmountDirection.None,
                        AgendaAction.ReviewGoal,
                        date <= today,
                        today,
                        "Goal target review")))
            {
                break;
            }
        }

        var ordered = items
            .GroupBy(item => item.OccurrenceKey, StringComparer.Ordinal)
            .Select(group => group.First())
            .OrderByDescending(item => item.IsOverdue)
            .ThenBy(item => item.OccurrenceDate)
            .ThenBy(item => item.Kind)
            .ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.SourceId)
            .ToList();

        return new UnifiedAgendaDto(
            today,
            period,
            range.StartDate,
            range.EndDate,
            ordered,
            ordered.Count(item => item.IsOverdue),
            isTruncated);
    }

    private static void ProjectSchedule(
        List<UnifiedAgendaItemDto> items,
        ref bool isTruncated,
        AgendaDateRangeDto range,
        DateOnly today,
        Guid sourceId,
        AgendaItemKind kind,
        string title,
        decimal amount,
        Currency currency,
        AgendaAmountDirection direction,
        AgendaAction action,
        string context,
        DateOnly anchor,
        Frequency frequency,
        int everyNMonths,
        int? dayOfMonth,
        DateOnly? endDate,
        IReadOnlySet<DateOnly> resolved,
        DateOnly? canonicalNext,
        bool carriesOverdue)
    {
        if (canonicalNext is null && carriesOverdue)
            return;

        if (carriesOverdue && canonicalNext is { } overdue &&
            Contains(range, today) && overdue < range.StartDate && overdue < today)
        {
            if (!TryAdd(
                    items,
                    ref isTruncated,
                    CreateItem(
                        kind,
                        sourceId,
                        title,
                        overdue,
                        amount,
                        currency,
                        direction,
                        action,
                        canActNow: true,
                        today,
                        context)))
            {
                return;
            }
        }

        var searchFrom = range.StartDate;
        if (canonicalNext is { } firstOutstanding && firstOutstanding > searchFrom)
            searchFrom = firstOutstanding;

        var candidate = RecurrenceCalculator.GetNextOccurrence(
            anchor,
            searchFrom,
            frequency,
            everyNMonths,
            dayOfMonth,
            endDate);

        while (candidate is { } date && date <= range.EndDate)
        {
            if (!resolved.Contains(date) &&
                !TryAdd(
                    items,
                    ref isTruncated,
                    CreateItem(
                        kind,
                        sourceId,
                        title,
                        date,
                        amount,
                        currency,
                        direction,
                        action,
                        action != AgendaAction.None && date <= today,
                        today,
                        context)))
            {
                return;
            }

            if (date == DateOnly.MaxValue)
                return;
            candidate = RecurrenceCalculator.GetNextOccurrence(
                anchor,
                date.AddDays(1),
                frequency,
                everyNMonths,
                dayOfMonth,
                endDate);
        }
    }

    private static UnifiedAgendaItemDto CreateItem(
        AgendaItemKind kind,
        Guid sourceId,
        string title,
        DateOnly date,
        decimal? amount,
        Currency? currency,
        AgendaAmountDirection direction,
        AgendaAction action,
        bool canActNow,
        DateOnly today,
        string context)
        => new(
            $"{(int)kind}:{sourceId:N}:{date:yyyyMMdd}",
            kind,
            sourceId,
            title,
            date,
            amount,
            currency,
            direction,
            date < today && action != AgendaAction.None,
            action,
            canActNow,
            context);

    private static bool TryAdd(
        ICollection<UnifiedAgendaItemDto> items,
        ref bool isTruncated,
        UnifiedAgendaItemDto item)
    {
        if (items.Count >= MaximumItems)
        {
            isTruncated = true;
            return false;
        }

        items.Add(item);
        return true;
    }

    private static HashSet<DateOnly> Dates(IEnumerable<DateOnly>? dates)
        => dates?.ToHashSet() ?? [];

    private static bool Contains(AgendaDateRangeDto range, DateOnly date)
        => date >= range.StartDate && date <= range.EndDate;

    private static DateOnly? Earlier(DateOnly? left, DateOnly? right)
        => left is null ? right : right is null ? left : left < right ? left : right;

    private static string Context(string? primary, string fallback)
        => string.IsNullOrWhiteSpace(primary) ? fallback : primary.Trim();
}
