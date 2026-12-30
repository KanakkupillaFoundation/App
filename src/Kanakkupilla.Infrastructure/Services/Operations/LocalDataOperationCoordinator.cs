using Kanakkupilla.Application.Interfaces;

namespace Kanakkupilla.Infrastructure.Services.Operations;

/// <summary>Owns the outer-operation gate; nested scoped services never acquire it again.</summary>
public sealed class LocalDataOperationCoordinator : IOriginalLocalDataOperationCoordinator
{
    private static readonly object LegacyEntrySelected = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private object? _entrySource;
    private long _generation;

    public long Generation => Interlocked.Read(ref _generation);

    public void InvalidateLifecycle() => Interlocked.Increment(ref _generation);

    public bool HasOriginalOperationSource
        => Volatile.Read(ref _entrySource) is IOriginalLocalDataOperationSource;

    /// <summary>Install the exact source once, before graph sealing and any legacy entry attempt.</summary>
    /// <remarks>Association checks are correspondence; the real source/common owner still authenticates entry.</remarks>
    public void BindOriginalOperationSourceOnce(IOriginalLocalDataOperationSource originalSource)
    {
        ArgumentNullException.ThrowIfNull(originalSource);
        if (!ReferenceEquals(originalSource.OriginalCoordinator, this))
            throw new InvalidOperationException("The source belongs to a different original coordinator.");
        if (Interlocked.CompareExchange(ref _entrySource, originalSource, null) is not null)
            throw new InvalidOperationException("Original source binding must precede every legacy entry attempt and occur once.");
    }

    public bool TryReserveOriginalOperation(object exactOriginalOperation,
        out IOriginalLocalDataOperation? issued)
    {
        ArgumentNullException.ThrowIfNull(exactOriginalOperation);
        return RequireOriginalSource().TryReserveOriginalOperation(this, exactOriginalOperation, out issued);
    }

    public ValueTask<IAsyncDisposable> EnterAsync(IOriginalLocalDataOperation sameIssuedOperation,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sameIssuedOperation);
        return RequireOriginalSource().EnterOriginalOperationScopeAsync(this, sameIssuedOperation, ct);
    }

    public Task CloseOriginalOperationAdmissionOnceAsync()
        => RequireOriginalSource().CloseOriginalOperationAdmissionOnceAsync(this);

    private IOriginalLocalDataOperationSource RequireOriginalSource()
        => Volatile.Read(ref _entrySource) as IOriginalLocalDataOperationSource
            ?? throw new InvalidOperationException("No original queued operation source is bound.");

    public async ValueTask<IAsyncDisposable> EnterAsync(CancellationToken ct = default)
    {
        // Select legacy before waiting, even if the wait is canceled. A later source
        // cannot coexist with a legacy waiter/lease whose physical scope is unknown.
        var source = Interlocked.CompareExchange(ref _entrySource, LegacyEntrySelected, null);
        if (source is IOriginalLocalDataOperationSource)
            throw new InvalidOperationException("The bound original coordinator requires its explicit issued operation.");
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        return new Lease(_gate);
    }

    private sealed class Lease(SemaphoreSlim gate) : IAsyncDisposable
    {
        private SemaphoreSlim? _gate = gate;

        public ValueTask DisposeAsync()
        {
            Interlocked.Exchange(ref _gate, null)?.Release();
            return ValueTask.CompletedTask;
        }
    }
}
