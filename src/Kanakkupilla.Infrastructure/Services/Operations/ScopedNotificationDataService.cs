using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;

namespace Kanakkupilla.Infrastructure.Services.Operations;

/// <summary>Ordinary scoped dependencies keep owner checks and notification data together.</summary>
public sealed class ScopedNotificationDataService(
    ICurrentUserProvider currentUser,
    IPhaseOneSetupService settings,
    IPhaseOneAlertService alerts,
    IUnifiedAgendaService agenda,
    TimeProvider timeProvider,
    ILocalDataOperationCoordinator coordinator,
    IUnitOfWork unitOfWork)
{
    public async Task<LocalNotificationDataIdentity> GetIdentityAsync(CancellationToken ct)
    {
        var generation = coordinator.Generation;
        return new LocalNotificationDataIdentity(await currentUser.GetUserIdAsync(ct), generation);
    }

    public async Task<LocalNotificationDataSnapshot?> ReadAsync(
        LocalNotificationDataIdentity identity, CancellationToken ct)
    {
        if (!await IsCurrentAsync(identity, ct))
            return null;
        var enabled = identity.OwnerId.HasValue && await settings.GetLocalNotificationsEnabledAsync(ct);
        if (!enabled)
            return new LocalNotificationDataSnapshot(false, [], []);
        var activeAlerts = await alerts.GetActiveAlertsAsync(ct);
        var today = DateOnly.FromDateTime(timeProvider.GetLocalNow().DateTime);
        var currentMonth = await agenda.GetAsync(today, AgendaPeriod.Month, ct);
        var nextMonth = await agenda.GetAsync(today.AddMonths(1), AgendaPeriod.Month, ct);
        if (!await IsCurrentAsync(identity, ct))
            return null;
        return new LocalNotificationDataSnapshot(true, activeAlerts,
            currentMonth.Items.Concat(nextMonth.Items)
                .GroupBy(item => item.OccurrenceKey, StringComparer.Ordinal)
                .Select(group => group.First()).ToList());
    }

    public async Task<bool> SetEnabledAsync(
        LocalNotificationDataIdentity identity, bool enabled, CancellationToken ct)
    {
        if (!await IsCurrentAsync(identity, ct))
            return false;
        if (!identity.OwnerId.HasValue)
            return !enabled; // Erasure can still clear native schedules without a profile.
        try
        {
            await unitOfWork.ExecuteAsync(async transactionCt =>
            {
                if (!await IsCurrentAsync(identity, transactionCt))
                    throw new StaleIdentityException();
                await settings.SetLocalNotificationsEnabledAsync(enabled, transactionCt);
                if (!await IsCurrentAsync(identity, transactionCt))
                    throw new StaleIdentityException();
            }, ct);
            return true;
        }
        catch (StaleIdentityException) { return false; }
    }

    private async Task<bool> IsCurrentAsync(LocalNotificationDataIdentity identity, CancellationToken ct)
        => coordinator.Generation == identity.Generation &&
           await currentUser.GetUserIdAsync(ct) == identity.OwnerId &&
           coordinator.Generation == identity.Generation;

    private sealed class StaleIdentityException : Exception { }
}
