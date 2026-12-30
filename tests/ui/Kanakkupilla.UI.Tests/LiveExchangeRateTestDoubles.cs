using System.Collections.Immutable;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

internal static class LiveRateTestData
{
    public static readonly DateTimeOffset Now = new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);

    public static LiveExchangeRateStatusDto Status(
        bool enabled = true,
        bool hasKey = true,
        bool stale = false,
        LiveExchangeRateKeyValidationState validation = LiveExchangeRateKeyValidationState.Validated,
        LiveExchangeRateError error = LiveExchangeRateError.None)
        => new(enabled, hasKey, Now, Now.AddHours(-1), Now.AddDays(1), stale,
            Enum.GetValues<Currency>().Where(currency => currency != Currency.INR)
                .Select(currency => new LiveExchangeRateQuoteDto(currency, 75.123456789m)).ToImmutableArray(),
            error, false, validation, error == LiveExchangeRateError.None ? null : Now.AddHours(1));
}

internal sealed class RecordingLiveRateService : ILiveExchangeRateService, ILiveExchangeRateOriginalOperations
{
    public LiveExchangeRateStatusDto Status { get; set; } = LiveRateTestData.Status();
    public Func<CancellationToken, Task<LiveExchangeRateStatusDto>>? Read { get; set; }
    public Func<CancellationToken, Task<LiveExchangeRateStatusDto>>? Refresh { get; set; }
    public Func<string, CancellationToken, Task<LiveExchangeRateStatusDto>>? Replace { get; set; }
    private int _refreshCalls;
    private int _statusCalls;
    public int RefreshCalls => Volatile.Read(ref _refreshCalls);
    public int StatusCalls => Volatile.Read(ref _statusCalls);
    public int ReplaceCalls { get; private set; }
    public int EnableCalls { get; private set; }
    public int RemoveCalls { get; private set; }
    public string? SavedTestKey { get; private set; }
    public Func<CancellationToken, Task<LiveExchangeRateStatusDto>>? Remove { get; set; }

    public int LegacyCalls { get; private set; }
    public List<Task<LiveExchangeRateStatusDto>> OriginalTasks { get; } = [];
    public Func<bool, CancellationToken, Task<LiveExchangeRateStatusDto>>? Enable { get; set; }
    private Task<LiveExchangeRateStatusDto> Original(Task<LiveExchangeRateStatusDto> task)
    { OriginalTasks.Add(task); return task; }
    public Task<LiveExchangeRateStatusDto> GetStatusAsync(CancellationToken ct = default) { LegacyCalls++; return GetStatusCoreAsync(ct); }
    public Task<LiveExchangeRateStatusDto> ReplaceApiKeyAsync(string key, CancellationToken ct = default) { LegacyCalls++; return ReplaceApiKeyCoreAsync(key, ct); }
    public Task<LiveExchangeRateStatusDto> SetEnabledAsync(bool enabled, CancellationToken ct = default) { LegacyCalls++; return SetEnabledCoreAsync(enabled, ct); }
    public Task<LiveExchangeRateStatusDto> RemoveApiKeyAsync(CancellationToken ct = default) { LegacyCalls++; return RemoveApiKeyCoreAsync(ct); }
    public Task<LiveExchangeRateStatusDto> ClearLocalConfigurationAsync(CancellationToken ct = default) { LegacyCalls++; return ClearLocalConfigurationCoreAsync(ct); }
    public Task<LiveExchangeRateStatusDto> RefreshAsync(CancellationToken ct = default) { LegacyCalls++; return RefreshCoreAsync(ct); }
    public Task<LiveExchangeRateStatusDto> BeginGetStatusAsync(CancellationToken ct = default) => Original(GetStatusCoreAsync(ct));
    public Task<LiveExchangeRateStatusDto> BeginReplaceApiKeyAsync(string key, CancellationToken ct = default) => Original(ReplaceApiKeyCoreAsync(key, ct));
    public Task<LiveExchangeRateStatusDto> BeginSetEnabledAsync(bool enabled, CancellationToken ct = default) => Original(SetEnabledCoreAsync(enabled, ct));
    public Task<LiveExchangeRateStatusDto> BeginRemoveApiKeyAsync(CancellationToken ct = default) => Original(RemoveApiKeyCoreAsync(ct));
    public Task<LiveExchangeRateStatusDto> BeginClearLocalConfigurationAsync(CancellationToken ct = default) => Original(ClearLocalConfigurationCoreAsync(ct));
    public Task<LiveExchangeRateStatusDto> BeginRefreshAsync(CancellationToken ct = default) => Original(RefreshCoreAsync(ct));

    public event EventHandler? ConfigurationStateChanged;
    public LiveExchangeRateStatusDto GetCachedStatus() => Status;
    public void PublishConfigurationStateChanged() => ConfigurationStateChanged?.Invoke(this, EventArgs.Empty);

