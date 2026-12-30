using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// Durable, versioned state for the single-user first-run workflow.
/// Stable entity IDs make every data-producing setup step safe to retry.
/// </summary>
public sealed class SetupProgress
{
    public const int CurrentSchemaVersion = 2;

    public Guid UserId { get; set; }
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public SetupState State { get; set; } = SetupState.NotStarted;
    public SetupStepFlags CompletedSteps { get; set; }
    public SetupStepFlags SkippedSteps { get; set; }
    public SetupState QuickStartState { get; set; } = SetupState.NotStarted;
    public QuickStartStepFlags QuickStartCompletedSteps { get; set; }
    public QuickStartMethod QuickStartMethod { get; set; } = QuickStartMethod.NotSelected;
    public Guid IncomeSourceId { get; set; } = Guid.NewGuid();
    public Guid AccountId { get; set; } = Guid.NewGuid();
    public Guid RecurringExpenseId { get; set; } = Guid.NewGuid();
    public Guid LoanEmiId { get; set; } = Guid.NewGuid();
    public Guid SubscriptionId { get; set; } = Guid.NewGuid();
    public Guid GoalId { get; set; } = Guid.NewGuid();
    public DateTime? StartedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public DateTime? QuickStartStartedAtUtc { get; set; }
    public DateTime? QuickStartCompletedAtUtc { get; set; }
    public DateTime LastModifiedAtUtc { get; set; } = DateTime.UtcNow;

    public User User { get; set; } = null!;

    public SetupStepFlags ResolvedSteps => CompletedSteps | SkippedSteps;

    public bool IsQuickStartCompleted(QuickStartStep step)
        => (QuickStartCompletedSteps & ToFlag(step)) != 0;

    public void MarkQuickStartCompleted(QuickStartStep step, DateTime utcNow)
    {
        QuickStartCompletedSteps |= ToFlag(step);
        QuickStartState = SetupState.InProgress;
        QuickStartStartedAtUtc ??= utcNow;
        QuickStartCompletedAtUtc = null;
        LastModifiedAtUtc = utcNow;
    }

    public void CompleteQuickStart(DateTime utcNow)
    {
        if ((QuickStartCompletedSteps & QuickStartStepFlags.All) != QuickStartStepFlags.All)
            throw new InvalidOperationException("Complete every quick-start decision before entering Home.");

        QuickStartState = SetupState.Completed;
        QuickStartStartedAtUtc ??= utcNow;
        QuickStartCompletedAtUtc ??= utcNow;
        LastModifiedAtUtc = utcNow;
    }

    public bool IsResolved(SetupStep step) => (ResolvedSteps & ToFlag(step)) != 0;

    public void MarkCompleted(SetupStep step, DateTime utcNow)
    {
        var flag = ToFlag(step);
        CompletedSteps |= flag;
        SkippedSteps &= ~flag;
        MarkInProgress(utcNow);
    }

    public void MarkSkipped(SetupStep step, DateTime utcNow)
    {
        var flag = ToFlag(step);
        SkippedSteps |= flag;
        CompletedSteps &= ~flag;
        MarkInProgress(utcNow);
    }

    public void Complete(DateTime utcNow)
    {
        if ((ResolvedSteps & SetupStepFlags.All) != SetupStepFlags.All)
            throw new InvalidOperationException("Resolve every setup step before completing setup.");

        State = SetupState.Completed;
        CompletedAtUtc ??= utcNow;
        LastModifiedAtUtc = utcNow;
    }

    public static SetupStepFlags ToFlag(SetupStep step)
    {
        if (!Enum.IsDefined(step))
            throw new ArgumentOutOfRangeException(nameof(step));

        return (SetupStepFlags)(1 << (int)step);
    }

    public static QuickStartStepFlags ToFlag(QuickStartStep step)
    {
        if (!Enum.IsDefined(step))
            throw new ArgumentOutOfRangeException(nameof(step));

        return (QuickStartStepFlags)(1 << (int)step);
    }

    private void MarkInProgress(DateTime utcNow)
    {
        State = SetupState.InProgress;
        StartedAtUtc ??= utcNow;
        CompletedAtUtc = null;
        LastModifiedAtUtc = utcNow;
    }
}
