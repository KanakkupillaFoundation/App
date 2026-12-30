using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class RecurringOccurrenceSkipPersistenceTests
{
    private const string ContributionMigration = "20260719173039_AddRecurringContributions";

    [Fact]
    public async Task Migration_PreservesContributionBoundaryAndAddsSkipTable()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var context = new KanakkupillaDbContext(options);
        var migrator = context.GetService<IMigrator>();

        await migrator.MigrateAsync(ContributionMigration);
        Assert.Contains("RecurringContributions", await GetTableNamesAsync(context));
        Assert.DoesNotContain("RecurringOccurrenceSkips", await GetTableNamesAsync(context));

        await migrator.MigrateAsync();

        Assert.Contains("RecurringOccurrenceSkips", await GetTableNamesAsync(context));
        var applied = await context.Database.GetAppliedMigrationsAsync();
        Assert.Contains(ContributionMigration, applied);
        Assert.Contains(applied, migration => migration.EndsWith("_AddRecurringOccurrenceSkips", StringComparison.Ordinal));
    }

    [Fact]
    public async Task LatestSchema_EnforcesShapeUniquenessAndScheduleHistoryRestriction()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var context = new KanakkupillaDbContext(options);
        await context.Database.EnsureCreatedAsync();

        var userId = Guid.NewGuid();
        var loanId = Guid.NewGuid();
        var occurrenceDate = new DateOnly(2026, 8, 5);
        context.Users.Add(new User { Id = userId, DisplayName = "Skip constraints" });
        context.LoanEmis.Add(new LoanEmi
        {
            Id = loanId,
            UserId = userId,
            Name = "Home loan",
            OutstandingAmount = 1000m,
            EmiAmount = 100m,
            RemainingMonths = 10,
            DueDayOfMonth = 5,
            StartDate = new DateOnly(2026, 1, 5),
        });
        context.RecurringOccurrenceSkips.Add(new RecurringOccurrenceSkip
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            LoanEmiId = loanId,
            OccurrenceDate = occurrenceDate,
            Reason = "Payment holiday",
        });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "RecurringOccurrenceSkips"
                ("Id", "UserId", "OccurrenceDate", "Reason", "SkippedAtUtc", "LoanEmiId")
            VALUES
                ({Guid.NewGuid()}, {userId}, {occurrenceDate}, {"Duplicate"}, {DateTime.UtcNow}, {loanId});
            """));
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "RecurringOccurrenceSkips"
                ("Id", "UserId", "OccurrenceDate", "Reason", "SkippedAtUtc")
            VALUES
                ({Guid.NewGuid()}, {userId}, {occurrenceDate.AddMonths(1)}, {"No schedule"}, {DateTime.UtcNow});
            """));
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM \"LoanEmis\" WHERE \"Id\" = {loanId}"));
    }

    [Fact]
    public async Task RestoreInvariant_RejectsOffCadenceSkipEvenWhenForeignKeysAreValid()
    {
        await using var context = TestDbContextFactory.Create();
        var userId = Guid.NewGuid();
        var loanId = Guid.NewGuid();
        context.Users.Add(new User { Id = userId, DisplayName = "Skip invariant" });
        context.LoanEmis.Add(new LoanEmi
        {
            Id = loanId,
            UserId = userId,
            Name = "Loan",
            OutstandingAmount = 1000m,
            EmiAmount = 100m,
            RemainingMonths = 10,
            DueDayOfMonth = 5,
            StartDate = new DateOnly(2026, 1, 5),
        });
        context.RecurringOccurrenceSkips.Add(new RecurringOccurrenceSkip
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            LoanEmiId = loanId,
            OccurrenceDate = new DateOnly(2026, 8, 6),
            Reason = "Off cadence",
        });
        await context.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None));

        Assert.Contains("anchored schedule cadence", exception.Message, StringComparison.Ordinal);
    }

    private static async Task<IReadOnlyList<string>> GetTableNamesAsync(KanakkupillaDbContext context)
    {
        var names = new List<string>();
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name;";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            names.Add(reader.GetString(0));
        return names;
    }
}
