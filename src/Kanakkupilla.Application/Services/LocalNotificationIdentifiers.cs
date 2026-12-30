namespace Kanakkupilla.Application.Services;

public static class LocalNotificationIdentifiers
{
    public const string AlertPrefix = "kanakkupilla.alert.";
    public const string AgendaPrefix = "kanakkupilla.agenda.";

    public static bool IsOwned(string? identifier)
        => identifier is not null &&
            (identifier.StartsWith(AlertPrefix, StringComparison.Ordinal) ||
             identifier.StartsWith(AgendaPrefix, StringComparison.Ordinal));
}
