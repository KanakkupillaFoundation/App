using System.Data;
using System.Runtime.ExceptionServices;
using Kanakkupilla.Domain.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Data;

/// <summary>Atomically repairs legacy representations and derived keys after schema migrations.</summary>
internal static class LocalDataRepresentationReconciler
{
    private const string GuidFunction = "kanakkupilla_canonical_guid";
    private const string AliasFunction = "kanakkupilla_canonical_alias";

    public static async Task ReconcileAsync(KanakkupillaDbContext db, CancellationToken ct)
    {
        if (!db.Database.IsSqlite())
            return;
        if (db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("Representation repair requires its own transaction.");
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        var shouldClose = connection.State != ConnectionState.Open;
        var guidRegistrationAttempted = false;
        var aliasRegistrationAttempted = false;
        SqliteTransaction? transaction = null;
        Exception? failure = null;
        var cleanupFailures = new List<Exception>();
        try
        {
            if (shouldClose)
                await connection.OpenAsync(ct);
            guidRegistrationAttempted = true;
            connection.CreateFunction<string?, string?>(GuidFunction,
                value => value is null ? null : Guid.Parse(value).ToString("D").ToUpperInvariant(), isDeterministic: true);
            aliasRegistrationAttempted = true;
            connection.CreateFunction<string, string>(AliasFunction,
                MerchantAliasMatcher.Normalize, isDeterministic: true);
            transaction = connection.BeginTransaction(IsolationLevel.Serializable);
            await ExecuteAsync(connection, transaction, "PRAGMA defer_foreign_keys = ON;", ct);
            foreach (var table in LocalIdentifierColumns.Tables)
                await ValidateColumnsAsync(connection, transaction, table, ct);
            foreach (var table in LocalIdentifierColumns.Tables)
            {
                await ValidateUniqueKeysAsync(connection, transaction, table, ct);
                await ValidateCanonicalForeignKeysAsync(connection, transaction, table, ct);
            }
            await ValidateAliasKeysAsync(connection, transaction, ct);

            // Both guard DDL and data updates roll back together on every failure path.
            var triggers = await DatabaseTriggerSnapshot.SuspendAsync(connection, transaction, ct);
            // Vacate changing alias keys before owner Guid normalization can make
            // previously case-distinct owner representations compare equal.
            await PrepareAliasKeysAsync(connection, transaction, ct);
            foreach (var table in LocalIdentifierColumns.Tables)
            {
                var assignments = string.Join(", ", table.Columns.Select(column =>
                    $"{Quote(column)} = {GuidFunction}({Quote(column)})"));
                var changed = string.Join(" OR ", table.Columns.Select(column =>
                    $"{Quote(column)} IS NOT NULL AND {Quote(column)} <> {GuidFunction}({Quote(column)})"));
                await ExecuteAsync(connection, transaction,
                    $"UPDATE {Quote(table.Name)} SET {assignments} WHERE {changed};", ct);
            }
            await ExecuteAsync(connection, transaction,
                $"UPDATE MerchantAliases SET NormalizedAlias = {AliasFunction}(AliasText) WHERE NormalizedAlias <> {AliasFunction}(AliasText);", ct);
            await DatabaseTriggerSnapshot.RestoreAsync(connection, transaction, triggers, ct);
            await using (var command = Command(connection, transaction, "PRAGMA foreign_key_check;"))
            await using (var reader = await command.ExecuteReaderAsync(ct))
            {
                if (await reader.ReadAsync(ct))
                    throw Failure("Repaired relationships failed validation. The original data and guards were retained.");
            }
            ct.ThrowIfCancellationRequested();
            transaction.Commit();
            db.ChangeTracker.Clear();
        }
        catch (Exception exception)
        {
            // Retain the body before transaction disposal or another cleanup can replace it.
            failure = exception;
        }
        finally
        {
            if (transaction is not null)
            {
                try { transaction.Dispose(); }
                catch (Exception exception) { cleanupFailures.Add(exception); }
            }
            if (guidRegistrationAttempted)
            {
                try { connection.CreateFunction<string?, string?>(GuidFunction, (Func<string?, string?>?)null); }
                catch (Exception exception) { cleanupFailures.Add(exception); }
            }
            if (aliasRegistrationAttempted)
            {
                try { connection.CreateFunction<string, string>(AliasFunction, (Func<string, string>?)null); }
                catch (Exception exception) { cleanupFailures.Add(exception); }
            }
            if (shouldClose)
            {
                try { await connection.CloseAsync(); }
                catch (Exception exception) { cleanupFailures.Add(exception); }
            }
        }
        if (failure is not null)
        {
            if (cleanupFailures.Count == 0)
                ExceptionDispatchInfo.Capture(failure).Throw();
            throw new AggregateException("Local representation repair and cleanup failed.",
                new[] { failure }.Concat(cleanupFailures));
        }
        if (cleanupFailures.Count == 1)
            ExceptionDispatchInfo.Capture(cleanupFailures[0]).Throw();
        if (cleanupFailures.Count > 1)
            throw new AggregateException("Local representation repair cleanup failed.", cleanupFailures);
    }

    private static async Task ValidateColumnsAsync(SqliteConnection connection, SqliteTransaction transaction,
        LocalIdentifierColumns.Table table, CancellationToken ct)
    {
        var actualColumns = new HashSet<string>(StringComparer.Ordinal);
        await using (var command = Command(connection, transaction, $"PRAGMA table_info({Quote(table.Name)});"))
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
                actualColumns.Add(reader.GetString(1));
        }
        foreach (var column in table.Columns)
        {
            if (!actualColumns.Contains(column))
                throw Failure($"Required identifier column {table.Name}.{column} is missing after migration.");
            await using var command = Command(connection, transaction,
                $"SELECT DISTINCT {Quote(column)} FROM {Quote(table.Name)} WHERE {Quote(column)} IS NOT NULL;");
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                if (reader.GetValue(0) is not string value || string.IsNullOrWhiteSpace(value) || !Guid.TryParse(value, out _))
                    throw Failure($"Malformed identifier in {table.Name}.{column}. Restore a valid recovery copy; no data was changed.");
            }
        }
    }

    private static async Task ValidateUniqueKeysAsync(SqliteConnection connection, SqliteTransaction transaction,
        LocalIdentifierColumns.Table table, CancellationToken ct)
    {
        var indexes = new List<string>();
        await using (var command = Command(connection, transaction, $"PRAGMA index_list({Quote(table.Name)});"))
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
                if (reader.GetInt64(2) != 0)
                    indexes.Add(reader.GetString(1));
        }
        foreach (var index in indexes)
        {
            var columns = new List<string>();
            await using (var command = Command(connection, transaction, $"PRAGMA index_info({Quote(index)});"))
            await using (var reader = await command.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    if (reader.IsDBNull(2))
                        throw Failure($"Unsupported expression-based unique index {index}. No data was changed.");
                    columns.Add(reader.GetString(2));
                }
            }
            // The dedicated alias preflight reports the colliding owner/type/IDs
            // and checks the final derived key together with the canonical owner.
            if (table.Name == "MerchantAliases" && columns.Contains("NormalizedAlias", StringComparer.Ordinal))
                continue;
            if (!columns.Any(column => table.Columns.Contains(column, StringComparer.Ordinal)))
                continue;
            var expressions = columns.Select(column => table.Columns.Contains(column, StringComparer.Ordinal)
                ? $"{GuidFunction}({Quote(column)})"
                : table.Name == "MerchantAliases" && column == "NormalizedAlias"
                    ? $"{AliasFunction}(AliasText)" : Quote(column)).ToArray();
            var predicates = columns.Select(column => $"{Quote(column)} IS NOT NULL").ToList();
            await using (var command = Command(connection, transaction,
                "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = $name;"))
            {
                command.Parameters.AddWithValue("$name", index);
                if (await command.ExecuteScalarAsync(ct) is string sql)
                {
                    var where = sql.IndexOf(" WHERE ", StringComparison.OrdinalIgnoreCase);
                    if (where >= 0)
                        predicates.Add("(" + sql[(where + 7)..].TrimEnd(';') + ")");
                }
            }
            await using var collision = Command(connection, transaction,
                $"SELECT 1 FROM {Quote(table.Name)} WHERE {string.Join(" AND ", predicates)} " +
                $"GROUP BY {string.Join(", ", expressions)} HAVING COUNT(*) > 1 LIMIT 1;");
            if (await collision.ExecuteScalarAsync(ct) is not null)
                throw Failure($"Canonical identifier collision at {table.Name}/{index}. Recover or explicitly resolve duplicate identities; no row was selected or deleted.");
        }
    }

    private sealed record ForeignKey(int Id, string ParentTable, string ChildColumn, string ParentColumn);

    private static async Task ValidateCanonicalForeignKeysAsync(SqliteConnection connection, SqliteTransaction transaction,
        LocalIdentifierColumns.Table table, CancellationToken ct)
    {
        var keys = new List<ForeignKey>();
        await using (var command = Command(connection, transaction, $"PRAGMA foreign_key_list({Quote(table.Name)});"))
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                if (reader.IsDBNull(4))
                    throw Failure($"Unsupported implicit parent key in {table.Name}.");
                keys.Add(new ForeignKey(reader.GetInt32(0), reader.GetString(2), reader.GetString(3), reader.GetString(4)));
            }
        }
        foreach (var group in keys.GroupBy(key => key.Id))
        {
            if (!group.Any(key => table.Columns.Contains(key.ChildColumn, StringComparer.Ordinal)))
                continue;
            var first = group.First();
            var nonNull = string.Join(" AND ", group.Select(key => $"child.{Quote(key.ChildColumn)} IS NOT NULL"));
            var matches = string.Join(" AND ", group.Select(key =>
                table.Columns.Contains(key.ChildColumn, StringComparer.Ordinal)
                    ? $"{GuidFunction}(parent.{Quote(key.ParentColumn)}) = {GuidFunction}(child.{Quote(key.ChildColumn)})"
                    : $"parent.{Quote(key.ParentColumn)} = child.{Quote(key.ChildColumn)}"));
            await using var command = Command(connection, transaction,
                $"SELECT 1 FROM {Quote(table.Name)} child WHERE {nonNull} AND NOT EXISTS " +
                $"(SELECT 1 FROM {Quote(first.ParentTable)} parent WHERE {matches}) LIMIT 1;");
            if (await command.ExecuteScalarAsync(ct) is not null)
                throw Failure($"Dangling canonical relationship {table.Name} to {first.ParentTable}. Restore a valid recovery copy; no data was changed.");
        }
    }

    private static async Task ValidateAliasKeysAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct)
    {
        await using (var command = Command(connection, transaction, "SELECT Id, AliasText FROM MerchantAliases;"))
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                if (MerchantAliasMatcher.Normalize(reader.GetString(1)).Length is < 2 or > 120)
                    throw Failure($"Alias {reader.GetString(0)} has an undersized or oversized canonical key. Explicitly edit it in a recovery copy; no data was changed.");
            }
        }
        await using var collisions = Command(connection, transaction,
            $"SELECT {GuidFunction}(UserId), TransactionType, group_concat(Id) FROM MerchantAliases " +
            $"GROUP BY {GuidFunction}(UserId), TransactionType, {AliasFunction}(AliasText) HAVING COUNT(*) > 1 LIMIT 1;");
        await using var collisionReader = await collisions.ExecuteReaderAsync(ct);
        if (await collisionReader.ReadAsync(ct))
            throw Failure($"Canonical alias collision for owner {collisionReader.GetString(0)}, type {collisionReader.GetValue(1)}, alias IDs {collisionReader.GetString(2)}. " +
                "Explicitly resolve the aliases in a recovery copy. Alias and audit text were retained; no partial upgrade occurred.");
    }

    private static async Task PrepareAliasKeysAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken ct)
    {
        var prefix = "~kp-" + Guid.NewGuid().ToString("N") + "-";
        await using (var command = Command(connection, transaction,
            "SELECT 1 FROM MerchantAliases WHERE instr(NormalizedAlias, $prefix) = 1 LIMIT 1;"))
        {
            command.Parameters.AddWithValue("$prefix", prefix);
            if (await command.ExecuteScalarAsync(ct) is not null)
                throw Failure("The temporary alias-key namespace is occupied. Retry the repair; no data was changed.");
        }
        await using (var command = Command(connection, transaction,
            $"UPDATE MerchantAliases SET NormalizedAlias = $prefix || Id WHERE NormalizedAlias <> {AliasFunction}(AliasText);"))
        {
            command.Parameters.AddWithValue("$prefix", prefix);
            await command.ExecuteNonQueryAsync(ct);
        }
    }

    private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction transaction, string sql)
        => new(sql, connection, transaction);

    private static async Task ExecuteAsync(SqliteConnection connection, SqliteTransaction transaction, string sql, CancellationToken ct)
    {
        await using var command = Command(connection, transaction, sql);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
    private static InvalidOperationException Failure(string message)
        => new("Local representation repair failed safely. " + message);
}
