using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed partial class OriginalRequestConnectionTests
{
    [Theory]
    [InlineData("add", "retirement")]
    [InlineData("add", "replacement")]
    [InlineData("add", "presentation")]
    [InlineData("add", "valid")]
    [InlineData("update", "retirement")]
    [InlineData("update", "replacement")]
    [InlineData("update", "presentation")]
    [InlineData("update", "valid")]
    [InlineData("revision", "retirement")]
    [InlineData("revision", "replacement")]
    [InlineData("revision", "presentation")]
    [InlineData("revision", "valid")]
    public async Task Budget_repository_saves_recheck_the_same_loan_after_their_original_callback(
        string route, string change)
    {
        var fixture = await Fixture.CreateAsync();
        var work = new AppWorkLifetime();
        ServiceProvider? provider = null;
        KanakkupillaDbContext? scopedContext = null;
        DatabaseRequestConnection? originalLoan = null;
        Task? producer = null, bodyTask = null, repositoryTask = null;
        Exception? observationFailure = null, operationFailure = null, acceptedRefusal = null;
        List<Exception> cleanupFailures = [];
        var saves = new BudgetSaveEntryRecorder();
        var callbackCalls = 0;
        try
        {
            var userId = Guid.NewGuid();
            var budgetId = Guid.NewGuid();
            var newBudgetId = Guid.NewGuid();
            var revisionId = Guid.NewGuid();
            var recordedAt = new DateTime(2026, 10, 1, 8, 0, 0, DateTimeKind.Utc);
            fixture.Context.Users.Add(new User { Id = userId, DisplayName = "Budget owner" });
            fixture.Context.Budgets.AddRange(
                new Budget
                {
                    Id = budgetId,
                    UserId = userId,
                    Category = "food",
                    LimitAmount = 100m,
                    StartDate = new DateOnly(2026, 10, 1),
                    CreatedAtUtc = recordedAt
                },
                new Budget
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    Category = "transport",
                    LimitAmount = 75m,
                    StartDate = new DateOnly(2026, 10, 1),
                    CreatedAtUtc = recordedAt
                });
            fixture.Context.BudgetRevisions.Add(new BudgetRevision
            {
                Id = Guid.NewGuid(),
                BudgetId = budgetId,
                UserId = userId,
                Sequence = 1,
                RevisionKind = BudgetRevisionKind.Created,
                Category = "food",
                LimitAmount = 100m,
                StartDate = new DateOnly(2026, 10, 1),
                EffectiveFromDate = new DateOnly(2026, 10, 1),
                RecordedAtUtc = recordedAt,
                IsActive = true
            });
            await fixture.Context.SaveChangesAsync();
            fixture.Context.ChangeTracker.Clear();
            var beforeBudgets = await ReadBudgetBoundaryRows(fixture.Context);
            var beforeRevisions = await ReadBudgetBoundaryRevisions(fixture.Context);
            var originalHistory = ReadOriginalMainHistory(fixture.Connection);
            var originalHandle = fixture.Connection.Handle;
            void AtOriginalCallback()
            {
                callbackCalls++;
                Assert.NotNull(originalLoan);
                Assert.Same(fixture.Connection, scopedContext!.Database.GetDbConnection());
                Assert.Same(originalHandle, fixture.Connection.Handle);
                if (change == "retirement") originalLoan!.Dispose();
                if (change == "replacement") fixture.Replacements.InvalidateBeforeReplacement();
                if (change == "presentation") fixture.Coordinator.InvalidateLifecycle();
            }
            var clock = new BudgetBoundaryClock(route == "update" ? AtOriginalCallback : null);
            provider = new ServiceCollection()
                .AddSingleton<TimeProvider>(clock)
                .AddScoped(_ =>
                {
                    var context = new KanakkupillaDbContext(new DbContextOptionsBuilder<KanakkupillaDbContext>()
                        .UseSqlite(fixture.Connection).AddInterceptors(saves).Options);
                    scopedContext = context;
                    context.ChangeTracker.Tracked += (_, tracked) =>
                    {
                        if (route == "add" && tracked.Entry.Entity is Budget { Id: var id } && id == newBudgetId
                            || route == "revision" && tracked.Entry.Entity is BudgetRevision { Id: var rid } && rid == revisionId)
                            AtOriginalCallback();
                    };
                    return context;
                })
                .AddScoped(services =>
                {
                    var loan = new DatabaseRequestConnection(
                        services.GetRequiredService<KanakkupillaDbContext>(), fixture.Requests, fixture.Baseline);
                    originalLoan = loan;
                    return loan;
                })
                // Constructor resolution supplies this SAME scope's original loan, as in production DI.
                .AddScoped<IBudgetRepository, BudgetRepository>()
                .AddScoped<IBudgetRevisionRepository, BudgetRevisionRepository>()
                .BuildServiceProvider();
            var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(),
                fixture.Coordinator, work, fixture.Requests);
            var addedBudget = new Budget
            {
                Id = newBudgetId,
                UserId = userId,
                Category = "rent",
                LimitAmount = 250m,
                StartDate = new DateOnly(2026, 10, 1),
                CreatedAtUtc = recordedAt
            };
            var addedRevision = new BudgetRevision
            {
                Id = revisionId,
                BudgetId = budgetId,
                UserId = userId,
                Sequence = 2,
                RevisionKind = BudgetRevisionKind.Updated,
                Category = "food",
                LimitAmount = 250m,
                StartDate = new DateOnly(2026, 10, 1),
                EffectiveFromDate = new DateOnly(2026, 10, 2),
                RecordedAtUtc = recordedAt.AddDays(1),
                IsActive = true
            };
            async Task InvokeBudget(IBudgetRepository repository, CancellationToken ct)
            {
                if (route == "update")
                {
                    var budget = await repository.GetByIdAsync(budgetId, ct);
                    Assert.NotNull(budget);
                    budget!.LimitAmount = 250m;
                    repositoryTask = repository.UpdateAsync(budget, ct);
                }
                else repositoryTask = repository.AddAsync(addedBudget, ct);
                await repositoryTask!;
            }
            async Task InvokeRevision(IBudgetRevisionRepository repository, CancellationToken ct)
            {
                repositoryTask = repository.AddAsync(addedRevision, ct);
                await repositoryTask!;
            }
            producer = route == "revision"
                ? runner.RunAsync<IBudgetRevisionRepository>((repository, ct) =>
                    bodyTask = InvokeRevision(repository, ct), CancellationToken.None)
                : runner.RunAsync<IBudgetRepository>((repository, ct) =>
                    bodyTask = InvokeBudget(repository, ct), CancellationToken.None);
            operationFailure = await Record.ExceptionAsync(() => producer);
            Assert.NotNull(bodyTask);
            Assert.NotNull(repositoryTask);
            var bodyFailure = await Record.ExceptionAsync(() => bodyTask!);
            var repositoryFailure = await Record.ExceptionAsync(() => repositoryTask!);
            Assert.Equal(1, callbackCalls);
            Assert.NotNull(originalLoan);
            Assert.Same(originalHandle, fixture.Connection.Handle);
            if (change is "retirement" or "replacement")
            {
                Assert.IsType<InvalidOperationException>(repositoryFailure);
                Assert.Same(repositoryFailure, bodyFailure);
                Assert.Same(repositoryFailure, operationFailure);
                acceptedRefusal = repositoryFailure;
                Assert.Equal(0, saves.Entries); // Even a later UoW rollback cannot satisfy this boundary assertion.
                Assert.Equal(beforeBudgets, await ReadBudgetBoundaryRows(fixture.Context));
                Assert.Equal(beforeRevisions, await ReadBudgetBoundaryRevisions(fixture.Context));
            }
            else
            {
                Assert.Null(repositoryFailure);
                Assert.Null(bodyFailure);
                Assert.Null(operationFailure);
                Assert.Equal(1, saves.Entries);
                var afterBudgets = await ReadBudgetBoundaryRows(fixture.Context);
                var afterRevisions = await ReadBudgetBoundaryRevisions(fixture.Context);
                var expectedBudgets = route switch
                {
                    "add" => beforeBudgets.Append(BudgetRow(addedBudget))
                        .OrderBy(row => row.Id.ToString("D"), StringComparer.Ordinal).ToArray(),
                    "update" => beforeBudgets.Select(row => row.Id == budgetId
                        ? row with { LimitAmount = 250m, ModifiedTicks = clock.Now.UtcTicks } : row).ToArray(),
                    _ => beforeBudgets
                };
                Assert.Equal(expectedBudgets, afterBudgets);
                Assert.Equal(route == "revision"
                    ? beforeRevisions.Append(BudgetRevisionRow(addedRevision))
                        .OrderBy(row => row.Id.ToString("D"), StringComparer.Ordinal).ToArray()
                    : beforeRevisions, afterRevisions);
            }
            Assert.Equal(change == "presentation" ? 1 : 0, fixture.Coordinator.Generation);
            Assert.Equal(change == "replacement" ? 1 : 0, fixture.Replacements.Generation);
            Assert.Equal(originalHistory, ReadOriginalMainHistory(fixture.Connection));
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            // Retain and join every exact entered task before retiring its context, work or fixture.
            var joined = new HashSet<Task>(ReferenceEqualityComparer.Instance);
            foreach (var task in new[] { repositoryTask, bodyTask, producer })
            {
                if (task is null || !joined.Add(task)) continue;
                var failure = await Record.ExceptionAsync(() => task);
                if (failure is not null && !ReferenceEquals(failure, acceptedRefusal)
                    && !ReferenceEquals(failure, observationFailure) && !cleanupFailures.Contains(failure))
                    cleanupFailures.Add(failure);
            }
            var drainFailure = await Record.ExceptionAsync(() => work.CloseAsync());
            if (drainFailure is not null) cleanupFailures.Add(drainFailure);
            var stopFailure = await Record.ExceptionAsync(() => work.RequestStop());
            if (stopFailure is not null) cleanupFailures.Add(stopFailure);
            try { work.Dispose(); } catch (Exception failure) { cleanupFailures.Add(failure); }
            if (provider is not null)
                try { await provider.DisposeAsync(); } catch (Exception failure) { cleanupFailures.Add(failure); }
            try { await fixture.DisposeAsync(); } catch (Exception failure) { cleanupFailures.Add(failure); }
        }
        if (observationFailure is not null) cleanupFailures.Insert(0, observationFailure);
        if (cleanupFailures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(cleanupFailures[0]).Throw();
        if (cleanupFailures.Count > 1)
            throw new AggregateException("Budget source-boundary observation and settlement failed.", cleanupFailures);
    }

    private sealed class BudgetBoundaryClock(Action? callback) : TimeProvider
    {
        private Action? _callback = callback;
        public DateTimeOffset Now { get; } = new(2026, 10, 2, 8, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow()
        {
            Interlocked.Exchange(ref _callback, null)?.Invoke();
            return Now;
        }
    }

    private sealed class BudgetSaveEntryRecorder : SaveChangesInterceptor
    {
        public int Entries { get; private set; }
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            Entries++;
            return ValueTask.FromResult(result);
        }
    }

    private static async Task<BudgetBoundaryRow[]> ReadBudgetBoundaryRows(KanakkupillaDbContext context)
        => (await context.Budgets.AsNoTracking().ToArrayAsync()).Select(BudgetRow)
            .OrderBy(row => row.Id.ToString("D"), StringComparer.Ordinal).ToArray();
    private static BudgetBoundaryRow BudgetRow(Budget row) => new(row.Id, row.UserId, row.Category,
        row.LimitAmount, row.Currency, row.Frequency, row.StartDate, row.EndDate, row.IsActive,
        row.CreatedAtUtc.Ticks, row.LastModifiedAtUtc?.Ticks);
    private sealed record BudgetBoundaryRow(Guid Id, Guid UserId, string Category, decimal LimitAmount,
        Currency Currency, Frequency Frequency, DateOnly StartDate, DateOnly? EndDate, bool IsActive,
        long CreatedTicks, long? ModifiedTicks);

    private static async Task<BudgetBoundaryRevisionRow[]> ReadBudgetBoundaryRevisions(KanakkupillaDbContext context)
        => (await context.BudgetRevisions.AsNoTracking().ToArrayAsync()).Select(BudgetRevisionRow)
            .OrderBy(row => row.Id.ToString("D"), StringComparer.Ordinal).ToArray();
    private static BudgetBoundaryRevisionRow BudgetRevisionRow(BudgetRevision row) => new(row.Id,
        row.BudgetId, row.UserId, row.Sequence, row.RevisionKind, row.Category, row.LimitAmount, row.Currency,
        row.Frequency, row.StartDate, row.EndDate, row.IsActive, row.EffectiveFromDate, row.RecordedAtUtc.Ticks);
    private sealed record BudgetBoundaryRevisionRow(Guid Id, Guid BudgetId, Guid UserId, int Sequence,
        BudgetRevisionKind RevisionKind, string Category, decimal LimitAmount, Currency Currency,
        Frequency Frequency, DateOnly StartDate, DateOnly? EndDate, bool IsActive,
        DateOnly EffectiveFromDate, long RecordedTicks);
}
