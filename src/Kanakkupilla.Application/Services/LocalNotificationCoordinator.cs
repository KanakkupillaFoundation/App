using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;

namespace Kanakkupilla.Application.Services;

public sealed class LocalNotificationCoordinator : ILocalNotificationCoordinator
{
    private readonly IPhaseOneAlertService _alerts;
    private readonly IPhaseOneSetupService _settings;
    private readonly ILocalNotificationService _notifications;
    private readonly TimeProvider _timeProvider;
    private readonly IUnifiedAgendaService? _agenda;
    private readonly ILocalDataOperationCoordinator? _coordinator;
    private readonly ILocalNotificationDataAccess? _dataAccess;
    private readonly SemaphoreSlim _nativeGate = new(1, 1);
    private long _intentVersion;
    private readonly IAppWorkLifetime? _work;

    public LocalNotificationCoordinator(
        IPhaseOneAlertService alerts,
        IPhaseOneSetupService settings,
        ILocalNotificationService notifications,
        TimeProvider timeProvider,
        IUnifiedAgendaService? agenda = null,
        ILocalDataOperationCoordinator? coordinator = null,
        ILocalNotificationDataAccess? dataAccess = null,
        IAppWorkLifetime? work = null)
    {
        _alerts = alerts;
        _settings = settings;
        _notifications = notifications;
        _timeProvider = timeProvider;
        _agenda = agenda;
        _coordinator = coordinator;
        _dataAccess = dataAccess;
        _work = work;
    }

    public Task<LocalNotificationRefreshResult> RefreshAsync(CancellationToken ct = default)
        => _work is null ? RefreshCoreAsync(ct) : _work.RunAsync(RefreshCoreAsync, ct);

    private async Task<LocalNotificationRefreshResult> RefreshCoreAsync(CancellationToken ct)
    {
        var version = Interlocked.Read(ref _intentVersion);
        var identity = await GetIdentityAsync(ct);
        await _nativeGate.WaitAsync(ct);
        try
        {
            var status = await _notifications.GetAuthorizationStatusAsync(ct);
            return await RefreshCoreAsync(identity, status, version, ct);
        }
        finally { _nativeGate.Release(); }
    }

    public Task<LocalNotificationRefreshResult> EnableAsync(CancellationToken ct = default)
        => _work is null ? EnableCoreAsync(ct) : _work.RunAsync(EnableCoreAsync, ct);

    private async Task<LocalNotificationRefreshResult> EnableCoreAsync(CancellationToken ct)
    {
        var version = Interlocked.Increment(ref _intentVersion);
        var identity = await GetIdentityAsync(ct);
        var status = await _notifications.GetAuthorizationStatusAsync(ct);
        // A permission prompt must hold neither the data gate nor native schedule gate.
        if (status is LocalNotificationAuthorizationStatus.NotDetermined
            or LocalNotificationAuthorizationStatus.Denied)
            status = await _notifications.RequestAuthorizationAsync(ct);

        await _nativeGate.WaitAsync(ct);
        try
        {
            if (!await IsCurrentAsync(identity, version, ct) ||
                !await SetEnabledAsync(identity, CanSchedule(status), ct))
                return new LocalNotificationRefreshResult(status, false, 0);
            return await RefreshCoreAsync(identity, status, version, ct);
        }
        finally { _nativeGate.Release(); }
    }

    public Task DisableAsync(CancellationToken ct = default)
        => _work is null ? DisableCoreAsync(ct) : _work.RunAsync(DisableCoreAsync, ct);

    private async Task DisableCoreAsync(CancellationToken ct)
    {
        var version = Interlocked.Increment(ref _intentVersion);
        var identity = await GetIdentityAsync(ct);
        await _nativeGate.WaitAsync(ct);
        try
        {
            if (!await IsCurrentAsync(identity, version, ct) ||
                !await SetEnabledAsync(identity, false, ct))
                return;
            await _notifications.ReplaceScheduledAsync([], ct);
        }
        finally { _nativeGate.Release(); }
    }

