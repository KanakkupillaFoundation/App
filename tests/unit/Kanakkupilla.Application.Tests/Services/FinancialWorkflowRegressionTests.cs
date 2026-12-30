using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class FinancialWorkflowRegressionTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task ValuationCorrection_RemainsCurrentWhenClockDoesNotAdvance(int clockOffset)
    {
        var data = new ServiceTestDoubles.FinancialData();
        var recorded = new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc);
        var asset = Asset.Create(data.UserId, "Home", AssetCategory.RealEstate, null, recorded);
        var original = AssetValuationSnapshot.Create(asset.Id, 100m, Currency.INR, new(2026, 7, 1),
            AssetValuationMethod.ManualEstimate, "Original", ValuationConfidence.Medium, null, null, recorded);
        var correction = AssetValuationSnapshot.Create(asset.Id, 120m, Currency.INR, original.AsOfDate,
            original.Method, "Correction", original.Confidence, null, original.Id, recorded.AddMinutes(clockOffset));
        asset.Valuations.Add(original);
        asset.Valuations.Add(correction);
        data.Assets.Add(asset);

        var service = data.CreateBalanceSheet();
        var snapshot = await service.GetSnapshotAsync();
        var summary = Assert.Single(snapshot.Assets);
        Assert.Equal(120m, summary.LatestValue);
        Assert.Equal(120m, snapshot.NetWorth);
        var detail = await service.GetAssetAsync(asset.Id);
        Assert.Equal(2, detail!.Valuations.Count);
        Assert.True(Assert.Single(detail.Valuations, row => row.Id == original.Id).IsSuperseded);
    }

    [Fact]
    public async Task Dashboard_UsesNonnegativeEligibleLiquidityAndRetainsDebtInNetWorth()
    {
        var data = new ServiceTestDoubles.FinancialData();
        var liquid = new Account { Id = Guid.NewGuid(), UserId = data.UserId, AccountType = AccountType.Current };
        var deposit = new Account { Id = Guid.NewGuid(), UserId = data.UserId, AccountType = AccountType.FixedDeposit };
        var card = new Account { Id = Guid.NewGuid(), UserId = data.UserId, AccountType = AccountType.CreditCard };
        data.Accounts.AddRange([liquid, deposit, card]);
        data.Balances[liquid.Id] = -500m;
        data.Balances[deposit.Id] = 100m;
        data.Balances[card.Id] = -1_000m;
        data.Income.Add(new IncomeSource { UserId = data.UserId, Amount = 2_000m, StartDate = new(2026, 1, 1) });
        data.Expenses.Add(new RecurringExpense { UserId = data.UserId, Amount = 500m, StartDate = new(2026, 1, 1) });

        var result = await data.CreateDashboard().GetSummaryAsync();

        Assert.Equal(-1_400m, result.NetWorth);
        Assert.True(result.FinancialSnapshot!.IsAvailable);
        Assert.Equal(0, Assert.Single(result.FinancialSnapshot.Factors, factor => factor.Key == "liquid-runway").Points);
    }

    [Fact]
    public async Task Dashboard_DepositAccountDoesNotSatisfyLiquidAccountInput()
    {
        var data = new ServiceTestDoubles.FinancialData();
        var deposit = new Account { Id = Guid.NewGuid(), UserId = data.UserId, AccountType = AccountType.FixedDeposit };
        data.Accounts.Add(deposit);
        data.Balances[deposit.Id] = 100_000m;
        data.Income.Add(new IncomeSource { UserId = data.UserId, Amount = 2_000m, StartDate = new(2026, 1, 1) });
        var result = await data.CreateDashboard().GetSummaryAsync();
        Assert.False(result.FinancialSnapshot!.IsAvailable);
        Assert.Contains("liquid account", result.FinancialSnapshot.Status, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FundingService_UsesRequestedCalendarMonthAndPreservesCurrencyCompleteness()
    {
        var data = new ServiceTestDoubles.FinancialData();
        var account = new Account { Id = Guid.NewGuid(), UserId = data.UserId, Name = "Main" };
        data.Accounts.Add(account);
        data.Income.Add(new IncomeSource
        {
            CreditAccountId = account.Id,
            Amount = 100m,
            Currency = Currency.USD,
            Frequency = Frequency.OneTime,
            EveryNMonths = 0,
            StartDate = new(2026, 9, 5)
        });
        var plan = data.CreatePlan();

        Assert.True(Assert.Single(await plan.GetAccountFundingAsync(new(2026, 8, 10))).IsCurrencyComplete);
        var september = Assert.Single(await plan.GetAccountFundingAsync(new(2026, 9, 20)));
        Assert.False(september.IsCurrencyComplete);
        Assert.Equal([Currency.USD], september.MissingExchangeRates);
        Assert.Equal(0m, september.InflowInInr);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SubscriptionWithPastAnchor_AllowsMetadataAndCurrentPriceEditsAfterRenewal(bool changePrice)
    {
        var data = SubscriptionData(out var item);
        var input = Input(item) with { Name = "Renamed", Amount = changePrice ? 120m : 100m };

        await data.CreatePlan(hasRenewals: true).UpdateSubscriptionAsync(item.Id, input);

        Assert.Equal("Renamed", item.Name);
        Assert.Equal(input.Amount, item.Amount);
        Assert.Equal(new DateOnly(2026, 1, 5), item.NextBillingDate);
        Assert.Equal(changePrice ? 2 : 1, data.PriceHistory.Count);
    }

    [Fact]
    public async Task SubscriptionWithPastAnchor_StillRejectsNewPastDateAndHistoryCadenceChanges()
    {
        var data = SubscriptionData(out var item);
        var plan = data.CreatePlan(hasRenewals: true);
        await Assert.ThrowsAsync<InvalidOperationException>(() => plan.UpdateSubscriptionAsync(item.Id,
            Input(item) with { NextBillingDate = new(2026, 1, 6) }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => plan.UpdateSubscriptionAsync(item.Id,
            Input(item) with { EveryNMonths = 2 }));
        Assert.Empty(data.PriceHistory);
    }

    [Theory]
    [InlineData(false, false, false, 800)]
    [InlineData(false, true, false, 800)]
    [InlineData(true, false, false, 800)]
    [InlineData(false, false, true, 0)]
    public async Task LinkedLiabilityUsesCanonicalLoanAcrossLifecycle(bool archived, bool paused, bool closed, int expected)
    {
        var data = new ServiceTestDoubles.FinancialData();
        var loan = new LoanEmi
        {
            Id = Guid.NewGuid(),
            UserId = data.UserId,
            Name = "Loan",
            OutstandingAmount = expected,
            EmiAmount = 100m,
            RemainingMonths = 12,
            IsArchived = archived,
            IsActive = !paused && !closed,
            ClosureDate = closed ? new DateOnly(2026, 7, 1) : null
        };
        data.Loans.Add(loan);
        data.Liabilities.Add(Liability.Create(data.UserId, "Linked debt", LiabilityCategory.PersonalLoan, 1_200m,
            Currency.INR, 0m, null, loan.Id, null, new ServiceTestDoubles.Clock().GetUtcNow().UtcDateTime));
        var snapshot = await data.CreateBalanceSheet().GetSnapshotAsync();
        Assert.Equal((decimal)expected, snapshot.Liabilities);
        Assert.Equal(-(decimal)expected, snapshot.NetWorth);
        Assert.StartsWith("Linked EMI outstanding balance", Assert.Single(snapshot.Lines).Provenance);
    }

    [Fact]
    public async Task PausedStandaloneDebtRemainsAndZeroPrincipalDoesNotBecomeFuturePayments()
    {
        var data = new ServiceTestDoubles.FinancialData();
        data.Loans.Add(new LoanEmi { Id = Guid.NewGuid(), UserId = data.UserId, IsActive = false, OutstandingAmount = 800m });
        data.Loans.Add(new LoanEmi
        {
            Id = Guid.NewGuid(),
            UserId = data.UserId,
            OutstandingAmount = 0m,
            EmiAmount = 100m,
            RemainingMonths = 12
        });
        data.Loans.Add(new LoanEmi { Id = Guid.NewGuid(), UserId = data.UserId, IsArchived = true, OutstandingAmount = 900m });
        var snapshot = await data.CreateBalanceSheet().GetSnapshotAsync();
        Assert.Equal(800m, snapshot.Liabilities);
        Assert.Equal(-800m, snapshot.NetWorth);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoanPlanEditUsesRecordedPrincipalAndNeverFutureInterest(bool changeOutstanding)
    {
        var data = new ServiceTestDoubles.FinancialData();
        var account = new Account { Id = Guid.NewGuid(), UserId = data.UserId, Name = "Main" };
        data.Accounts.Add(account);
        var loan = new LoanEmi
        {
            Id = Guid.NewGuid(),
            UserId = data.UserId,
            DebitAccountId = account.Id,
            Name = "Loan",
            PrincipalAmount = 1_000m,
            OutstandingAmount = 800m,
            EmiAmount = 200m,
            AnnualInterestRate = 12m,
            OriginalTenureMonths = 12,
            RemainingMonths = 12,
            StartDate = new(2026, 1, 1)
        };
        data.Loans.Add(loan);
        await data.CreatePlan().UpdateLoanEmiAsync(loan.Id, new("Renamed", changeOutstanding ? 1_500m : 800m,
            loan.EmiAmount, loan.RemainingMonths, loan.DueDayOfMonth, loan.AnnualInterestRate,
            account.Id, loan.Currency, loan.StartDate));
        Assert.Equal(changeOutstanding ? 1_500m : 1_000m, loan.PrincipalAmount);
        Assert.Equal("Renamed", loan.Name);
        Assert.Equal(12m, loan.AnnualInterestRate);
    }

    [Fact]
    public async Task ResidualDebtRemainsButDoesNotBecomeMonthlyScheduledPayment()
    {
        var data = new ServiceTestDoubles.FinancialData();
        var account = new Account { Id = Guid.NewGuid(), UserId = data.UserId };
        data.Accounts.Add(account);
        data.Loans.Add(new LoanEmi
        {
            Id = Guid.NewGuid(),
            UserId = data.UserId,
            DebitAccountId = account.Id,
            Name = "Residual",
            OutstandingAmount = 125m,
            EmiAmount = 75m,
            RemainingMonths = 0,
            StartDate = new(2026, 1, 1)
        });
        data.Loans.Add(new LoanEmi
        {
            Id = Guid.NewGuid(),
            UserId = data.UserId,
            Name = "Paused",
            IsActive = false,
            OutstandingAmount = 50m,
            EmiAmount = 25m,
            RemainingMonths = 2
        });
        var dashboard = await data.CreateDashboard().GetSummaryAsync();
        var plan = data.CreatePlan();
        Assert.Equal(175m, dashboard.PendingEmiBalance);
        Assert.Equal(-175m, dashboard.NetWorth);
        Assert.Equal(0m, dashboard.MonthlyEmiTotal);
        Assert.Equal(0m, (await plan.GetPlanSummaryAsync()).MonthlyEmiTotal);
        Assert.Null(Assert.Single(await plan.GetLoanEmisAsync(), row => row.Name == "Residual").NextDueDate);
        Assert.Equal(0m, Assert.Single(await plan.GetAccountFundingAsync()).OutflowInInr);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(125)]
    public async Task LoanWithoutPayableScheduleCannotAppendSkipOrRestoreDueAlert(int outstanding)
    {
        var data = new ServiceTestDoubles.FinancialData();
        var loan = new LoanEmi
        {
            Id = Guid.NewGuid(),
            UserId = data.UserId,
            OutstandingAmount = outstanding,
            EmiAmount = 75m,
            RemainingMonths = 0,
            StartDate = new(2026, 1, 1)
        };
        data.Loans.Add(loan);
        var plan = data.CreatePlan();
        await Assert.ThrowsAsync<InvalidOperationException>(() => plan.SkipNextOccurrenceAsync(RecurringPlanKind.LoanEmi, loan.Id));
        Assert.Empty(data.OccurrenceSkips);
        await plan.SetLoanEmiActiveAsync(loan.Id, true);
        Assert.Equal(1, data.DismissedAlertCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(125)]
    public async Task ForeignDebtRequiresFxOnlyForNonzeroCanonicalAmount(int outstanding)
    {
        var data = new ServiceTestDoubles.FinancialData();
        var loan = new LoanEmi
        {
            Id = Guid.NewGuid(),
            UserId = data.UserId,
            Currency = Currency.USD,
            OutstandingAmount = outstanding,
            RemainingMonths = 0
        };
        data.Loans.Add(loan);
        data.Liabilities.Add(Liability.Create(data.UserId, "Linked", LiabilityCategory.PersonalLoan, 900m,
            Currency.INR, 0m, null, loan.Id, null, new ServiceTestDoubles.Clock().GetUtcNow().UtcDateTime));
        var snapshot = await data.CreateBalanceSheet().GetSnapshotAsync();
        var dashboard = await data.CreateDashboard().GetSummaryAsync();
        Assert.Equal(outstanding == 0, snapshot.IsComplete);
        Assert.Equal(outstanding == 0, dashboard.IsCurrencyComplete);
        if (outstanding > 0) Assert.Contains(Currency.USD, dashboard.MissingExchangeRates!);
        else Assert.Empty(snapshot.MissingExchangeRates);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InactiveOwnedLoanLinkCanBePreservedForMetadataButNotNewlyAssigned(bool archived)
    {
        var data = new ServiceTestDoubles.FinancialData();
        var loan = new LoanEmi
        {
            Id = Guid.NewGuid(),
            UserId = data.UserId,
            IsActive = false,
            IsArchived = archived,
            OutstandingAmount = 800m
        };
        data.Loans.Add(loan);
        var liability = Liability.Create(data.UserId, "Linked", LiabilityCategory.PersonalLoan, 900m, Currency.INR,
            0m, null, loan.Id, null, new ServiceTestDoubles.Clock().GetUtcNow().UtcDateTime);
        data.Liabilities.Add(liability);
        var service = data.CreateBalanceSheet();
        var input = new SaveLiabilityDto("Renamed", liability.Category, liability.OutstandingAmount, liability.Currency,
            liability.AnnualInterestRate, LoanEmiId: loan.Id);
        await service.UpdateLiabilityAsync(liability.Id, input);
        Assert.Equal("Renamed", liability.Name);
        Assert.Equal(loan.Id, liability.LoanEmiId);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.CreateLiabilityAsync(input));
    }

    [Theory]
    [InlineData(-25)]
    [InlineData(25)]
    public async Task NonzeroForeignLedgerBalanceStillRequiresActiveFx(int balance)
    {
        var data = new ServiceTestDoubles.FinancialData();
        var account = new Account { Id = Guid.NewGuid(), UserId = data.UserId, Currency = Currency.USD };
        data.Accounts.Add(account);
        data.Balances[account.Id] = balance;
        data.Rates.Add(new ExchangeRate { Currency = Currency.USD, RateToInr = 85m, IsActive = false });
        var snapshot = await data.CreateBalanceSheet().GetSnapshotAsync();
        Assert.False(snapshot.IsComplete);
        Assert.Contains(Currency.USD, snapshot.MissingExchangeRates);
        Assert.Empty(snapshot.Lines);
    }

    [Fact]
    public async Task OwnershipRejectsRawTotalThatWouldBecomeIncorrectAfterIndependentRounding()
    {
        var data = new ServiceTestDoubles.FinancialData();
        var owner = new HouseholdMember { Id = Guid.NewGuid(), UserId = data.UserId };
        var otherOwner = new HouseholdMember { Id = Guid.NewGuid(), UserId = data.UserId };
        data.Members.AddRange([owner, otherOwner]);
        AssetOwnershipInputDto[] shares = [new(null, 33.33335m), new(owner.Id, 33.33335m), new(otherOwner.Id, 33.33330m)];
        var service = data.CreateBalanceSheet();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.CreateAssetAsync(
            new("Home", AssetCategory.RealEstate, null, shares)));
        Assert.Empty(data.Assets);

        var existing = Asset.Create(data.UserId, "Original", AssetCategory.RealEstate, null, DateTime.UtcNow);
        data.Assets.Add(existing);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.UpdateAssetAsync(existing.Id,
            new("Changed", existing.Category, null, shares)));
        Assert.Equal("Original", existing.Name);
        Assert.Empty(existing.Ownerships);
    }

    [Fact]
    public async Task OwnershipAcceptsRepresentableFourDigitSharesWithExactTotal()
    {
        var data = new ServiceTestDoubles.FinancialData();
        var owner = new HouseholdMember { Id = Guid.NewGuid(), UserId = data.UserId };
        data.Members.Add(owner);
        await data.CreateBalanceSheet().CreateAssetAsync(new("Home", AssetCategory.RealEstate, null,
            [new(null, 33.333300m), new(owner.Id, 66.6667m)]));
        var asset = Assert.Single(data.Assets);
        Assert.Equal(100m, asset.Ownerships.Sum(item => item.SharePercentage));
        Assert.Equal([33.333300m, 66.6667m], asset.Ownerships.Select(item => item.SharePercentage));
    }

    [Fact]
    public async Task OwnershipRejectsNearTotalInsteadOfRoundingAggregateToOneHundred()
    {
        var data = new ServiceTestDoubles.FinancialData();
        await Assert.ThrowsAsync<InvalidOperationException>(() => data.CreateBalanceSheet().CreateAssetAsync(
            new("Home", AssetCategory.RealEstate, null, [new(null, 99.9999m)])));
        Assert.Empty(data.Assets);
    }

    private static ServiceTestDoubles.FinancialData SubscriptionData(out Subscription item)
    {
        var data = new ServiceTestDoubles.FinancialData();
        var account = new Account { Id = Guid.NewGuid(), UserId = data.UserId, Name = "Main" };
        data.Accounts.Add(account);
        item = new Subscription
        {
            Id = Guid.NewGuid(),
            UserId = data.UserId,
            Name = "Music",
            Amount = 100m,
            DebitAccountId = account.Id,
            NextBillingDate = new(2026, 1, 5),
            StartDate = new(2026, 1, 1),
            CreatedAtUtc = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };
        data.Subscriptions.Add(item);
        return data;
    }

    private static SubscriptionSetupDto Input(Subscription item) => new(item.Name, item.Category, item.Amount,
        item.BillingFrequency, item.NextBillingDate, item.IsEssential, DebitAccountId: item.DebitAccountId,
        Currency: item.Currency, EveryNMonths: item.EveryNMonths, StartDate: item.StartDate, EndDate: item.EndDate);
}
