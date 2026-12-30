using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class PinLockTransactionTests
{
    private const string ExistingPin = "4321";
    private const string NewPin = "1234";
    private static readonly TimeProvider Clock = new FixedTimeProvider(
        new DateTimeOffset(2026, 10, 4, 12, 0, 0, TimeSpan.Zero));

    [Theory]
    [InlineData(PinChange.Enable)]
    [InlineData(PinChange.Replace)]
    [InlineData(PinChange.Disable)]
    public async Task SetPinLockAsync_WhenAuditWriteFails_RollsBackSecurityAndPreservesAudit(
        PinChange change)
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var before = await SeedAsync(connection, change);

        await using (var context = CreateContext(connection))
        {
            await context.Database.ExecuteSqlRawAsync("""
                CREATE TRIGGER "TRG_Test_Abort_PIN_Audit"
                BEFORE INSERT ON "AuditLogEntries"
                WHEN NEW."Action" IN ('PinLockEnabled', 'PinLockDisabled')
                BEGIN
                    SELECT RAISE(ABORT, 'Injected PIN audit failure');
                END;
                """);
            var request = RequestFor(change);
            var exception = await Assert.ThrowsAsync<DbUpdateException>(() =>
                CreateService(context).SetPinLockAsync(
                    request.Enabled, request.Pin, request.EnableBiometric));

            var databaseError = Assert.IsType<SqliteException>(exception.InnerException);
            Assert.Equal(19, databaseError.SqliteErrorCode);
            Assert.Contains("Injected PIN audit failure", databaseError.Message);
        }

        // A fresh context must see the durable state, not mutated tracked entities.
        await using var reopened = CreateContext(connection);
        var retained = await reopened.Users.AsNoTracking().SingleAsync();
        Assert.Equal(before.Security, SecuritySnapshot.From(retained));
        var retainedAudit = Assert.Single(await reopened.AuditLogEntries.AsNoTracking().ToListAsync());
        Assert.Equal(before.Audit, AuditSnapshot.From(retainedAudit));
        if (before.Security.PinHash is not null)
        {
            Assert.True((await new Argon2PinCredentialHasher().VerifyAsync(
                ExistingPin, retained.PinHash!)).Succeeded);
        }
    }

    [Theory]
    [InlineData(PinChange.Enable)]
    [InlineData(PinChange.Replace)]
    [InlineData(PinChange.Disable)]
    public async Task SetPinLockAsync_WhenAuditWriteSucceeds_CommitsSecurityAndOneAudit(
        PinChange change)
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var before = await SeedAsync(connection, change);
        var request = RequestFor(change);

        await using (var context = CreateContext(connection))
        {
            await CreateService(context).SetPinLockAsync(
                request.Enabled, request.Pin, request.EnableBiometric);
        }

        await using var reopened = CreateContext(connection);
        var saved = await reopened.Users.AsNoTracking().SingleAsync();
        Assert.Equal(before.Security.UserId, saved.Id);
        Assert.Equal(request.Enabled, saved.IsPinEnabled);
        Assert.Equal(request.Enabled && request.EnableBiometric, saved.IsBiometricEnabled);
        Assert.Equal(0, saved.FailedPinAttempts);
        Assert.Null(saved.LastFailedPinAttemptUtc);
        Assert.Null(saved.PinLockedUntilUtc);
        Assert.Equal(Clock.GetUtcNow().UtcDateTime, saved.LastModifiedAtUtc);
        if (request.Enabled)
        {
            Assert.False(string.IsNullOrWhiteSpace(saved.PinHash));
            Assert.NotEqual(before.Security.PinHash, saved.PinHash);
            var hasher = new Argon2PinCredentialHasher();
            Assert.True((await hasher.VerifyAsync(NewPin, saved.PinHash!)).Succeeded);
            Assert.False((await hasher.VerifyAsync(ExistingPin, saved.PinHash!)).Succeeded);
        }
        else
        {
            Assert.Null(saved.PinHash);
        }

        var audits = await reopened.AuditLogEntries.AsNoTracking().ToListAsync();
        Assert.Equal(2, audits.Count);
        Assert.Contains(before.Audit, audits.Select(AuditSnapshot.From));
        var securityAudit = Assert.Single(audits, entry => entry.Action == request.AuditAction);
        Assert.Equal(saved.Id, securityAudit.UserId);
        Assert.Equal(saved.Id, securityAudit.EntityId);
        Assert.Equal(nameof(User), securityAudit.EntityType);
        Assert.Equal(Clock.GetUtcNow().UtcDateTime, securityAudit.CreatedAtUtc);
    }

    private static async Task<SeededState> SeedAsync(SqliteConnection connection, PinChange change)
    {
        await using var context = CreateContext(connection);
        await context.Database.MigrateAsync();
        var hadPin = change != PinChange.Enable;
        var now = Clock.GetUtcNow().UtcDateTime;
        var user = new User
        {
            Id = Guid.NewGuid(),
            DisplayName = "PIN transaction fixture",
            HasCompletedSetup = true,
            IsPinEnabled = hadPin,
            IsBiometricEnabled = hadPin,
            PinHash = hadPin ? await new Argon2PinCredentialHasher().HashAsync(ExistingPin) : null,
            FailedPinAttempts = hadPin ? 5 : 0,
            LastFailedPinAttemptUtc = hadPin ? now.AddSeconds(-5) : null,
            PinLockedUntilUtc = hadPin ? now.AddSeconds(30) : null,
            CreatedAtUtc = now.AddDays(-1),
            LastModifiedAtUtc = now.AddHours(-1),
        };
        var audit = new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Action = "ProfileSaved",
            EntityType = nameof(User),
            EntityId = user.Id,
            Summary = "Existing local profile audit.",
            CreatedAtUtc = now.AddHours(-1),
        };
        context.Users.Add(user);
        context.AuditLogEntries.Add(audit);
        await context.SaveChangesAsync();
        return new SeededState(SecuritySnapshot.From(user), AuditSnapshot.From(audit));
    }

    private static PinRequest RequestFor(PinChange change) => change switch
    {
        PinChange.Enable => new(true, NewPin, true, "PinLockEnabled"),
        PinChange.Replace => new(true, NewPin, false, "PinLockEnabled"),
        PinChange.Disable => new(false, null, true, "PinLockDisabled"),
        _ => throw new ArgumentOutOfRangeException(nameof(change)),
    };

    private static KanakkupillaDbContext CreateContext(SqliteConnection connection)
        => new(new DbContextOptionsBuilder<KanakkupillaDbContext>().UseSqlite(connection).Options);

    private static PhaseOneSetupService CreateService(KanakkupillaDbContext context)
    {
        var phaseRepository = new PhaseOneRepository(context, Clock);
        return new PhaseOneSetupService(
            new UserRepository(context, Clock),
            phaseRepository,
            new AccountRepository(context, Clock),
            phaseRepository,
            phaseRepository,
            phaseRepository,
            new GoalRepository(context, Clock),
            phaseRepository,
            phaseRepository,
            new SetupProgressRepository(context),
            new Argon2PinCredentialHasher(),
            new EfUnitOfWork(context),
            new SubscriptionHistoryRepository(context),
            Clock,
            new GoalRevisionRepository(context));
    }

    public enum PinChange { Enable, Replace, Disable }

    private sealed record PinRequest(bool Enabled, string? Pin, bool EnableBiometric, string AuditAction);

    private sealed record SeededState(SecuritySnapshot Security, AuditSnapshot Audit);

    private sealed record SecuritySnapshot(
        Guid UserId,
        bool IsPinEnabled,
        string? PinHash,
        bool IsBiometricEnabled,
        int FailedPinAttempts,
        DateTime? LastFailedPinAttemptUtc,
        DateTime? PinLockedUntilUtc,
        DateTime? LastModifiedAtUtc)
    {
        public static SecuritySnapshot From(User user) => new(
            user.Id, user.IsPinEnabled, user.PinHash, user.IsBiometricEnabled,
            user.FailedPinAttempts, user.LastFailedPinAttemptUtc,
            user.PinLockedUntilUtc, user.LastModifiedAtUtc);
    }

    private sealed record AuditSnapshot(
        Guid Id,
        Guid? UserId,
        string Action,
        string EntityType,
        Guid? EntityId,
        string Summary,
        DateTime CreatedAtUtc)
    {
        public static AuditSnapshot From(AuditLogEntry entry) => new(
            entry.Id, entry.UserId, entry.Action, entry.EntityType,
            entry.EntityId, entry.Summary, entry.CreatedAtUtc);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
