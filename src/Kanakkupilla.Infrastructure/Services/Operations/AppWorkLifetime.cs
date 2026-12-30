using Innvt.Framework.Core.Lifetime;
using Kanakkupilla.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Kanakkupilla.Infrastructure.Services.Operations;

/// <summary>Product cancellation/outcome adapter; Core owns admission and actual-Task custody.</summary>
public sealed class AppWorkLifetime : IAppWorkLifetime, IDisposable
{
    // Includes queued scoped work and optional native work. Refusal never invokes a producer.
    public const int DefaultCapacity = 256;
    private readonly OperationAdmission _admission;
    private readonly CancellationTokenSource _stopping = new();
    private readonly ILogger<AppWorkLifetime>? _logger;
    private readonly object _failureSync = new();
    private readonly List<(OperationAdmission.Reservation Reservation, Task Producer)> _bindingFailures = [];
    private readonly CancellationToken _stoppingToken;
    private int _closing;
    private int _stopRequested;
    private readonly TaskCompletionSource _stopCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _disposed;

    public AppWorkLifetime(ILogger<AppWorkLifetime>? logger = null, int capacity = DefaultCapacity)
    {
        _admission = new OperationAdmission(capacity);
        _logger = logger;
        _stoppingToken = _stopping.Token;
    }

    public bool IsClosing => Volatile.Read(ref _closing) != 0;
    public CancellationToken Stopping => _stoppingToken;

    public Task RunAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return RunAsync(async token => { await operation(token).ConfigureAwait(false); return true; }, ct);
    }

    public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ct.ThrowIfCancellationRequested();
        if (IsClosing || !_admission.TryReserve(out var reservation))
            return Task.FromException<T>(IsClosing
                ? new OperationCanceledException("Application shutdown has closed work admission.", Stopping)
                : new InvalidOperationException("Application work capacity is exhausted. Retry after current work finishes."));

        Task<T> producer;
        try { producer = CompleteAsync(operation, ct); }
        catch
        {
            // Only an invocation which actually threw before returning any Task may abandon.
            reservation.AbandonBeforeTask();
            throw;
        }
        try { reservation.Bind(producer); }
        catch (Exception failure)
        {
            // Preserve the exact pair for explicit diagnosis/recovery. Never falsely release
            // custody, bind a wrapper/timeout, or automatically retry a registration failure.
            lock (_failureSync) _bindingFailures.Add((reservation, producer));
            // A failed custody observer is terminal for new product admission.
            // Already-admitted producers retain their outcome and actual-task ownership.
            _ = CloseAsync();
            Report(failure);
            // Observer setup failure is not the already-running producer's outcome.
            // Return its exact task; unjoined custody remains fail-closed for shutdown.
        }
        return producer;
    }

    private async Task<T> CompleteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct, Stopping);
        try
        {
            cancellation.Token.ThrowIfCancellationRequested();
            return await operation(cancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception failure) { Report(failure); throw; }
        // The using finalizer is inside this actual Task's terminal boundary.
    }

    public Task CloseAdmission()
    {
        Interlocked.Exchange(ref _closing, 1);
        return _admission.CloseAdmission();
    }

    public Task RequestStop()
    {
        if (!IsClosing) throw new InvalidOperationException("Close admission before requesting app cancellation.");
        if (Interlocked.Exchange(ref _stopRequested, 1) != 0) return _stopCompletion.Task;
        // Cancellation callbacks may reenter; no gate or app lock is held.
        try
        {
            _stopping.Cancel();
            _stopCompletion.TrySetResult();
        }
        catch (Exception failure)
        {
            Report(failure);
            _stopCompletion.TrySetException(failure);
        }
        return _stopCompletion.Task;
    }

    public Task CloseAsync()
    {
        var quiescence = CloseAdmission();
        // Actual work quiescence is distinct from the shared cancellation outcome.
        // Retirement owners must also join RequestStop before releasing resources.
        _ = RequestStop();
        return quiescence;
    }

    /// <summary>DI releases the cancellation source only after the app has joined real work.</summary>
    public void Dispose()
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        var quiescence = CloseAsync();
        if (!quiescence.IsCompleted || !_stopCompletion.Task.IsCompleted)
            throw new InvalidOperationException("Join app work and finish cancellation callbacks before disposal.");
        if (Interlocked.Exchange(ref _disposed, 1) == 0) _stopping.Dispose();
        // The cached canceled token remains readable by closed-admission refusals.
        // No post-disposal WaitHandle/native handle contract is supplied.
    }

    /// <summary>Explicit recovery only for a previously failed same-Task observer registration.</summary>
    public void RetryFailedBindings()
    {
        (OperationAdmission.Reservation Reservation, Task Producer)[] failures;
        lock (_failureSync) failures = _bindingFailures.ToArray();
        foreach (var failure in failures)
        {
            try { failure.Reservation.Bind(failure.Producer); }
            catch (InvalidOperationException) when (failure.Producer.IsCompleted)
            {
                // The exact Core body may settle a terminal producer in its failed
                // registration catch; same-task Bind then rejects that retired slot.
            }
            lock (_failureSync) _bindingFailures.Remove(failure);
        }
    }

    private void Report(Exception failure)
    {
        try { _logger?.LogError(failure, "Application work lifetime failure"); }
        catch (Exception) { /* Diagnostics cannot settle work or suppress its original outcome. */ }
    }
}
