#if WINDOWS
using Kanakkupilla.Application.Interfaces.Platform;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace Kanakkupilla.Platform.Desktop.Services.Windows;

internal sealed class WindowsLocalNotificationService : ILocalNotificationService
{
    private const string NotificationGroup = "kanakkupilla";
    private const string RouteArgument = "route";
    private const string AlertIdArgument = "alertId";
    private const string RelatedEntityIdArgument = "relatedEntityId";

    private readonly object _gate = new();
    private readonly AppNotificationManager _manager = AppNotificationManager.Default;
    private readonly bool _isRegistered;
    private LocalNotificationActivation? _pendingActivation;

    public WindowsLocalNotificationService()
    {
        try
        {
            _manager.NotificationInvoked += OnNotificationInvoked;
            _manager.Register();
            _isRegistered = true;
        }
        catch
        {
            _manager.NotificationInvoked -= OnNotificationInvoked;
            _isRegistered = false;
        }
    }

    public bool IsSupported => _isRegistered && ReadSetting() != AppNotificationSetting.Unsupported;

    public LocalNotificationActivation? PendingActivation
    {
        get
        {
            lock (_gate)
                return _pendingActivation;
        }
    }

    public event Action<LocalNotificationActivation>? Activated;

    public Task<LocalNotificationAuthorizationStatus> GetAuthorizationStatusAsync(
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!_isRegistered)
            return Task.FromResult(LocalNotificationAuthorizationStatus.Unsupported);

        var status = ReadSetting() switch
        {
            AppNotificationSetting.Enabled => LocalNotificationAuthorizationStatus.Authorized,
            AppNotificationSetting.Unsupported => LocalNotificationAuthorizationStatus.Unsupported,
            _ => LocalNotificationAuthorizationStatus.SettingsRequired,
        };
        return Task.FromResult(status);
    }

    public Task<LocalNotificationAuthorizationStatus> RequestAuthorizationAsync(
        CancellationToken ct = default)
        => GetAuthorizationStatusAsync(ct);

    public Task ReplaceScheduledAsync(
        IReadOnlyCollection<LocalNotificationRequest> requests,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(requests);
        ct.ThrowIfCancellationRequested();
        if (!_isRegistered)
            return Task.CompletedTask;

        var notifier = ToastNotificationManager.CreateToastNotifier();
        foreach (var scheduled in notifier
            .GetScheduledToastNotifications()
            .Where(notification => string.Equals(
                notification.Group,
                NotificationGroup,
                StringComparison.Ordinal)))
        {
            notifier.RemoveFromSchedule(scheduled);
        }

        foreach (var request in requests
            .Where(request => request.DeliverAt > DateTimeOffset.Now)
            .OrderBy(request => request.DeliverAt)
            .ThenBy(request => request.Identifier, StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            var document = new XmlDocument();
            document.LoadXml(BuildPayload(request));
            var scheduled = new ScheduledToastNotification(document, request.DeliverAt)
            {
                Group = NotificationGroup,
                Tag = StableTag(request.AlertId),
            };
            notifier.AddToSchedule(scheduled);
        }

        return Task.CompletedTask;
    }

    public void ClearPendingActivation()
    {
        lock (_gate)
            _pendingActivation = null;
    }

    private static string BuildPayload(LocalNotificationRequest request)
    {
        var builder = new AppNotificationBuilder()
            .AddArgument(RouteArgument, request.Route)
            .AddArgument(AlertIdArgument, request.AlertId.ToString("D"))
            .AddText(request.Title)
            .AddText(request.Body);
        if (request.RelatedEntityId is not null)
        {
            builder.AddArgument(
                RelatedEntityIdArgument,
                request.RelatedEntityId.Value.ToString("D"));
        }

        return builder.BuildNotification().Payload;
    }

    private void OnNotificationInvoked(
        AppNotificationManager sender,
        AppNotificationActivatedEventArgs args)
    {
        if (!args.Arguments.TryGetValue(RouteArgument, out var route) ||
            string.IsNullOrWhiteSpace(route) ||
            !args.Arguments.TryGetValue(AlertIdArgument, out var alertIdText) ||
            !Guid.TryParse(alertIdText, out var alertId))
        {
            return;
        }

        Guid? relatedEntityId = args.Arguments.TryGetValue(
            RelatedEntityIdArgument,
            out var relatedEntityIdText) &&
            Guid.TryParse(relatedEntityIdText, out var parsedRelatedEntityId)
            ? parsedRelatedEntityId
            : null;
        var activation = new LocalNotificationActivation(route, alertId, relatedEntityId);

        lock (_gate)
            _pendingActivation = activation;

        Activated?.Invoke(activation);
    }

    private AppNotificationSetting ReadSetting()
    {
        try
        {
            return _manager.Setting;
        }
        catch
        {
            return AppNotificationSetting.Unsupported;
        }
    }

    private static string StableTag(Guid alertId)
        => alertId.ToString("N")[..16];
}
#endif
