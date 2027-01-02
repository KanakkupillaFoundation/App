#if !INNVT_FRAMEWORK_OPENSOURCE
using Innvt.Framework.Abstractions.Onboarding;

namespace Kanakkupilla.Infrastructure.Services;

/// <summary>
/// Coordinates mutual exclusion between manual/scheduled snapshot writes and destination migrations.
/// </summary>
internal sealed class BackupScheduledSyncPauseHandle : IBackupScheduledSyncPauseHandle, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<IAsyncDisposable?> TryAcquirePauseAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var acquired = await _gate.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
        return acquired ? new PauseLease(_gate) : null;
    }

    public void Dispose() => _gate.Dispose();

    private sealed class PauseLease(SemaphoreSlim gate) : IAsyncDisposable
    {
        private SemaphoreSlim? _gate = gate;

        public ValueTask DisposeAsync()
        {
            Interlocked.Exchange(ref _gate, null)?.Release();
            return ValueTask.CompletedTask;
        }
    }
}
#endif
