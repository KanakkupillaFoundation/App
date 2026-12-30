using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class BalanceSheetMigrationTests
{
    [Fact]
    public async Task LatestMigration_EnforcesAppendOnlyValuationHistory()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var context = new KanakkupillaDbContext(options);
        await context.Database.MigrateAsync();

        var userId = Guid.NewGuid();
        var asset = Asset.Create(userId, "Home", AssetCategory.RealEstate, null, DateTime.UtcNow);
        var valuation = AssetValuationSnapshot.Create(
            asset.Id,
            1_000_000m,
            Currency.INR,
            new DateOnly(2026, 7, 18),
            AssetValuationMethod.ProfessionalAppraisal,
            "Valuer report",
            ValuationConfidence.High,
            null,
            null,
            DateTime.UtcNow);
        context.Users.Add(new User { Id = userId, DisplayName = "Migration" });
        context.Assets.Add(asset);
        context.AssetValuationSnapshots.Add(valuation);
        await context.SaveChangesAsync();

        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlRawAsync(
            "UPDATE AssetValuationSnapshots SET Amount = 1 WHERE Id = {0}",
            valuation.Id));
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlRawAsync(
            "DELETE FROM AssetValuationSnapshots WHERE Id = {0}",
            valuation.Id));

        context.ChangeTracker.Clear();
        var persisted = await context.AssetValuationSnapshots.AsNoTracking().SingleAsync();
        Assert.Equal(1_000_000m, persisted.Amount);
    }
}
