using System.Collections.Immutable;
using Innvt.Framework.Abstractions.Lifecycle;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.ExchangeRates;

/// <summary>One protected provider configuration and one shared indicative-rate cache.</summary>
public sealed class LiveExchangeRateService(
    ISecureStorageService secureStorage,
    IExchangeRateApiClient client,
    TimeProvider timeProvider,
    ILocalDataOperationCoordinator coordinator,
    IAppWorkLifetime? work = null,
    ProtectedDatabaseRequestCapture? requests = null,
    IOriginalProtectedConfigurationWork? providerWork = null) : ILiveExchangeRateService, ILiveExchangeRateOriginalOperations
{
    private const string StorageKey = "exchange_rate_api_configuration_v1";
    private static readonly TimeSpan ConfigurationWait = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan RefreshWait = TimeSpan.FromSeconds(17);
    private readonly object _sync = new();
    private readonly IAppWorkLifetime _work = work ?? new AppWorkLifetime();
    private readonly SemaphoreSlim _storageGate = new(1, 1);
    private ExchangeRateApiConfiguration _configuration = new();
    private bool _loaded;
    private Task<bool>? _loadTask;
    private long _configurationRevision;
    private long _configurationGeneration;
    private long _epoch;
    private int _pendingMutations;
    private CancellationTokenSource? _requestCancellation;
    private Task<LiveExchangeRateStatusDto>? _refreshTask;
    private long _refreshEpoch;
    private long _refreshGeneration;
    private LiveExchangeRateError _transientError;
    private DateTimeOffset? _transientRetryAfter;
    private int _transientConsecutiveFailures;

    public event EventHandler? ConfigurationStateChanged;

    public Task<LiveExchangeRateStatusDto> BeginGetStatusAsync(CancellationToken operationCt = default)
        => RunOriginalAsync((token, invocation) => GetStatusInvocationAsync(token, invocation), operationCt);
    public Task<LiveExchangeRateStatusDto> BeginReplaceApiKeyAsync(string apiKey, CancellationToken operationCt = default)
        => RunOriginalAsync((token, invocation) => ReplaceApiKeyInvocationAsync(apiKey, token, invocation), operationCt);
    public Task<LiveExchangeRateStatusDto> BeginSetEnabledAsync(bool enabled, CancellationToken operationCt = default)
        => RunOriginalAsync((token, invocation) => SetEnabledInvocationAsync(enabled, token, invocation), operationCt);
    public Task<LiveExchangeRateStatusDto> BeginRemoveApiKeyAsync(CancellationToken operationCt = default)
        => RunOriginalAsync((token, invocation) => RemoveApiKeyInvocationAsync(token, invocation), operationCt);
    public Task<LiveExchangeRateStatusDto> BeginClearLocalConfigurationAsync(CancellationToken operationCt = default)
        => RunOriginalAsync((token, invocation) => MutateAsync(null, remove: true, token, invocation: invocation), operationCt);
    public Task<LiveExchangeRateStatusDto> BeginRefreshAsync(CancellationToken operationCt = default)
        => RunOriginalAsync((token, invocation) => RefreshInvocationAsync(token, invocation), operationCt);

    private Task<LiveExchangeRateStatusDto> RunOriginalAsync(
        Func<CancellationToken, OriginalInvocation, Task<LiveExchangeRateStatusDto>> body, CancellationToken ct)
        => _work.RunAsync(token =>
        {
            var invocation = new OriginalInvocation();
            return invocation.CompleteAsync(() => body(token, invocation));
        }, ct);


    public LiveExchangeRateStatusDto GetCachedStatus()
    {
        lock (_sync) return Status();
    }

    public Task<LiveExchangeRateStatusDto> GetStatusAsync(CancellationToken ct = default)
        => GetStatusInvocationAsync(ct);

    private async Task<LiveExchangeRateStatusDto> GetStatusInvocationAsync(CancellationToken ct, OriginalInvocation? invocation = null, IOriginalRequestCapture? originalRequest = null)
    {
        await EnsureLoadedAsync(ct, originalRequest, invocation).ConfigureAwait(false);
        lock (_sync) return Status();
    }

    public Task<LiveExchangeRateStatusDto> ReplaceApiKeyAsync(string apiKey, CancellationToken ct = default)
        => ReplaceApiKeyInvocationAsync(apiKey, ct);

    private async Task<LiveExchangeRateStatusDto> ReplaceApiKeyInvocationAsync(string apiKey, CancellationToken ct, OriginalInvocation? invocation = null)
    {
        var originalRequest = requests?.CaptureForInvocation(coordinator.Generation);
        if (!ExchangeRateApiKeyPolicy.TryNormalize(apiKey, out var key))
            return (await GetStatusInvocationAsync(ct, invocation, invocation is null ? null : originalRequest).ConfigureAwait(false)) with { Error = LiveExchangeRateError.InvalidKey };
        if (!await EnsureLoadedAsync(ct, originalRequest, invocation).ConfigureAwait(false))
        {
            lock (_sync) return Status() with { Error = LiveExchangeRateError.SecureStorageUnavailable };
        }
        lock (_sync)
        {
            if (_loaded && _pendingMutations == 0 && string.Equals(_configuration.ApiKey, key, StringComparison.Ordinal))
                return Status();
        }
        return await MutateAsync(configuration => configuration with
        {
            ApiKey = key,
            Validation = LiveExchangeRateKeyValidationState.Pending,
            LastError = LiveExchangeRateError.None,
            RetryAfterUtc = null,
            ConsecutiveFailures = 0,
        }, remove: false, ct, originalRequest, invocation).ConfigureAwait(false);
    }

    public Task<LiveExchangeRateStatusDto> SetEnabledAsync(bool enabled, CancellationToken ct = default)
        => SetEnabledInvocationAsync(enabled, ct);

    private async Task<LiveExchangeRateStatusDto> SetEnabledInvocationAsync(bool enabled, CancellationToken ct, OriginalInvocation? invocation = null)
    {
        var originalRequest = requests?.CaptureForInvocation(coordinator.Generation);
        if (!await EnsureLoadedAsync(ct, originalRequest, invocation).ConfigureAwait(false))
        {
            lock (_sync) return Status() with { Error = LiveExchangeRateError.SecureStorageUnavailable };
        }
        lock (_sync)
        {
            if (_pendingMutations == 0 && _configuration.Enabled == enabled) return Status();
        }
        return await MutateAsync(configuration => configuration with
        {
            Enabled = enabled,
            LastError = LiveExchangeRateError.None,
            RetryAfterUtc = null,
            ConsecutiveFailures = 0,
        }, remove: false, ct, originalRequest, invocation).ConfigureAwait(false);
    }

    public Task<LiveExchangeRateStatusDto> RemoveApiKeyAsync(CancellationToken ct = default)
        => RemoveApiKeyInvocationAsync(ct);

    private Task<LiveExchangeRateStatusDto> RemoveApiKeyInvocationAsync(CancellationToken ct, OriginalInvocation? invocation = null)
        => MutateAsync(configuration => configuration with
        {
            Enabled = false,
            ApiKey = null,
            Validation = LiveExchangeRateKeyValidationState.NotConfigured,
            LastError = LiveExchangeRateError.None,
            RetryAfterUtc = null,
            ConsecutiveFailures = 0,
        }, remove: false, ct, invocation: invocation);

    public Task<LiveExchangeRateStatusDto> ClearLocalConfigurationAsync(CancellationToken ct = default)
        => MutateAsync(null, remove: true, ct);

    public Task<LiveExchangeRateStatusDto> RefreshAsync(CancellationToken ct = default)
        => RefreshInvocationAsync(ct);

    private async Task<LiveExchangeRateStatusDto> RefreshInvocationAsync(CancellationToken ct, OriginalInvocation? invocation = null)
    {
        var originalRequest = requests?.CaptureForInvocation(coordinator.Generation);
        if (!await EnsureLoadedAsync(ct, originalRequest, invocation).ConfigureAwait(false))
        {
            lock (_sync) return Status();
        }
        Task<LiveExchangeRateStatusDto> request;
        CancellationTokenSource? superseded = null;
        lock (_sync)
        {
            ct.ThrowIfCancellationRequested();
            var status = Status();
            if (_pendingMutations != 0) return status;
            if (!_configuration.Enabled) return status with { Error = LiveExchangeRateError.Disabled };
            if (_configuration.ApiKey is null) return status with { Error = LiveExchangeRateError.NotConfigured };
            // A replaced key must validate itself, even when the prior key's public table is fresh.
            if (_configuration.Validation == LiveExchangeRateKeyValidationState.Validated && !status.IsStale)
                return status;
            if (status.RetryAfterUtc > timeProvider.GetUtcNow()) return status;
            if (_requestCancellation is not null && _refreshTask is { IsCompleted: false } &&
                _refreshEpoch == _epoch && _refreshGeneration == coordinator.Generation)
                request = _refreshTask;
            else
            {
                var epoch = _epoch;
                var generation = coordinator.Generation;
                var configuration = _configuration;
                _refreshTask = _work.RunAsync(_ =>
                {
                    var cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct, _work.Stopping);
                    superseded = _requestCancellation;
                    _requestCancellation = cancellation;
                    _refreshEpoch = epoch;
                    _refreshGeneration = generation;
                    // No data gate or scoped DbContext is retained during HTTP.
                    try { return Task.Run(() => RefreshCoreAsync(configuration, epoch, generation, cancellation, originalRequest)); }
                    catch { _requestCancellation = superseded; cancellation.Dispose(); throw; }
                });
                request = _refreshTask;
            }
        }
        invocation?.Track(request);
        CancelRequest(superseded);
        if (invocation is not null) return await invocation.AwaitAsync(request).ConfigureAwait(false);
        try
        {
            // The client has a 15-second request budget; allow two more seconds for storage.
            // Only this caller leaves on timeout. An entered native write keeps its real gate.
            return await request.WaitAsync(RefreshWait, timeProvider, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            lock (_sync) return Status() with { Error = LiveExchangeRateError.TimedOut };
        }
    }

    private async Task<bool> EnsureLoadedAsync(CancellationToken ct, IOriginalRequestCapture? originalRequest = null, OriginalInvocation? invocation = null)
    {
        ct.ThrowIfCancellationRequested();
        originalRequest ??= requests?.CaptureForInvocation(coordinator.Generation);
        originalRequest?.VerifyBeforeScopeResolution();
        Task<bool> load;
        lock (_sync)
        {
            InvalidateObsoleteConfiguration();
            if (_loaded) return true;
            if (_work.IsClosing) return false;
            if (_loadTask is null || (_loadTask.IsCompleted &&
                (_transientRetryAfter is null || _transientRetryAfter <= timeProvider.GetUtcNow())))
            {
                _transientError = LiveExchangeRateError.None;
                _transientRetryAfter = null;
                var revision = _configurationRevision;
                var generation = coordinator.Generation;
                // GetAsync may enter a synchronous native Keychain call before returning a Task.
                // Only this shared worker owns that call and its real storage-gate lifetime.
                _loadTask = _work.RunAsync(_ => Task.Run(async () =>
                {
                    try { return await LoadConfigurationAsync(revision, generation, originalRequest).ConfigureAwait(false); }
                    finally { NotifyConfigurationStateChanged(); }
                }));
            }
            load = _loadTask;
        }
        invocation?.Track(load);
        try
        {
            return await load.WaitAsync(ConfigurationWait, timeProvider, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // Abandon only this caller's wait, never the shared native read or its gate.
            return false;
        }
        catch (Exception failure)
        {
            invocation?.ObserveBoundedFailure(load, failure);
            throw;
        }
    }

    private async Task<bool> LoadConfigurationAsync(long revision, long generation, IOriginalRequestCapture? originalRequest)
    {
        await _storageGate.WaitAsync().ConfigureAwait(false);
        try
        {
            lock (_sync)
            {
                if (_loaded) return true;
                if (_work.IsClosing || _configurationRevision != revision || coordinator.Generation != generation)
                {
                    InvalidateLoadedConfiguration();
                    return false;
                }
            }
            originalRequest?.VerifyBeforeScopeResolution();
            void CheckOriginalLoad()
            {
                originalRequest?.VerifyBeforeScopeResolution();
                lock (_sync) if (_work.IsClosing || _configurationRevision != revision || coordinator.Generation != generation)
                    throw new OperationCanceledException("The original FX load changed.");
            }
            var stored = providerWork is null
                ? await secureStorage.GetAsync(StorageKey).ConfigureAwait(false)
                : await providerWork.ReadAsync(_work, this, RequireProviderRequest(originalRequest),
                    CheckOriginalLoad, StorageKey).ConfigureAwait(false);
            originalRequest?.VerifyBeforeScopeResolution();
            var configuration = stored is null ? new ExchangeRateApiConfiguration()
                : ExchangeRateApiConfigurationSerializer.Deserialize(stored);
            lock (_sync)
            {
                if (_work.IsClosing || _configurationRevision != revision || coordinator.Generation != generation)
                {
                    InvalidateLoadedConfiguration();
                    return false;
                }
                _configuration = configuration;
                _loaded = true;
                _configurationGeneration = generation;
                _transientError = LiveExchangeRateError.None;
                _transientRetryAfter = null;
                _transientConsecutiveFailures = 0;
            }
            return true;
        }
        catch (Exception)
        {
            // Inaccessible/corrupt storage is not a missing credential and is never overwritten.
            lock (_sync)
            {
                if (_configurationRevision == revision && coordinator.Generation == generation)
                    SetTransientError(LiveExchangeRateError.SecureStorageUnavailable);
                else InvalidateLoadedConfiguration();
            }
            return false;
        }
        finally { _storageGate.Release(); }
    }

    private async Task<LiveExchangeRateStatusDto> MutateAsync(
        Func<ExchangeRateApiConfiguration, ExchangeRateApiConfiguration>? update, bool remove, CancellationToken ct,
        IOriginalRequestCapture? originalRequest = null, OriginalInvocation? invocation = null)
    {
        originalRequest ??= requests?.CaptureForInvocation(coordinator.Generation);
        originalRequest?.VerifyBeforeScopeResolution();
        var operation = _work.RunAsync(token => MutateOwnedAsync(update, remove, token, originalRequest, invocation), ct);
        invocation?.Track(operation);
        if (invocation is not null) return await invocation.AwaitAsync(operation).ConfigureAwait(false);
        try { return await operation.WaitAsync(ConfigurationWait, timeProvider, ct).ConfigureAwait(false); }
        catch (TimeoutException)
        {
            lock (_sync) return Status() with { Error = LiveExchangeRateError.SecureStorageUnavailable };
        }
    }

    private async Task<LiveExchangeRateStatusDto> MutateOwnedAsync(
        Func<ExchangeRateApiConfiguration, ExchangeRateApiConfiguration>? update, bool remove, CancellationToken ct,
        IOriginalRequestCapture? originalRequest, OriginalInvocation? invocation)
    {
        ct.ThrowIfCancellationRequested();
        originalRequest?.VerifyBeforeScopeResolution();
        using var deadline = new CancellationTokenSource(ConfigurationWait, timeProvider);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        ct.ThrowIfCancellationRequested(); // Setup may reenter terminal admission.
        long epoch;
        CancellationTokenSource? superseded;
        var generation = coordinator.Generation;
        lock (_sync)
        {
            epoch = ++_epoch;
            _pendingMutations++;
            superseded = _requestCancellation;
        }
        CancelRequest(superseded);
        try
        {
            // This actual task awaits the worker, final notification and CTS disposal.
            // A bounded caller wait never releases its completion custody.
            Task<LiveExchangeRateStatusDto> worker;
            try { worker = Task.Run(() => MutateCoreAsync(update, remove, epoch, generation, cancellation.Token, originalRequest, invocation)); }
            catch
            {
                lock (_sync) --_pendingMutations;
                throw;
            }
            return await worker.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            lock (_sync) return Status() with { Error = LiveExchangeRateError.SecureStorageUnavailable };
        }
        finally { NotifyConfigurationStateChanged(); }
    }

    private async Task<LiveExchangeRateStatusDto> MutateCoreAsync(
        Func<ExchangeRateApiConfiguration, ExchangeRateApiConfiguration>? update, bool remove,
        long epoch, long generation, CancellationToken ct, IOriginalRequestCapture? originalRequest, OriginalInvocation? invocation)
    {
        var acquired = false;
        try
        {
            if (!remove && !await EnsureLoadedAsync(ct, originalRequest, invocation).ConfigureAwait(false))
            {
                lock (_sync) return Status() with { Error = LiveExchangeRateError.SecureStorageUnavailable };
            }
            await _storageGate.WaitAsync(ct).ConfigureAwait(false);
            acquired = true;
            ExchangeRateApiConfiguration next;
            lock (_sync)
            {
                EnsureCurrent(epoch, generation, ct);
                next = remove ? new ExchangeRateApiConfiguration() : update!(_configuration);
            }
            var serialized = remove ? null : ExchangeRateApiConfigurationSerializer.Serialize(next);
            lock (_sync) EnsureCurrent(epoch, generation, ct);
            originalRequest?.VerifyBeforeScopeResolution();
            void CheckOriginalMutation()
            {
                originalRequest?.VerifyBeforeScopeResolution();
                lock (_sync) EnsureCurrent(epoch, generation, ct);
            }
            if (providerWork is null)
            {
                if (remove) await secureStorage.RemoveAsync(StorageKey).ConfigureAwait(false);
                else await secureStorage.SetAsync(StorageKey, serialized!).ConfigureAwait(false);
            }
            else if (remove) await providerWork.RemoveAsync(_work, this, RequireProviderRequest(originalRequest),
                CheckOriginalMutation, StorageKey, ct).ConfigureAwait(false);
            else await providerWork.WriteAsync(_work, this, RequireProviderRequest(originalRequest),
                CheckOriginalMutation, StorageKey, serialized!, ct).ConfigureAwait(false);
            // The entered write is settled; verify its original frame BEFORE advertising loaded cache.
            try { originalRequest?.VerifyBeforeScopeResolution(); }
            catch
            {
                lock (_sync) InvalidateLoadedConfiguration();
                throw;
            }
            lock (_sync)
            {
                SetStoredConfiguration(next, generation);
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        {
            lock (_sync)
            {
                if (originalRequest is not null || coordinator.Generation != generation) InvalidateLoadedConfiguration();
                else if (_epoch == epoch) SetTransientError(LiveExchangeRateError.SecureStorageUnavailable);
            }
        }
        finally
        {
            if (acquired) _storageGate.Release();
            lock (_sync) _pendingMutations--;
        }
        lock (_sync) return Status();
    }

    private async Task<LiveExchangeRateStatusDto> RefreshCoreAsync(
        ExchangeRateApiConfiguration configuration, long epoch, long generation, CancellationTokenSource cancellation,
        IOriginalRequestCapture? originalRequest)
    {
        var ct = cancellation.Token;
        try
        {
            lock (_sync) EnsureCurrent(epoch, generation, ct);
            originalRequest?.VerifyBeforeScopeResolution();
            var response = await client.FetchLatestAsync(configuration.ApiKey!, ct).ConfigureAwait(false);
            var now = timeProvider.GetUtcNow();
            var error = response.Error;
            if (!Enum.IsDefined(error) || error == LiveExchangeRateError.ConfigurationLoading ||
                (error == LiveExchangeRateError.None &&
                (response.Snapshot is null || !ExchangeRateApiConfigurationSerializer.IsCompleteSnapshot(response.Snapshot) ||
                 response.Snapshot.NextUpdateUtc <= now || response.Snapshot.AsOfUtc > now.AddMinutes(5) ||
                 (configuration.Snapshot is not null && response.Snapshot.AsOfUtc < configuration.Snapshot.AsOfUtc))))
                error = LiveExchangeRateError.InvalidResponse;

            var next = error == LiveExchangeRateError.None
                ? configuration with
                {
                    Snapshot = response.Snapshot,
                    Validation = LiveExchangeRateKeyValidationState.Validated,
                    LastError = LiveExchangeRateError.None,
                    RetryAfterUtc = null,
                    ConsecutiveFailures = 0,
                }
                : configuration with
                {
                    LastError = error,
                    RetryAfterUtc = now.Add(Backoff(error, configuration.ConsecutiveFailures)),
                    ConsecutiveFailures = Math.Min(configuration.ConsecutiveFailures + 1,
                        ExchangeRateApiConfigurationSerializer.MaximumConsecutiveFailures),
                    Validation = error is LiveExchangeRateError.InvalidKey or LiveExchangeRateError.InactiveAccount
                        ? LiveExchangeRateKeyValidationState.Rejected : configuration.Validation,
                };
            await PersistRefreshAsync(next, epoch, generation, ct, originalRequest).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            // No exception message can reveal the credential-bearing URI to callers.
            lock (_sync)
            {
                if (_epoch == epoch && coordinator.Generation == generation && !ct.IsCancellationRequested)
                {
                    SetTransientError(LiveExchangeRateError.NetworkUnavailable);
                }
            }
        }
        finally
        {
            lock (_sync)
            {
                if (ReferenceEquals(_requestCancellation, cancellation)) _requestCancellation = null;
            }
            cancellation.Dispose();
            NotifyConfigurationStateChanged();
        }
        lock (_sync) return Status();
    }

    private async Task PersistRefreshAsync(
        ExchangeRateApiConfiguration configuration, long epoch, long generation, CancellationToken ct,
        IOriginalRequestCapture? originalRequest)
    {
        await _storageGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var serialized = ExchangeRateApiConfigurationSerializer.Serialize(configuration);
            lock (_sync) EnsureCurrent(epoch, generation, ct);
            originalRequest?.VerifyBeforeScopeResolution();
            void CheckOriginalRefreshPersistence()
            {
                originalRequest?.VerifyBeforeScopeResolution();
                lock (_sync) EnsureCurrent(epoch, generation, ct);
            }
            if (providerWork is null) await secureStorage.SetAsync(StorageKey, serialized).ConfigureAwait(false);
            else await providerWork.WriteAsync(_work, this, RequireProviderRequest(originalRequest),
                CheckOriginalRefreshPersistence, StorageKey, serialized, ct).ConfigureAwait(false);
            // This entered native write is settled; qualification precedes loaded cache publication.
            try { originalRequest?.VerifyBeforeScopeResolution(); }
            catch
            {
                lock (_sync) InvalidateLoadedConfiguration();
                throw;
            }
            lock (_sync)
            {
                SetStoredConfiguration(configuration, generation);
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        {
            lock (_sync)
            {
                if (originalRequest is not null || coordinator.Generation != generation) InvalidateLoadedConfiguration();
                else if (_epoch == epoch && !ct.IsCancellationRequested)
                {
                    SetTransientError(LiveExchangeRateError.SecureStorageUnavailable);
                }
            }
        }
        finally
        {
            _storageGate.Release();
        }
    }


    private static IOriginalRequestCapture RequireProviderRequest(IOriginalRequestCapture? request)
        => request ?? throw new InvalidOperationException("Captured continuing provider work requires the actual original request.");

    // Local to one Begin invocation. This holds actual child tasks, never a global LastTask
    // or a timeout proxy. A nested worker may enroll its load before its parent settles.
    private sealed class OriginalInvocation
    {
        private readonly object _sync = new();
        private readonly List<Task> _children = [];
        private readonly HashSet<Task> _observedFailures = new(ReferenceEqualityComparer.Instance);

        public void Track(Task child)
        {
            lock (_sync)
                if (!_children.Any(item => ReferenceEquals(item, child))) _children.Add(child);
        }

        public async Task<T> AwaitAsync<T>(Task<T> child)
        {
            Track(child);
            try { return await child.ConfigureAwait(false); }
            catch
            {
                lock (_sync) _observedFailures.Add(child);
                throw;
            }
        }

        public void ObserveBoundedFailure(Task child, Exception failure)
        {
            // A caller's cancellation/timeout is not the still-running child's outcome.
            if (child.Exception?.InnerExceptions.Any(item => ReferenceEquals(item, failure)) == true)
                lock (_sync) _observedFailures.Add(child);
        }

        public async Task<T> CompleteAsync<T>(Func<Task<T>> body)
        {
            T result = default!;
            var failures = new List<Exception>();
            try { result = await body().ConfigureAwait(false); }
            catch (Exception failure) { failures.Add(failure); }
            for (var index = 0; ; ++index)
            {
                Task child;
                lock (_sync)
                {
                    if (index == _children.Count) break;
                    child = _children[index];
                }
                try { await child.ConfigureAwait(false); }
                catch (Exception failure)
                {
                    lock (_sync)
                        if (!_observedFailures.Contains(child)
                            && !failures.Any(item => ReferenceEquals(item, failure))) failures.Add(failure);
                }
            }
            if (failures.Count == 1)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
            if (failures.Count > 1) throw new AggregateException(failures);
            return result;
        }
    }

    private void SetStoredConfiguration(ExchangeRateApiConfiguration configuration, long generation)
    {
        _configurationRevision++;
        if (coordinator.Generation != generation)
        {
            InvalidateLoadedConfiguration();
            return;
        }
        _configuration = configuration;
        _loaded = true;
        _configurationGeneration = generation;
        _transientError = LiveExchangeRateError.None;
        _transientRetryAfter = null;
        _transientConsecutiveFailures = 0;
    }

    private void InvalidateLoadedConfiguration()
    {
        _configuration = new ExchangeRateApiConfiguration();
        _loaded = false;
        _transientError = LiveExchangeRateError.None;
        _transientRetryAfter = null;
        _transientConsecutiveFailures = 0;
    }

    private void InvalidateObsoleteConfiguration()
    {
        if (_loaded && _configurationGeneration != coordinator.Generation)
            InvalidateLoadedConfiguration();
    }

    private void EnsureCurrent(long epoch, long generation, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (_work.IsClosing || _epoch != epoch || coordinator.Generation != generation)
            throw new OperationCanceledException("Provider work was superseded by the local lifecycle.", ct);
    }

    private static void CancelRequest(CancellationTokenSource? cancellation)
    {
        // Callback failures cannot prevent an explicit disable, removal or key change.
        try { cancellation?.Cancel(); }
        catch (AggregateException) { }
        catch (ObjectDisposedException) { }
    }

    private LiveExchangeRateStatusDto Status()
    {
        InvalidateObsoleteConfiguration();
        var snapshot = _configuration.Snapshot;
        var now = timeProvider.GetUtcNow();
        var retryAfter = _configuration.RetryAfterUtc;
        if (_transientRetryAfter is { } transient && (retryAfter is null || transient > retryAfter))
            retryAfter = transient;
        return new LiveExchangeRateStatusDto(
            _configuration.Enabled, _configuration.ApiKey is not null,
            snapshot?.FetchedAtUtc, snapshot?.AsOfUtc, snapshot?.NextUpdateUtc,
            snapshot is null || now < snapshot.AsOfUtc || now >= snapshot.NextUpdateUtc,
            snapshot?.Quotes ?? ImmutableArray<LiveExchangeRateQuoteDto>.Empty,
            _transientError != LiveExchangeRateError.None ? _transientError
                : !_loaded ? LiveExchangeRateError.ConfigurationLoading : _configuration.LastError,
            _requestCancellation is not null && _refreshEpoch == _epoch &&
                _refreshGeneration == coordinator.Generation, _configuration.Validation,
            retryAfter, _loaded);
    }

    private void NotifyConfigurationStateChanged()
    {
        if (_work.IsClosing) return;
        var notification = ConfigurationStateChanged;
        if (notification is null) return;
        foreach (var observer in notification.GetInvocationList().Cast<EventHandler>())
        {
            if (_work.IsClosing) return;
            try { observer(this, EventArgs.Empty); }
            catch (Exception) { /* Optional presentation observers cannot fault protected state. */ }
        }
    }

    private void SetTransientError(LiveExchangeRateError error)
    {
        _transientError = error;
        _transientRetryAfter = timeProvider.GetUtcNow().Add(Backoff(error, _transientConsecutiveFailures));
        _transientConsecutiveFailures = Math.Min(_transientConsecutiveFailures + 1,
            ExchangeRateApiConfigurationSerializer.MaximumConsecutiveFailures);
    }

    private static TimeSpan Backoff(LiveExchangeRateError error, int priorFailures) => error switch
    {
        LiveExchangeRateError.QuotaReached or LiveExchangeRateError.InvalidKey or
            LiveExchangeRateError.InactiveAccount or LiveExchangeRateError.MalformedRequest or
            LiveExchangeRateError.UnsupportedCurrency => TimeSpan.FromHours(24),
        _ => TimeSpan.FromMinutes(Math.Min(5 * (1 << Math.Min(priorFailures, 7)), 360)),
    };
}
