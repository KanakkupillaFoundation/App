using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class BudgetMigrationTests
{
    private const string PreviousMigration = "20260719232939_AddStatementImportReconciliation";

    [Fact]
    public async Task Migration_NormalizesLegacyBudgetsBackfillsHistoryAndEnforcesImmutability()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var context = new KanakkupillaDbContext(options);
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration);

        var userId = Guid.NewGuid();
        var olderBudgetId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var newerBudgetId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var olderCreatedAt = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        var newerCreatedAt = olderCreatedAt.AddDays(1);
        await context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Users" (
                "Id", "DisplayName", "PreferredCurrency", "PreferredLanguage",
                "ThemePreference", "HasCompletedSetup", "IsPinEnabled",
                "IsBiometricEnabled", "FontScale", "BottomNavigationLayout",
                "FailedPinAttempts", "CreatedAtUtc")
            VALUES (
                {userId}, {"Budget migration"}, {"INR"}, {"en"}, {"System"},
                {false}, {false}, {false}, {1.0}, {string.Empty}, {0}, {olderCreatedAt})
            """);
        await InsertLegacyBudgetAsync(
            context,
            olderBudgetId,
            userId,
            " FOOD ",
            1_000m,
            olderCreatedAt);
        await InsertLegacyBudgetAsync(
            context,
            newerBudgetId,
            userId,
            "food",
            2_000m,
            newerCreatedAt);

        await migrator.MigrateAsync();
        context.ChangeTracker.Clear();

        var budgets = await context.Budgets.AsNoTracking().OrderBy(item => item.Id).ToListAsync();
        var revisions = await context.BudgetRevisions.AsNoTracking()
            .OrderBy(item => item.BudgetId)
            .ToListAsync();
        Assert.Equal(2, budgets.Count);
        Assert.All(budgets, budget => Assert.Equal("food", budget.Category));
        Assert.False(budgets.Single(item => item.Id == olderBudgetId).IsActive);
        Assert.True(budgets.Single(item => item.Id == newerBudgetId).IsActive);
        Assert.Equal(2, revisions.Count);
        Assert.All(revisions, revision => Assert.Equal(BudgetRevisionKind.MigratedSnapshot, revision.RevisionKind));
        Assert.All(revisions, revision => Assert.Equal(1, revision.Sequence));
        var triggerNames = await context.Database.SqlQueryRaw<string>("""
            SELECT "name" AS "Value"
            FROM "sqlite_master"
            WHERE "type" = 'trigger'
              AND "name" LIKE 'TRG_Budget%'
            """).ToListAsync();
        Assert.Contains("TRG_Budgets_Immutable_Identity_Update", triggerNames);
        Assert.Contains("TRG_BudgetRevisions_Immutable_Update", triggerNames);
        Assert.Contains("TRG_BudgetRevisions_Immutable_Delete", triggerNames);

        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlRawAsync(
            "UPDATE BudgetRevisions SET LimitAmount = 1 WHERE BudgetId = {0}",
            newerBudgetId));
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlRawAsync(
            "DELETE FROM BudgetRevisions WHERE BudgetId = {0}",
            newerBudgetId));
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "Budgets" SET "Category" = 'rent' WHERE "Id" = {newerBudgetId}
            """));
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Budgets" (
                "Id", "UserId", "Category", "LimitAmount", "Currency", "Frequency",
                "StartDate", "IsActive", "CreatedAtUtc")
            VALUES (
                {Guid.NewGuid()}, {userId}, {"food"}, {3_000m}, {"INR"}, {"Monthly"},
                {new DateOnly(2026, 7, 1)}, {true}, {newerCreatedAt})
            """));

        var phaseOneRepo = new PhaseOneRepository(context, TimeProvider.System);
        var service = new BudgetService(
            new BudgetRepository(context, TimeProvider.System),
            new BudgetRevisionRepository(context),
            new TransactionRepository(context, TimeProvider.System),
            phaseOneRepo,
            phaseOneRepo,
            new CurrentUserProvider(new UserRepository(context, TimeProvider.System)),
            new EfUnitOfWork(context),
            TimeProvider.System);
        await service.UpdateAsync(newerBudgetId, 2_500m, Frequency.Weekly);

        var updatedHistory = await service.GetHistoryAsync(newerBudgetId);
        Assert.Equal([1, 2], updatedHistory.Select(item => item.Sequence));
        Assert.Equal(BudgetRevisionKind.Updated, updatedHistory[^1].RevisionKind);
        await DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None);

        var revisionCountBeforeRoundTrip = await context.BudgetRevisions.CountAsync();
        await migrator.MigrateAsync("20260720014250_AddBudgetPolicyHistory");
        await migrator.MigrateAsync();
        Assert.Equal(revisionCountBeforeRoundTrip, await context.BudgetRevisions.CountAsync());
    }

    private static Task InsertLegacyBudgetAsync(
        KanakkupillaDbContext context,
        Guid id,
        Guid userId,
        string category,
        decimal limit,
        DateTime createdAt)
        => context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Budgets" (
                "Id", "UserId", "Category", "LimitAmount", "Currency", "Frequency",
                "StartDate", "EndDate", "IsActive", "CreatedAtUtc", "LastModifiedAtUtc")
            VALUES (
                {id}, {userId}, {category}, {limit}, {"INR"}, {"Monthly"},
                {new DateOnly(2026, 7, 1)}, {null}, {true}, {createdAt}, {null})
            """);
}
