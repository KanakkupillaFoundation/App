using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class SubscriptionLifecyclePersistenceTests
{
    private const string PreviousMigration = "20260719182047_AddRecurringOccurrenceSkips";

    [Fact]
    public async Task Migration_BackfillsLegacyPriceAndCreationEvidenceWithoutChangingRenewalBehavior()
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
        var subscriptionId = Guid.NewGuid();
        var createdAt = new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc);
        await context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Users"
                ("Id", "DisplayName", "PreferredCurrency", "PreferredLanguage", "ThemePreference",
                 "HasCompletedSetup", "IsPinEnabled", "FailedPinAttempts", "IsBiometricEnabled",
                 "AreLocalNotificationsEnabled", "FontScale", "BottomNavigationLayout", "CreatedAtUtc")
            VALUES
                ({userId}, {"Legacy"}, {"INR"}, {"en"}, {"System"}, 1, 0, 0, 0, 0, 1.0, {string.Empty}, {createdAt});

            INSERT INTO "Subscriptions"
                ("Id", "UserId", "DebitAccountId", "Name", "Category", "Amount", "Currency",
                 "BillingFrequency", "EveryNMonths", "NextBillingDate", "StartDate", "EndDate",
                 "IsEssential", "IsActive", "IsArchived", "CreatedAtUtc", "LastModifiedAtUtc")
            VALUES
                ({subscriptionId}, {userId}, NULL, {"Legacy plan"}, {"media"}, 499, {"INR"},
                 {"Monthly"}, 1, {new DateOnly(2026, 8, 1)}, {new DateOnly(2026, 6, 1)}, NULL,
                 0, 1, 0, {createdAt}, NULL);
            """);

        await migrator.MigrateAsync();

        var subscription = await context.Subscriptions.AsNoTracking().SingleAsync();
        var price = await context.SubscriptionPriceChanges.AsNoTracking().SingleAsync();
        var lifecycle = await context.SubscriptionLifecycleEvents.AsNoTracking().SingleAsync();
        Assert.True(subscription.IsAutoRenewing);
        Assert.True(price.IsInitial);
        Assert.Equal(499m, price.NewAmount);
        Assert.Equal(new DateOnly(2026, 6, 1), price.EffectiveDate);
        Assert.Equal(SubscriptionLifecycleEventType.Created, lifecycle.EventType);
        await DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None);
    }

    [Fact]
    public async Task LatestSchema_EnforcesInitialPriceAndCancellationShapeAndCascadesStructuralHistory()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var context = new KanakkupillaDbContext(options);
        await context.Database.EnsureCreatedAsync();

        var userId = Guid.NewGuid();
        var subscriptionId = Guid.NewGuid();
        context.Users.Add(new User { Id = userId, DisplayName = "Constraints" });
        context.Subscriptions.Add(new Subscription
        {
            Id = subscriptionId,
            UserId = userId,
            Name = "Plan",
            Category = "software",
            Amount = 499m,
            NextBillingDate = new DateOnly(2026, 8, 1),
        });
        context.SubscriptionPriceChanges.Add(new SubscriptionPriceChange
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            SubscriptionId = subscriptionId,
            NewAmount = 499m,
            NewCurrency = Currency.INR,
            EffectiveDate = new DateOnly(2026, 7, 1),
            Reason = "Initial recorded subscription price.",
            IsInitial = true,
        });
        context.SubscriptionLifecycleEvents.Add(new SubscriptionLifecycleEvent
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            SubscriptionId = subscriptionId,
            EventType = SubscriptionLifecycleEventType.Created,
            EffectiveDate = new DateOnly(2026, 7, 1),
            Note = "Subscription created.",
        });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "SubscriptionPriceChanges"
                ("Id", "UserId", "SubscriptionId", "NewAmount", "NewCurrency", "EffectiveDate",
                 "Reason", "IsInitial", "RecordedAtUtc")
            VALUES
                ({Guid.NewGuid()}, {userId}, {subscriptionId}, 499, {"INR"},
                 {new DateOnly(2026, 7, 1)}, {"Duplicate initial"}, 1, {DateTime.UtcNow});
            """));
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "Subscriptions"
            SET "CancellationEffectiveDate" = {new DateOnly(2026, 8, 1)}
            WHERE "Id" = {subscriptionId};
            """));

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM \"Subscriptions\" WHERE \"Id\" = {subscriptionId}");
        Assert.Equal(0, await context.SubscriptionPriceChanges.CountAsync());
        Assert.Equal(0, await context.SubscriptionLifecycleEvents.CountAsync());
    }

    [Fact]
    public async Task RestoreInvariant_RejectsCurrentPriceThatDoesNotMatchLatestHistory()
    {
        await using var context = TestDbContextFactory.Create();
        var userId = Guid.NewGuid();
        var subscriptionId = Guid.NewGuid();
        context.Users.Add(new User { Id = userId, DisplayName = "Restore" });
        context.Subscriptions.Add(new Subscription
        {
            Id = subscriptionId,
            UserId = userId,
            Name = "Plan",
            Category = "software",
            Amount = 799m,
            NextBillingDate = new DateOnly(2026, 8, 1),
        });
        context.SubscriptionPriceChanges.Add(new SubscriptionPriceChange
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            SubscriptionId = subscriptionId,
            NewAmount = 499m,
            NewCurrency = Currency.INR,
            EffectiveDate = new DateOnly(2026, 7, 1),
            Reason = "Initial recorded subscription price.",
            IsInitial = true,
        });
        context.SubscriptionLifecycleEvents.Add(new SubscriptionLifecycleEvent
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            SubscriptionId = subscriptionId,
            EventType = SubscriptionLifecycleEventType.Created,
            EffectiveDate = new DateOnly(2026, 7, 1),
            Note = "Subscription created.",
        });
        await context.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None));

        Assert.Contains("current price", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PriceHistoryFailure_RollsBackSubscriptionUpdateInRealSqliteTransaction()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var context = new KanakkupillaDbContext(options);
        await context.Database.EnsureCreatedAsync();

        var time = new FixedTimeProvider(new DateTimeOffset(2026, 7, 19, 10, 0, 0, TimeSpan.Zero));
        var userId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var subscriptionId = Guid.NewGuid();
        context.Users.Add(new User { Id = userId, DisplayName = "Rollback" });
        context.Accounts.Add(new Account
        {
            Id = accountId,
            UserId = userId,
            Name = "Debit account",
            AccountType = AccountType.Savings,
        });
        context.Subscriptions.Add(new Subscription
        {
            Id = subscriptionId,
            UserId = userId,
            DebitAccountId = accountId,
            Name = "Plan",
            Category = "software",
            Amount = 499m,
            NextBillingDate = new DateOnly(2026, 8, 1),
            StartDate = new DateOnly(2026, 7, 1),
            CreatedAtUtc = time.GetUtcNow().UtcDateTime,
        });
        context.SubscriptionPriceChanges.Add(new SubscriptionPriceChange
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            SubscriptionId = subscriptionId,
            NewAmount = 499m,
            NewCurrency = Currency.INR,
            EffectiveDate = new DateOnly(2026, 7, 1),
            Reason = "Initial recorded subscription price.",
            IsInitial = true,
            RecordedAtUtc = time.GetUtcNow().UtcDateTime,
        });
        await context.SaveChangesAsync();

        var phaseRepository = new PhaseOneRepository(context, time);
        var userRepository = new UserRepository(context, time);
        var currentUser = new CurrentUserProvider(userRepository);
        var goalRepository = new GoalRepository(context, time);
        var service = new PhaseOnePlanService(
            new StubDashboardService(),
            currentUser,
            phaseRepository,
            phaseRepository,
            phaseRepository,
            phaseRepository,
            phaseRepository,
            phaseRepository,
            phaseRepository,
            phaseRepository,
            new GoalService(
                goalRepository,
                new GoalRevisionRepository(context),
                new RecurringContributionRepository(context),
                phaseRepository,
                currentUser,
                new InlineUnitOfWork(),
                time),
            goalRepository,
            new AccountRepository(context, time),
            time,
            new ThrowingPriceHistoryRepository(new SubscriptionHistoryRepository(context)),
            new EfUnitOfWork(context));

        await Assert.ThrowsAsync<InjectedHistoryFailureException>(() => service.UpdateSubscriptionAsync(
            subscriptionId,
            new SubscriptionSetupDto(
                "Plan",
                "software",
                699m,
                Frequency.Monthly,
                new DateOnly(2026, 8, 1),
                false,
                DebitAccountId: accountId,
                StartDate: new DateOnly(2026, 7, 1),
                PriceChangeEffectiveDate: new DateOnly(2026, 7, 19))));

        context.ChangeTracker.Clear();
        Assert.Equal(499m, (await context.Subscriptions.AsNoTracking().SingleAsync()).Amount);
        Assert.Single(await context.SubscriptionPriceChanges.AsNoTracking().ToListAsync());
    }

    private sealed class ThrowingPriceHistoryRepository(ISubscriptionHistoryRepository inner)
        : ISubscriptionHistoryRepository
    {
        public Task<IReadOnlyList<SubscriptionPriceChange>> GetPriceHistoryByUserIdAsync(
            Guid userId,
            CancellationToken ct = default)
            => inner.GetPriceHistoryByUserIdAsync(userId, ct);

        public Task<IReadOnlyList<SubscriptionLifecycleEvent>> GetLifecycleEventsByUserIdAsync(
            Guid userId,
            CancellationToken ct = default)
            => inner.GetLifecycleEventsByUserIdAsync(userId, ct);

        public Task AddPriceChangeAsync(SubscriptionPriceChange priceChange, CancellationToken ct = default)
            => throw new InjectedHistoryFailureException();

        public Task AddLifecycleEventAsync(SubscriptionLifecycleEvent lifecycleEvent, CancellationToken ct = default)
            => inner.AddLifecycleEventAsync(lifecycleEvent, ct);
    }

    private sealed class StubDashboardService : IPhaseOneDashboardService
    {
        public Task<DashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class InjectedHistoryFailureException : Exception
    {
    }
}
