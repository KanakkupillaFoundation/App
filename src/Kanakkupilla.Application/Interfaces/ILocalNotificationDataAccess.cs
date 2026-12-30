using Kanakkupilla.Application.DTOs;

namespace Kanakkupilla.Application.Interfaces;

/// <summary>Checks a native workflow's original owner inside each atomic data phase.</summary>
public interface ILocalNotificationDataAccess
{
    Task<LocalNotificationDataIdentity> GetIdentityAsync(CancellationToken ct = default);
    Task<LocalNotificationDataSnapshot?> ReadAsync(LocalNotificationDataIdentity identity,
        CancellationToken ct = default);
    Task<bool> SetEnabledAsync(LocalNotificationDataIdentity identity, bool enabled,
        CancellationToken ct = default);
}

public sealed record LocalNotificationDataIdentity(Guid? OwnerId, long Generation);

public sealed record LocalNotificationDataSnapshot(
    bool IsEnabled,
    IReadOnlyList<FinancialAlertDto> Alerts,
    IReadOnlyList<UnifiedAgendaItemDto> AgendaItems);
