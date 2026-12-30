using Kanakkupilla.Application.Interfaces.Platform;

namespace Kanakkupilla.Application.Services;

public sealed class UnavailableLocalNotificationService : ILocalNotificationService
{
    public bool IsSupported => false;
    public LocalNotificationActivation? PendingActivation => null;

    public event Action<LocalNotificationActivation>? Activated
    {
        add { }
        remove { }
    }

    public Task<LocalNotificationAuthorizationStatus> GetAuthorizationStatusAsync(
        CancellationToken ct = default)
        => Task.FromResult(LocalNotificationAuthorizationStatus.Unsupported);

    public Task<LocalNotificationAuthorizationStatus> RequestAuthorizationAsync(
        CancellationToken ct = default)
        => Task.FromResult(LocalNotificationAuthorizationStatus.Unsupported);

    public Task ReplaceScheduledAsync(
        IReadOnlyCollection<LocalNotificationRequest> requests,
        CancellationToken ct = default)
        => Task.CompletedTask;

    public void ClearPendingActivation()
    {
    }
}
