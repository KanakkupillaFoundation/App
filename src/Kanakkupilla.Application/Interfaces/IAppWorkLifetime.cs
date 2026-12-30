namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// App-owned terminal lifetime. Admission covers the complete returned Task,
/// including scope disposal and notification/cancellation-source finalization.
/// No Framework types cross this portable boundary.
/// </summary>
public interface IAppWorkLifetime
{
    bool IsClosing { get; }
    CancellationToken Stopping { get; }
    /// <summary>
    /// Reserves before invoking the producer synchronously on the calling thread.
    /// Accepted producer preludes run before this call returns; asynchronous completion
    /// remains in the returned actual envelope. Refusal returns a terminal faulted task
    /// without invoking the producer. It never schedules the prelude on a later queue.
    /// </summary>
    Task RunAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default);
    /// <summary>Uses the same eager producer/admission contract and preserves its result.</summary>
    Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct = default);
    /// <summary>Closes new work without invoking cancellation callbacks; returns stable actual-work quiescence.</summary>
    Task CloseAdmission();
    /// <summary>Requests cancellation outside the gate after app-owned UI retirement; joins the one actual callback sequence.</summary>
    Task RequestStop();
    /// <summary>Convenience close-and-cancel returns stable actual-work quiescence. A concurrent stop callback sequence must be joined separately through RequestStop.</summary>
    Task CloseAsync();
}
