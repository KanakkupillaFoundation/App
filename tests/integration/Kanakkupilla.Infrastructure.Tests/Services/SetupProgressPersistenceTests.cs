using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class SetupProgressPersistenceTests : IAsyncLifetime
{
    private readonly string _databasePath = Path.Combine(
        Path.GetTempPath(),
        $"kanakkupilla-setup-{Guid.NewGuid():N}.db");
    private readonly TimeProvider _timeProvider = new FixedTimeProvider(
        new DateTimeOffset(2026, 7, 18, 0, 0, 0, TimeSpan.Zero));

    public async Task InitializeAsync()
    {
        await using var context = CreateContext();
        await context.Database.MigrateAsync();
    }

    public Task DisposeAsync()
    {
        foreach (var suffix in new[] { "", "-shm", "-wal" })
        {
            var path = _databasePath + suffix;
            if (File.Exists(path))
                File.Delete(path);
        }

        return Task.CompletedTask;
    }

    [Fact]
    public async Task ReopeningDatabaseAfterEveryStep_ResumesWithoutLossOrDuplicates()
    {
        for (var boundary = 0; boundary <= (int)SetupStep.Goal; boundary++)
        {
            await using (var context = CreateContext())
            {
                var service = CreateService(context);
                await SaveBoundaryAsync(service, boundary);
            }

            await using (var reopened = CreateContext())
            {
                var service = CreateService(reopened);
                var progress = await service.GetProgressAsync();
                Assert.Equal(boundary + 1, progress.ResumeStepIndex);
                Assert.Equal(SetupState.InProgress, progress.State);
                Assert.Equal(boundary >= 1 ? 1 : 0, await reopened.IncomeSources.CountAsync());
                Assert.Equal(boundary >= 2 ? 1 : 0, await reopened.Accounts.CountAsync());
                Assert.Equal(boundary >= 3 ? 1 : 0, await reopened.RecurringExpenses.CountAsync());
                Assert.Equal(boundary >= 4 ? 1 : 0, await reopened.LoanEmis.CountAsync());
                Assert.Equal(boundary >= 5 ? 1 : 0, await reopened.Subscriptions.CountAsync());
                Assert.Equal(boundary >= 6 ? 1 : 0, await reopened.Goals.CountAsync());
            }
        }

        await using (var context = CreateContext())
        {
            var service = CreateService(context);
            await service.MarkSetupCompleteAsync();
            await service.MarkSetupCompleteAsync();
        }

        await using (var reopened = CreateContext())
        {
            var service = CreateService(reopened);
            var progress = await service.GetProgressAsync();
            Assert.Equal(SetupState.Completed, progress.State);
            Assert.Equal(SetupStepFlags.All, progress.CompletedSteps);
            Assert.Single(await reopened.IncomeSources.ToListAsync());
            Assert.Single(await reopened.Accounts.ToListAsync());
            Assert.Single(await reopened.RecurringExpenses.ToListAsync());
            Assert.Single(await reopened.LoanEmis.ToListAsync());
            Assert.Single(await reopened.Subscriptions.ToListAsync());
            Assert.Single(await reopened.Goals.ToListAsync());
            Assert.Equal(2, await reopened.FinancialAlerts.CountAsync());
            Assert.Single(await reopened.AuditLogEntries
                .Where(entry => entry.Action == "SetupCompleted")
                .ToListAsync());
        }
    }

    [Fact]
    public async Task ReopeningDatabaseAfterEveryQuickStartDecision_ResumesAtExactBoundary()
    {
        await using (var context = CreateContext())
            await CreateService(context).SaveQuickStartCurrencyAsync(Currency.SGD);

        await using (var context = CreateContext())
        {
            var progress = await CreateService(context).GetQuickStartProgressAsync();
            Assert.Equal(Currency.SGD, progress.BaseCurrency);
            Assert.Equal((int)QuickStartStep.StartMethod, progress.ResumeStepIndex);
            await CreateService(context).SaveQuickStartMethodAsync(QuickStartMethod.Import);
        }

        await using (var context = CreateContext())
        {
            var progress = await CreateService(context).GetQuickStartProgressAsync();
            Assert.Equal(QuickStartMethod.Import, progress.StartMethod);
            Assert.Equal((int)QuickStartStep.AppLock, progress.ResumeStepIndex);
            await CreateService(context).SaveQuickStartLockAsync(false, null, false);
        }

        await using (var context = CreateContext())
        {
            var progress = await CreateService(context).GetQuickStartProgressAsync();
            Assert.Equal((int)QuickStartStep.Home, progress.ResumeStepIndex);
            await CreateService(context).CompleteQuickStartAsync();
        }

        await using (var context = CreateContext())
        {
            var progress = await CreateService(context).GetQuickStartProgressAsync();
            Assert.Equal(SetupState.Completed, progress.State);
            Assert.Equal(QuickStartStepFlags.All, progress.CompletedSteps);
            Assert.Empty(await context.Accounts.ToListAsync());
            Assert.Empty(await context.Transactions.ToListAsync());
            Assert.Empty(await context.IncomeSources.ToListAsync());
        }
    }

    [Fact]
    public async Task FailureAfterEntityWrite_RollsBackWholeStepAndRetryCreatesOneRecord()
    {
        await SaveProfileAsync();

        await using (var context = CreateContext())
        {
            var repository = new PhaseOneRepository(context, _timeProvider);
            var service = CreateService(
                context,
                incomeSources: new ThrowAfterIncomeSourceRepository(repository));

            await Assert.ThrowsAsync<InjectedSetupFailureException>(() =>
                service.SaveSetupIncomeSourceAsync(new("Income", 75_000m, Frequency.Monthly, 1)));
        }

        await AssertIncomeStepRolledBackAndRetryAsync();
    }

    [Fact]
    public async Task FailureAfterProgressWrite_RollsBackWholeStepAndRetryCreatesOneRecord()
    {
        await SaveProfileAsync();

        await using (var context = CreateContext())
        {
            var setupProgress = new SetupProgressRepository(context);
            var service = CreateService(
                context,
                setupProgress: new ThrowAfterSetupProgressRepository(setupProgress));

            await Assert.ThrowsAsync<InjectedSetupFailureException>(() =>
                service.SaveSetupIncomeSourceAsync(new("Income", 75_000m, Frequency.Monthly, 1)));
        }

        await AssertIncomeStepRolledBackAndRetryAsync();
    }

    [Fact]
    public async Task FailureAfterAuditWrite_RollsBackWholeStepAndRetryCreatesOneRecord()
    {
        await SaveProfileAsync();

        await using (var context = CreateContext())
        {
            var repository = new PhaseOneRepository(context, _timeProvider);
            var service = CreateService(
                context,
                auditLog: new ThrowAfterAuditLogRepository(repository));

            await Assert.ThrowsAsync<InjectedSetupFailureException>(() =>
                service.SaveSetupIncomeSourceAsync(new("Income", 75_000m, Frequency.Monthly, 1)));
        }

        await AssertIncomeStepRolledBackAndRetryAsync();
    }

    [Fact]
    public async Task FailureAfterAlertWrite_RollsBackEntityAlertAndProgressBeforeRetry()
    {
        await using (var context = CreateContext())
        {
            var service = CreateService(context);
            await service.SaveProfileAsync(new("Persistent household", "en", false, null, false));
            await service.SaveSetupIncomeSourceAsync(new("Income", 75_000m, Frequency.Monthly, 1));
            await service.SaveSetupAccountAsync(new("Bank", AccountType.Savings, 25_000m));
        }

        await using (var context = CreateContext())
        {
            var repository = new PhaseOneRepository(context, _timeProvider);
            var service = CreateService(
                context,
                alerts: new ThrowAfterAlertRepository(repository));

            await Assert.ThrowsAsync<InjectedSetupFailureException>(() =>
                service.SaveSetupLoanEmiAsync(new("Loan", 300_000m, 9_000m, 36, 7, 8m)));
        }

        await using (var context = CreateContext())
        {
            var service = CreateService(context);
            var progress = await service.GetProgressAsync();
            Assert.Empty(await context.LoanEmis.ToListAsync());
            Assert.Empty(await context.FinancialAlerts.ToListAsync());
            Assert.Equal(SetupStepFlags.None, progress.CompletedSteps & SetupStepFlags.LoanEmi);

            await service.SaveSetupLoanEmiAsync(new("Loan", 300_000m, 9_000m, 36, 7, 8m));
            Assert.Single(await context.LoanEmis.ToListAsync());
            Assert.Single(await context.FinancialAlerts.ToListAsync());
        }
    }

    private async Task SaveProfileAsync()
    {
        await using var context = CreateContext();
        await CreateService(context).SaveProfileAsync(
            new("Persistent household", "en", false, null, false));
    }

    private async Task AssertIncomeStepRolledBackAndRetryAsync()
    {
        await using var context = CreateContext();
        var service = CreateService(context);
        var progress = await service.GetProgressAsync();
        Assert.Empty(await context.IncomeSources.ToListAsync());
        Assert.Equal((int)SetupStep.Income, progress.ResumeStepIndex);

        await service.SaveSetupIncomeSourceAsync(new("Income", 75_000m, Frequency.Monthly, 1));
        Assert.Single(await context.IncomeSources.ToListAsync());
        Assert.Equal((int)SetupStep.Account, (await service.GetProgressAsync()).ResumeStepIndex);
    }

    private async Task SaveBoundaryAsync(PhaseOneSetupService service, int boundary)
    {
        switch ((SetupStep)boundary)
        {
            case SetupStep.Profile:
                await service.SaveProfileAsync(new("Persistent household", "en", false, null, false));
                break;
            case SetupStep.Income:
                await service.SaveSetupIncomeSourceAsync(new("Income", 75_000m, Frequency.Monthly, 1));
                break;
            case SetupStep.Account:
                await service.SaveSetupAccountAsync(new("Bank", AccountType.Savings, 25_000m));
                break;
            case SetupStep.RecurringExpense:
                await service.SaveSetupRecurringExpenseAsync(new("Rent", "rent", 20_000m, Frequency.Monthly, 5));
                break;
            case SetupStep.LoanEmi:
                await service.SaveSetupLoanEmiAsync(new("Loan", 300_000m, 9_000m, 36, 7, 8m));
                break;
            case SetupStep.Subscription:
                await service.SaveSetupSubscriptionAsync(new(
                    "Phone",
                    "Utilities",
                    500m,
                    Frequency.Monthly,
                    new DateOnly(2026, 8, 1),
                    true));
                break;
            case SetupStep.Goal:
                await service.SaveSetupGoalAsync(new(
                    "Reserve",
                    100_000m,
                    5_000m,
                    new DateOnly(2027, 7, 18)));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(boundary));
        }
    }

    private KanakkupillaDbContext CreateContext()
    {
        SqlCipherTestRuntime.EnsureInitialized();
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite($"Data Source={_databasePath}")
            .Options;
        return new KanakkupillaDbContext(options);
    }

    private PhaseOneSetupService CreateService(
        KanakkupillaDbContext context,
        IIncomeSourceRepository? incomeSources = null,
        IFinancialAlertRepository? alerts = null,
        IAuditLogRepository? auditLog = null,
        ISetupProgressRepository? setupProgress = null)
    {
        var phaseRepository = new PhaseOneRepository(context, _timeProvider);
        return new PhaseOneSetupService(
            new UserRepository(context, _timeProvider),
            incomeSources ?? phaseRepository,
            new AccountRepository(context, _timeProvider),
            phaseRepository,
            phaseRepository,
            phaseRepository,
            new GoalRepository(context, _timeProvider),
            alerts ?? phaseRepository,
            auditLog ?? phaseRepository,
            setupProgress ?? new SetupProgressRepository(context),
            new Argon2PinCredentialHasher(),
            new EfUnitOfWork(context),
            new SubscriptionHistoryRepository(context),
            _timeProvider,
            new GoalRevisionRepository(context));
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class InjectedSetupFailureException : Exception
    {
    }

    private sealed class ThrowAfterIncomeSourceRepository(IIncomeSourceRepository inner)
        : IIncomeSourceRepository
    {
        public Task<IReadOnlyList<IncomeSource>> GetByUserIdAsync(
            Guid userId,
            CancellationToken ct = default)
            => inner.GetByUserIdAsync(userId, ct);

        public async Task AddAsync(IncomeSource item, CancellationToken ct = default)
        {
            await inner.AddAsync(item, ct);
            throw new InjectedSetupFailureException();
        }

        public async Task UpdateAsync(IncomeSource item, CancellationToken ct = default)
        {
            await inner.UpdateAsync(item, ct);
            throw new InjectedSetupFailureException();
        }

        public Task DeleteAsync(Guid id, CancellationToken ct = default)
            => inner.DeleteAsync(id, ct);
    }

    private sealed class ThrowAfterSetupProgressRepository(ISetupProgressRepository inner)
        : ISetupProgressRepository
    {
        public Task<SetupProgress?> GetByUserIdAsync(Guid userId, CancellationToken ct = default)
            => inner.GetByUserIdAsync(userId, ct);

        public Task AddAsync(SetupProgress progress, CancellationToken ct = default)
            => inner.AddAsync(progress, ct);

        public async Task UpdateAsync(SetupProgress progress, CancellationToken ct = default)
        {
            await inner.UpdateAsync(progress, ct);
            throw new InjectedSetupFailureException();
        }
    }

    private sealed class ThrowAfterAuditLogRepository(IAuditLogRepository inner)
        : IAuditLogRepository
    {
        public Task AddAsync(AuditLogEntry item, CancellationToken ct = default)
            => inner.AddAsync(item, ct);

        public async Task AddIfMissingAsync(AuditLogEntry item, CancellationToken ct = default)
        {
            await inner.AddIfMissingAsync(item, ct);
            throw new InjectedSetupFailureException();
        }

        public Task<IReadOnlyList<AuditLogEntry>> GetRecentAsync(
            Guid? userId,
            int count,
            CancellationToken ct = default)
            => inner.GetRecentAsync(userId, count, ct);

        public Task<IReadOnlyList<AuditLogEntry>> GetRecentByUserAndEntityTypeAsync(
            Guid userId,
            string entityType,
            int count,
            CancellationToken ct = default)
            => inner.GetRecentByUserAndEntityTypeAsync(userId, entityType, count, ct);

        public Task<IReadOnlyList<AuditLogEntry>> GetByUserAndEntityTypeAndEntityIdsAsync(
            Guid userId,
            string entityType,
            IReadOnlyCollection<Guid> entityIds,
            CancellationToken ct = default)
            => inner.GetByUserAndEntityTypeAndEntityIdsAsync(
                userId,
                entityType,
                entityIds,
                ct);
    }

    private sealed class ThrowAfterAlertRepository(IFinancialAlertRepository inner)
        : IFinancialAlertRepository
    {
        public Task<IReadOnlyList<FinancialAlert>> GetActiveByUserIdAsync(
            Guid userId,
            CancellationToken ct = default)
            => inner.GetActiveByUserIdAsync(userId, ct);

        public Task<FinancialAlert?> GetByRelatedEntityAsync(
            Guid userId,
            AlertType alertType,
            Guid relatedEntityId,
            CancellationToken ct = default)
            => inner.GetByRelatedEntityAsync(userId, alertType, relatedEntityId, ct);

        public Task AddAsync(FinancialAlert item, CancellationToken ct = default)
            => inner.AddAsync(item, ct);

        public Task UpdateAsync(FinancialAlert item, CancellationToken ct = default)
            => inner.UpdateAsync(item, ct);

        public async Task UpsertAsync(FinancialAlert item, CancellationToken ct = default)
        {
            await inner.UpsertAsync(item, ct);
            throw new InjectedSetupFailureException();
        }

        public Task DismissAsync(Guid id, CancellationToken ct = default)
            => inner.DismissAsync(id, ct);

        public Task DismissByRelatedEntityAsync(
            Guid userId,
            AlertType alertType,
            Guid relatedEntityId,
            CancellationToken ct = default)
            => inner.DismissByRelatedEntityAsync(userId, alertType, relatedEntityId, ct);
    }
}
