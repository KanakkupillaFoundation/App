using System.Runtime.ExceptionServices;
using Kanakkupilla.Application.Interfaces;

namespace Kanakkupilla.UI.Services;

/// <summary>Preserves the app's synchronous navigation/feature entry contract without awaiting its cleanup task.</summary>
internal static class AppWorkPrelude
{
    public static void Run(IAppWorkLifetime? work, Func<Task> producer, Func<bool> isRetired)
    {
        if (isRetired()) return;
        if (work is null) { ObserveFault(producer()); return; }
        ExceptionDispatchInfo? synchronousFailure = null;
        var invoked = false;
        var actual = work.RunAsync(_ =>
        {
            invoked = true;
            try { return producer(); }
            catch (Exception failure)
            {
                synchronousFailure = ExceptionDispatchInfo.Capture(failure);
                return Task.FromException(failure);
            }
        });
        ObserveFault(actual);
        if (synchronousFailure is not null) synchronousFailure.Throw(); // Actual envelope was bound first.
        if (!invoked)
        {
            if (isRetired()) return;
            if (!actual.IsCompleted)
                throw new InvalidOperationException("App navigation requires the lifetime's eager producer contract.");
            actual.GetAwaiter().GetResult(); // Completed refusal only, never a potentially asynchronous task.
        }
    }

    private static void ObserveFault(Task actual)
    {
        // The observer owns no product resource, UI callback or ambient execution context.
        if (ExecutionContext.IsFlowSuppressed()) Register();
        else { using (ExecutionContext.SuppressFlow()) Register(); }
        void Register() => _ = actual.ContinueWith(static completed => { _ = completed.Exception; },
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
