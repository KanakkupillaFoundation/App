using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class IncomeEvidencePersistenceTests
{
    private const string PreviousMigration = "20260719001327_AddLocalNotificationPreference";

    [Theory]
    [InlineData(80000d, 75000d, null)]
    [InlineData(80000d, null, 10000d)]
    [InlineData(80000d, 85000d, 10000d)]
    public async Task LatestSchema_RejectsInconsistentIncomeEvidence(
        double netAmount,
        double? grossAmount,
        double? taxWithheldAmount)
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var context = new KanakkupillaDbContext(options);
        await context.Database.EnsureCreatedAsync();
        var (userId, accountId) = await AddProfileAndAccountAsync(context);

        context.IncomeSources.Add(new IncomeSource
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            CreditAccountId = accountId,
            Name = "Invalid income evidence",
            Amount = (decimal)netAmount,
            GrossAmount = (decimal?)grossAmount,
            TaxWithheldAmount = (decimal?)taxWithheldAmount,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        Assert.Equal(0, await context.IncomeSources.CountAsync());
    }

    [Fact]
    public async Task Migration_PreservesLegacyNetAmountAndAddsNullableEvidence()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var context = new KanakkupillaDbContext(options);
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration);
        var (userId, accountId) = await AddProfileAndAccountAsync(context);
        var incomeId = Guid.NewGuid();

        await context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "IncomeSources" (
                "Id", "UserId", "CreditAccountId", "Name", "Amount", "Currency",
                "Frequency", "EveryNMonths", "IsActive", "CreatedAtUtc")
            VALUES (
                {incomeId}, {userId}, {accountId}, {"Legacy salary"}, {80_000m}, {"INR"},
                {"Monthly"}, {1}, {true}, {DateTime.UtcNow})
            """);

        await migrator.MigrateAsync();
        context.ChangeTracker.Clear();

        var migrated = await context.IncomeSources.SingleAsync(source => source.Id == incomeId);
        Assert.Equal(80_000m, migrated.Amount);
        Assert.Null(migrated.GrossAmount);
        Assert.Null(migrated.TaxWithheldAmount);

        migrated.GrossAmount = 100_000m;
        migrated.TaxWithheldAmount = 15_000m;
        await context.SaveChangesAsync();

        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"IncomeSources\" SET \"GrossAmount\" = {70_000m} WHERE \"Id\" = {incomeId}"));
    }

    [Fact]
    public async Task RestoreInvariant_RejectsInconsistentIncomeEvidence()
    {
        await using var context = TestDbContextFactory.Create();
        context.IncomeSources.Add(new IncomeSource
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            Name = "Corrupt restored income",
            Amount = 80_000m,
            GrossAmount = 75_000m,
        });
        await context.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None));

        Assert.Contains("net, gross, or tax-withheld", error.Message, StringComparison.Ordinal);
    }

    private static async Task<(Guid UserId, Guid AccountId)> AddProfileAndAccountAsync(
        KanakkupillaDbContext context)
    {
        var userId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        context.Users.Add(new User { Id = userId, DisplayName = "Income migration" });
        await context.SaveChangesAsync();
        await LegacyMigrationSeeder.InsertAccountAsync(
            context,
            userId,
            accountId,
            "Salary account");
        return (userId, accountId);
    }
}
