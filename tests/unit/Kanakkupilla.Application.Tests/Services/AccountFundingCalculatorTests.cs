using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class AccountFundingCalculatorTests
{
    [Fact]
    public void CalendarForecast_PreservesBillingCadenceMonthEndAndInternalSavingMovement()
    {
        var main = new Account { Id = Guid.NewGuid(), Name = "Main" };
        var reserve = new Account { Id = Guid.NewGuid(), Name = "Reserve" };
        var income = new IncomeSource { CreditAccountId = main.Id, Amount = 1_000m, StartDate = new(2026, 1, 31) };
        var subscription = new Subscription
        {
            DebitAccountId = main.Id,
            Amount = 200m,
            StartDate = new(2026, 1, 1),
            NextBillingDate = new(2026, 2, 28),
            EveryNMonths = 2
        };
        var saving = new RecurringSaving
        {
            SourceAccountId = main.Id,
            BankAccountId = reserve.Id,
            Amount = 300m,
            StartDate = new(2026, 1, 31)
        };
        var rates = new Dictionary<Currency, decimal> { [Currency.INR] = 1m };

        var february = AccountFundingCalculator.Calculate([main, reserve], [income], [], [subscription], [], [], [saving], new(2026, 2, 15), rates);
        var mainRow = Assert.Single(february, row => row.AccountId == main.Id);
        Assert.Equal(1_000m, mainRow.InflowInInr);
        Assert.Equal(500m, mainRow.OutflowInInr);
        Assert.Equal(300m, Assert.Single(february, row => row.AccountId == reserve.Id).InflowInInr);
        var march = AccountFundingCalculator.Calculate([main], [income], [], [subscription], [], [], [saving], new(2026, 3, 1), rates);
        Assert.Equal(300m, Assert.Single(march).OutflowInInr);
    }

    [Fact]
    public void MissingRate_LeavesKnownAmountsButMarksOnlyAffectedAccountIncomplete()
    {
        var main = new Account { Id = Guid.NewGuid(), Name = "Main" };
        var other = new Account { Id = Guid.NewGuid(), Name = "Other" };
        var income = new IncomeSource { CreditAccountId = main.Id, Amount = 1_000m, StartDate = new(2026, 8, 1) };
        var expense = new RecurringExpense
        {
            AccountId = main.Id,
            Amount = 100m,
            Currency = Currency.USD,
            StartDate = new(2026, 8, 1)
        };
        var rows = AccountFundingCalculator.Calculate([main, other], [income], [], [], [expense], [], [], new(2026, 8, 1), new Dictionary<Currency, decimal>());
        var affected = Assert.Single(rows, row => row.AccountId == main.Id);
        Assert.Equal(1_000m, affected.InflowInInr);
        Assert.False(affected.IsCurrencyComplete);
        Assert.Equal([Currency.USD], affected.MissingExchangeRates);
        Assert.True(Assert.Single(rows, row => row.AccountId == other.Id).IsCurrencyComplete);
    }

    [Fact]
    public void CalendarForecast_ExcludesExplicitSkipWithoutSubtractingRecordedPayments()
    {
        var main = new Account { Id = Guid.NewGuid(), Name = "Main" };
        var skipped = new Subscription
        {
            Id = Guid.NewGuid(),
            DebitAccountId = main.Id,
            Amount = 200m,
            NextBillingDate = new(2026, 8, 5)
        };
        var recorded = new Subscription
        {
            Id = Guid.NewGuid(),
            DebitAccountId = main.Id,
            Amount = 100m,
            NextBillingDate = new(2026, 8, 5)
        };
        recorded.Renewals.Add(new SubscriptionRenewal { SubscriptionId = recorded.Id, OccurrenceDate = new(2026, 8, 5) });
        var rows = AccountFundingCalculator.Calculate([main], [], [], [skipped, recorded], [], [], [], new(2026, 8, 1),
            new Dictionary<Currency, decimal>(), [new RecurringOccurrenceSkip { SubscriptionId = skipped.Id, OccurrenceDate = new(2026, 8, 5) }]);
        Assert.Equal(100m, Assert.Single(rows).OutflowInInr);
    }

    [Fact]
    public async Task Assistant_DoesNotInterpretIncompleteZeroTotalsAsNoTopUpNeeded()
    {
        IReadOnlyList<AccountFundingRowDto> rows = [new(Guid.NewGuid(), "Main", 0m, 0m, 0m, 0m, false, [Currency.USD])];
        var plan = ServiceTestDoubles.Proxy<IPhaseOnePlanService>((method, _) =>
            method == "GetAccountFundingAsync" ? Task.FromResult(rows) : throw new NotSupportedException(method));
        var result = await new LocalAssistantService(plan).HandleAsync("top-up");
        Assert.Contains("unavailable", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("USD", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("No account needs", result.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("add recurring investment", false, FeatureIds.RecurringInvestments, true, true, false)]
    [InlineData("add recurring-investments", true, FeatureIds.RecurringInvestments, false, true, true)]
    [InlineData("  ADD ReCuRrInG InVeStMeNt  ", false, FeatureIds.RecurringInvestments, true, true, false)]
    [InlineData("add unrecognized thing", false, FeatureIds.More, true, true, false)]
    [InlineData("add more", true, FeatureIds.More, false, true, true)]
    [InlineData("open recurring investment", false, FeatureIds.RecurringInvestments, false, false, false)]
    [InlineData("account funding", false, FeatureIds.AccountFunding, false, false, false)]
    [InlineData("add account funding", false, FeatureIds.AccountFunding, true, true, false)]
    [InlineData("  ", false, null, false, false, false)]
    [InlineData("add\trecurring investment", false, FeatureIds.RecurringInvestments, false, false, false)]
    public async Task Assistant_AddClassificationPrecedesOnlyGenericNavigation(
        string input, bool confirmed, string? target, bool requiresConfirmation, bool isMutation, bool wasApplied)
    {
        var planCalls = 0;
        var plan = ServiceTestDoubles.Proxy<IPhaseOnePlanService>((method, _) =>
        {
            planCalls++;
            throw new InvalidOperationException($"Routing must not enter the plan service: {method}");
        });

        var result = await new LocalAssistantService(plan).HandleAsync(input, confirmed);

        Assert.Equal(target, result.TargetFeatureId);
        Assert.Equal(requiresConfirmation, result.RequiresConfirmation);
        Assert.Equal(isMutation, result.IsMutation);
        Assert.Equal(wasApplied, result.WasApplied); // Existing guidance flags, never a domain-save receipt.
        Assert.Equal(0, planCalls);
    }

    [Theory]
    [InlineData("top-up")]
    [InlineData("add topup")]
    public async Task Assistant_FundingQueryStillPrecedesAddAndForwardsOriginalToken(string input)
    {
        using var cancellation = new CancellationTokenSource();
        var planCalls = 0;
        IReadOnlyList<AccountFundingRowDto> rows = [];
        var plan = ServiceTestDoubles.Proxy<IPhaseOnePlanService>((method, args) =>
        {
            Assert.Equal(nameof(IPhaseOnePlanService.GetAccountFundingAsync), method);
            Assert.Null(args[0]);
            Assert.Equal(cancellation.Token, Assert.IsType<CancellationToken>(args[1]));
            planCalls++;
            return Task.FromResult(rows);
        });

        var result = await new LocalAssistantService(plan).HandleAsync(input, false, cancellation.Token);

        Assert.Equal(1, planCalls);
        Assert.Equal(FeatureIds.AccountFunding, result.TargetFeatureId);
        Assert.False(result.RequiresConfirmation);
        Assert.False(result.IsMutation);
        Assert.False(result.WasApplied);
        Assert.Contains("whole selected month", result.Message, StringComparison.Ordinal);
        Assert.Contains("Planned top-up is zero", result.Message, StringComparison.Ordinal);
    }
}
