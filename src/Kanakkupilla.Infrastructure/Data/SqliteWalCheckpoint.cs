using System.Data;
using System.Data.Common;

namespace Kanakkupilla.Infrastructure.Data;

internal static class SqliteWalCheckpoint
{
    /// <summary>A raw main-file copy is safe only after a fully completed checkpoint.</summary>
    public static async Task RequireCompleteAsync(DbConnection connection, CancellationToken ct)
    {
        var shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose)
            await connection.OpenAsync(ct);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            await using var reader = await command.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct) || reader.FieldCount < 3)
                throw new InvalidOperationException("SQLite did not report a complete checkpoint. Retry after active data operations finish.");
            var busy = reader.GetInt64(0);
            var logFrames = reader.GetInt64(1);
            var checkpointedFrames = reader.GetInt64(2);
            if (busy != 0 || logFrames != checkpointedFrames || logFrames < -1)
                throw new InvalidOperationException("The database is busy and its recovery snapshot is incomplete. Retry after active data operations finish.");
        }
        finally
        {
            if (shouldClose)
                await connection.CloseAsync();
        }
    }
}
