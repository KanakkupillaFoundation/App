using System.Reflection;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class UnifiedAgendaServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 2, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task GetAsync_ProjectsEveryApprovedKindAndExcludesInactiveRows()
    {
        var date = new DateOnly(2026, 8, 2);
        var data = new AgendaPlanData
        {
            Income = [new(Guid.NewGuid(), "Salary", 80_000m, Currency.INR, Frequency.OneTime, true, StartDate: date)],
            Expenses =
            [
                new(Guid.NewGuid(), "Rent", "housing", 20_000m, Currency.INR, Frequency.Monthly, 2, true, StartDate: date),
                new(Guid.NewGuid(), "Paused bill", "utility", 500m, Currency.INR, Frequency.Monthly, 2, false, StartDate: date),
            ],
            Loans = [new(Guid.NewGuid(), "Home loan", 100_000m, 8_000m, 12, 2, Currency.INR, true, StartDate: date, NextDueDate: date)],
            Subscriptions = [new(Guid.NewGuid(), "Music", "media", 199m, Currency.INR, Frequency.Monthly, date, false, true, NextOccurrenceDate: date)],
            Savings = [Saving("Reserve", date)],
            Investments = [Investment("Index fund", date)],
            Goals = [Goal("Emergency fund", date)],
        };
        var service = CreateService(data);

        var result = await service.GetAsync(date, AgendaPeriod.Day);

        Assert.Equal(7, result.Items.Count);
        Assert.Equal(Enum.GetValues<AgendaItemKind>().Order(), result.Items.Select(item => item.Kind).Order());
        Assert.DoesNotContain(result.Items, item => item.Title == "Paused bill");
        Assert.Equal(5, result.Items.Count(item => item.CanActNow));
        Assert.Equal(0, result.OverdueCount);
        Assert.Equal(result.Items.Count, result.Items.Select(item => item.OccurrenceKey).Distinct().Count());
    }

    [Fact]
    public async Task GetAsync_SuppressesRecordedAndSkippedOccurrenceDates()
    {
        var date = new DateOnly(2026, 8, 2);
        var loanId = Guid.NewGuid();
        var subscriptionId = Guid.NewGuid();
        var saving = Saving("Reserve", date) with
        {
            ContributionStatus = new RecurringContributionStatusDto(1, 1000m, date, date.AddMonths(1), [date]),
        };
        var investment = Investment("Index fund", date) with
        {
            SkipStatus = new RecurringOccurrenceSkipStatusDto(1, date, [date]),
        };
        var data = new AgendaPlanData
        {
            Loans =
            [
                new(
                    loanId,
                    "Home loan",
                    100_000m,
                    8_000m,
                    12,
                    2,
                    Currency.INR,
                    true,
                    StartDate: date,
                    NextDueDate: date,
                    ServicingHistory:
                    [
                        new(Guid.NewGuid(), Guid.NewGuid(), LoanEmiEventType.ScheduledPayment, date, 8_000m, null, null, null, null, 100_000m, 92_000m, 0m, 0m, 8_000m, 8_000m, 12, 11, "Paid", Now.UtcDateTime),
                    ]),
            ],
            Subscriptions =
            [
                new(
                    subscriptionId,
                    "Music",
                    "media",
                    199m,
                    Currency.INR,
                    Frequency.Monthly,
                    date,
                    false,
                    true,
                    NextOccurrenceDate: date,
                    RenewalHistory: [new(Guid.NewGuid(), Guid.NewGuid(), subscriptionId, date, 199m, Currency.INR, Now.UtcDateTime)]),
            ],
            Savings = [saving],
            Investments = [investment],
        };
        var service = CreateService(data);

        var result = await service.GetAsync(date, AgendaPeriod.Day);

        Assert.Empty(result.Items);
    }

    [Fact]
    public async Task GetAsync_CurrentPeriodCarriesOnlyOldestBacklogOccurrencePerSchedule()
    {
        var today = new DateOnly(2026, 8, 2);
        var firstDue = new DateOnly(2026, 5, 2);
        var data = new AgendaPlanData
        {
            Loans = [new(Guid.NewGuid(), "Home loan", 100_000m, 8_000m, 12, 2, Currency.INR, true, StartDate: firstDue, NextDueDate: firstDue)],
        };
        var service = CreateService(data);

        var result = await service.GetAsync(today, AgendaPeriod.Week);

        Assert.Equal([firstDue, today], result.Items.Select(item => item.OccurrenceDate));
        Assert.Single(result.Items, item => item.IsOverdue);
        Assert.All(result.Items, item => Assert.True(item.CanActNow));
    }

    [Fact]
    public async Task GetAsync_IsDeterministicAndDisclosesBoundedResult()
    {
        var month = new DateOnly(2026, 8, 1);
        var data = new AgendaPlanData
        {
            Income = Enumerable.Range(0, 17)
                .Select(index => new IncomeSourceDto(
                    Guid.Parse($"00000000-0000-0000-0000-{index + 1:000000000000}"),
                    $"Daily {index:00}",
                    100m,
                    Currency.INR,
                    Frequency.Daily,
                    true,
                    StartDate: month))
                .Reverse()
                .ToList(),
        };
        var service = CreateService(data);

        var result = await service.GetAsync(month, AgendaPeriod.Month);

        Assert.Equal(UnifiedAgendaService.MaximumItems, result.Items.Count);
        Assert.True(result.IsTruncated);
        Assert.Equal(
            result.Items.OrderByDescending(item => item.IsOverdue)
                .ThenBy(item => item.OccurrenceDate)
                .ThenBy(item => item.Kind)
                .ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.SourceId),
            result.Items);
    }

    [Fact]
    public async Task SubscriptionAgenda_UsesBillingAnchorInsteadOfEarlierStartMonth()
    {
        var billDate = new DateOnly(2026, 2, 28);
        var data = new AgendaPlanData
        {
            Subscriptions = [new(Guid.NewGuid(), "Music", "media", 199m, Currency.INR, Frequency.Monthly,
                billDate, false, true, EveryNMonths: 2, StartDate: new(2026, 1, 1), NextOccurrenceDate: billDate)],
        };
        Assert.Empty((await CreateService(data).GetAsync(new(2026, 3, 1), AgendaPeriod.Month)).Items);
        var april = await CreateService(data).GetAsync(new(2026, 4, 1), AgendaPeriod.Month);
        Assert.Equal(new DateOnly(2026, 4, 28), Assert.Single(april.Items).OccurrenceDate);
    }

    private static UnifiedAgendaService CreateService(AgendaPlanData data)
    {
        var service = DispatchProxy.Create<IPhaseOnePlanService, AgendaPlanProxy>();
        ((AgendaPlanProxy)(object)service).Data = data;
        return new UnifiedAgendaService(service, new FixedTimeProvider(Now));
    }

    private static RecurringSavingDto Saving(string name, DateOnly date)
        => new(
            Guid.NewGuid(),
            name,
            1_000m,
            Currency.INR,
            1,
            null,
            date,
            null,
            true,
            1_000m,
            1_000m,
            NextOccurrenceDate: date);

    private static RecurringInvestmentDto Investment(string name, DateOnly date)
        => new(
            Guid.NewGuid(),
            name,
            "equity",
            1_500m,
            Currency.INR,
            1,
            null,
            date,
            null,
            true,
            1_500m,
            1_500m,
            NextOccurrenceDate: date);

    private static GoalProgressDto Goal(string name, DateOnly date)
        => new(
            Guid.NewGuid(),
            name,
            100_000m,
            40_000m,
            60_000m,
            Currency.INR,
            0.4,
            date,
            null,
            false,
            60_000m,
            false,
            StartDate: date.AddMonths(-6));

    private sealed class AgendaPlanData
    {
        public IReadOnlyList<IncomeSourceDto> Income { get; init; } = [];
        public IReadOnlyList<RecurringExpenseDto> Expenses { get; init; } = [];
        public IReadOnlyList<LoanEmiDto> Loans { get; init; } = [];
        public IReadOnlyList<SubscriptionDto> Subscriptions { get; init; } = [];
        public IReadOnlyList<RecurringSavingDto> Savings { get; init; } = [];
        public IReadOnlyList<RecurringInvestmentDto> Investments { get; init; } = [];
        public IReadOnlyList<GoalProgressDto> Goals { get; init; } = [];
    }

    private class AgendaPlanProxy : DispatchProxy
    {
        public AgendaPlanData Data { get; set; } = new();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.Name switch
            {
                nameof(IPhaseOnePlanService.GetIncomeSourcesAsync) => Task.FromResult(Data.Income),
                nameof(IPhaseOnePlanService.GetRecurringExpensesAsync) => Task.FromResult(Data.Expenses),
                nameof(IPhaseOnePlanService.GetLoanEmisAsync) => Task.FromResult(Data.Loans),
                nameof(IPhaseOnePlanService.GetSubscriptionsAsync) => Task.FromResult(Data.Subscriptions),
                nameof(IPhaseOnePlanService.GetRecurringSavingsAsync) => Task.FromResult(Data.Savings),
                nameof(IPhaseOnePlanService.GetRecurringInvestmentsAsync) => Task.FromResult(Data.Investments),
                nameof(IPhaseOnePlanService.GetGoalsAsync) => Task.FromResult(Data.Goals),
                _ => throw new NotSupportedException(targetMethod?.Name),
            };
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