    private async Task<LocalNotificationRefreshResult> RefreshCoreAsync(
        LocalNotificationDataIdentity identity,
        LocalNotificationAuthorizationStatus status,
        long version,
        CancellationToken ct)
    {
        if (!await IsCurrentAsync(identity, version, ct))
            return new LocalNotificationRefreshResult(status, false, 0);
        var snapshot = await ReadSnapshotAsync(identity, ct);
        if (snapshot is null || !await IsCurrentAsync(identity, version, ct))
            return new LocalNotificationRefreshResult(status, false, 0);
        IReadOnlyList<LocalNotificationRequest> requests = snapshot.IsEnabled && CanSchedule(status)
            ? LocalNotificationSchedulePlanner.Plan(snapshot.Alerts, snapshot.AgendaItems,
                _timeProvider.GetUtcNow(), _timeProvider.LocalTimeZone)
            : [];
        try
        {
            await _notifications.ReplaceScheduledAsync(requests, ct);
            if (!await IsCurrentAsync(identity, version, ct))
            {
                // Serialize this cleanup with newer native work, even if the caller cancelled.
                await _notifications.ReplaceScheduledAsync([], CancellationToken.None);
                return new LocalNotificationRefreshResult(status, false, 0);
            }
            return new LocalNotificationRefreshResult(status, snapshot.IsEnabled, requests.Count);
        }
        catch (Exception operationFailure)
        {
            try { await _notifications.ReplaceScheduledAsync([], CancellationToken.None); }
            catch (Exception cleanupFailure)
            {
                throw new AggregateException("Notification scheduling and stale-output cleanup both failed.",
                    operationFailure, cleanupFailure);
            }
            throw;
        }
    }

    private Task<LocalNotificationDataIdentity> GetIdentityAsync(CancellationToken ct)
        => _dataAccess is not null
            ? _dataAccess.GetIdentityAsync(ct)
            : Task.FromResult(new LocalNotificationDataIdentity(null, _coordinator?.Generation ?? 0));

    private async Task<bool> IsCurrentAsync(
        LocalNotificationDataIdentity identity, long version, CancellationToken ct)
    {
        if (Interlocked.Read(ref _intentVersion) != version ||
            (_coordinator?.Generation ?? 0) != identity.Generation)
            return false;
        return _dataAccess is null || await _dataAccess.GetIdentityAsync(ct) == identity;
    }

    private async Task<bool> SetEnabledAsync(
        LocalNotificationDataIdentity identity, bool enabled, CancellationToken ct)
    {
        if (_dataAccess is not null)
            return await _dataAccess.SetEnabledAsync(identity, enabled, ct);
        await _settings.SetLocalNotificationsEnabledAsync(enabled, ct);
        return true;
    }

    private async Task<LocalNotificationDataSnapshot?> ReadSnapshotAsync(
        LocalNotificationDataIdentity identity, CancellationToken ct)
    {
        if (_dataAccess is not null)
            return await _dataAccess.ReadAsync(identity, ct);
        var enabled = await _settings.GetLocalNotificationsEnabledAsync(ct);
        return !enabled
            ? new LocalNotificationDataSnapshot(false, [], [])
            : new LocalNotificationDataSnapshot(true, await _alerts.GetActiveAlertsAsync(ct),
                await GetUpcomingAgendaItemsAsync(ct));
    }

    private static bool CanSchedule(LocalNotificationAuthorizationStatus status)
        => status is LocalNotificationAuthorizationStatus.Authorized
            or LocalNotificationAuthorizationStatus.Provisional;

    private async Task<IReadOnlyList<UnifiedAgendaItemDto>> GetUpcomingAgendaItemsAsync(
        CancellationToken ct)
    {
        if (_agenda is null)
            return [];

        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        var currentMonth = await _agenda.GetAsync(today, AgendaPeriod.Month, ct);
        var nextMonth = await _agenda.GetAsync(today.AddMonths(1), AgendaPeriod.Month, ct);
        return currentMonth.Items
            .Concat(nextMonth.Items)
            .GroupBy(item => item.OccurrenceKey, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToList();
    }
}
