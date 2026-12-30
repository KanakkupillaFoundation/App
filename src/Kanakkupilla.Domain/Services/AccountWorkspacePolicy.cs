using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Services;

public static class AccountWorkspacePolicy
{
    public const decimal MaximumThresholdAmount = 999_999_999_999_999.99m;

    public static AccountWorkspaceGroup GetGroup(AccountType accountType) => accountType switch
    {
        AccountType.Savings or
        AccountType.Current or
        AccountType.Cash or
        AccountType.Wallet => AccountWorkspaceGroup.Everyday,
        AccountType.CreditCard => AccountWorkspaceGroup.Credit,
        AccountType.FixedDeposit or
        AccountType.RecurringDeposit or
        AccountType.PostOffice or
        AccountType.ChitFund => AccountWorkspaceGroup.Deposits,
        _ => throw new ArgumentOutOfRangeException(
            nameof(accountType),
            accountType,
            "Unknown account type."),
    };

    public static AccountReportRole GetReportRole(AccountType accountType) => accountType switch
    {
        AccountType.Savings or
        AccountType.Current or
        AccountType.Cash or
        AccountType.Wallet => AccountReportRole.LiquidAsset,
        AccountType.CreditCard => AccountReportRole.CreditLiability,
        AccountType.FixedDeposit or
        AccountType.RecurringDeposit or
        AccountType.PostOffice or
        AccountType.ChitFund => AccountReportRole.SavingsAsset,
        _ => throw new ArgumentOutOfRangeException(
            nameof(accountType),
            accountType,
            "Unknown account type."),
    };

    public static AccountBalanceThresholdState EvaluateThresholds(
        decimal currentBalance,
        decimal? minimumBalance,
        decimal? maximumBalance)
    {
        ValidateThresholds(minimumBalance, maximumBalance);
        if (!minimumBalance.HasValue && !maximumBalance.HasValue)
            return AccountBalanceThresholdState.Disabled;
        if (minimumBalance.HasValue && currentBalance < minimumBalance.Value)
            return AccountBalanceThresholdState.BelowMinimum;
        if (maximumBalance.HasValue && currentBalance > maximumBalance.Value)
            return AccountBalanceThresholdState.AboveMaximum;
        return AccountBalanceThresholdState.WithinRange;
    }

    public static void ValidateThresholds(decimal? minimumBalance, decimal? maximumBalance)
    {
        ValidateThreshold(minimumBalance, nameof(minimumBalance));
        ValidateThreshold(maximumBalance, nameof(maximumBalance));
        if (minimumBalance.HasValue && maximumBalance.HasValue &&
            minimumBalance.Value >= maximumBalance.Value)
        {
            throw new ArgumentException(
                "The minimum balance threshold must be lower than the maximum threshold.");
        }
    }

    public static DateOnly GetTrendStart(
        AccountTrendRange range,
        DateOnly endDate,
        DateOnly earliestMovementDate)
        => range switch
        {
            AccountTrendRange.ThirtyDays => endDate.AddDays(-29),
            AccountTrendRange.NinetyDays => endDate.AddDays(-89),
            AccountTrendRange.TwelveMonths =>
                new DateOnly(endDate.Year, endDate.Month, 1).AddMonths(-11),
            AccountTrendRange.All => earliestMovementDate <= endDate
                ? earliestMovementDate
                : endDate,
            _ => throw new ArgumentOutOfRangeException(
                nameof(range),
                range,
                "Unknown account trend range."),
        };

    private static void ValidateThreshold(decimal? value, string parameterName)
    {
        if (!value.HasValue)
            return;
        if (Math.Abs(value.Value) > MaximumThresholdAmount)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                value,
                $"A balance threshold must be between {-MaximumThresholdAmount:N2} and {MaximumThresholdAmount:N2}.");
        }
        if (decimal.Round(value.Value, 2) != value.Value)
        {
            throw new ArgumentException(
                "A balance threshold cannot have more than two decimal places.",
                parameterName);
        }
    }
}

public static class AccountBalanceTrendCalculator
{
    public const int MaximumChartPoints = 120;

    public static AccountBalanceTrend Calculate(
        IEnumerable<AccountBalanceMovement> movements,
        DateOnly startDate,
        DateOnly endDate)
    {
        ArgumentNullException.ThrowIfNull(movements);
        if (startDate > endDate)
            throw new ArgumentException("The trend start date cannot be after its end date.");

        var dailyMovements = movements
            .Where(movement => movement.Date <= endDate)
            .GroupBy(movement => movement.Date)
            .Select(group => new AccountBalanceMovement(
                group.Key,
                group.Sum(movement => movement.SignedAmount)))
            .OrderBy(movement => movement.Date)
            .ToList();

        var openingBalance = dailyMovements
            .Where(movement => movement.Date < startDate)
            .Sum(movement => movement.SignedAmount);
        var runningBalance = openingBalance;
        var points = new List<AccountBalancePoint>
        {
            new(startDate, openingBalance),
        };

        foreach (var movement in dailyMovements.Where(movement => movement.Date >= startDate))
        {
            runningBalance += movement.SignedAmount;
            if (movement.Date == startDate)
                points[0] = new AccountBalancePoint(startDate, runningBalance);
            else
                points.Add(new AccountBalancePoint(movement.Date, runningBalance));
        }

        if (points[^1].Date != endDate)
            points.Add(new AccountBalancePoint(endDate, runningBalance));

        var lowestBalance = points.Min(point => point.Balance);
        var highestBalance = points.Max(point => point.Balance);
        return new AccountBalanceTrend(
            startDate,
            endDate,
            openingBalance,
            runningBalance,
            runningBalance - openingBalance,
            lowestBalance,
            highestBalance,
            Sample(points, MaximumChartPoints));
    }

    private static IReadOnlyList<AccountBalancePoint> Sample(
        IReadOnlyList<AccountBalancePoint> points,
        int maximumPoints)
    {
        if (points.Count <= maximumPoints)
            return points;

        var sampled = new List<AccountBalancePoint>(maximumPoints) { points[0] };
        var interiorCount = points.Count - 2;
        var stride = (double)interiorCount / (maximumPoints - 2);
        for (var index = 0; index < maximumPoints - 2; index++)
        {
            var sourceIndex = 1 + (int)Math.Floor(index * stride);
            sampled.Add(points[Math.Min(sourceIndex, points.Count - 2)]);
        }
        sampled.Add(points[^1]);
        return sampled;
    }
}

public sealed record AccountBalanceMovement(DateOnly Date, decimal SignedAmount);

public sealed record AccountBalancePoint(DateOnly Date, decimal Balance);

public sealed record AccountBalanceTrend(
    DateOnly StartDate,
    DateOnly EndDate,
    decimal OpeningBalance,
    decimal ClosingBalance,
    decimal NetChange,
    decimal LowestBalance,
    decimal HighestBalance,
    IReadOnlyList<AccountBalancePoint> Points);
