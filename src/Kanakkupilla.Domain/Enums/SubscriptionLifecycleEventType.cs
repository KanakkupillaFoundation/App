namespace Kanakkupilla.Domain.Enums;

public enum SubscriptionLifecycleEventType
{
    Created = 0,
    TrialConfigured = 1,
    TrialRemoved = 2,
    CancellationScheduled = 3,
    CancellationReversed = 4,
}
