using System.Data.Common;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking.Internal;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

// Test-only EF services inject cleanup faults while retaining the real context,
// SQLite connection and transaction. Production services have no test hooks.
public sealed class EfUnitOfWorkFailureTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task OperationOrCommitFailure_RetainsPrimaryAndAttemptsEveryCleanupOnce(
        bool commitFails, bool cleanupFails)
    {
        var primary = new InvalidOperationException("original operation or commit failure");
        var probe = new TransactionProbe
        {
            CommitFailure = commitFails ? primary : null,
            RollbackFailure = cleanupFails ? new IOException("rollback failure") : null,
            ClearFailure = cleanupFails ? new IOException("tracker failure") : null,
            DisposeFailure = cleanupFails ? new IOException("dispose failure") : null,
        };
        await using var fixture = await Fixture.CreateAsync(probe);
        using var cancellation = new CancellationTokenSource();

        var actual = await Record.ExceptionAsync(() => new EfUnitOfWork(fixture.Context).ExecuteAsync(ct =>
        {
            Assert.Equal(cancellation.Token, ct);
            probe.Events.Add("operation");
            fixture.Context.Tags.Add(new Tag { Id = Guid.NewGuid(), Name = "tracked-before-failure" });
            if (!commitFails)
                throw primary;
            return Task.CompletedTask;
        }, cancellation.Token));

        if (cleanupFails)
        {
            var aggregate = Assert.IsType<AggregateException>(actual);
            Assert.Equal<Exception>(
                [primary, probe.RollbackFailure!, probe.ClearFailure!, probe.DisposeFailure!],
                aggregate.InnerExceptions);
        }
        else
        {
            Assert.Same(primary, actual);
            Assert.Contains(commitFails ? "CommitAsync" : nameof(OperationOrCommitFailure_RetainsPrimaryAndAttemptsEveryCleanupOnce),
                primary.StackTrace!);
        }
        Assert.Equal(commitFails
            ? new[] { "operation", "commit", "rollback", "clear", "dispose" }
            : new[] { "operation", "rollback", "clear", "dispose" }, probe.Events);
        Assert.Equal(CancellationToken.None, probe.RollbackToken);
        if (commitFails)
            Assert.Equal(cancellation.Token, probe.CommitToken);
        Assert.Empty(fixture.Context.ChangeTracker.Entries());
        Assert.Null(fixture.Context.Database.CurrentTransaction);
    }

    [Fact]
    public async Task CancelledOperation_RetainsOriginalCancellationAndDoesNotCancelRollback()
    {
        var probe = new TransactionProbe();
        await using var fixture = await Fixture.CreateAsync(probe);
        using var cancellation = new CancellationTokenSource();
        var primary = new OperationCanceledException(cancellation.Token);

        var actual = await Record.ExceptionAsync(() => new EfUnitOfWork(fixture.Context).ExecuteAsync(ct =>
        {
            Assert.Equal(cancellation.Token, ct);
            cancellation.Cancel();
            throw primary;
        }, cancellation.Token));

        Assert.Same(primary, actual);
        Assert.Equal(CancellationToken.None, probe.RollbackToken);
        Assert.Equal(new[] { "rollback", "clear", "dispose" }, probe.Events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SuccessfulCommit_StaysPendingThroughOriginalDisposalWithoutRollback(bool disposalFails)
    {
        var probe = new TransactionProbe
        {
            DisposeRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
            DisposeFailure = disposalFails ? new IOException("original disposal failure") : null,
        };
        await using var fixture = await Fixture.CreateAsync(probe);
        var producer = new EfUnitOfWork(fixture.Context).ExecuteAsync(_ => Task.CompletedTask);
        Exception? observationFailure = null;
        Exception? disposalOutcome = null;
        try
        {
            await probe.DisposeEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(producer.IsCompleted);
            Assert.Equal(new[] { "commit", "dispose" }, probe.Events);
        }
        catch (Exception failure)
        {
            observationFailure = failure;
        }
        finally
        {
            probe.DisposeRelease.TrySetResult();
            disposalOutcome = await Record.ExceptionAsync(() => producer);
        }

        if (observationFailure is not null)
        {
            if (disposalOutcome is not null)
                throw new AggregateException(
                    "The test observation and original transaction producer both failed.",
                    observationFailure, disposalOutcome);
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(observationFailure).Throw();
        }

        var actual = disposalOutcome;
        if (disposalFails)
            Assert.Same(probe.DisposeFailure, actual);
        else
            Assert.Null(actual);
        Assert.Equal(new[] { "commit", "dispose" }, probe.Events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExistingTransaction_RemainsBorrowedEvenWhenOperationFails(bool operationFails)
    {
        var probe = new TransactionProbe();
        await using var fixture = await Fixture.CreateAsync(probe);
        await using var borrowed = await fixture.Context.Database.BeginTransactionAsync();
        using var cancellation = new CancellationTokenSource();
        var primary = new InvalidOperationException("borrowed operation failure");

        var actual = await Record.ExceptionAsync(() => new EfUnitOfWork(fixture.Context).ExecuteAsync(ct =>
        {
            Assert.Equal(cancellation.Token, ct);
            if (operationFails)
                throw primary;
            return Task.CompletedTask;
        }, cancellation.Token));

        Assert.Same(operationFails ? primary : null, actual);
        Assert.Same(borrowed, fixture.Context.Database.CurrentTransaction);
        Assert.Same(borrowed, probe.Transaction);
        Assert.Empty(probe.Events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Actual_erasure_commit_failure_retains_primary_and_every_original_cleanup(bool cleanupFails)
    {
        var primary = new IOException("original erasure commit failure");
        var probe = new TransactionProbe
        {
            CommitFailure = primary,
            RollbackFailure = cleanupFails ? new IOException("erasure rollback failure") : null,
            ClearFailure = cleanupFails ? new IOException("erasure tracker failure") : null,
            DisposeFailure = cleanupFails ? new IOException("erasure disposal failure") : null,
            SkipUnenteredClear = true,
        };
        await using var fixture = await Fixture.CreateAsync(probe, erasureDatabase: true);
        var actual = await Record.ExceptionAsync(() =>
            new BackupService(fixture.Context, TimeProvider.System).DeleteLocalDataAsync());

        if (cleanupFails)
            Assert.Equal<Exception>([primary, probe.RollbackFailure!, probe.ClearFailure!, probe.DisposeFailure!],
                Assert.IsType<AggregateException>(actual).InnerExceptions);
        else
            Assert.Same(primary, actual);
        Assert.Equal(new[] { "commit", "rollback", "clear", "dispose" }, probe.Events);
        Assert.Equal(CancellationToken.None, probe.RollbackToken);
        Assert.Null(fixture.Context.Database.CurrentTransaction);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Actual_committed_erasure_joins_original_disposal_and_never_rolls_back_after_commit(bool disposalFails)
    {
        var probe = new TransactionProbe
        {
            DisposeRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
            DisposeFailure = disposalFails ? new IOException("original erasure disposal failure") : null,
            SkipUnenteredClear = true,
        };
        await using var fixture = await Fixture.CreateAsync(probe, erasureDatabase: true);
        var producer = new BackupService(fixture.Context, TimeProvider.System).DeleteLocalDataAsync();
        Exception? observationFailure = null;
        Exception? outcome = null;
        try
        {
            await probe.DisposeEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(producer.IsCompleted);
            Assert.Equal(new[] { "commit", "clear", "dispose" }, probe.Events);
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            probe.DisposeRelease.TrySetResult();
            outcome = await Record.ExceptionAsync(() => producer);
        }
        if (observationFailure is not null)
        {
            if (outcome is not null)
                throw new AggregateException("Erasure observation and original producer both failed.", observationFailure, outcome);
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(observationFailure).Throw();
        }
        Assert.Same(disposalFails ? probe.DisposeFailure : null, outcome);
        Assert.Equal(new[] { "commit", "clear", "dispose" }, probe.Events);
        Assert.Null(fixture.Context.Database.CurrentTransaction);
    }

    private sealed class TransactionProbe
    {
        public List<string> Events { get; } = [];
        public bool RecordingEnabled { get; set; } = true;
        public bool SkipUnenteredClear { get; init; }
        public Exception? CommitFailure { get; init; }
        public Exception? RollbackFailure { get; init; }
        public Exception? ClearFailure { get; init; }
        public Exception? DisposeFailure { get; init; }
        public CancellationToken CommitToken { get; set; }
        public CancellationToken RollbackToken { get; set; }
        public RelationalTransaction? Transaction { get; set; }
        public TaskCompletionSource DisposeEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource? DisposeRelease { get; init; }
    }

    private sealed class Fixture(
        SqliteConnection connection, ServiceProvider services, KanakkupillaDbContext context,
        string? directory = null) : IAsyncDisposable
    {
        public KanakkupillaDbContext Context { get; } = context;

        public static async Task<Fixture> CreateAsync(TransactionProbe probe, bool erasureDatabase = false)
        {
            var directory = erasureDatabase
                ? Path.Combine(Path.GetTempPath(), "kanakkupilla-erasure-cleanup-" + Guid.NewGuid().ToString("N"))
                : null;
            SqliteConnection? connection = null;
            ServiceProvider? provider = null;
            KanakkupillaDbContext? context = null;
            try
            {
                if (directory is not null) Directory.CreateDirectory(directory);
                connection = SqlCipherTestRuntime.CreateConnection(directory is null
                    ? "Data Source=:memory:"
                    : new SqliteConnectionStringBuilder
                    {
                        DataSource = Path.Combine(directory, "kanakkupilla.db"),
                        Pooling = false,
                    }.ToString());
                await connection.OpenAsync();
                var services = new ServiceCollection().AddEntityFrameworkSqlite();
                services.AddSingleton(probe);
                services.AddSingleton<IRelationalTransactionFactory, RecordingTransactionFactory>();
#pragma warning disable EF1001 // Test-only original EF tracker fault injection; no production replacement.
                services.AddScoped<IStateManager, RecordingStateManager>();
#pragma warning restore EF1001
                provider = services.BuildServiceProvider();
                var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
                    .UseSqlite(connection).UseInternalServiceProvider(provider).Options;
                context = new KanakkupillaDbContext(options);
                if (erasureDatabase)
                {
                    probe.RecordingEnabled = false; // Setup migrations are not the tested erasure transaction.
                    try { await context.Database.MigrateAsync(); }
                    finally { probe.RecordingEnabled = true; }
                    probe.Transaction = null;
                }
                return new Fixture(connection, provider, context, directory);
            }
            catch (Exception primary)
            {
                List<Exception> failures = [primary];
                if (context is not null)
                    try { await context.DisposeAsync(); } catch (Exception failure) { failures.Add(failure); }
                if (provider is not null)
                    try { await provider.DisposeAsync(); } catch (Exception failure) { failures.Add(failure); }
                if (connection is not null)
                    try { await connection.DisposeAsync(); } catch (Exception failure) { failures.Add(failure); }
                if (directory is not null && Directory.Exists(directory))
                    try { Directory.Delete(directory, recursive: true); } catch (Exception failure) { failures.Add(failure); }
                if (failures.Count > 1) throw new AggregateException("Erasure fixture setup and cleanup failed.", failures);
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(primary).Throw();
                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            await Context.DisposeAsync();
            await services.DisposeAsync();
            await connection.DisposeAsync();
            if (directory is not null) Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class RecordingTransactionFactory : RelationalTransactionFactory
    {
        private readonly TransactionProbe _probe;

        public RecordingTransactionFactory(RelationalTransactionFactoryDependencies dependencies, TransactionProbe probe)
            : base(dependencies) => _probe = probe;

        public override RelationalTransaction Create(
            IRelationalConnection connection, DbTransaction transaction, Guid transactionId,
            IDiagnosticsLogger<DbLoggerCategory.Database.Transaction> logger, bool transactionOwned)
        {
            var original = new RecordingTransaction(connection, transaction, transactionId, logger,
                transactionOwned, Dependencies.SqlGenerationHelper, _probe);
            _probe.Transaction = original;
            return original;
        }
    }

    private sealed class RecordingTransaction(
        IRelationalConnection connection, DbTransaction transaction, Guid transactionId,
        IDiagnosticsLogger<DbLoggerCategory.Database.Transaction> logger, bool transactionOwned,
        ISqlGenerationHelper sqlGenerationHelper, TransactionProbe probe)
        : RelationalTransaction(connection, transaction, transactionId, logger, transactionOwned, sqlGenerationHelper)
    {
        public override async Task CommitAsync(CancellationToken cancellationToken = default)
        {
            if (!probe.RecordingEnabled) { await base.CommitAsync(cancellationToken); return; }
            probe.Events.Add("commit");
            probe.CommitToken = cancellationToken;
            if (probe.CommitFailure is { } failure)
                throw failure;
            await base.CommitAsync(cancellationToken);
        }

        public override async Task RollbackAsync(CancellationToken cancellationToken = default)
        {
            if (!probe.RecordingEnabled) { await base.RollbackAsync(cancellationToken); return; }
            probe.Events.Add("rollback");
            probe.RollbackToken = cancellationToken;
            await base.RollbackAsync(cancellationToken);
            if (probe.RollbackFailure is { } failure)
                throw failure;
        }

        public override async ValueTask DisposeAsync()
        {
            if (!probe.RecordingEnabled) { await base.DisposeAsync(); return; }
            probe.Events.Add("dispose");
            probe.DisposeEntered.TrySetResult();
            if (probe.DisposeRelease is { } release)
                await release.Task;
            await base.DisposeAsync();
            if (probe.DisposeFailure is { } failure)
                throw failure;
        }
    }

#pragma warning disable EF1001 // EF 10.0.12 tracker seam is confined to this regression helper.
    private sealed class RecordingStateManager : StateManager
    {
        private readonly TransactionProbe _probe;

        public RecordingStateManager(StateManagerDependencies dependencies, TransactionProbe probe)
            : base(dependencies) => _probe = probe;

        public override void Clear(bool resetting)
        {
            base.Clear(resetting);
            if (resetting || !_probe.RecordingEnabled
                || _probe.SkipUnenteredClear && _probe.Transaction is null)
                return;
            _probe.Events.Add("clear");
            if (_probe.ClearFailure is { } failure)
                throw failure;
        }
    }
#pragma warning restore EF1001
}
