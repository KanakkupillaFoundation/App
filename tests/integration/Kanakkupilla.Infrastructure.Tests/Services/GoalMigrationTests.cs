using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class GoalMigrationTests
{
    private const string PreviousMigration = "20260720014733_EnforceBudgetHistoryTriggers";

    [Fact]
    public async Task Migration_BackfillsManualProgressAndHistoryAndEnforcesTriggers()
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
        var goalId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var createdAt = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        await context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Users" (
                "Id", "DisplayName", "PreferredCurrency", "PreferredLanguage",
                "ThemePreference", "HasCompletedSetup", "IsPinEnabled",
                "IsBiometricEnabled", "FontScale", "BottomNavigationLayout",
                "FailedPinAttempts", "CreatedAtUtc")
            VALUES (
                {userId}, {"Goal migration"}, {"INR"}, {"en"}, {"System"},
                {false}, {false}, {false}, {1.0}, {string.Empty}, {0}, {createdAt})
            """);
        await context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Goals" (
                "Id", "UserId", "Name", "TargetAmount", "SavedAmount", "Currency",
                "TargetDate", "IconKey", "IsCompleted", "IsArchived",
                "CreatedAtUtc", "LastModifiedAtUtc")
            VALUES (
                {goalId}, {userId}, {" Legacy reserve "}, {100_000m}, {25_000m}, {"INR"},
                {new DateOnly(2027, 6, 1)}, {null}, {false}, {false}, {createdAt}, {null})
            """);

        await migrator.MigrateAsync();
        context.ChangeTracker.Clear();

        var goal = await context.Goals.AsNoTracking().SingleAsync();
        Assert.Equal("Legacy reserve", goal.Name);
        Assert.Equal(new DateOnly(2026, 6, 1), goal.StartDate);
        Assert.Equal(25_000m, goal.ManualSavedAmount);
        Assert.Equal(25_000m, goal.SavedAmount);
        var migratedRevision = Assert.Single(await context.GoalRevisions.AsNoTracking().ToListAsync());
        Assert.Equal(GoalRevisionKind.MigratedSnapshot, migratedRevision.RevisionKind);
        Assert.Equal(1, migratedRevision.Sequence);

        var triggerNames = await context.Database.SqlQueryRaw<string>("""
            SELECT "name" AS "Value"
            FROM "sqlite_master"
            WHERE "type" = 'trigger'
              AND ("name" LIKE 'TRG_Goal%' OR "name" LIKE 'TRG_RecurringContributions%')
            """).ToListAsync();
        Assert.Contains("TRG_Goals_Immutable_Identity_Update", triggerNames);
        Assert.Contains("TRG_Goals_Validate_Progress_Update", triggerNames);
        Assert.Contains("TRG_GoalRevisions_Immutable_Update", triggerNames);
        Assert.Contains("TRG_GoalRevisions_Immutable_Delete", triggerNames);
        Assert.Contains("TRG_RecurringContributions_Immutable_Update", triggerNames);
        Assert.Contains("TRG_RecurringContributions_Immutable_Delete", triggerNames);

        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "Goals" SET "Currency" = 'USD' WHERE "Id" = {goalId}
            """));
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "Goals" SET "Name" = 'Renamed reserve' WHERE "Id" = {goalId}
            """));
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "Goals" SET "ManualSavedAmount" = 1 WHERE "Id" = {goalId}
            """));
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "Goals" SET "IconKey" = 'IconTravel' WHERE "Id" = {goalId}
            """));
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "Goals" SET "SavedAmount" = 30_000 WHERE "Id" = {goalId}
            """));
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "GoalRevisions" SET "TargetAmount" = 1 WHERE "GoalId" = {goalId}
            """));
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM "GoalRevisions" WHERE "GoalId" = {goalId}
            """));

        var clock = TimeProvider.System;
        var phaseOneRepository = new PhaseOneRepository(context, clock);
        var service = new GoalService(
            new GoalRepository(context, clock),
            new GoalRevisionRepository(context),
            new RecurringContributionRepository(context),
            phaseOneRepository,
            new CurrentUserProvider(new UserRepository(context, clock)),
            new EfUnitOfWork(context),
            clock);
        await service.UpdateAsync(
            goalId,
            "Legacy reserve",
            120_000m,
            new DateOnly(2028, 6, 1),
            manualSavedAmount: 25_000m);

        var updatedHistory = await service.GetHistoryAsync(goalId);
        Assert.Equal([1, 2], updatedHistory.Select(item => item.Sequence));
        Assert.Equal(GoalRevisionKind.Updated, updatedHistory[^1].RevisionKind);

        var sourceAccountId = Guid.NewGuid();
        var destinationAccountId = Guid.NewGuid();
        var savingId = Guid.NewGuid();
        context.Accounts.AddRange(
            new Account
            {
                Id = sourceAccountId,
                UserId = userId,
                Name = "Goal source",
                AccountType = AccountType.Savings,
                Currency = Currency.INR,
            },
            new Account
            {
                Id = destinationAccountId,
                UserId = userId,
                Name = "Goal reserve",
                AccountType = AccountType.Savings,
                Currency = Currency.INR,
            });
        context.RecurringSavings.Add(new RecurringSaving
        {
            Id = savingId,
            UserId = userId,
            SourceAccountId = sourceAccountId,
            BankAccountId = destinationAccountId,
            Name = "Monthly reserve",
            InstrumentType = SavingInstrumentType.SavingsAccount,
            GoalId = goalId,
            Amount = 500m,
            Currency = Currency.INR,
            EveryNMonths = 1,
            StartDate = new DateOnly(2026, 7, 19),
            CreatedAtUtc = new DateTime(2026, 7, 19, 6, 0, 0, DateTimeKind.Utc),
        });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var fixedClock = new FixedTimeProvider(
            new DateTimeOffset(2026, 7, 19, 12, 0, 0, TimeSpan.Zero));
        var contributionRepository = new RecurringContributionRepository(context);
        var contributionService = new RecurringContributionService(
            new CurrentUserProvider(new UserRepository(context, fixedClock)),
            phaseOneRepository,
            phaseOneRepository,
            contributionRepository,
            new TransactionRepository(context, fixedClock),
            new AccountRepository(context, fixedClock),
            new GoalRepository(context, fixedClock),
            phaseOneRepository,
            new EfUnitOfWork(context),
            fixedClock,
            new RecurringOccurrenceSkipRepository(context));
        var contributionId = await contributionService.RecordSavingAsync(
            savingId,
            new DateOnly(2026, 7, 19));

        var progress = await service.GetProgressByIdAsync(goalId);
        Assert.NotNull(progress);
        Assert.Equal(25_500m, progress.SavedAmount);
        Assert.Equal(25_000m, progress.ManualSavedAmount);
        Assert.Equal(500m, progress.RecordedContributionAmount);
        Assert.Equal(1, progress.ContributionCount);
        Assert.Single(await service.GetContributionHistoryAsync(goalId));
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "RecurringContributions" SET "GoalAmount" = 1 WHERE "Id" = {contributionId}
            """));
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM "RecurringContributions" WHERE "Id" = {contributionId}
            """));
        await DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None);

        await migrator.MigrateAsync(PreviousMigration);
        await migrator.MigrateAsync();
        Assert.Single(await context.GoalRevisions.AsNoTracking().ToListAsync());
        await DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
