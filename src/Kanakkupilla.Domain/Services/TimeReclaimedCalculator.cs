namespace Kanakkupilla.Domain.Services;

public sealed record TimeReclaimedResult(
    int HandledEventCount,
    int EstimatedMinutes,
    decimal EstimatedHours,
    string Formula);

/// <summary>
/// Converts confirmed local cash-flow postings into a transparent time estimate.
/// This is a product estimate, not a measured claim about an individual user.
/// </summary>
public static class TimeReclaimedCalculator
{
    public const int EstimatedMinutesPerHandledEvent = 8;

    public static TimeReclaimedResult Calculate(int handledEventCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(handledEventCount);

        var minutes = checked(handledEventCount * EstimatedMinutesPerHandledEvent);
        return new TimeReclaimedResult(
            handledEventCount,
            minutes,
            decimal.Round(minutes / 60m, 1, MidpointRounding.AwayFromZero),
            $"{handledEventCount} handled event(s) x {EstimatedMinutesPerHandledEvent} estimated minutes");
    }
}