    private Task<LiveExchangeRateStatusDto> GetStatusCoreAsync(CancellationToken ct = default)
    {
        Interlocked.Increment(ref _statusCalls);
        ct.ThrowIfCancellationRequested();
        return Read?.Invoke(ct) ?? Task.FromResult(Status);
    }

    private Task<LiveExchangeRateStatusDto> ReplaceApiKeyCoreAsync(string apiKey, CancellationToken ct = default)
    {
        ReplaceCalls++;
        SavedTestKey = apiKey;
        if (Replace is not null) return Replace(apiKey, ct);
        Status = Status with { HasApiKey = true, KeyValidationState = LiveExchangeRateKeyValidationState.Pending };
        return Task.FromResult(Status);
    }

    private Task<LiveExchangeRateStatusDto> SetEnabledCoreAsync(bool enabled, CancellationToken ct = default)
    {
        EnableCalls++;
        if (Enable is not null) return Enable(enabled, ct);
        Status = Status with { Enabled = enabled };
        return Task.FromResult(Status);
    }

    private Task<LiveExchangeRateStatusDto> RemoveApiKeyCoreAsync(CancellationToken ct = default)
    {
        RemoveCalls++;
        if (Remove is not null) return Remove(ct);
        Status = Status with
        {
            Enabled = false,
            HasApiKey = false,
            KeyValidationState = LiveExchangeRateKeyValidationState.NotConfigured
        };
        return Task.FromResult(Status);
    }

    private Task<LiveExchangeRateStatusDto> ClearLocalConfigurationCoreAsync(CancellationToken ct = default)
    {
        Status = LiveRateTestData.Status(enabled: false, hasKey: false,
            validation: LiveExchangeRateKeyValidationState.NotConfigured) with
        { Quotes = ImmutableArray<LiveExchangeRateQuoteDto>.Empty };
        return Task.FromResult(Status);
    }

    private Task<LiveExchangeRateStatusDto> RefreshCoreAsync(CancellationToken ct = default)
    {
        Interlocked.Increment(ref _refreshCalls);
        return Refresh?.Invoke(ct) ?? Task.FromResult(Status);
    }
}

internal sealed class RecordingLiveRateSession : ILiveExchangeRateSession, ILiveExchangeRateSessionOriginalOperations
{
    public event Action? RatesChanged;
    public event Action? StatusChanged;
    public event Action? SensitiveDraftsInvalidated;
    public LiveExchangeRateStatusDto Status { get; set; } = LiveRateTestData.Status();
    public Func<CancellationToken, Task<LiveExchangeRateStatusDto>>? Refresh { get; set; }
    public int RefreshCalls { get; private set; }
    public int ConfigurationChanges { get; private set; }
    public int LegacyCalls { get; private set; }
    public List<Task<LiveExchangeRateStatusDto>> OriginalTasks { get; } = [];
    public Task<LiveExchangeRateStatusDto> RefreshAsync(CancellationToken ct = default)
    { LegacyCalls++; return RefreshCoreAsync(ct); }
    public Task<LiveExchangeRateStatusDto> BeginRefreshAsync(CancellationToken ct = default)
    { var task = RefreshCoreAsync(ct); OriginalTasks.Add(task); return task; }
    public void Initialize() { }
    public void MarkLocalDataReady() { }
    public void OnBackgrounded() => SensitiveDraftsInvalidated?.Invoke();
    public void OnForegrounded() { }
    public void ConfigurationChanged() => ConfigurationChanges++;
    public void PublishRatesChanged() => RatesChanged?.Invoke();
    public void PublishStatusChanged() => StatusChanged?.Invoke();
    private Task<LiveExchangeRateStatusDto> RefreshCoreAsync(CancellationToken ct)
    {
        RefreshCalls++;
        return Refresh?.Invoke(ct) ?? Task.FromResult(Status);
    }
}

internal sealed class LiveRateLocalData : ILocalDataOperationCoordinator
{
    public long Generation { get; private set; }
    public void InvalidateLifecycle() => Generation++;
    public ValueTask<IAsyncDisposable> EnterAsync(CancellationToken ct = default)
        => throw new InvalidOperationException("The UI session must not hold the local-data gate during HTTP.");
}

internal sealed class LiveRateCurrentUser : ICurrentUserProvider
{
    public CurrentUserSnapshot Snapshot { get; set; } = new(Guid.NewGuid(), Currency.INR, true);
    public Func<CancellationToken, Task<CurrentUserSnapshot>>? Read { get; set; }
    public Task<CurrentUserSnapshot> GetSnapshotAsync(CancellationToken ct = default)
        => Read?.Invoke(ct) ?? Task.FromResult(Snapshot);
    public Task<Guid?> GetUserIdAsync(CancellationToken ct = default) => Task.FromResult(Snapshot.UserId);
    public Task<Currency> GetPreferredCurrencyAsync(CancellationToken ct = default)
        => Task.FromResult(Snapshot.PreferredCurrency);
}

