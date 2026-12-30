using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Domain.Tests.Services;

public sealed class AccountWorkspacePolicyTests
{
    [Theory]
    [InlineData(AccountType.Savings, AccountWorkspaceGroup.Everyday, AccountReportRole.LiquidAsset)]
    [InlineData(AccountType.Current, AccountWorkspaceGroup.Everyday, AccountReportRole.LiquidAsset)]
    [InlineData(AccountType.Cash, AccountWorkspaceGroup.Everyday, AccountReportRole.LiquidAsset)]
    [InlineData(AccountType.Wallet, AccountWorkspaceGroup.Everyday, AccountReportRole.LiquidAsset)]
    [InlineData(AccountType.CreditCard, AccountWorkspaceGroup.Credit, AccountReportRole.CreditLiability)]
    [InlineData(AccountType.FixedDeposit, AccountWorkspaceGroup.Deposits, AccountReportRole.SavingsAsset)]
    [InlineData(AccountType.RecurringDeposit, AccountWorkspaceGroup.Deposits, AccountReportRole.SavingsAsset)]
    [InlineData(AccountType.PostOffice, AccountWorkspaceGroup.Deposits, AccountReportRole.SavingsAsset)]
    [InlineData(AccountType.ChitFund, AccountWorkspaceGroup.Deposits, AccountReportRole.SavingsAsset)]
    public void AccountType_HasOneStableWorkspaceAndReportClassification(
        AccountType accountType,
        AccountWorkspaceGroup expectedGroup,
        AccountReportRole expectedRole)
    {
        Assert.Equal(expectedGroup, AccountWorkspacePolicy.GetGroup(accountType));
        Assert.Equal(expectedRole, AccountWorkspacePolicy.GetReportRole(accountType));
    }

    [Fact]
    public void UnknownAccountType_FailsClosed()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AccountWorkspacePolicy.GetGroup((AccountType)999));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AccountWorkspacePolicy.GetReportRole((AccountType)999));
    }

    [Theory]
    [InlineData(99, 100, 200, AccountBalanceThresholdState.BelowMinimum)]
    [InlineData(100, 100, 200, AccountBalanceThresholdState.WithinRange)]
    [InlineData(200, 100, 200, AccountBalanceThresholdState.WithinRange)]
    [InlineData(201, 100, 200, AccountBalanceThresholdState.AboveMaximum)]
    [InlineData(150, null, null, AccountBalanceThresholdState.Disabled)]
    public void Thresholds_UseLiteralStrictBoundaries(
        int balance,
        int? minimum,
        int? maximum,
        AccountBalanceThresholdState expected)
        => Assert.Equal(
            expected,
            AccountWorkspacePolicy.EvaluateThresholds(
                balance,
                minimum.HasValue ? minimum.Value : null,
                maximum.HasValue ? maximum.Value : null));

    [Fact]
    public void ThresholdValidation_RejectsOrderScaleAndBounds()
    {
        Assert.Throws<ArgumentException>(() =>
            AccountWorkspacePolicy.ValidateThresholds(100m, 100m));
        Assert.Throws<ArgumentException>(() =>
            AccountWorkspacePolicy.ValidateThresholds(100.001m, null));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AccountWorkspacePolicy.ValidateThresholds(
                null,
                AccountWorkspacePolicy.MaximumThresholdAmount + 0.01m));
    }

    [Fact]
    public void Trend_UsesCanonicalSignedMovementsAndExactRangeOpening()
    {
        var trend = AccountBalanceTrendCalculator.Calculate(
        [
            new AccountBalanceMovement(new DateOnly(2026, 7, 1), 1_000m),
            new AccountBalanceMovement(new DateOnly(2026, 7, 10), -200m),
            new AccountBalanceMovement(new DateOnly(2026, 7, 10), 50m),
            new AccountBalanceMovement(new DateOnly(2026, 7, 20), -900m),
            new AccountBalanceMovement(new DateOnly(2026, 8, 5), 9_999m),
        ],
        new DateOnly(2026, 7, 5),
        new DateOnly(2026, 8, 3));

        Assert.Equal(1_000m, trend.OpeningBalance);
        Assert.Equal(-50m, trend.ClosingBalance);
        Assert.Equal(-1_050m, trend.NetChange);
        Assert.Equal(-50m, trend.LowestBalance);
        Assert.Equal(1_000m, trend.HighestBalance);
        Assert.Equal(new DateOnly(2026, 7, 5), trend.Points[0].Date);
        Assert.Equal(new DateOnly(2026, 8, 3), trend.Points[^1].Date);
        Assert.DoesNotContain(trend.Points, point => point.Date == new DateOnly(2026, 8, 5));
    }

    [Fact]
    public void TrendSampling_IsBoundedAndPreservesEndpoints()
    {
        var start = new DateOnly(2025, 1, 1);
        var movements = Enumerable.Range(0, 500)
            .Select(index => new AccountBalanceMovement(start.AddDays(index), 1m));

        var trend = AccountBalanceTrendCalculator.Calculate(
            movements,
            start,
            start.AddDays(499));

        Assert.Equal(AccountBalanceTrendCalculator.MaximumChartPoints, trend.Points.Count);
        Assert.Equal(start, trend.Points[0].Date);
        Assert.Equal(start.AddDays(499), trend.Points[^1].Date);
        Assert.Equal(500m, trend.ClosingBalance);
    }

    [Theory]
    [InlineData(AccountTrendRange.ThirtyDays, "2026-07-06")]
    [InlineData(AccountTrendRange.NinetyDays, "2026-05-07")]
    [InlineData(AccountTrendRange.TwelveMonths, "2025-09-01")]
    [InlineData(AccountTrendRange.All, "2024-02-03")]
    public void TrendRange_HasDeterministicCalendarBoundary(
        AccountTrendRange range,
        string expected)
    {
        var result = AccountWorkspacePolicy.GetTrendStart(
            range,
            new DateOnly(2026, 8, 4),
            new DateOnly(2024, 2, 3));

        Assert.Equal(DateOnly.Parse(expected), result);
    }
}
