using Microsoft.Data.Sqlite;

namespace Kanakkupilla.Infrastructure.Data;

/// <summary>Preserves exact existing guards inside a caller-owned repair or erasure transaction.</summary>
internal static class DatabaseTriggerSnapshot
{
    internal sealed record Trigger(string Name, string Sql);

    public static async Task<IReadOnlyList<Trigger>> SuspendAsync(
        SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct, Action? verifyBeforeEffect = null)
    {
        var triggers = new List<Trigger>();
        await using (var command = new SqliteCommand(
            "SELECT name, sql FROM sqlite_master WHERE type = 'trigger' AND sql IS NOT NULL ORDER BY name;", connection, transaction))
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
                triggers.Add(new Trigger(reader.GetString(0), reader.GetString(1)));
        }
        foreach (var trigger in triggers)
        {
            verifyBeforeEffect?.Invoke();
            await using var command = new SqliteCommand(
                "DROP TRIGGER \"" + trigger.Name.Replace("\"", "\"\"") + "\";", connection, transaction);
            await command.ExecuteNonQueryAsync(ct);
        }
        return triggers;
    }

    public static async Task RestoreAsync(SqliteConnection connection, SqliteTransaction transaction,
        IReadOnlyList<Trigger> triggers, CancellationToken ct, Action? verifyBeforeEffect = null)
    {
        foreach (var trigger in triggers)
        {
            verifyBeforeEffect?.Invoke();
            await using var command = new SqliteCommand(trigger.Sql, connection, transaction);
            await command.ExecuteNonQueryAsync(ct);
        }
    }
}
