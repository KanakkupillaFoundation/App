using Kanakkupilla.Application.Services;

namespace Kanakkupilla.Infrastructure.Data;

/// <summary>Migration identity is independent of application and backup-format versions.</summary>
internal static class DatabaseMigrationHistory
{
    internal static void AddAppliedMigration(ISet<string> appliedMigrations, string migrationId)
    {
        if (!appliedMigrations.Add(migrationId))
            throw new InvalidOperationException("The original migration history contains duplicate entries.");
    }

    internal static void RequireCompatible(
        IEnumerable<string> knownMigrations,
        IReadOnlySet<string> appliedMigrations,
        bool hasApplicationTables,
        bool requireHistory = false)
    {
        var known = knownMigrations.Order(StringComparer.Ordinal).ToArray();
        var unknown = appliedMigrations.Except(known, StringComparer.Ordinal)
            .Order(StringComparer.Ordinal).ToArray();
        if (unknown.Length != 0)
            throw new DatabaseMigrationRecoveryRequiredException(
                DatabaseMigrationRecoveryKind.DowngradeRequired,
                "The local database was created by a newer or incompatible app version. "
                + "Update the app before opening this data. Unknown migrations: "
                + string.Join(", ", unknown));

        if (appliedMigrations.Count == 0 && (hasApplicationTables || requireHistory))
            throw new InvalidOperationException(
                "The existing database has no migration history and cannot be opened safely. "
                + "The local data was retained; restore a compatible recovery backup.");

        if (!appliedMigrations.SetEquals(known.Take(appliedMigrations.Count)))
            throw new InvalidOperationException(
                "The database migration history is incomplete or out of order. "
                + "The local data was retained; restore a compatible recovery backup.");
    }
}
