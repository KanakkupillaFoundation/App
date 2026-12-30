using Avalonia.Threading;

namespace Kanakkupilla.UI.Tests;

/// <summary>Establishes real background entry before a fixture joins its original producer.</summary>
internal static class OriginalUiBackgroundWork
{
    internal static void Start(Action action, out Task original)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        original = Task.Run(() =>
        {
            // This signal is not the producer or the queued UI operation.
            // Signal first so an assertion or action failure remains joinable.
            entered.SetResult();
            Assert.False(Dispatcher.UIThread.CheckAccess());
            action();
        });
        // A promise-only wait cannot inline the separate queued producer.
        entered.Task.GetAwaiter().GetResult();
    }
}
