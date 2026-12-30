using System.Data;
using System.Text;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed partial class OriginalRequestConnectionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Backup_conversion_round_trip_preserves_keyed_source_schema_settings_and_sql_owned_drafts(bool encrypted)
    {
        const string password = "synthetic-active-database-passphrase";
        const string restoredPassword = "different-synthetic-restored-passphrase";
        await using var fixture = await Fixture.CreateAsync(password: encrypted ? password : null, fullAutoVacuum: true);
        await fixture.Loan.OpenAndVerifyAsync(fixture.Requests.CaptureRequest(fixture.Admission), CancellationToken.None);
        var originalHandle = fixture.Connection.Handle;
        var user = new User { Id = Guid.NewGuid(), DisplayName = "Original conversion profile" };
        fixture.Context.Users.Add(user);
        await fixture.Context.SaveChangesAsync();
        var identity = Guid.NewGuid().ToString("N");
        var raw = Encoding.UTF8.GetBytes("  invalid draft amount: 1..2\nopaque metadata  ");
        await BackupConversionScalarAsync(fixture.Connection, "PRAGMA user_version = 47;");
        await BackupConversionScalarAsync(fixture.Connection,
            "INSERT INTO RecoveryDocumentIdentities VALUES('Account','',$id);", ("$id", identity));
        await BackupConversionScalarAsync(fixture.Connection,
            "INSERT INTO RecoveryDocuments VALUES('Account','',1,$id,1,1,$payload);",
            ("$id", identity), ("$payload", raw));
        var triggerCount = Convert.ToInt64(await BackupConversionScalarAsync(fixture.Connection,
            "SELECT count(*) FROM sqlite_schema WHERE type='trigger';"));
        Assert.True(triggerCount > 0);
        var service = new BackupService(fixture.Context, TimeProvider.System, request: fixture.Loan);
        await using var container = new MemoryStream();

        await service.ExportAsync(container, "synthetic-recovery-password");

        Assert.Same(originalHandle, fixture.Connection.Handle);
        Assert.Equal(ConnectionState.Open, fixture.Connection.State);
        Assert.Null(fixture.Context.Database.CurrentTransaction);
        Assert.Equal(0L, Convert.ToInt64(await BackupConversionScalarAsync(fixture.Connection,
            "SELECT count(*) FROM pragma_database_list WHERE name NOT IN ('main','temp');")));
        fixture.Loan.RevalidateAtEffect();
        // Import owns a different disposable profile. Its connection is opened by EF,
        // so ReplaceActiveDatabase can physically close it before replacing that file.
        await using var restored = await Fixture.CreateAsync(password: encrypted ? restoredPassword : null,
            openThroughContext: true);
        await restored.Loan.OpenAndVerifyAsync(restored.Requests.CaptureRequest(restored.Admission), CancellationToken.None);
        restored.Context.Users.Add(new User { Id = Guid.NewGuid(), DisplayName = "Destination before restore" });
        await restored.Context.SaveChangesAsync();
        container.Position = 0;

        await new BackupService(restored.Context, TimeProvider.System, request: restored.Loan)
            .ImportAsync(container, "synthetic-recovery-password");

        // Verification has its own explicit open; EF queries may close the restored scope.
        await using var independent = SqlCipherTestRuntime.CreateConnection(restored.Connection.ConnectionString);
        await independent.OpenAsync();
        Assert.Equal("Original conversion profile", await BackupConversionScalarAsync(independent,
            "SELECT DisplayName FROM Users;"));
        Assert.Equal(raw, (byte[])(await BackupConversionScalarAsync(independent,
            "SELECT Payload FROM RecoveryDocuments WHERE Kind='Account' AND Context='';"))!);
        Assert.Equal(identity, await BackupConversionScalarAsync(independent,
            "SELECT RecordIdentity FROM RecoveryDocumentIdentities WHERE Kind='Account' AND Context='';"));
        Assert.Equal(47L, Convert.ToInt64(await BackupConversionScalarAsync(independent, "PRAGMA user_version;")));
        Assert.Equal(1L, Convert.ToInt64(await BackupConversionScalarAsync(independent, "PRAGMA auto_vacuum;")));
        Assert.Equal(triggerCount, Convert.ToInt64(await BackupConversionScalarAsync(independent,
            "SELECT count(*) FROM sqlite_schema WHERE type='trigger';")));
        Assert.Same(originalHandle, fixture.Connection.Handle);
        Assert.Equal(ConnectionState.Open, fixture.Connection.State);
        fixture.Loan.RevalidateAtEffect();
        if (encrypted)
        {
            var withoutKey = new SqliteConnectionStringBuilder(restored.Connection.ConnectionString) { Password = string.Empty };
            await using var unreadable = SqlCipherTestRuntime.CreateConnection(withoutKey.ToString());
            await unreadable.OpenAsync();
            await Assert.ThrowsAsync<SqliteException>(() => BackupConversionScalarAsync(unreadable,
                "SELECT count(*) FROM sqlite_schema;"));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Backup_conversion_refuses_caller_transaction_without_committing_or_rolling_it_back(bool tracked)
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.Loan.OpenAndVerifyAsync(fixture.Requests.CaptureRequest(fixture.Admission), CancellationToken.None);
        var originalHandle = fixture.Connection.Handle;
        await using var container = new MemoryStream();
        var service = new BackupService(fixture.Context, TimeProvider.System, request: fixture.Loan);
        if (tracked)
        {
            await using var transaction = await fixture.Context.Database.BeginTransactionAsync();
            fixture.Context.Users.Add(new User { Id = Guid.NewGuid(), DisplayName = "Uncommitted caller row" });
            await fixture.Context.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExportAsync(container, "synthetic-recovery-password"));
            Assert.Same(transaction, fixture.Context.Database.CurrentTransaction);
            Assert.Equal(1, await fixture.Context.Users.CountAsync());
            Assert.Equal(0, SQLitePCL.raw.sqlite3_get_autocommit(originalHandle!));
            await transaction.RollbackAsync();
            fixture.Context.ChangeTracker.Clear();
        }
        else
        {
            await BackupConversionScalarAsync(fixture.Connection, "BEGIN;");
            try
            {
                await BackupConversionScalarAsync(fixture.Connection,
                    "INSERT INTO RecoveryDocumentIdentities VALUES('Account','',$id);",
                    ("$id", Guid.NewGuid().ToString("N")));
                await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExportAsync(container, "synthetic-recovery-password"));
                Assert.Equal(0, SQLitePCL.raw.sqlite3_get_autocommit(originalHandle!));
                Assert.Equal(1L, Convert.ToInt64(await BackupConversionScalarAsync(fixture.Connection,
                    "SELECT count(*) FROM RecoveryDocumentIdentities;")));
            }
            finally { await BackupConversionScalarAsync(fixture.Connection, "ROLLBACK;"); }
        }
        Assert.Equal(0, container.Length);
        Assert.Same(originalHandle, fixture.Connection.Handle);
        Assert.Equal(ConnectionState.Open, fixture.Connection.State);
        Assert.Equal(0, await fixture.Context.Users.CountAsync());
        Assert.Equal(0L, Convert.ToInt64(await BackupConversionScalarAsync(fixture.Connection,
            "SELECT count(*) FROM RecoveryDocumentIdentities;")));
        Assert.Equal(0L, Convert.ToInt64(await BackupConversionScalarAsync(fixture.Connection,
            "SELECT count(*) FROM pragma_database_list WHERE name NOT IN ('main','temp');")));
        fixture.Loan.RevalidateAtEffect();
    }

    [Fact]
    public async Task Backup_conversion_export_failure_rolls_back_and_detaches_without_retiring_original_source()
    {
        await using var fixture = await Fixture.CreateAsync(memory: true);
        await fixture.Loan.OpenAndVerifyAsync(fixture.Requests.CaptureRequest(fixture.Admission), CancellationToken.None);
        var originalHandle = fixture.Connection.Handle;
        // Inject a SQL execution fault on this fixture's actual connection after ATTACH;
        // successful conversion and encryption are exercised separately above.
        fixture.Connection.CreateFunction<string, string, long>("sqlcipher_export",
            (_, _) => throw new IOException("synthetic SQL export failure"));
        var service = new BackupService(fixture.Context, TimeProvider.System, request: fixture.Loan);
        await using var container = new MemoryStream();

        var failure = await Assert.ThrowsAsync<SqliteException>(() => service.ExportAsync(container, "synthetic-recovery-password"));

        Assert.Contains("synthetic SQL export failure", failure.Message);
        Assert.Equal(0, container.Length);
        Assert.Same(originalHandle, fixture.Connection.Handle);
        Assert.Equal(ConnectionState.Open, fixture.Connection.State);
        Assert.Null(fixture.Context.Database.CurrentTransaction);
        Assert.Equal(1, SQLitePCL.raw.sqlite3_get_autocommit(originalHandle!));
        Assert.Equal(0L, Convert.ToInt64(await BackupConversionScalarAsync(fixture.Connection,
            "SELECT count(*) FROM pragma_database_list WHERE name NOT IN ('main','temp');")));
        fixture.Loan.RevalidateAtEffect();
    }

    private static async Task<object?> BackupConversionScalarAsync(SqliteConnection connection, string sql,
        params (string Name, object Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var parameter in parameters)
            command.Parameters.AddWithValue(parameter.Name, parameter.Value);
        return await command.ExecuteScalarAsync();
    }
}
