using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class QuickStartMigrationTests
{
    private const string PreviousMigration = "20260720024841_EnforceGoalProgressTriggers";

    [Fact]
    public async Task Migration_PreservesCompletedUsersAndStartsPartialUsersAtCurrencyDecision()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var context = new KanakkupillaDbContext(options);
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration);

        var completedUserId = Guid.NewGuid();
        var partialUserId = Guid.NewGuid();
        var recordedAt = new DateTime(2026, 7, 20, 8, 0, 0, DateTimeKind.Utc);
        await InsertUserAsync(context, completedUserId, true, recordedAt);
        await InsertUserAsync(context, partialUserId, false, recordedAt);
        await InsertSetupProgressAsync(
            context,
            completedUserId,
            "Completed",
            (int)SetupStepFlags.All,
            recordedAt);
        await InsertSetupProgressAsync(
            context,
            partialUserId,
            "InProgress",
            (int)SetupStepFlags.Profile,
            recordedAt);

        await migrator.MigrateAsync();
        context.ChangeTracker.Clear();

        Assert.All(
            await context.Users.AsNoTracking().ToArrayAsync(),
            user => Assert.False(user.AreAmountsHidden));

        var completed = await context.SetupProgress.AsNoTracking()
            .SingleAsync(item => item.UserId == completedUserId);
        Assert.Equal(2, completed.SchemaVersion);
        Assert.Equal(SetupState.Completed, completed.QuickStartState);
        Assert.Equal(QuickStartStepFlags.All, completed.QuickStartCompletedSteps);
        Assert.Equal(QuickStartMethod.ExistingLocalData, completed.QuickStartMethod);
        Assert.NotNull(completed.QuickStartStartedAtUtc);
        Assert.NotNull(completed.QuickStartCompletedAtUtc);

        var partial = await context.SetupProgress.AsNoTracking()
            .SingleAsync(item => item.UserId == partialUserId);
        Assert.Equal(2, partial.SchemaVersion);
        Assert.Equal(SetupState.NotStarted, partial.QuickStartState);
        Assert.Equal(QuickStartStepFlags.None, partial.QuickStartCompletedSteps);
        Assert.Equal(QuickStartMethod.NotSelected, partial.QuickStartMethod);
        Assert.Null(partial.QuickStartCompletedAtUtc);
    }

    private static Task InsertUserAsync(
        KanakkupillaDbContext context,
        Guid userId,
        bool completed,
        DateTime recordedAt)
        => context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Users" (
                "Id", "DisplayName", "PreferredCurrency", "PreferredLanguage",
                "ThemePreference", "HasCompletedSetup", "IsPinEnabled",
                "IsBiometricEnabled", "AreLocalNotificationsEnabled", "FontScale",
                "BottomNavigationLayout", "FailedPinAttempts", "CreatedAtUtc")
            VALUES (
                {userId}, {"Migration user"}, {"INR"}, {"en"}, {"System"},
                {completed}, {false}, {false}, {false}, {1.0}, {string.Empty}, {0}, {recordedAt})
            """);

    private static Task InsertSetupProgressAsync(
        KanakkupillaDbContext context,
        Guid userId,
        string state,
        int completedSteps,
        DateTime recordedAt)
        => context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "SetupProgress" (
                "UserId", "SchemaVersion", "State", "CompletedSteps", "SkippedSteps",
                "IncomeSourceId", "AccountId", "RecurringExpenseId", "LoanEmiId",
                "SubscriptionId", "GoalId", "StartedAtUtc", "CompletedAtUtc",
                "LastModifiedAtUtc")
            VALUES (
                {userId}, {1}, {state}, {completedSteps}, {0},
                {Guid.NewGuid()}, {Guid.NewGuid()}, {Guid.NewGuid()}, {Guid.NewGuid()},
                {Guid.NewGuid()}, {Guid.NewGuid()}, {recordedAt},
                {(state == "Completed" ? recordedAt : (DateTime?)null)}, {recordedAt})
            """);
}