internal sealed class LiveRateNavigation : INavigationService
{
    public ViewModelBase? CurrentView { get; private set; } = new ProtectedRateView();
    public bool CanGoBack => false;
    public bool CanHandleBackRequest => false;
    public event Action<ViewModelBase>? CurrentViewChanged;
    public event Action<bool>? BackRequestAvailabilityChanged { add { } remove { } }
    public void Show(ViewModelBase view) { CurrentView = view; CurrentViewChanged?.Invoke(view); }
    public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase => throw new NotSupportedException();
    public void NavigateTo<TViewModel>(Action<TViewModel> configure) where TViewModel : ViewModelBase
        => throw new NotSupportedException();
    public void NavigateTo(ViewModelBase viewModel) => Show(viewModel);
    public bool TryHandleBackRequest() => false;
    public bool TryGoBack() => false;
    public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase
        => Show((ViewModelBase)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(TViewModel)));
    private sealed class ProtectedRateView : ViewModelBase { public override string Title => "Test local view"; }
}

internal sealed class LiveRateTimeProvider : TimeProvider
{
    private readonly object _sync = new();
    private DateTimeOffset _now = LiveRateTestData.Now;
    public override DateTimeOffset GetUtcNow() { lock (_sync) return _now; }
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() { lock (_sync) return _now.UtcTicks; }
    public List<ManualTimer> Timers { get; } = [];
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(callback, state, dueTime);
        lock (_sync) Timers.Add(timer);
        return timer;
    }
    public void Advance(TimeSpan duration) { lock (_sync) _now += duration; }
    // Explicit firing preserves older fixtures' Advance/manual-Fire behavior.
    public void FireObservationTimers()
    {
        ManualTimer[] due;
        lock (_sync) due = Timers.Where(timer => !timer.IsDisposed && timer.Due <= TimeSpan.FromSeconds(17)).ToArray();
        foreach (var timer in due) timer.Fire();
    }
    public ManualTimer? LastTimer { get { lock (_sync) return Timers.LastOrDefault(); } }

    public sealed class ManualTimer(TimerCallback callback, object? state, TimeSpan due) : ITimer
    {
        public TimeSpan Due { get; private set; } = due;
        public bool IsDisposed { get; private set; }
        public void Fire() { if (!IsDisposed) callback(state); }
        public bool Change(TimeSpan dueTime, TimeSpan period) { Due = dueTime; return !IsDisposed; }
        public void Dispose() => IsDisposed = true;
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }
}

internal static class OriginalUiTaskSettlement
{
    // Settings' shared publication cell has one real managed owner thread.
    // Dispatch the entire original async test observation, then join real session cleanup.
    public static async Task OnSettingsUiAsync(Func<Task> observe)
    {
        var session = Avalonia.Headless.HeadlessUnitTestSession.StartNew(typeof(DatePickerAccessibilityTests));
        Exception? first = null;
        Task? disposal = null;
        try
        {
            var original = session.Dispatch(async () => { await observe(); return true; }, CancellationToken.None);
            await original;
        }
        catch (Exception failure) { first = failure; }
        finally
        {
            try { disposal = session.DisposeAsync().AsTask(); }
            catch (Exception failure)
            {
                first = first is null ? failure
                    : new AggregateException("Original Settings UI dispatch then session cleanup failed.", first, failure);
            }
            await JoinAsync(first, [disposal]);
        }
    }

    public static async Task JoinAsync(Exception? observation, IEnumerable<Task?> originals,
        ISet<Task>? verifiedFailures = null,
        Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime? work = null,
        IDisposable? owner = null)
    {
        var failures = new List<Exception>();
        if (observation is not null) failures.Add(observation);
        foreach (var task in originals.Where(task => task is not null).Cast<Task>().Distinct())
        {
            try { await task; }
            catch (Exception failure)
            {
                if (observation is not null || verifiedFailures?.Contains(task) != true)
                    if (!failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
            }
        }
        if (work is not null)
        {
            try { await work.CloseAdmission(); } catch (Exception failure) { failures.Add(failure); }
            try { await work.RequestStop(); } catch (Exception failure) { failures.Add(failure); }
        }
        try { owner?.Dispose(); } catch (Exception failure) { failures.Add(failure); }
        try { work?.Dispose(); } catch (Exception failure) { failures.Add(failure); }
        if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Original UI fixture settlement failed.", failures);
    }
}
