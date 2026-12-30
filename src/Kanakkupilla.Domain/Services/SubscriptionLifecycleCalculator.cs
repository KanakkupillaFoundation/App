using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Services;

public static class SubscriptionLifecycleCalculator
{
    public static SubscriptionTrialStatus GetTrialStatus(
        DateOnly? startDate,
        DateOnly? trialEndDate,
        DateOnly today)
    {
        if (trialEndDate is null)
            return SubscriptionTrialStatus.None;
        if (startDate is { } startsOn && today < startsOn)
            return SubscriptionTrialStatus.Scheduled;
        return today <= trialEndDate.Value
            ? SubscriptionTrialStatus.Active
            : SubscriptionTrialStatus.Ended;
    }

    public static DateOnly? GetLastBillableDate(
        DateOnly? configuredEndDate,
        DateOnly? cancellationEffectiveDate)
    {
        var cancellationBoundary = cancellationEffectiveDate?.AddDays(-1);
        if (configuredEndDate is null)
            return cancellationBoundary;
        if (cancellationBoundary is null)
            return configuredEndDate;
        return configuredEndDate.Value <= cancellationBoundary.Value
            ? configuredEndDate
            : cancellationBoundary;
    }
}
