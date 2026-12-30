using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Tests.Entities;

public sealed class SetupProgressQuickStartTests
{
    [Fact]
    public void CompleteQuickStart_RequiresEveryDecision()
    {
        var progress = new SetupProgress();
        var now = new DateTime(2026, 8, 1, 10, 0, 0, DateTimeKind.Utc);

        progress.MarkQuickStartCompleted(QuickStartStep.BaseCurrency, now);
        progress.MarkQuickStartCompleted(QuickStartStep.StartMethod, now);
        progress.MarkQuickStartCompleted(QuickStartStep.AppLock, now);

        Assert.Throws<InvalidOperationException>(() => progress.CompleteQuickStart(now));
        Assert.Equal(SetupState.InProgress, progress.QuickStartState);
    }

    [Fact]
    public void CompleteQuickStart_PreservesFirstCompletionTimestamp()
    {
        var progress = new SetupProgress();
        var first = new DateTime(2026, 8, 1, 10, 0, 0, DateTimeKind.Utc);
        foreach (var step in Enum.GetValues<QuickStartStep>())
            progress.MarkQuickStartCompleted(step, first);

        progress.CompleteQuickStart(first);
        progress.CompleteQuickStart(first.AddHours(1));

        Assert.Equal(SetupState.Completed, progress.QuickStartState);
        Assert.Equal(QuickStartStepFlags.All, progress.QuickStartCompletedSteps);
        Assert.Equal(first, progress.QuickStartStartedAtUtc);
        Assert.Equal(first, progress.QuickStartCompletedAtUtc);
    }
}
