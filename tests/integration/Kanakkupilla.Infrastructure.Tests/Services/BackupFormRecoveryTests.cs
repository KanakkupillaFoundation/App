using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed partial class BackupServicePortableTests
{
    [Fact]
    public async Task Encrypted_whole_backup_restores_drafts_and_used_ids_while_local_erase_removes_both_and_financial_json_omits_them()
    {
        var active = Guid.NewGuid().ToString("N");
        var retired = Guid.NewGuid().ToString("N");
        var earlier = Guid.NewGuid().ToString("N");
        var raw = Encoding.UTF8.GetBytes("{\"opaqueRaw\":\"  unfinished private recovery marker  \"}");
        await _context.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO RecoveryDocumentIdentities VALUES ('Account','',{active});");
        await _context.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO RecoveryDocumentIdentities VALUES ('Goal','',{retired});");
        await _context.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO RecoveryDocumentIdentities VALUES ('Goal','',{earlier});");
        await _context.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO RecoveryDocuments VALUES ('Account','',1,{active},1,1,{raw});");
        await _context.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO RecoveryDocuments VALUES ('Goal','',1,{retired},4,2,NULL);");
        await using (var personal = new MemoryStream())
        {
            await CreatePersonalDataExportService().ExportJsonAsync(personal);
            using var json = JsonDocument.Parse(personal.ToArray());
            Assert.False(json.RootElement.GetProperty("data").TryGetProperty("recoveryDocuments", out _));
            Assert.False(json.RootElement.GetProperty("data").TryGetProperty("recoveryDocumentIdentities", out _));
            Assert.DoesNotContain("private recovery marker", Encoding.UTF8.GetString(personal.ToArray()));
        }
        await using var backup = await ExportAsync();
        await CreateService().DeleteLocalDataAsync();
        var erased = await ReadTechnicalRecoveryAsync();
        Assert.Empty(erased.Rows); Assert.Equal(0, erased.IdentityCount);
        backup.Position = 0;
        await CreateService().ImportAsync(backup, RecoveryPassword);
        var restored = await ReadTechnicalRecoveryAsync();
        Assert.Equal(3, restored.IdentityCount);
        var storedActive = Assert.Single(restored.Rows, row => row.Kind == "Account");
        Assert.Equal(active, storedActive.Identity); Assert.Equal(raw, storedActive.Payload);
        var storedRetired = Assert.Single(restored.Rows, row => row.Kind == "Goal");
        Assert.Equal(retired, storedRetired.Identity); Assert.Equal(4L, storedRetired.Revision);
        Assert.Null(storedRetired.Payload);
        // Whole encrypted backups intentionally retain then-current drafts. Restore does not Resume or apply any editor.
        // Logical erasure here makes no forensic claim about old encrypted backups or SQLite/WAL pages.
    }

    private async Task<(List<TechnicalRecoveryRow> Rows, long IdentityCount)> ReadTechnicalRecoveryAsync()
    {
        await _context.Database.OpenConnectionAsync();
        try
        {
            var connection = (SqliteConnection)_context.Database.GetDbConnection();
            var rows = new List<TechnicalRecoveryRow>();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT Kind,RecordIdentity,Revision,Payload FROM RecoveryDocuments ORDER BY Kind;";
                using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync()) rows.Add(new(reader.GetString(0), reader.GetString(1), reader.GetInt64(2),
                    reader.IsDBNull(3) ? null : reader.GetFieldValue<byte[]>(3)));
            }
            using var count = connection.CreateCommand();
            count.CommandText = "SELECT COUNT(*) FROM RecoveryDocumentIdentities;";
            return (rows, (long)(await count.ExecuteScalarAsync())!);
        }
        finally { await _context.Database.CloseConnectionAsync(); }
    }
    private sealed record TechnicalRecoveryRow(string Kind, string Identity, long Revision, byte[]? Payload);
}
