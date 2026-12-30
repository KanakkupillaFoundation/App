using Kanakkupilla.Application.Interfaces.Platform;

namespace Kanakkupilla.Application.Interfaces;

public sealed record LocalNotificationRefreshResult(
    LocalNotificationAuthorizationStatus AuthorizationStatus,
    bool IsEnabled,
    int ScheduledCount);

public interface ILocalNotificationCoordinator
{
    Task<LocalNotificationRefreshResult> RefreshAsync(CancellationToken ct = default);
    Task<LocalNotificationRefreshResult> EnableAsync(CancellationToken ct = default);
    Task DisableAsync(CancellationToken ct = default);
}
