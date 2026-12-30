using System.Globalization;
using System.Text.Json;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services.Operations;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed partial class OriginalRequestConnectionTests
{
    public static IEnumerable<object[]> RepositoryBoundaryCases()
    {
        string[] routes = ["goal-add", "goal-update", "goal-revision", "loan-event", "contribution",
            "rule-add", "rule-update", "rule-delete", "progress-update", "price-history",
            "lifecycle-history", "renewal", "tag-add", "tag-update", "tag-delete", "transaction-add",
            "transaction-delete"];
        foreach (var route in routes)
            foreach (var change in new[] { "retirement", "replacement", "presentation", "valid" })
                yield return [route, change];
    }

    [Theory]
    [MemberData(nameof(RepositoryBoundaryCases))]
    public Task Remaining_repository_saves_recheck_the_original_loan_after_their_actual_callback(
        string route, string change) => ObserveRepositoryBoundary(route, change);

    [Theory]
    [InlineData("rule-delete")]
    [InlineData("tag-delete")]
    [InlineData("transaction-delete")]
    public Task Missing_repository_deletes_keep_the_original_no_save_behavior(string route)
        => ObserveRepositoryBoundary(route, "missing");

    [Fact]
    public Task Contribution_duplicate_occurrence_retains_its_original_sqlite_error_chain()
        => ObserveRepositoryBoundary("contribution", "duplicate");

    private static async Task ObserveRepositoryBoundary(string route, string change)
    {
        var fixture = await Fixture.CreateAsync();
        var work = new AppWorkLifetime();
        ServiceProvider? provider = null;
        KanakkupillaDbContext? scopedContext = null;
        DatabaseRequestConnection? originalLoan = null;
        Task? producer = null, bodyTask = null, repositoryTask = null;
        Exception? observationFailure = null, acceptedFailure = null;
        List<Exception> cleanupFailures = [];
        var saves = new RepositoryBoundarySaveEntries();
        var callbackCalls = 0;
        try
        {
            var seed = await SeedRepositoryBoundary(fixture.Context);
            var targetId = change == "missing" ? Guid.NewGuid() : route switch
            {
                "goal-update" => seed.Goal,
                "rule-update" or "rule-delete" => seed.Rule,
                "progress-update" => seed.User,
                "tag-update" or "tag-delete" => seed.Tag,
                "transaction-delete" => seed.FreeTransaction,
                _ => Guid.NewGuid()
            };
            var targetTable = RepositoryBoundaryTable(route);
            var before = ReadRepositoryBoundaryState(fixture.Connection);
            var originalHistory = ReadOriginalMainHistory(fixture.Connection);
            var originalHandle = fixture.Connection.Handle;
            void AtActualMutation()
            {
                callbackCalls++;
                Assert.NotNull(originalLoan);
                Assert.Same(fixture.Connection, scopedContext!.Database.GetDbConnection());
                Assert.Same(originalHandle, fixture.Connection.Handle);
                if (change == "retirement") originalLoan!.Dispose();
                if (change == "replacement") fixture.Replacements.InvalidateBeforeReplacement();
                if (change == "presentation") fixture.Coordinator.InvalidateLifecycle();
            }
            var clockRoute = route is "goal-update" or "rule-update";
            var clock = new RepositoryBoundaryClock(clockRoute ? AtActualMutation : null);
            void OnTracking(EntityEntry entry)
            {
                if (clockRoute || entry.Metadata.GetTableName() != targetTable) return;
                var key = entry.Property(targetTable == "SetupProgress" ? "UserId" : "Id").CurrentValue;
                var expectedState = route.EndsWith("-delete", StringComparison.Ordinal)
                    ? EntityState.Deleted : route.EndsWith("-update", StringComparison.Ordinal)
                        ? EntityState.Modified : EntityState.Added;
                // FindAsync can track Unchanged before Remove; detached Update can track Modified directly.
                if (key is Guid id && id == targetId && entry.State == expectedState) AtActualMutation();
            }
            provider = new ServiceCollection()
                .AddSingleton<TimeProvider>(clock)
                .AddScoped(_ =>
                {
                    var context = new KanakkupillaDbContext(new DbContextOptionsBuilder<KanakkupillaDbContext>()
                        .UseSqlite(fixture.Connection).AddInterceptors(saves).Options);
                    scopedContext = context;
                    context.ChangeTracker.Tracked += (_, tracked) => OnTracking(tracked.Entry);
                    context.ChangeTracker.StateChanged += (_, changed) => OnTracking(changed.Entry);
                    return context;
                })
                .AddScoped(services =>
                {
                    var loan = new DatabaseRequestConnection(
                        services.GetRequiredService<KanakkupillaDbContext>(), fixture.Requests, fixture.Baseline);
                    originalLoan = loan;
                    return loan;
                })
                // Match production's constructor resolution: every repository gets this scope's SAME loan.
                .AddScoped<IGoalRepository, GoalRepository>()
                .AddScoped<IGoalRevisionRepository, GoalRevisionRepository>()
                .AddScoped<ILoanEmiServicingEventRepository, LoanEmiServicingEventRepository>()
                .AddScoped<IRecurringContributionRepository, RecurringContributionRepository>()
                .AddScoped<IRecurringTransactionRepository, RecurringTransactionRepository>()
                .AddScoped<ISetupProgressRepository, SetupProgressRepository>()
                .AddScoped<ISubscriptionHistoryRepository, SubscriptionHistoryRepository>()
                .AddScoped<ISubscriptionRenewalRepository, SubscriptionRenewalRepository>()
                .AddScoped<ITagRepository, TagRepository>()
                .AddScoped<ITransactionRepository, TransactionRepository>()
                .BuildServiceProvider();
            var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(),
                fixture.Coordinator, work, fixture.Requests);
            async Task Invoke(IServiceProvider services, CancellationToken ct)
            {
                Assert.Same(scopedContext, services.GetRequiredService<KanakkupillaDbContext>());
                Assert.Same(originalLoan, services.GetRequiredService<DatabaseRequestConnection>());
                repositoryTask = await PrepareRepositoryBoundaryCall(services, route, change, seed, targetId, ct);
                await repositoryTask;
            }
            producer = runner.RunAsync<IServiceProvider>((services, ct) => bodyTask = Invoke(services, ct),
                CancellationToken.None);
            var operationFailure = await Record.ExceptionAsync(() => producer);
            Assert.NotNull(repositoryTask);
            Assert.NotNull(bodyTask);
            var repositoryFailure = await Record.ExceptionAsync(() => repositoryTask!);
            var bodyFailure = await Record.ExceptionAsync(() => bodyTask!);
            Assert.Equal(change == "missing" ? 0 : 1, callbackCalls);
            Assert.Same(originalHandle, fixture.Connection.Handle);
            var after = ReadRepositoryBoundaryState(fixture.Connection);
            if (change is "retirement" or "replacement" or "duplicate")
            {
                var failure = Assert.IsType<InvalidOperationException>(repositoryFailure);
                Assert.Same(failure, bodyFailure);
                Assert.Same(failure, operationFailure);
                if (change == "duplicate")
                {
                    Assert.Equal("This contribution occurrence was already recorded or no longer matches its schedule.",
                        failure.Message);
                    var update = Assert.IsType<DbUpdateException>(failure.InnerException);
                    Assert.Equal(19, Assert.IsType<SqliteException>(update.InnerException).SqliteErrorCode);
                }
                else Assert.Null(failure.InnerException); // Original owner refusal is not the constraint wrapper.
                acceptedFailure = failure;
                Assert.Equal(change == "duplicate" ? 1 : 0, saves.Entries);
                Assert.Equal(before, after);
            }
            else
            {
                Assert.Null(repositoryFailure);
                Assert.Null(bodyFailure);
                Assert.Null(operationFailure);
                Assert.Equal(change == "missing" ? 0 : 1, saves.Entries);
                if (change == "missing") Assert.Equal(before, after);
                else AssertRepositoryBoundaryMutation(before, after, route, targetId, clock.Now.UtcTicks);
            }
            Assert.Equal(change == "presentation" ? 1 : 0, fixture.Coordinator.Generation);
            Assert.Equal(change == "replacement" ? 1 : 0, fixture.Replacements.Generation);
            Assert.Equal(originalHistory, ReadOriginalMainHistory(fixture.Connection));
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            var joined = new HashSet<Task>(ReferenceEqualityComparer.Instance);
            foreach (var task in new[] { repositoryTask, bodyTask, producer })
            {
                if (task is null || !joined.Add(task)) continue;
                var failure = await Record.ExceptionAsync(() => task);
                if (failure is not null && !ReferenceEquals(failure, acceptedFailure)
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
            throw new AggregateException("Repository boundary observation and settlement failed.", cleanupFailures);
    }

    // Returns the actual mutation Task without awaiting it; the caller retains it before observation/cleanup.
    private static async Task<Task> PrepareRepositoryBoundaryCall(IServiceProvider services, string route,
        string change, RepositoryBoundarySeed seed, Guid id, CancellationToken ct)
    {
        var day = new DateOnly(2026, 10, 17);
        var now = new DateTime(2026, 10, 17, 8, 0, 0, DateTimeKind.Utc);
        switch (route)
        {
            case "goal-add":
                return services.GetRequiredService<IGoalRepository>().AddAsync(new Goal
                {
                    Id = id,
                    UserId = seed.User,
                    Name = "Boundary addition",
                    TargetAmount = 42m,
                    StartDate = day,
                    CreatedAtUtc = now
                }, ct);
            case "goal-update":
                var goals = services.GetRequiredService<IGoalRepository>();
                var goal = await goals.GetByIdAsync(id, ct);
                Assert.NotNull(goal); goal!.TargetAmount = 42m;
                return goals.UpdateAsync(goal, ct);
            case "goal-revision":
                return services.GetRequiredService<IGoalRevisionRepository>().AddAsync(
                new GoalRevision
                {
                    Id = id,
                    UserId = seed.User,
                    GoalId = seed.Goal,
                    Sequence = 2,
                    Name = "Boundary addition",
                    TargetAmount = 42m,
                    StartDate = day,
                    EffectiveFromDate = day,
                    RecordedAtUtc = now,
                    RevisionKind = GoalRevisionKind.Updated
                }, ct);
            case "loan-event":
                return services.GetRequiredService<ILoanEmiServicingEventRepository>().AddAsync(
                new LoanEmiServicingEvent
                {
                    Id = id,
                    UserId = seed.User,
                    LoanEmiId = seed.Loan,
                    EventType = LoanEmiEventType.ClosedExternally,
                    EffectiveDate = day,
                    PreviousOutstandingAmount = 100m,
                    PreviousEmiAmount = 10m,
                    PreviousRemainingMonths = 10,
                    PreviousIsActive = true,
                    Note = "Boundary addition",
                    RecordedAtUtc = now
                }, ct);
            case "contribution":
                return services.GetRequiredService<IRecurringContributionRepository>().AddAsync(
                new RecurringContribution
                {
                    Id = id,
                    UserId = seed.User,
                    RecurringSavingId = seed.Saving,
                    TransactionId = seed.FreeTransaction,
                    Amount = 42m,
                    OccurrenceDate = change == "duplicate" ? day.AddDays(-1) : day,
                    CreatedAtUtc = now
                }, ct);
            case "rule-add":
                return services.GetRequiredService<IRecurringTransactionRepository>().AddAsync(
                new RecurringTransaction
                {
                    Id = id,
                    AccountId = seed.Account,
                    Amount = 42m,
                    Category = "Boundary addition",
                    Frequency = Frequency.Monthly,
                    StartDate = day,
                    CreatedAtUtc = now
                }, ct);
            case "rule-update":
                var rules = services.GetRequiredService<IRecurringTransactionRepository>();
                var rule = await rules.GetByIdAsync(id, ct);
                Assert.NotNull(rule); rule!.Amount = 42m;
                return rules.UpdateAsync(rule, ct);
            case "rule-delete": return services.GetRequiredService<IRecurringTransactionRepository>().DeleteAsync(id, ct);
            case "progress-update":
                var progress = services.GetRequiredService<ISetupProgressRepository>();
                var row = await progress.GetByUserIdAsync(id, ct);
                Assert.NotNull(row); row!.State = SetupState.InProgress; row.LastModifiedAtUtc = now;
                return progress.UpdateAsync(row, ct);
            case "price-history":
                return services.GetRequiredService<ISubscriptionHistoryRepository>().AddPriceChangeAsync(
                new SubscriptionPriceChange
                {
                    Id = id,
                    UserId = seed.User,
                    SubscriptionId = seed.Subscription,
                    PreviousAmount = 10m,
                    PreviousCurrency = Currency.INR,
                    NewAmount = 42m,
                    EffectiveDate = day,
                    Reason = "Boundary addition",
                    RecordedAtUtc = now
                }, ct);
            case "lifecycle-history":
                return services.GetRequiredService<ISubscriptionHistoryRepository>().AddLifecycleEventAsync(
                new SubscriptionLifecycleEvent
                {
                    Id = id,
                    UserId = seed.User,
                    SubscriptionId = seed.Subscription,
                    EventType = SubscriptionLifecycleEventType.CancellationScheduled,
                    EffectiveDate = day,
                    Note = "Boundary addition",
                    RecordedAtUtc = now
                }, ct);
            case "renewal":
                return services.GetRequiredService<ISubscriptionRenewalRepository>().AddAsync(
                new SubscriptionRenewal
                {
                    Id = id,
                    UserId = seed.User,
                    SubscriptionId = seed.Subscription,
                    TransactionId = seed.FreeTransaction,
                    Amount = 42m,
                    OccurrenceDate = day,
                    RecordedAtUtc = now
                }, ct);
            case "tag-add":
                return services.GetRequiredService<ITagRepository>().AddAsync(
                new Tag { Id = id, Name = "Boundary addition", ColorHex = "#123456", CreatedAtUtc = now }, ct);
            case "tag-update":
                var tags = services.GetRequiredService<ITagRepository>();
                var tag = await tags.GetByIdAsync(id, ct);
                Assert.NotNull(tag); tag!.Name = "Boundary update";
                return tags.UpdateAsync(tag, ct);
            case "tag-delete": return services.GetRequiredService<ITagRepository>().DeleteAsync(id, ct);
            case "transaction-add":
                return services.GetRequiredService<ITransactionRepository>().AddAsync(
                new Transaction
                {
                    Id = id,
                    AccountId = seed.Account,
                    Amount = 42m,
                    Category = "Boundary addition",
                    TransactionDate = day,
                    CreatedAtUtc = now
                }, ct);
            case "transaction-delete": return services.GetRequiredService<ITransactionRepository>().DeleteAsync(id, ct);
            default: throw new ArgumentOutOfRangeException(nameof(route));
        }
    }

    private static async Task<RepositoryBoundarySeed> SeedRepositoryBoundary(KanakkupillaDbContext context)
    {
        var seed = new RepositoryBoundarySeed(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var day = new DateOnly(2026, 10, 16);
        var now = new DateTime(2026, 10, 16, 8, 0, 0, DateTimeKind.Utc);
        var contributionTransaction = Guid.NewGuid();
        var renewalTransaction = Guid.NewGuid();
        var transactionRule = Guid.NewGuid();
        context.Users.Add(new User { Id = seed.User, DisplayName = "Repository owner" });
        context.Accounts.Add(new Account { Id = seed.Account, UserId = seed.User, Name = "Boundary account", CreatedAtUtc = now });
        context.Goals.Add(new Goal
        {
            Id = seed.Goal,
            UserId = seed.User,
            Name = "Original goal",
            TargetAmount = 100m,
            StartDate = day,
            CreatedAtUtc = now
        });
        context.GoalRevisions.Add(new GoalRevision
        {
            Id = Guid.NewGuid(),
            UserId = seed.User,
            GoalId = seed.Goal,
            Sequence = 1,
            Name = "Original goal",
            TargetAmount = 100m,
            StartDate = day,
            EffectiveFromDate = day,
            RecordedAtUtc = now
        });
        context.LoanEmis.Add(new LoanEmi
        {
            Id = seed.Loan,
            UserId = seed.User,
            Name = "Boundary loan",
            PrincipalAmount = 100m,
            OutstandingAmount = 100m,
            EmiAmount = 10m,
            OriginalTenureMonths = 10,
            RemainingMonths = 10,
            StartDate = day,
            CreatedAtUtc = now
        });
        context.LoanEmiServicingEvents.Add(new LoanEmiServicingEvent
        {
            Id = Guid.NewGuid(),
            UserId = seed.User,
            LoanEmiId = seed.Loan,
            EventType = LoanEmiEventType.Reopened,
            EffectiveDate = day,
            NewOutstandingAmount = 100m,
            NewEmiAmount = 10m,
            NewRemainingMonths = 10,
            NewIsActive = true,
            Note = "Original event",
            RecordedAtUtc = now
        });
        context.Subscriptions.Add(new Subscription
        {
            Id = seed.Subscription,
            UserId = seed.User,
            Name = "Boundary subscription",
            Amount = 10m,
            NextBillingDate = day,
            CreatedAtUtc = now
        });
        context.SubscriptionPriceChanges.Add(new SubscriptionPriceChange
        {
            Id = Guid.NewGuid(),
            UserId = seed.User,
            SubscriptionId = seed.Subscription,
            IsInitial = true,
            NewAmount = 10m,
            EffectiveDate = day,
            Reason = "Original price",
            RecordedAtUtc = now
        });
        context.SubscriptionLifecycleEvents.Add(new SubscriptionLifecycleEvent
        {
            Id = Guid.NewGuid(),
            UserId = seed.User,
            SubscriptionId = seed.Subscription,
            EffectiveDate = day,
            Note = "Original lifecycle",
            RecordedAtUtc = now
        });
        context.RecurringSavings.Add(new RecurringSaving
        {
            Id = seed.Saving,
            UserId = seed.User,
            Name = "Boundary saving",
            Amount = 10m,
            CreatedAtUtc = now
        });
        foreach (var id in new[] { contributionTransaction, renewalTransaction, seed.FreeTransaction })
            context.Transactions.Add(new Transaction
            {
                Id = id,
                AccountId = seed.Account,
                Amount = 10m,
                Category = "Original transaction",
                TransactionDate = day,
                CreatedAtUtc = now,
                RecurringTransactionId = id == seed.FreeTransaction ? transactionRule : null
            });
        context.RecurringContributions.Add(new RecurringContribution
        {
            Id = Guid.NewGuid(),
            UserId = seed.User,
            RecurringSavingId = seed.Saving,
            TransactionId = contributionTransaction,
            Amount = 10m,
            OccurrenceDate = day,
            CreatedAtUtc = now
        });
        context.SubscriptionRenewals.Add(new SubscriptionRenewal
        {
            Id = Guid.NewGuid(),
            UserId = seed.User,
            SubscriptionId = seed.Subscription,
            TransactionId = renewalTransaction,
            Amount = 10m,
            OccurrenceDate = day,
            RecordedAtUtc = now
        });
        context.RecurringTransactions.Add(new RecurringTransaction
        {
            Id = seed.Rule,
            AccountId = seed.Account,
            Amount = 10m,
            Category = "Original rule",
            Frequency = Frequency.Monthly,
            StartDate = day,
            CreatedAtUtc = now
        }); // No generated children: delete has no cascade side effect.
        context.RecurringTransactions.Add(new RecurringTransaction
        {
            Id = transactionRule,
            AccountId = seed.Account,
            Amount = 10m,
            Category = "Generated transaction rule",
            Frequency = Frequency.Monthly,
            StartDate = day,
            CreatedAtUtc = now
        }); // The separate generated transaction is legitimately deletable.
        context.Tags.Add(new Tag { Id = seed.Tag, Name = "Original tag", ColorHex = "#654321", CreatedAtUtc = now });
        context.SetupProgress.Add(new SetupProgress { UserId = seed.User, LastModifiedAtUtc = now });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        return seed;
    }

    private static string RepositoryBoundaryTable(string route) => route switch
    {
        "goal-add" or "goal-update" => "Goals",
        "goal-revision" => "GoalRevisions",
        "loan-event" => "LoanEmiServicingEvents",
        "contribution" => "RecurringContributions",
        "rule-add" or "rule-update" or "rule-delete" => "RecurringTransactions",
        "progress-update" => "SetupProgress",
        "price-history" => "SubscriptionPriceChanges",
        "lifecycle-history" => "SubscriptionLifecycleEvents",
        "renewal" => "SubscriptionRenewals",
        "tag-add" or "tag-update" or "tag-delete" => "Tags",
        "transaction-add" or "transaction-delete" => "Transactions",
        _ => throw new ArgumentOutOfRangeException(nameof(route))
    };

    private static RepositoryBoundaryRow[] ReadRepositoryBoundaryState(SqliteConnection connection)
    {
        List<RepositoryBoundaryRow> rows = [];
        string[] tables = ["Users", "Accounts", "Goals", "GoalRevisions", "LoanEmis", "LoanEmiServicingEvents",
            "RecurringSavings", "RecurringContributions", "RecurringTransactions", "SetupProgress", "Subscriptions",
            "SubscriptionPriceChanges", "SubscriptionLifecycleEvents", "SubscriptionRenewals", "Tags", "Transactions"];
        foreach (var table in tables)
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT * FROM \"{table}\";"; // Fixed source roster, never an input identifier.
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                Dictionary<string, object?> values = [];
                for (var i = 0; i < reader.FieldCount; i++)
                    values.Add(reader.GetName(i), reader.IsDBNull(i) ? null : reader.GetValue(i));
                var key = reader.GetGuid(reader.GetOrdinal(table == "SetupProgress" ? "UserId" : "Id"));
                rows.Add(new(table, key, JsonSerializer.Serialize(values)));
            }
        }
        return rows.OrderBy(row => row.Table, StringComparer.Ordinal)
            .ThenBy(row => row.Id.ToString("D"), StringComparer.Ordinal).ToArray();
    }

    private static void AssertRepositoryBoundaryMutation(RepositoryBoundaryRow[] before,
        RepositoryBoundaryRow[] after, string route, Guid id, long nowTicks)
    {
        var table = RepositoryBoundaryTable(route);
        Assert.Equal(before.Where(row => row.Table != table || row.Id != id),
            after.Where(row => row.Table != table || row.Id != id));
        if (route.EndsWith("-delete", StringComparison.Ordinal))
        {
            Assert.Single(before, row => row.Table == table && row.Id == id);
            Assert.DoesNotContain(after, row => row.Table == table && row.Id == id);
            return;
        }
        var target = Assert.Single(after, row => row.Table == table && row.Id == id);
        using var actual = JsonDocument.Parse(target.Values);
        var value = actual.RootElement;
        if (route.EndsWith("-update", StringComparison.Ordinal))
        {
            var original = Assert.Single(before, row => row.Table == table && row.Id == id);
            using var prior = JsonDocument.Parse(original.Values);
            string[] changed = route switch
            {
                "goal-update" => ["TargetAmount", "LastModifiedAtUtc"],
                "rule-update" => ["Amount", "LastModifiedAtUtc"],
                "progress-update" => ["State", "LastModifiedAtUtc"],
                _ => ["Name"]
            };
            Assert.Equal(prior.RootElement.EnumerateObject().Where(p => !changed.Contains(p.Name)).Select(p => p.ToString()),
                value.EnumerateObject().Where(p => !changed.Contains(p.Name)).Select(p => p.ToString()));
            if (route is "goal-update" or "rule-update") Assert.Equal(42m,
                decimal.Parse(value.GetProperty(route == "goal-update" ? "TargetAmount" : "Amount").ToString(), CultureInfo.InvariantCulture));
            else if (route == "progress-update") Assert.Equal("InProgress", value.GetProperty("State").GetString());
            else Assert.Equal("Boundary update", value.GetProperty("Name").GetString());
            if (route != "tag-update") Assert.Equal(nowTicks,
                DateTime.Parse(value.GetProperty("LastModifiedAtUtc").GetString()!, CultureInfo.InvariantCulture).Ticks);
            return;
        }
        Assert.DoesNotContain(before, row => row.Table == table && row.Id == id);
        var marker = route switch
        {
            "loan-event" or "lifecycle-history" => "Note",
            "price-history" => "Reason",
            "rule-add" or "transaction-add" => "Category",
            "contribution" or "renewal" => null,
            _ => "Name"
        };
        if (marker is not null) Assert.Equal("Boundary addition", value.GetProperty(marker).GetString());
        var amount = route switch
        {
            "goal-add" or "goal-revision" => "TargetAmount",
            "price-history" => "NewAmount",
            "rule-add" or "transaction-add" or "contribution" or "renewal" => "Amount",
            _ => null
        };
        if (amount is not null) Assert.Equal(42m, decimal.Parse(value.GetProperty(amount).ToString(), CultureInfo.InvariantCulture));
        var timestamp = route is "goal-add" or "rule-add" or "tag-add" or "transaction-add" or "contribution"
            ? "CreatedAtUtc" : "RecordedAtUtc";
        Assert.Equal(nowTicks, DateTime.Parse(value.GetProperty(timestamp).GetString()!, CultureInfo.InvariantCulture).Ticks);
    }

    private sealed record RepositoryBoundarySeed(Guid User, Guid Account, Guid Goal, Guid Loan,
        Guid Subscription, Guid Saving, Guid Rule, Guid Tag, Guid FreeTransaction);
    private sealed record RepositoryBoundaryRow(string Table, Guid Id, string Values);
    private sealed class RepositoryBoundaryClock(Action? callback) : TimeProvider
    {
        private Action? _callback = callback;
        public DateTimeOffset Now { get; } = new(2026, 10, 17, 8, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() { Interlocked.Exchange(ref _callback, null)?.Invoke(); return Now; }
    }
    private sealed class RepositoryBoundarySaveEntries : SaveChangesInterceptor
    {
        public int Entries { get; private set; }
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        { Entries++; return ValueTask.FromResult(result); }
    }
}
