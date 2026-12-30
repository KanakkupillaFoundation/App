namespace Kanakkupilla.Application.Interfaces.Platform;

public enum LocalNotificationAuthorizationStatus
{
    Unsupported = 0,
    NotDetermined = 1,
    Denied = 2,
    SettingsRequired = 3,
    Authorized = 4,
    Provisional = 5,
}

public sealed record LocalNotificationRequest(
    string Identifier,
    DateTime LocalDeliveryTime,
    DateTimeOffset DeliverAt,
    string Title,
    string Body,
    string Route,
    Guid AlertId,
    Guid? RelatedEntityId);

public sealed record LocalNotificationActivation(
    string Route,
    Guid AlertId,
    Guid? RelatedEntityId);

/// <summary>
/// Owns only OS notification authorization, pending-request replacement, and activation delivery.
/// Product scheduling and lock-screen-safe content are decided by the Application layer.
/// </summary>
public interface ILocalNotificationService
{
    bool IsSupported { get; }
    LocalNotificationActivation? PendingActivation { get; }
    event Action<LocalNotificationActivation>? Activated;

    Task<LocalNotificationAuthorizationStatus> GetAuthorizationStatusAsync(
        CancellationToken ct = default);

    Task<LocalNotificationAuthorizationStatus> RequestAuthorizationAsync(
        CancellationToken ct = default);

    Task ReplaceScheduledAsync(
        IReadOnlyCollection<LocalNotificationRequest> requests,
        CancellationToken ct = default);

    void ClearPendingActivation();
}
