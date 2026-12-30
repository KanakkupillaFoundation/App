using Avalonia.Threading;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.UI.Services;

public interface ILiveExchangeRateSession
{
    event Action? RatesChanged;
    event Action? StatusChanged;
    event Action? SensitiveDraftsInvalidated;
    void Initialize();
    void MarkLocalDataReady();
    void OnBackgrounded();
    void OnForegrounded();
    void ConfigurationChanged();
    Task<LiveExchangeRateStatusDto> RefreshAsync(CancellationToken ct = default);
}

/// <summary>The SAME session's complete original invocation, separate from caller observation.</summary>
public interface ILiveExchangeRateSessionOriginalOperations
{
    Task<LiveExchangeRateStatusDto> BeginRefreshAsync(CancellationToken operationCt = default);
}

/// <summary>Owns optional refresh work for an unlocked, foreground local profile.</summary>
public sealed class LiveExchangeRateSession(
    ILiveExchangeRateService rates,
    [FromKeyedServices(LocalDataServiceKeys.Ui)] ICurrentUserProvider currentUser,
    INavigationService navigation,
    IAppLockState lockState,
    ILocalDataOperationCoordinator localData,
    TimeProvider timeProvider,
    IAppWorkLifetime? work = null) : ILiveExchangeRateSession, ILiveExchangeRateSessionOriginalOperations, IDisposable, IAsyncDisposable
{
    private readonly object _sync = new();
    private CancellationTokenSource _foregroundCancellation = new();
    private ITimer? _dueTimer;
    private Task? _cycle;
    private bool _startingCycle;
    private AutomaticCycle? _cycleOwner;
    private readonly List<AutomaticCycle> _automaticCycles = [];
    private PendingDue? _pendingDue;
    private long _dueSerial;
    private bool _dueArmed;
    private readonly TaskCompletionSource _retirement = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Exact managed Tasks, including the returned AppWork envelope; never completion proxies.
    private sealed class AutomaticCycle(long version, long generation)
    {
        public readonly long Version = version;
        public readonly long Generation = generation;
        public Task? Cycle;
        public Task? Continuation;
        public Task? Completion;
        public Exception? RegistrationFailure;
        public Exception? StartFailure;
        public readonly TaskCompletionSource Published = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool ProducerEntered;
        public Exception? NoEntryFailure;
        public bool NoEntryObserved;
        public bool NoEntryRearmed;
    }

    private sealed record PendingDue(long Version, long Generation, long Serial, AutomaticCycle Owner);
    private bool _initialized;
    private bool _localDataReady;
    private bool _foreground = true;
    private bool _disposed;
    private long _version;
    private LiveExchangeRateStatusDto? _lastPublished;

    public event Action? RatesChanged;
    public event Action? StatusChanged;
    public event Action? SensitiveDraftsInvalidated;

    public void Initialize()
    {
        lock (_sync)
        {
            if (_initialized || _disposed) return;
            _initialized = true;
        }
        // External event accessors may retire this owner before their add returns.
        navigation.CurrentViewChanged += OnNavigationChanged;
        bool retired;
        lock (_sync) retired = _disposed;
        if (retired) { navigation.CurrentViewChanged -= OnNavigationChanged; return; }
        rates.ConfigurationStateChanged += OnConfigurationStateChanged;
        lock (_sync) retired = _disposed;
        if (retired) rates.ConfigurationStateChanged -= OnConfigurationStateChanged;
    }

    public void MarkLocalDataReady()
    {
        lock (_sync)
        {
            if (_disposed || work?.IsClosing == true) return;
            _localDataReady = true;
        }
        StartCycle(refreshDue: true);
    }

    public void OnBackgrounded()
    {
        CancellationTokenSource detached;
        lock (_sync)
        {
            if (_disposed) return;
            _foreground = false;
            detached = ResetCore();
        }
        CancelDetached(detached);
        // This also runs for PIN-off profiles and native-document authentication suspension.
        Publish(SensitiveDraftsInvalidated);
    }

    public void OnForegrounded()
    {
        lock (_sync)
        {
            if (_disposed || work?.IsClosing == true) return;
            _foreground = true;
        }
        StartCycle(refreshDue: true);
    }

    public void ConfigurationChanged()
    {
        CancellationTokenSource detached;
        lock (_sync)
        {
            if (_disposed || work?.IsClosing == true) return;
            detached = ResetCore(clearPublishedState: false);
        }
        CancelDetached(detached);
        // Saving or replacing a key never spends a request. Explicit enable/refresh validates it.
        StartCycle(refreshDue: false);
    }

    public Task<LiveExchangeRateStatusDto> RefreshAsync(CancellationToken ct = default)
        => work is null ? RefreshCoreAsync(ct) : work.RunAsync(RefreshCoreAsync, ct);

    private async Task<LiveExchangeRateStatusDto> RefreshCoreAsync(CancellationToken ct)
    {
        long version;
        CancellationToken foregroundToken;
        lock (_sync)
        {
            if (!CanWork())
                throw new OperationCanceledException("Live rates require a visible unlocked local profile.", ct);
            version = _version;
            foregroundToken = _foregroundCancellation.Token;
        }
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct, foregroundToken);
        var generation = localData.Generation;
        var profile = await ReadEligibleProfileAsync(cancellation.Token).ConfigureAwait(false);
        if (!profile.HasValue || !IsCurrent(version, generation, cancellation.Token))
            return await rates.GetStatusAsync(ct).ConfigureAwait(false);
        // The keyed facade has disposed its DbContext and released the local-data gate here.
        var result = await rates.RefreshAsync(cancellation.Token).ConfigureAwait(false);
        if (IsCurrent(version, generation, cancellation.Token)
            && await ReadEligibleProfileAsync(cancellation.Token).ConfigureAwait(false) == profile)
        {
            PublishCurrentState(version, generation);
            Schedule(version, generation);
        }
        return result;
    }

    public Task<LiveExchangeRateStatusDto> BeginRefreshAsync(CancellationToken operationCt = default)
        => work is null ? RunOriginalRefreshAsync(operationCt, refreshDue: true, explicitRefresh: true)
            : work.RunAsync(ct => RunOriginalRefreshAsync(ct, refreshDue: true, explicitRefresh: true), operationCt);

    // Deadlines choose whether another child may enter. They never stand in for settlement.
    private async Task<LiveExchangeRateStatusDto> RunOriginalRefreshAsync(
        CancellationToken stopping, bool refreshDue, bool explicitRefresh,
        long? expectedVersion = null, long? expectedGeneration = null)
    {
        var original = rates as ILiveExchangeRateOriginalOperations
            ?? throw new InvalidOperationException("The original provider operation is unavailable.");
        long version;
        long generation;
        CancellationToken foreground;
        lock (_sync)
        {
            if (!CanWork() || expectedVersion.HasValue && expectedVersion.Value != _version
                || expectedGeneration.HasValue && expectedGeneration.Value != localData.Generation)
                throw new OperationCanceledException("Live rates require a visible unlocked local profile.", stopping);
            version = expectedVersion ?? _version;
            generation = expectedGeneration ?? localData.Generation;
            foreground = _foregroundCancellation.Token;
        }
        var started = timeProvider.GetTimestamp();
        var children = new List<Task>();
        var failures = new List<Exception>();
        CancellationTokenSource? cancellation = null;
        LiveExchangeRateStatusDto result = rates.GetCachedStatus();
        void Keep(Exception failure)
        {
            if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
        }
        bool Current() => cancellation is not null && IsCurrent(version, generation, cancellation.Token);
        TimeSpan Remaining(TimeSpan budget) => budget - timeProvider.GetElapsedTime(started);
        bool MayEnter(TimeSpan budget) => Current() && Remaining(budget) > TimeSpan.Zero;
        Task<T> Own<T>(Task<T> task) { children.Add(task); return task; }
        try
        {
            cancellation = CancellationTokenSource.CreateLinkedTokenSource(stopping, foreground);
            if (!Current()) throw new OperationCanceledException(cancellation.Token);
            var profileTask = Own(ReadEligibleProfileAsync(cancellation.Token));
            var profile = await profileTask.ConfigureAwait(false);
            // A late profile query cannot revive an expired setup decision.
            if (profile.HasValue && MayEnter(TimeSpan.FromSeconds(2)))
            {
                var statusTask = Own(original.BeginGetStatusAsync(cancellation.Token));
                result = await statusTask.WaitAsync(Remaining(TimeSpan.FromSeconds(2)), timeProvider,
                    cancellation.Token).ConfigureAwait(false);
                if (MayEnter(TimeSpan.FromSeconds(2)))
                {
                    PublishCurrentState(version, generation);
                    var due = result.IsConfigurationLoaded && result.Enabled && result.HasApiKey
                        && result.KeyValidationState == LiveExchangeRateKeyValidationState.Validated && result.IsStale;
                    if (MayEnter(TimeSpan.FromSeconds(2)) && (explicitRefresh || refreshDue && due))
                    {
                        // The same service owns first-owner/shared HTTP policy.
                        var refreshTask = Own(original.BeginRefreshAsync(cancellation.Token));
                        result = await refreshTask.WaitAsync(Remaining(TimeSpan.FromSeconds(17)), timeProvider,
                            cancellation.Token).ConfigureAwait(false);
                    }
                    if (MayEnter(TimeSpan.FromSeconds(17)))
                    {
                        var recheck = Own(ReadEligibleProfileAsync(cancellation.Token));
                        if (await recheck.ConfigureAwait(false) == profile
                            && MayEnter(TimeSpan.FromSeconds(17)))
                        {
                            PublishCurrentState(version, generation);
                            Schedule(version, generation);
                        }
                    }
                }
            }
        }
        catch (TimeoutException timeout)
        {
            try { result = rates.GetCachedStatus() with { Error = LiveExchangeRateError.TimedOut }; }
            catch (Exception projection)
            {
                // Failed safe projection cannot bypass original entered-child settlement.
                Keep(timeout);
                Keep(projection);
            }
        }
        catch (OperationCanceledException failure) { Keep(failure); }
        catch (Exception failure) { Keep(failure); }
        // Await each exact entered child, even after observation expires or cancellation.
        foreach (var child in children)
        {
            try { await child.ConfigureAwait(false); }
            catch (Exception failure) { Keep(failure); }
        }
        try { cancellation?.Dispose(); }
        catch (Exception failure) { Keep(failure); }
        if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Original live-rate work failed.", failures);
        return result;
    }

    private void OnNavigationChanged(ViewModelBase view)
    {
        if (view is OnboardingViewModel or LockViewModel or SetupWizardViewModel)
        {
            CancellationTokenSource detached;
            lock (_sync)
            {
                if (_disposed || work?.IsClosing == true) return;
                detached = ResetCore();
            }
            CancelDetached(detached);
            Publish(SensitiveDraftsInvalidated);
            return;
        }
        // A protected navigation shares the existing request; subscribers own their visible visit.
        StartCycle(refreshDue: true);
    }

    private void OnConfigurationStateChanged(object? sender, EventArgs args)
    {
        long version;
        long generation;
        lock (_sync)
        {
            if (!CanWork()) return;
            version = _version;
            generation = localData.Generation;
        }
        // Project completed protected loads, writes and removals from current safe memory
        // without another native read or provider request, even after the caller left.
        PublishCurrentState(version, generation);
        Schedule(version, generation);
    }

    private enum CycleStart { Entered, KnownNoEntry, NotStarted, Unknown }

    private CycleStart StartCycle(bool refreshDue)
    {
        lock (_sync)
        {
            if (!CanWork() || _startingCycle || _cycle is { IsCompleted: false }) return CycleStart.NotStarted;
            // Release successful terminal owners or fully observed/re-armed no-entry attempts only.
            _automaticCycles.RemoveAll(owner => owner.RegistrationFailure is null && owner.StartFailure is null
                && !ReferenceEquals(_pendingDue?.Owner, owner)
                && (owner.Cycle?.IsCompletedSuccessfully == true && owner.Completion?.IsCompletedSuccessfully == true
                    || !owner.ProducerEntered && owner.NoEntryObserved && owner.NoEntryRearmed
                        && owner.Cycle?.IsCompleted == true && owner.Published.Task.IsCompleted));
            var owner = new AutomaticCycle(_version, localData.Generation);
            _automaticCycles.Add(owner);
            _cycleOwner = owner;
            var priorDue = _pendingDue;
            _startingCycle = true;
            try
            {
                try
                {
                    Task Produce(CancellationToken stopping)
                    {
                        owner.ProducerEntered = true; // Actual eager invocation, before any cycle effect.
                        return CreateCycle(refreshDue, stopping, owner.Version, owner.Generation);
                    }
                    _cycle = work is null ? Produce(CancellationToken.None) : work.RunAsync(Produce);
                    owner.Cycle = _cycle;
                }
                finally { _startingCycle = false; }
                if (owner.ProducerEntered)
                {
                    if (ReferenceEquals(_pendingDue, priorDue)) _pendingDue = null;
                    ObserveCycleCompletion(owner);
                    return CycleStart.Entered;
                }
                var returned = owner.Cycle ?? throw new InvalidOperationException("No original cycle Task was received.");
                if (returned.IsCompleted && !returned.IsCompletedSuccessfully)
                {
                    try { returned.GetAwaiter().GetResult(); }
                    catch (Exception refusal) { owner.NoEntryFailure = refusal; }
                    if (owner.NoEntryFailure is InvalidOperationException
                        || owner.NoEntryFailure is OperationCanceledException && work?.IsClosing == true)
                    {
                        owner.NoEntryObserved = true; // Known eager capacity/closing refusal, not cleanup success.
                        return CycleStart.KnownNoEntry;
                    }
                    owner.RegistrationFailure = owner.NoEntryFailure; // Unexpected pre-producer fault stays held.
                    return CycleStart.Unknown;
                }
                owner.RegistrationFailure = new InvalidOperationException("Work returned without eager producer or terminal refusal.");
                return CycleStart.Unknown; // Retain unknown custody; no retry from this claim.
            }
            catch (Exception failure) { owner.StartFailure = failure; throw; }
            finally { owner.Published.TrySetResult(); } // Reference publication only, not cycle settlement.
        }
    }

    private void ObserveCycleCompletion(AutomaticCycle owner)
    {
        var original = owner.Cycle ?? throw new InvalidOperationException("The original cycle was not returned.");
        Task Register(CancellationToken _)
        {
            // No cancellation of observation: the exact entered cycle must settle even after retirement.
            var continuation = original.ContinueWith(completed =>
            {
                completed.GetAwaiter().GetResult();
                lock (_sync)
                {
                    if (_startingCycle || !ReferenceEquals(_cycleOwner, owner)
                        || !ReferenceEquals(_cycle, completed) || !completed.IsCompleted) return;
                    var pending = _pendingDue;
                    if (pending is null || !ReferenceEquals(pending.Owner, owner)) return;
                    RunDue(pending.Version, pending.Generation, pending.Serial);
                }
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            owner.Continuation = continuation;
            return continuation;
        }
        // The SAME session owns this observer. Actual async DI joins DisposeAsync after app drain.
        // It must not consume another AppWork slot while its original cycle owns capacity.
        try { owner.Completion = Register(CancellationToken.None); }
        catch (Exception failure)
        {
            // Keep the exact registration failure and every received Task; no retry or fake completion.
            owner.RegistrationFailure = failure;
        }
    }

    private void OnDue(long version, long generation, long serial)
    {
        lock (_sync)
        {
            if (!IsCurrent(version, generation, CancellationToken.None)
                || serial != _dueSerial || !_dueArmed) return;
            _dueArmed = false; // The actual one-shot callback is consumed exactly once.
            if (_startingCycle || _cycle is { IsCompleted: false })
            {
                if (_cycleOwner is { } owner)
                    _pendingDue = new PendingDue(version, generation, serial, owner);
                return;
            }
            RunDue(version, generation, serial);
        }
    }

    // Called only under this session's original synchronization, never from a cycle's own tail.
    private void RunDue(long version, long generation, long serial)
    {
        void ForgetObsolete()
        {
            if (_pendingDue is { } pending && pending.Version == version
                && pending.Generation == generation && pending.Serial == serial) _pendingDue = null;
        }
        if (!IsCurrent(version, generation, CancellationToken.None) || serial != _dueSerial)
        { ForgetObsolete(); return; }
        var status = rates.GetCachedStatus();
        if (!IsCurrent(version, generation, CancellationToken.None) || serial != _dueSerial)
        { ForgetObsolete(); return; }
        if (!status.IsConfigurationLoaded || !status.Enabled || !status.HasApiKey
            || status.KeyValidationState != LiveExchangeRateKeyValidationState.Validated)
        { ForgetObsolete(); return; }
        if (_startingCycle || _cycle is { IsCompleted: false })
        {
            if (_cycleOwner is { } owner) _pendingDue = new PendingDue(version, generation, serial, owner);
            return;
        }
        var now = timeProvider.GetUtcNow();
        if (!IsCurrent(version, generation, CancellationToken.None) || serial != _dueSerial)
        { ForgetObsolete(); return; }
        if (!status.IsStale || status.RetryAfterUtc > now || status.NextUpdateUtc > now)
        {
            Schedule(version, generation); // Existing date/backoff/delay bounds remain authoritative.
            return;
        }
        if (StartCycle(refreshDue: true) == CycleStart.KnownNoEntry
            && IsCurrent(version, generation, CancellationToken.None) && serial == _dueSerial)
        {
            var refused = _cycleOwner;
            Schedule(version, generation); // Known eager no-entry refusal retains a bounded due trigger.
            if (refused is not null && !refused.ProducerEntered && refused.NoEntryObserved
                && IsCurrent(version, generation, CancellationToken.None)
                && _dueSerial != serial && _dueArmed && _dueTimer is not null)
                refused.NoEntryRearmed = true; // A real returned one-shot now owns the intent.
        }
    }

    private Task CreateCycle(bool refreshDue, CancellationToken stopping, long version, long generation)
    {
        var timer = _dueTimer;
        _dueTimer = null;
        timer?.Dispose();
        if (!IsCurrent(version, generation, stopping)) return Task.CompletedTask;
        return RunCycleOwnedAsync(version, generation, _foregroundCancellation.Token, stopping, refreshDue);
    }

    private async Task RunCycleOwnedAsync(long version, long generation, CancellationToken foreground,
        CancellationToken stopping, bool refreshDue)
    {
        CancellationTokenSource? cancellation = null;
        Exception? primary = null;
        try
        {
            cancellation = CancellationTokenSource.CreateLinkedTokenSource(foreground, stopping);
            await Task.Run(() => RunCycleAsync(version, generation, cancellation.Token, refreshDue)).ConfigureAwait(false);
        }
        catch (Exception failure) { primary = failure; }
        Exception? cleanup = null;
        try { cancellation?.Dispose(); } catch (Exception failure) { cleanup = failure; }
        if (primary is not null && cleanup is not null)
            throw new AggregateException("Original cycle retirement failed.", primary, cleanup);
        if (primary is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(primary).Throw();
        if (cleanup is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(cleanup).Throw();
    }

    private async Task RunCycleAsync(long version, long generation, CancellationToken ct, bool refreshDue)
    {
        try
        {
            if (!IsCurrent(version, generation, ct)) return;
            await RunOriginalRefreshAsync(ct, refreshDue, explicitRefresh: false,
                expectedVersion: version, expectedGeneration: generation).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            // Optional automatic work retains/joins its originals, but never displays raw errors.
        }
    }

    private async Task<Guid?> ReadEligibleProfileAsync(CancellationToken ct)
    {
        var profile = await currentUser.GetSnapshotAsync(ct).ConfigureAwait(false);
        return profile.HasCompletedSetup ? profile.UserId : null;
    }

    private bool CanWork()
        => !_disposed && work?.IsClosing != true && _foreground && _localDataReady && lockState.IsUnlocked
            && navigation.CurrentView is not null and not OnboardingViewModel
                and not LockViewModel and not SetupWizardViewModel;

    private bool IsCurrent(long version, long generation, CancellationToken ct)
    {
        lock (_sync)
            return !ct.IsCancellationRequested && version == _version
                && generation == localData.Generation && CanWork();
    }

    private void Schedule(long version, long generation)
    {
        lock (_sync)
        {
            if (!IsCurrent(version, generation, CancellationToken.None)) return;
            var status = rates.GetCachedStatus();
            var prior = _dueTimer;
            _dueTimer = null;
            prior?.Dispose();
            if (!IsCurrent(version, generation, CancellationToken.None)) return;
            if (!status.IsConfigurationLoaded || !status.Enabled || !status.HasApiKey
                || status.KeyValidationState != LiveExchangeRateKeyValidationState.Validated) return;
            var now = timeProvider.GetUtcNow();
            var next = status.RetryAfterUtc > now ? status.RetryAfterUtc.Value
                : status.NextUpdateUtc > now ? status.NextUpdateUtc.Value.AddSeconds(1)
                : now.AddMinutes(5);
            var delay = next - now;
            if (status.Error != LiveExchangeRateError.None && delay < TimeSpan.FromMinutes(30))
                delay = TimeSpan.FromMinutes(30);
            if (delay < TimeSpan.FromSeconds(30)) delay = TimeSpan.FromSeconds(30);
            if (delay > TimeSpan.FromDays(1)) delay = TimeSpan.FromDays(1);
            if (!IsCurrent(version, generation, CancellationToken.None)) return;
            var serial = ++_dueSerial;
            _dueArmed = true;
            var nextTimer = timeProvider.CreateTimer(_ => OnDue(version, generation, serial), null,
                delay, Timeout.InfiniteTimeSpan);
            if (!IsCurrent(version, generation, CancellationToken.None) || serial != _dueSerial) nextTimer.Dispose();
            else
            {
                _dueTimer = nextTimer;
                if (_dueArmed) _pendingDue = null; // A returned unfired schedule owns the due intent now.
            }
        }
    }

    private CancellationTokenSource ResetCore(bool clearPublishedState = true)
    {
        _version++;
        ++_dueSerial;
        _dueArmed = false;
        _pendingDue = null;
        _cycleOwner = null;
        // A restored identical table must still reach the new protected visit.
        if (clearPublishedState) _lastPublished = null;
        var timer = _dueTimer;
        _dueTimer = null;
        var detached = _foregroundCancellation;
        _foregroundCancellation = new CancellationTokenSource();
        _cycle = null;
        try { timer?.Dispose(); }
        catch { CancelDetached(detached); throw; }
        return detached;
    }

    private static void CancelDetached(CancellationTokenSource cancellation)
    {
        try { cancellation.Cancel(); }
        catch (AggregateException) { /* Optional-provider callbacks must never prevent the app's lock barrier. */ }
        catch (ObjectDisposedException) { }
        finally { cancellation.Dispose(); }
    }

    private void PublishCurrentState(long version, long generation)
    {
        // A queued UI publication must still belong to this unlocked local-data generation.
        void Deliver()
        {
            Action? notification;
            Action? statusNotification;
            lock (_sync)
            {
                if (!IsCurrent(version, generation, CancellationToken.None)) return;
                var prior = _lastPublished;
                // A queued publication may outlive the native state it captured. Re-read
                // current memory after lifecycle qualification, including genuine invalidation.
                var status = rates.GetCachedStatus();
                var sameValuation = prior is not null && prior.CanUseForCurrentValuation == status.CanUseForCurrentValuation
                    && prior.AsOfUtc == status.AsOfUtc && prior.LastFetchUtc == status.LastFetchUtc
                    && prior.NextUpdateUtc == status.NextUpdateUtc && prior.IsStale == status.IsStale
                    && prior.Quotes.SequenceEqual(status.Quotes);
                var samePresentation = sameValuation && prior!.Enabled == status.Enabled
                    && prior.IsConfigurationLoaded == status.IsConfigurationLoaded
                    && prior.HasApiKey == status.HasApiKey && prior.Error == status.Error
                    && prior.KeyValidationState == status.KeyValidationState
                    && prior.RetryAfterUtc == status.RetryAfterUtc && prior.IsRefreshing == status.IsRefreshing;
                if (samePresentation) return;
                _lastPublished = status;
                notification = sameValuation ? null : RatesChanged;
                statusNotification = StatusChanged;
            }
            NotifyObservers(notification);
            NotifyObservers(statusNotification);
        }
        Publish(Deliver);
    }

    private void Publish(Action? notification)
    {
        if (notification is null) return;
        void NotifySafely() => NotifyObservers(notification);
        if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
            NotifySafely();
        else Dispatcher.UIThread.Post(NotifySafely);
    }

    private void NotifyObservers(Action? notification)
    {
        if (notification is null) return;
        foreach (var observer in notification.GetInvocationList().Cast<Action>())
        {
            lock (_sync)
                if (_disposed || work?.IsClosing == true) return;
            try { observer(); }
            catch (Exception) { /* One optional observer must not suppress core protection or other subscribers. */ }
        }
    }

    // Work-null callers can join the SAME complete cycle and observer Tasks after retirement.
    public async ValueTask DisposeAsync()
    {
        var failures = new List<Exception>();
        Exception? synchronousRetirementFailure = null;
        try { Dispose(); }
        catch (Exception failure) { synchronousRetirementFailure = failure; failures.Add(failure); }
        // Early sync retirement can fail or still be inside an external removal callback.
        // Every async caller joins that SAME actual once sequence, including its prior outcome.
        try { await _retirement.Task.ConfigureAwait(false); }
        catch (Exception failure)
        {
            // This is re-observation of one cached sequence, not a second cleanup occurrence.
            if (!ReferenceEquals(failure, synchronousRetirementFailure)) failures.Add(failure);
        }
        AutomaticCycle[] owners;
        lock (_sync) owners = _automaticCycles.ToArray();
        foreach (var owner in owners)
        {
            // A synchronous producer/removal callback can reenter async retirement before RunAsync returns.
            await owner.Published.Task.ConfigureAwait(false);
            if (owner.StartFailure is { } start) failures.Add(start);
            if (owner.RegistrationFailure is { } registration) failures.Add(registration);
            foreach (var task in new[] { owner.Cycle, owner.Continuation, owner.Completion }
                .Where(task => task is not null).Cast<Task>().Distinct())
            {
                try { await task.ConfigureAwait(false); }
                catch (Exception failure)
                {
                    if (!owner.ProducerEntered && owner.NoEntryObserved && ReferenceEquals(task, owner.Cycle))
                    {
                        owner.NoEntryFailure ??= failure; // Preserve the first known-refusal observation.
                        owner.NoEntryObserved = true;
                    }
                    else if (!owner.ProducerEntered && ReferenceEquals(task, owner.Cycle)
                        && ReferenceEquals(failure, owner.NoEntryFailure)
                        && ReferenceEquals(failure, owner.RegistrationFailure))
                    { /* Re-observation of this SAME no-entry Task already recorded above. */ }
                    else failures.Add(failure); // Ordered actual owner/Task observations, even for a shared exception object.
                }
            }
        }
        if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Original automatic live-rate retirement failed.", failures);
    }

    public void Dispose()
    {
        CancellationTokenSource detached;
        ITimer? timer;
        bool subscribed;
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            ++_version;
            ++_dueSerial;
            _dueArmed = false;
            _pendingDue = null;
            _cycleOwner = null;
            subscribed = _initialized;
            timer = _dueTimer;
            _dueTimer = null;
            _cycle = null; // Global app custody still joins its actual task.
            detached = _foregroundCancellation;
        }
        var failures = new List<Exception>();
        void Attempt(Action action) { try { action(); } catch (Exception failure) { failures.Add(failure); } }
        if (subscribed)
        {
            Attempt(() => navigation.CurrentViewChanged -= OnNavigationChanged);
            Attempt(() => rates.ConfigurationStateChanged -= OnConfigurationStateChanged);
        }
        Attempt(() => timer?.Dispose());
        Attempt(() => CancelDetached(detached));
        RatesChanged = null;
        StatusChanged = null;
        SensitiveDraftsInvalidated = null;
        if (failures.Count != 0)
        {
            var failure = new AggregateException("Live-rate retirement failed.", failures);
            _retirement.TrySetException(failure); // Exact FIRST/later outcome after all original attempts.
            throw failure;
        }
        _retirement.TrySetResult();
    }
}
