using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Services;

public static class LocalNotificationSchedulePlanner
{
    public const int MaximumPendingRequests = 60;
    public const string PrivateTitle = "Kanakkupilla reminder";
    public const string PrivateBody = "A reminder is ready. Unlock Kanakkupilla to review it.";
    private static readonly TimeOnly ReminderTime = new(9, 0);

    public static IReadOnlyList<LocalNotificationRequest> Plan(
        IEnumerable<FinancialAlertDto> alerts,
        DateTimeOffset now,
        TimeZoneInfo timeZone)
        => Plan(alerts, [], now, timeZone);

    public static IReadOnlyList<LocalNotificationRequest> Plan(
        IEnumerable<FinancialAlertDto> alerts,
        IEnumerable<UnifiedAgendaItemDto> agendaItems,
        DateTimeOffset now,
        TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        ArgumentNullException.ThrowIfNull(agendaItems);
        ArgumentNullException.ThrowIfNull(timeZone);

        var alertRows = alerts.ToList();
        var alertOccurrences = alertRows
            .Where(alert => alert.RelatedEntityId.HasValue && alert.DueDate.HasValue)
            .Select(alert => (alert.RelatedEntityId!.Value, alert.DueDate!.Value))
            .ToHashSet();
        var alertRequests = alertRows
            .Where(alert => alert.DueDate is not null)
            .Select(alert => CreateAlertRequest(alert, timeZone));
        var thresholdRequests = alertRows
            .Where(alert =>
                alert.DueDate is null &&
                alert.CreatedAtUtc.HasValue &&
                alert.AlertType is AlertType.LowBalance or AlertType.HighBalance)
            .Select(alert => CreateThresholdRequest(alert, timeZone));
        var agendaRequests = agendaItems
            .Where(item => !alertOccurrences.Contains((item.SourceId, item.OccurrenceDate)))
            .Select(item => CreateAgendaRequest(item, timeZone));

        return alertRequests
            .Concat(thresholdRequests)
            .Concat(agendaRequests)
            .Where(request => request.DeliverAt > now)
            .GroupBy(request => request.Identifier, StringComparer.Ordinal)
            .Select(group => group.First())
            .OrderBy(request => request.DeliverAt)
            .ThenBy(request => request.Identifier, StringComparer.Ordinal)
            .Take(MaximumPendingRequests)
            .ToList();
    }

    private static LocalNotificationRequest CreateAlertRequest(
        FinancialAlertDto alert,
        TimeZoneInfo timeZone)
    {
        var reminderDate = alert.DueDate!.Value.AddDays(-1);
        var localDelivery = reminderDate.ToDateTime(ReminderTime, DateTimeKind.Unspecified);
        var deliveryUtc = TimeZoneInfo.ConvertTimeToUtc(localDelivery, timeZone);

        return new LocalNotificationRequest(
            $"{LocalNotificationIdentifiers.AlertPrefix}{alert.Id:N}",
            localDelivery,
            new DateTimeOffset(deliveryUtc, TimeSpan.Zero),
            PrivateTitle,
            PrivateBody,
            BuildRoute(alert),
            alert.Id,
            alert.RelatedEntityId);
    }

    private static LocalNotificationRequest CreateAgendaRequest(
        UnifiedAgendaItemDto item,
        TimeZoneInfo timeZone)
    {
        var reminderDate = item.OccurrenceDate.AddDays(-1);
        var localDelivery = reminderDate.ToDateTime(ReminderTime, DateTimeKind.Unspecified);
        var deliveryUtc = TimeZoneInfo.ConvertTimeToUtc(localDelivery, timeZone);

        return new LocalNotificationRequest(
            $"{LocalNotificationIdentifiers.AgendaPrefix}{(int)item.Kind}.{item.SourceId:N}.{item.OccurrenceDate:yyyyMMdd}",
            localDelivery,
            new DateTimeOffset(deliveryUtc, TimeSpan.Zero),
            PrivateTitle,
            PrivateBody,
            BuildRoute(item),
            item.SourceId,
            item.SourceId);
    }

    private static LocalNotificationRequest CreateThresholdRequest(
        FinancialAlertDto alert,
        TimeZoneInfo timeZone)
    {
        var createdAtUtc = DateTime.SpecifyKind(alert.CreatedAtUtc!.Value, DateTimeKind.Utc);
        var deliveryUtc = createdAtUtc.AddMinutes(1);
        var localDelivery = TimeZoneInfo.ConvertTimeFromUtc(deliveryUtc, timeZone);
        return new LocalNotificationRequest(
            $"{LocalNotificationIdentifiers.AlertPrefix}{alert.Id:N}",
            localDelivery,
            new DateTimeOffset(deliveryUtc, TimeSpan.Zero),
            PrivateTitle,
            PrivateBody,
            BuildRoute(alert),
            alert.Id,
            alert.RelatedEntityId);
    }

    private static string BuildRoute(FinancialAlertDto alert)
    {
        var relatedId = alert.RelatedEntityId?.ToString("N");
        return alert.AlertType switch
        {
            AlertType.EmiDue when relatedId is not null => $"plans/emi/{relatedId}",
            AlertType.SubscriptionDue when relatedId is not null => $"plans/subscription/{relatedId}",
            AlertType.LowBalance when relatedId is not null => $"accounts/{relatedId}",
            AlertType.HighBalance when relatedId is not null => $"accounts/{relatedId}",
            AlertType.BudgetRisk when relatedId is not null => $"budgets/{relatedId}",
            AlertType.GoalRisk when relatedId is not null => $"goals/{relatedId}",
            AlertType.SetupIncomplete => "setup",
            _ => $"alerts/{alert.Id:N}",
        };
    }

    private static string BuildRoute(UnifiedAgendaItemDto item)
        => item.Kind == AgendaItemKind.GoalReview
            ? $"goals/{item.SourceId:N}"
            : $"plans/agenda/{(int)item.Kind}/{item.SourceId:N}/{item.OccurrenceDate:yyyyMMdd}";
}
