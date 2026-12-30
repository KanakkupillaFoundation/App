namespace Kanakkupilla.Application.Interfaces;

/// <summary>Serializes complete local-data operations without sharing their scoped state.</summary>
public interface ILocalDataOperationCoordinator
{
    long Generation { get; }

    /// <summary>Invalidates pending presentation work after lock or owned-data replacement.</summary>
    void InvalidateLifecycle();

    ValueTask<IAsyncDisposable> EnterAsync(CancellationToken ct = default);
}
