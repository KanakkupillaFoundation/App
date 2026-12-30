using System.Collections.Immutable;
using Innvt.Framework.Abstractions.Lifecycle;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.Gateway;

/// <summary>Lazy device-owned configuration and explicit discovery, outside all financial scopes.</summary>
public sealed class OptionalGatewayConnectionService(
    ISecureStorageService secureStorage,
    IGatewayCapabilitiesClient client,
    TimeProvider timeProvider,
    ILocalDataOperationCoordinator coordinator,
    IAppWorkLifetime? work = null,
    ProtectedDatabaseRequestCapture? requests = null,
    IOriginalProtectedConfigurationWork? providerWork = null) : IOptionalGatewayConnectionService, IOptionalGatewayOriginalOperations
{
    private const string StorageKey = "optional_gateway_configuration_v1";
    private static readonly TimeSpan NativeWait = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan CheckWait = TimeSpan.FromSeconds(15);
    private readonly object _sync = new();
    private readonly IAppWorkLifetime _work = work ?? new AppWorkLifetime();
    private readonly SemaphoreSlim _storageGate = new(1, 1);
    private GatewayConfiguration _configuration = new();
    private bool _loaded;
    private long _observedGeneration = coordinator.Generation;
    private long _configurationGeneration;
    private long _revision;
    private long _loadEpoch;
    private long _mutationEpoch;
    private long _checkEpoch;
    private int _pendingMutations;
    private Task<bool>? _loadTask;
    private Task<GatewayConnectionStatusDto>? _checkTask;
    private CancellationTokenSource? _checkCancellation;
    private long _activeCheckEpoch;
    private long _activeCheckGeneration;
    private GatewayConnectionError _error;
    private DateTimeOffset? _checkedAt;
    private ImmutableArray<GatewayCapabilityDto> _capabilities = [];

    public event EventHandler? StateChanged;

    public Task<GatewayConnectionStatusDto> BeginLoadConfigurationAsync(CancellationToken operationCt = default)
        => RunOriginalAsync((token, invocation) => LoadConfigurationInvocationAsync(token, invocation), operationCt);
    public Task<GatewayConnectionStatusDto> BeginSaveConfigurationAsync(
        string baseAddress, string accessToken, bool consentEnabled, CancellationToken operationCt = default)
        => RunOriginalAsync((token, invocation) => SaveConfigurationInvocationAsync(baseAddress, accessToken, consentEnabled, token, invocation), operationCt);
    public Task<GatewayConnectionStatusDto> BeginCheckCapabilitiesAsync(CancellationToken operationCt = default)
        => RunOriginalAsync((token, invocation) => CheckCapabilitiesInvocationAsync(token, invocation), operationCt);
    public Task<GatewayConnectionStatusDto> BeginDisableAsync(CancellationToken operationCt = default)
        => RunOriginalAsync((token, invocation) => MutateAsync(configuration => configuration with { ConsentEnabled = false }, remove: false, token, invocation: invocation), operationCt);
    public Task<GatewayConnectionStatusDto> BeginForgetAsync(CancellationToken operationCt = default)
        => RunOriginalAsync((token, invocation) => MutateAsync(null, remove: true, token, invocation: invocation), operationCt);

    private Task<GatewayConnectionStatusDto> RunOriginalAsync(
        Func<CancellationToken, OriginalInvocation, Task<GatewayConnectionStatusDto>> body, CancellationToken ct)
        => _work.RunAsync(token =>
        {
            var invocation = new OriginalInvocation();
            return invocation.CompleteAsync(() => body(token, invocation));
        }, ct);


    public GatewayConnectionStatusDto GetCachedStatus()
    {
        lock (_sync) return Status();
    }

    public Task<GatewayConnectionStatusDto> LoadConfigurationAsync(CancellationToken ct = default)
        => LoadConfigurationInvocationAsync(ct);

    private async Task<GatewayConnectionStatusDto> LoadConfigurationInvocationAsync(CancellationToken ct, OriginalInvocation? invocation = null)
    {
        await EnsureLoadedAsync(ct, invocation: invocation).ConfigureAwait(false);
        lock (_sync) return Status();
    }

    public Task<GatewayConnectionStatusDto> SaveConfigurationAsync(
        string baseAddress, string accessToken, bool consentEnabled, CancellationToken ct = default)
        => SaveConfigurationInvocationAsync(baseAddress, accessToken, consentEnabled, ct);

    private Task<GatewayConnectionStatusDto> SaveConfigurationInvocationAsync(
        string baseAddress, string accessToken, bool consentEnabled, CancellationToken ct, OriginalInvocation? invocation = null)
    {
        ct.ThrowIfCancellationRequested();
        if (!GatewayConfigurationPolicy.TryNormalizeBaseAddress(baseAddress, out var address)
            || !GatewayConfigurationPolicy.IsValidAccessToken(accessToken))
            return Task.FromResult(GetCachedStatus() with { Error = GatewayConnectionError.InvalidConfiguration });
        return MutateAsync(_ => new GatewayConfiguration
        {
            BaseAddress = address,
            AccessToken = accessToken,
            ConsentEnabled = consentEnabled,
        }, remove: false, ct, invocation: invocation);
    }

    public Task<GatewayConnectionStatusDto> DisableAsync(CancellationToken ct = default)
        => MutateAsync(configuration => configuration with { ConsentEnabled = false }, remove: false, ct);

    public Task<GatewayConnectionStatusDto> ForgetAsync(CancellationToken ct = default)
        => MutateAsync(null, remove: true, ct);

    public void CancelPendingCheck()
    {
        CancellationTokenSource? cancellation;
        lock (_sync)
        {
            ++_checkEpoch;
            ++_loadEpoch; // A queued native read must not begin after its explicit owner departed.
            cancellation = _checkCancellation;
        }
        Cancel(cancellation);
    }

    public Task<GatewayConnectionStatusDto> CheckCapabilitiesAsync(CancellationToken ct = default)
        => CheckCapabilitiesInvocationAsync(ct);

    private async Task<GatewayConnectionStatusDto> CheckCapabilitiesInvocationAsync(CancellationToken ct, OriginalInvocation? invocation = null)
    {
        var originalRequest = requests?.CaptureForInvocation(coordinator.Generation);
        if (!await EnsureLoadedAsync(ct, originalRequest, invocation).ConfigureAwait(false))
        {
            lock (_sync) return Status();
        }
        // A shared loader may settle after this caller's original frame has changed.
        originalRequest?.VerifyBeforeScopeResolution();
        Task<GatewayConnectionStatusDto> request;
        lock (_sync)
        {
            ct.ThrowIfCancellationRequested();
            var status = Status();
            if (!status.IsConfigurationLoaded) return status;
            if (_configuration.BaseAddress is null || _configuration.AccessToken is null)
                return status with { Error = GatewayConnectionError.NotConfigured };
            if (!_configuration.ConsentEnabled) return status with { Error = GatewayConnectionError.Disabled };
            if (_checkTask is { IsCompleted: false })
            {
                // Invalidation cancels publication, never the actual HTTP admission lifetime.
                if (_checkCancellation is null || _activeCheckEpoch != _checkEpoch
                    || _activeCheckGeneration != coordinator.Generation)
                    return status with { ConnectionState = GatewayConnectionState.Failed, Error = GatewayConnectionError.GatewayUnavailable };
                request = _checkTask;
            }
            else
            {
                var configuration = _configuration;
                var revision = _revision;
                var epoch = _checkEpoch;
                var generation = coordinator.Generation;
                // Reserve before allocating shared HTTP ownership or invoking its producer.
                _checkTask = _work.RunAsync(_ =>
                {
                    var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_work.Stopping);
                    _checkCancellation = cancellation;
                    _activeCheckEpoch = epoch;
                    _activeCheckGeneration = generation;
                    _error = GatewayConnectionError.None;
                    ClearObservation();
                    try
                    {
                        return Task.Run(async () =>
                        {
                            try { return await CheckCoreAsync(configuration, revision, epoch, generation, cancellation, originalRequest).ConfigureAwait(false); }
                            finally { NotifyStateChanged(); }
                        });
                    }
                    catch { _checkCancellation = null; cancellation.Dispose(); throw; }
                });
                request = _checkTask;
            }
        }
        invocation?.Track(request);
        if (invocation is not null) return await invocation.AwaitAsync(request).ConfigureAwait(false);
        try
        {
            return await request.WaitAsync(CheckWait, timeProvider, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            lock (_sync) return Status() with { Error = GatewayConnectionError.TimedOut };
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
            ObserveGeneration();
            if (_loaded) return true;
            if (_work.IsClosing) return false;
            if (_loadTask is null || _loadTask.IsCompleted)
            {
                _error = GatewayConnectionError.None;
                var revision = _revision;
                var epoch = _loadEpoch;
                var generation = coordinator.Generation;
                _loadTask = _work.RunAsync(_ => Task.Run(async () =>
                {
                    try { return await LoadCoreAsync(revision, epoch, generation, originalRequest).ConfigureAwait(false); }
                    finally { NotifyStateChanged(); }
                }));
            }
            load = _loadTask;
        }
        invocation?.Track(load);
        try { return await load.WaitAsync(NativeWait, timeProvider, ct).ConfigureAwait(false); }
        catch (TimeoutException) { return false; }
        catch (Exception failure)
        {
            invocation?.ObserveBoundedFailure(load, failure);
            throw;
        }
    }

    private async Task<bool> LoadCoreAsync(long revision, long epoch, long generation, IOriginalRequestCapture? originalRequest)
    {
        await _storageGate.WaitAsync().ConfigureAwait(false);
        try
        {
            lock (_sync)
            {
                if (_loaded && _configurationGeneration == coordinator.Generation) return true;
                if (!IsCurrentLoad(revision, epoch, generation)) return false;
            }
            // GetAsync may synchronously enter native Keychain before returning its Task.
            originalRequest?.VerifyBeforeScopeResolution();
            void CheckOriginalLoad()
            {
                originalRequest?.VerifyBeforeScopeResolution();
                lock (_sync) if (!IsCurrentLoad(revision, epoch, generation))
                    throw new OperationCanceledException("The original Gateway load changed.");
            }
            var stored = providerWork is null
                ? await secureStorage.GetAsync(StorageKey).ConfigureAwait(false)
                : await providerWork.ReadAsync(_work, this, RequireProviderRequest(originalRequest),
                    CheckOriginalLoad, StorageKey).ConfigureAwait(false);
            originalRequest?.VerifyBeforeScopeResolution();
            var configuration = stored is null ? new GatewayConfiguration() : GatewayConfigurationSerializer.Deserialize(stored);
            lock (_sync)
            {
                if (!IsCurrentLoad(revision, epoch, generation)) return false;
                _configuration = configuration;
                _configurationGeneration = generation;
                _loaded = true;
                _error = GatewayConnectionError.None;
            }
            return true;
        }
        catch (Exception)
        {
            lock (_sync)
                if (IsCurrentLoad(revision, epoch, generation)) _error = GatewayConnectionError.SecureStorageUnavailable;
            return false;
        }
        finally { _storageGate.Release(); }
    }

    private async Task<GatewayConnectionStatusDto> MutateAsync(
        Func<GatewayConfiguration, GatewayConfiguration>? update, bool remove, CancellationToken ct,
        IOriginalRequestCapture? originalRequest = null, OriginalInvocation? invocation = null)
    {
        originalRequest ??= requests?.CaptureForInvocation(coordinator.Generation);
        originalRequest?.VerifyBeforeScopeResolution();
        var operation = _work.RunAsync(token => MutateOwnedAsync(update, remove, token, originalRequest, invocation), ct);
        invocation?.Track(operation);
        if (invocation is not null) return await invocation.AwaitAsync(operation).ConfigureAwait(false);
        try { return await operation.WaitAsync(NativeWait, timeProvider, ct).ConfigureAwait(false); }
        catch (TimeoutException)
        {
            lock (_sync) return Status() with { Error = GatewayConnectionError.SecureStorageUnavailable };
        }
    }

    private async Task<GatewayConnectionStatusDto> MutateOwnedAsync(
        Func<GatewayConfiguration, GatewayConfiguration>? update, bool remove, CancellationToken ct,
        IOriginalRequestCapture? originalRequest, OriginalInvocation? invocation)
    {
        ct.ThrowIfCancellationRequested();
        originalRequest?.VerifyBeforeScopeResolution();
        using var deadline = new CancellationTokenSource(NativeWait, timeProvider);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        ct.ThrowIfCancellationRequested(); // Setup may reenter terminal admission.
        long epoch;
        long generation;
        CancellationTokenSource? superseded;
        lock (_sync)
        {
            ObserveGeneration();
            epoch = ++_mutationEpoch;
            generation = coordinator.Generation;
            ++_checkEpoch;
            ++_pendingMutations;
            superseded = _checkCancellation;
            _error = GatewayConnectionError.None;
            ClearObservation();
        }
        Cancel(superseded);
        try
        {
            // This actual task awaits the worker, final notification and CTS disposal.
            // A bounded caller wait never releases its completion custody.
            Task<GatewayConnectionStatusDto> worker;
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
            lock (_sync) return Status() with { Error = GatewayConnectionError.SecureStorageUnavailable };
        }
        finally { NotifyStateChanged(); }
    }

    private async Task<GatewayConnectionStatusDto> MutateCoreAsync(
        Func<GatewayConfiguration, GatewayConfiguration>? update, bool remove,
        long epoch, long generation, CancellationToken ct, IOriginalRequestCapture? originalRequest, OriginalInvocation? invocation)
    {
        var acquired = false;
        var nativeEntered = false;
        var loadFailed = false;
        try
        {
            lock (_sync) EnsureCurrentMutation(epoch, generation, ct);
            if (!remove && !await EnsureLoadedAsync(ct, originalRequest, invocation).ConfigureAwait(false))
            {
                loadFailed = true;
            }
            else
            {
                await _storageGate.WaitAsync(ct).ConfigureAwait(false);
                acquired = true;
                GatewayConfiguration next = default!;
                bool unchanged;
                lock (_sync)
                {
                    EnsureCurrentMutation(epoch, generation, ct);
                    if (!remove && !_loaded)
                    {
                        loadFailed = true;
                        unchanged = true;
                    }
                    else
                    {
                        next = remove ? new GatewayConfiguration() : update!(_configuration);
                        unchanged = !remove && next == _configuration;
                    }
                }
                if (!loadFailed && !unchanged)
                {
                    var serialized = remove ? null : GatewayConfigurationSerializer.Serialize(next);
                    lock (_sync) EnsureCurrentMutation(epoch, generation, ct);
                    originalRequest?.VerifyBeforeScopeResolution();
                    nativeEntered = true; // Native storage has no caller-token contract once entered.
                    void CheckOriginalMutation()
                    {
                        originalRequest?.VerifyBeforeScopeResolution();
                        lock (_sync) EnsureCurrentMutation(epoch, generation, ct);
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
                    // The entered native write is settled; a failed original frame cannot publish loaded cache.
                    originalRequest?.VerifyBeforeScopeResolution();
                    lock (_sync)
                    {
                        ++_revision;
                        _configuration = next;
                        _configurationGeneration = generation;
                        _loaded = generation == coordinator.Generation;
                        _error = GatewayConnectionError.None;
                        ClearObservation();
                    }
                }
            }
        }
        catch (OperationCanceledException) when (!nativeEntered) { throw; }
        catch (Exception)
        {
            lock (_sync)
            {
                // An atomic native failure does not prove the old persisted value is still current.
                ++_revision;
                _loaded = false;
                _error = generation == coordinator.Generation
                    ? GatewayConnectionError.SecureStorageUnavailable : GatewayConnectionError.None;
                ClearObservation();
            }
        }
        finally
        {
            if (acquired) _storageGate.Release();
            lock (_sync) --_pendingMutations;
        }
        lock (_sync)
        {
            var status = Status();
            return loadFailed && status.Error != GatewayConnectionError.SecureStorageUnavailable
                ? status with { Error = GatewayConnectionError.SecureStorageUnavailable }
                : status;
        }
    }

    private async Task<GatewayConnectionStatusDto> CheckCoreAsync(
        GatewayConfiguration configuration, long revision, long epoch, long generation, CancellationTokenSource owner,
        IOriginalRequestCapture? originalRequest)
    {
        CancellationTokenSource? deadline = null;
        CancellationTokenSource? cancellation = null;
        GatewayConnectionStatusDto result = default!;
        var failures = new List<Exception>();
        try
        {
            // The check owner already exists. Setup failure must also retire that owner.
            deadline = new CancellationTokenSource(CheckWait, timeProvider);
            cancellation = CancellationTokenSource.CreateLinkedTokenSource(owner.Token, deadline.Token);
            Exception? originalRequestFailure = null;
            try
            {
                lock (_sync)
                    if (!IsCurrentCheck(revision, epoch, generation, owner.Token)) throw new OperationCanceledException(owner.Token);
                try { originalRequest?.VerifyBeforeScopeResolution(); }
                catch (Exception failure) { originalRequestFailure = failure; throw; }
                var response = await client.CheckAsync(configuration.BaseAddress!, configuration.AccessToken!, cancellation.Token).ConfigureAwait(false);
                // The entered HTTP call settles on its original task; stale response publication is refused.
                try { originalRequest?.VerifyBeforeScopeResolution(); }
                catch (Exception failure) { originalRequestFailure = failure; throw; }
                lock (_sync)
                {
                    if (deadline.IsCancellationRequested && IsCurrentCheck(revision, epoch, generation, owner.Token))
                        _error = GatewayConnectionError.TimedOut;
                    else if (IsCurrentCheck(revision, epoch, generation, cancellation.Token))
                    {
                        _error = IsValidResult(response, configuration.AccessToken!) ? response.Error : GatewayConnectionError.InvalidResponse;
                        if (_error == GatewayConnectionError.None)
                        {
                            _capabilities = response.Capabilities;
                            _checkedAt = timeProvider.GetUtcNow();
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (originalRequestFailure is null)
            {
                lock (_sync)
                    if (deadline.IsCancellationRequested && IsCurrentCheck(revision, epoch, generation, owner.Token))
                        _error = GatewayConnectionError.TimedOut;
            }
            catch (Exception) when (originalRequestFailure is null)
            {
                lock (_sync)
                    if (IsCurrentCheck(revision, epoch, generation, owner.Token)) _error = GatewayConnectionError.NetworkUnavailable;
            }
        }
        catch (Exception failure) { failures.Add(failure); }
        finally
        {
            lock (_sync)
                if (ReferenceEquals(_checkCancellation, owner)) _checkCancellation = null;
            // Preserve the original producer error before ordered resource retirement.
            try { owner.Dispose(); } catch (Exception failure) { failures.Add(failure); }
            if (failures.Count == 0)
                try { lock (_sync) result = Status(); } catch (Exception failure) { failures.Add(failure); }
            try { cancellation?.Dispose(); } catch (Exception failure) { failures.Add(failure); }
            try { deadline?.Dispose(); } catch (Exception failure) { failures.Add(failure); }
        }
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException(failures);
        return result;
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

    private bool IsCurrentLoad(long revision, long epoch, long generation)
        => !_work.IsClosing && revision == _revision && epoch == _loadEpoch && generation == coordinator.Generation;

    private bool IsCurrentCheck(long revision, long epoch, long generation, CancellationToken ct)
        => !_work.IsClosing && !ct.IsCancellationRequested && revision == _revision && epoch == _checkEpoch
            && generation == coordinator.Generation && _pendingMutations == 0 && _loaded;

    private void EnsureCurrentMutation(long epoch, long generation, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (_work.IsClosing || epoch != _mutationEpoch || generation != coordinator.Generation)
            throw new OperationCanceledException(ct);
    }

    private void ObserveGeneration()
    {
        var generation = coordinator.Generation;
        if (_observedGeneration == generation) return;
        _observedGeneration = generation;
        ++_loadEpoch;
        ++_checkEpoch;
        _loaded = false;
        _error = GatewayConnectionError.None;
        ClearObservation();
    }

    private GatewayConnectionStatusDto Status()
    {
        ObserveGeneration();
        if (!_loaded || _pendingMutations != 0)
        {
            var loading = _pendingMutations != 0 || _loadTask is { IsCompleted: false };
            var unavailable = !loading && _error == GatewayConnectionError.SecureStorageUnavailable;
            return new(unavailable ? GatewayConfigurationKnowledge.ProtectedStorageUnavailable : GatewayConfigurationKnowledge.Unknown,
                GatewayConnectionState.Unknown, false, false, false, null, [],
                loading ? GatewayConnectionError.ConfigurationLoading : _error);
        }
        var checking = _checkCancellation is not null && _checkTask is { IsCompleted: false }
            && _activeCheckEpoch == _checkEpoch && _activeCheckGeneration == coordinator.Generation;
        var state = _configuration.BaseAddress is null || _configuration.AccessToken is null ? GatewayConnectionState.NotConfigured
            : !_configuration.ConsentEnabled ? GatewayConnectionState.Disabled
            : checking ? GatewayConnectionState.Checking
            : _error != GatewayConnectionError.None ? GatewayConnectionState.Failed
            : _checkedAt.HasValue ? GatewayConnectionState.Connected : GatewayConnectionState.ReadyToCheck;
        return new(GatewayConfigurationKnowledge.Loaded, state, _configuration.BaseAddress is not null,
            _configuration.ConsentEnabled, _configuration.AccessToken is not null, _checkedAt, _capabilities, _error);
    }

    private static bool IsValidResult(GatewayCapabilitiesResultDto? result, string accessToken)
    {
        if (result is null || !Enum.IsDefined(result.Error) || result.Capabilities.IsDefault || result.Capabilities.Length > 32)
            return false;
        if (result.Error != GatewayConnectionError.None)
            return result.Capabilities.IsEmpty && result.Error is GatewayConnectionError.Unauthorized
                or GatewayConnectionError.GatewayDisabled or GatewayConnectionError.GatewayUnavailable or GatewayConnectionError.RateLimited
                or GatewayConnectionError.NetworkUnavailable or GatewayConnectionError.TimedOut
                or GatewayConnectionError.InvalidResponse or GatewayConnectionError.UnsupportedProtocol;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return result.Capabilities.All(row => row is not null && row.Id is { Length: >= 1 and <= 64 }
            && row.Id.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '_' or '-')
            && !row.Id.Contains(accessToken, StringComparison.Ordinal)
            && seen.Add(row.Id) && Enum.IsDefined(row.State) && Enum.IsDefined(row.ExecutionLocation)
            && row.ExecutionLocation != GatewayCapabilityExecutionLocation.PlatformManagedLocal);
    }

    private void ClearObservation() { _checkedAt = null; _capabilities = []; }

    private static void Cancel(CancellationTokenSource? cancellation)
    {
        try { cancellation?.Cancel(); }
        catch (AggregateException) { }
        catch (ObjectDisposedException) { }
    }

    private void NotifyStateChanged()
    {
        if (_work.IsClosing || StateChanged is not { } observers) return;
        foreach (var observer in observers.GetInvocationList().Cast<EventHandler>())
        {
            if (_work.IsClosing) return;
            try { observer(this, EventArgs.Empty); }
            catch (Exception) { /* An optional observer must never gate native settlement or local protection. */ }
        }
    }
}
