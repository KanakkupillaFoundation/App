using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Kanakkupilla.Infrastructure.Services.Operations;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed partial class OriginalRequestConnectionTests
{
    public static IEnumerable<object[]> StatementSaveBoundaryCases()
    {
        foreach (var route in new[] { "import", "apply", "bulk", "dismiss", "undo", "alias" })
            foreach (var change in new[] { "retirement", "replacement", "presentation", "valid" })
                yield return [route, change];
    }

    [Theory]
    [MemberData(nameof(StatementSaveBoundaryCases))]
    public Task Statement_saves_recheck_the_same_loan_after_the_original_final_callback(
        string route, string change) => ObserveStatementSaveBoundary(route, change);

    [Fact]
    public Task Unchanged_statement_alias_preserves_the_original_no_save_path()
        => ObserveStatementSaveBoundary("alias", "no-op");

    private static async Task ObserveStatementSaveBoundary(string route, string change)
    {
        var fixture = await Fixture.CreateAsync();
        var work = new AppWorkLifetime();
        var previews = new StatementImportPreviewStore();
        ServiceProvider? provider = null;
        KanakkupillaDbContext? scopedContext = null;
        DatabaseRequestConnection? originalLoan = null;
        Task? producer = null, bodyTask = null, serviceTask = null;
        StatementImportResultDto? importResult = null;
        Exception? observationFailure = null, acceptedRefusal = null;
        List<Exception> cleanupFailures = [];
        var saves = new RepositoryBoundarySaveEntries();
        var callbackCalls = 0;
        var observedId = Guid.Empty;
        try
        {
            var seed = await SeedStatementSaveBoundary(fixture.Context, previews, route);
            var before = ReadStatementSaveBoundaryState(fixture.Connection);
            var beforeBalance = await StatementBoundaryBalance(fixture.Context, seed.Account);
            var originalHistory = ReadOriginalMainHistory(fixture.Connection);
            var originalHandle = fixture.Connection.Handle;
            void AtActualMutation(Guid id)
            {
                callbackCalls++;
                observedId = id;
                Assert.NotNull(originalLoan);
                Assert.Same(fixture.Connection, scopedContext!.Database.GetDbConnection());
                Assert.Same(originalHandle, fixture.Connection.Handle);
                if (change == "retirement") originalLoan!.Dispose();
                if (change == "replacement") fixture.Replacements.InvalidateBeforeReplacement();
                if (change == "presentation") fixture.Coordinator.InvalidateLifecycle();
            }
            var clock = new RepositoryBoundaryClock(route == "alias" ? () => AtActualMutation(seed.Alias) : null);
            var action = route == "dismiss" ? StatementReviewAction.Dismissed
                : route == "undo" ? StatementReviewAction.Undone : StatementReviewAction.Applied;
            provider = new ServiceCollection()
                .AddSingleton<TimeProvider>(clock)
                .AddSingleton(previews)
                .AddScoped(_ =>
                {
                    var context = new KanakkupillaDbContext(new DbContextOptionsBuilder<KanakkupillaDbContext>()
                        .UseSqlite(fixture.Connection).AddInterceptors(saves).Options);
                    scopedContext = context;
                    context.ChangeTracker.Tracked += (_, tracked) =>
                    {
                        if (tracked.Entry.State != EntityState.Added) return; // Ignore real lookup tracking.
                        if (route == "import" && tracked.Entry.Entity is StatementImport statement
                            && statement.AccountId == seed.Account && statement.UserId == seed.User
                            && statement.SourceFileName == "boundary.ofx") AtActualMutation(statement.Id);
                        if (route is "apply" or "bulk" or "dismiss" or "undo"
                            && tracked.Entry.Entity is StatementReviewDecision decision
                            && decision.StatementImportRowId == seed.Row && decision.Action == action)
                            AtActualMutation(decision.Id);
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
                .AddScoped<IUserRepository, UserRepository>()
                .AddScoped<ICurrentUserProvider, CurrentUserProvider>()
                .AddScoped<IUnitOfWork, EfUnitOfWork>()
                .AddScoped<IStatementImportService, StatementImportService>()
                .AddScoped<IStatementReviewService, StatementReviewService>()
                .BuildServiceProvider();
            var runner = new ScopedDataOperationRunner(provider.GetRequiredService<IServiceScopeFactory>(),
                fixture.Coordinator, work, fixture.Requests);
            async Task Invoke(IServiceProvider services, CancellationToken ct)
            {
                Assert.Same(scopedContext, services.GetRequiredService<KanakkupillaDbContext>());
                Assert.Same(originalLoan, services.GetRequiredService<DatabaseRequestConnection>());
                if (route == "import")
                {
                    var task = services.GetRequiredService<IStatementImportService>().CommitAsync(seed.Preview, ct);
                    serviceTask = task;
                    importResult = await task;
                    return;
                }
                var review = services.GetRequiredService<IStatementReviewService>();
                serviceTask = route switch
                {
                    "apply" => review.ApplyAsync(new StatementReviewApplyRequest(seed.Row,
                        "groceries", ["reviewed"], true, "Fresh Market"), ct),
                    "bulk" => review.ApplySuggestedBulkAsync([seed.Row], ct),
                    "dismiss" => review.DismissAsync(seed.Row, ct),
                    "undo" => review.UndoLatestAsync(ct),
                    "alias" => review.SetAliasActiveAsync(seed.Alias, change == "no-op", ct),
                    _ => throw new ArgumentOutOfRangeException(nameof(route))
                };
                await serviceTask;
            }
            producer = runner.RunAsync<IServiceProvider>((services, ct) => bodyTask = Invoke(services, ct),
                CancellationToken.None);
            var operationFailure = await Record.ExceptionAsync(() => producer);
            Assert.NotNull(serviceTask);
            Assert.NotNull(bodyTask);
            var serviceFailure = await Record.ExceptionAsync(() => serviceTask!);
            var bodyFailure = await Record.ExceptionAsync(() => bodyTask!);
            Assert.Equal(change == "no-op" ? 0 : 1, callbackCalls);
            Assert.Same(originalHandle, fixture.Connection.Handle);
            var after = ReadStatementSaveBoundaryState(fixture.Connection);
            if (change is "retirement" or "replacement")
            {
                Assert.IsType<InvalidOperationException>(serviceFailure);
                Assert.Same(serviceFailure, bodyFailure);
                Assert.Same(serviceFailure, operationFailure);
                acceptedRefusal = serviceFailure;
                Assert.Equal(0, saves.Entries); // A pre-commit refusal or rollback alone cannot satisfy this assertion.
                Assert.Equal(before, after);
                Assert.Null(importResult);
            }
            else
            {
                Assert.Null(serviceFailure);
                Assert.Null(bodyFailure);
                Assert.Null(operationFailure);
                Assert.Equal(change == "no-op" ? 0 : 1, saves.Entries);
                if (change == "no-op") Assert.Equal(before, after);
                else await AssertStatementSaveBoundaryResult(fixture.Context, seed, before, after,
                    route, observedId, clock.Now.UtcTicks, importResult);
            }
            if (route == "import")
            {
                // Observe consumed ownership only after the original Commit/finally Task has settled.
                var unexpected = previews.Take(seed.Preview, seed.User);
                try { Assert.Null(unexpected); }
                finally
                {
                    if (unexpected is not null) CryptographicOperations.ZeroMemory(unexpected.State.Bytes);
                }
            }
            Assert.Equal(change == "presentation" ? 1 : 0, fixture.Coordinator.Generation);
            Assert.Equal(change == "replacement" ? 1 : 0, fixture.Replacements.Generation);
            Assert.Equal(originalHistory, ReadOriginalMainHistory(fixture.Connection));
            var expectedBalance = route == "import" && change is ("valid" or "presentation")
                ? -40m : beforeBalance;
            Assert.Equal(expectedBalance, await StatementBoundaryBalance(fixture.Context, seed.Account));
        }
        catch (Exception failure) { observationFailure = failure; }
        finally
        {
            var joined = new HashSet<Task>(ReferenceEqualityComparer.Instance);
            foreach (var task in new[] { serviceTask, bodyTask, producer })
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
            try { previews.Invalidate(); } catch (Exception failure) { cleanupFailures.Add(failure); }
            if (provider is not null)
                try { await provider.DisposeAsync(); } catch (Exception failure) { cleanupFailures.Add(failure); }
            try { await fixture.DisposeAsync(); } catch (Exception failure) { cleanupFailures.Add(failure); }
        }
        if (observationFailure is not null) cleanupFailures.Insert(0, observationFailure);
        if (cleanupFailures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(cleanupFailures[0]).Throw();
        if (cleanupFailures.Count > 1)
            throw new AggregateException("Statement save-boundary observation and settlement failed.", cleanupFailures);
    }

    private static async Task<StatementSaveBoundarySeed> SeedStatementSaveBoundary(
        KanakkupillaDbContext context, StatementImportPreviewStore previews, string route)
    {
        var user = Guid.NewGuid();
        var account = Guid.NewGuid();
        var clock = new RepositoryBoundaryClock(null);
        context.Users.Add(new User { Id = user, DisplayName = "Statement boundary owner" });
        await context.SaveChangesAsync();
        await LegacyMigrationSeeder.InsertAccountAsync(context, user, account, "Statement boundary account");
        var users = new CurrentUserProvider(new UserRepository(context, clock));
        var import = new StatementImportService(context, users, new EfUnitOfWork(context), clock, previews);
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(StatementSaveBoundaryOfx));
        var preview = await import.PreviewOfxAsync(input, "boundary.ofx", account);
        Assert.True(preview.CanCommit, string.Join(' ', preview.Errors));
        Assert.Equal(1, preview.ImportCount);
        if (route == "import")
            return new(user, account, preview.PreviewId, Guid.Empty, Guid.Empty, Guid.Empty, Guid.Empty, 0);
        await import.CommitAsync(preview.PreviewId);
        context.ChangeTracker.Clear();
        var row = await context.StatementImportRows.AsNoTracking().SingleAsync();
        var activeTransaction = row.TransactionId;
        var latest = (await context.Transactions.AsNoTracking().SingleAsync()).CreatedAtUtc.Ticks;
        var aliasId = Guid.Empty;
        var priorDecision = Guid.Empty;
        if (route == "undo")
        {
            var review = new StatementReviewService(context, users, new EfUnitOfWork(context), clock);
            await review.ApplyAsync(new StatementReviewApplyRequest(row.Id,
                "groceries", ["reviewed"], true, "Fresh Market"));
            context.ChangeTracker.Clear();
            var decision = await context.StatementReviewDecisions.AsNoTracking().SingleAsync();
            priorDecision = decision.Id;
            activeTransaction = decision.TransactionId;
            latest = decision.RecordedAtUtc.Ticks;
            aliasId = await context.MerchantAliases.Select(alias => alias.Id).SingleAsync();
        }
        if (route is "bulk" or "alias")
        {
            aliasId = Guid.NewGuid();
            var prior = new DateTime(2026, 10, 16, 8, 0, 0, DateTimeKind.Utc);
            context.MerchantAliases.Add(new MerchantAlias
            {
                Id = aliasId,
                UserId = user,
                TransactionType = TransactionType.Expense,
                AliasText = "Fresh Market",
                NormalizedAlias = "FRESH MARKET",
                Category = "groceries",
                Labels = "reviewed",
                IsActive = true,
                CreatedAtUtc = prior,
                UpdatedAtUtc = prior
            });
            await context.SaveChangesAsync();
        }
        context.ChangeTracker.Clear();
        return new(user, account, Guid.Empty, row.Id, activeTransaction, aliasId, priorDecision, latest);
    }

    private const string StatementSaveBoundaryOfx = """
        <?xml version="1.0" encoding="UTF-8"?>
        <?OFX OFXHEADER="200" VERSION="220" SECURITY="NONE" OLDFILEUID="NONE" NEWFILEUID="NONE"?>
        <OFX><BANKMSGSRSV1><STMTTRNRS>
          <STATUS><CODE>0</CODE><SEVERITY>INFO</SEVERITY></STATUS>
          <STMTRS><CURDEF>INR</CURDEF>
            <BANKACCTFROM><BANKID>TEST</BANKID><ACCTID>12345678</ACCTID><ACCTTYPE>CHECKING</ACCTTYPE></BANKACCTFROM>
            <BANKTRANLIST><DTSTART>20261016000000.000[0:GMT]</DTSTART><DTEND>20261016235959.000[0:GMT]</DTEND>
              <STMTTRN><TRNTYPE>DEBIT</TRNTYPE><DTPOSTED>20261016120000.000[0:GMT]</DTPOSTED>
                <TRNAMT>-40.00</TRNAMT><FITID>BOUNDARY-STATEMENT-1</FITID><NAME>Fresh Market weekly order</NAME></STMTTRN>
            </BANKTRANLIST>
            <LEDGERBAL><BALAMT>-40.00</BALAMT><DTASOF>20261016235959.000[0:GMT]</DTASOF></LEDGERBAL>
          </STMTRS>
        </STMTTRNRS></BANKMSGSRSV1></OFX>
        """;

    private static string[] ReadStatementSaveBoundaryState(SqliteConnection connection)
    {
        // Reuse the prior accepted partial's full financial/user controls; no fixture copy.
        var rows = ReadRepositoryBoundaryState(connection).Select(row => row.Table + ":" + row.Values).ToList();
        foreach (var table in new[] { "LedgerEntries", "TransactionTags", "TransactionSplits", "StatementImports",
                     "StatementImportRows", "StatementReviewDecisions", "MerchantAliases" })
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT * FROM \"{table}\";"; // Fixed test roster; no input identifier.
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                Dictionary<string, object?> values = [];
                for (var index = 0; index < reader.FieldCount; index++)
                    values.Add(reader.GetName(index), reader.IsDBNull(index) ? null : reader.GetValue(index));
                rows.Add(table + ":" + JsonSerializer.Serialize(values));
            }
        }
        return rows.Order(StringComparer.Ordinal).ToArray();
    }

    private static Task<decimal> StatementBoundaryBalance(KanakkupillaDbContext context, Guid account)
        => context.LedgerEntries.AsNoTracking().Where(entry => entry.AccountId == account)
            .SumAsync(entry => entry.Direction == LedgerDirection.Credit ? entry.Amount : -entry.Amount);

    private static async Task AssertStatementSaveBoundaryResult(KanakkupillaDbContext context,
        StatementSaveBoundarySeed seed, string[] before, string[] after, string route, Guid observedId,
        long nowTicks, StatementImportResultDto? importResult)
    {
        if (route == "alias")
        {
            Assert.Equal(before.Where(row => !row.StartsWith("MerchantAliases:", StringComparison.Ordinal)),
                after.Where(row => !row.StartsWith("MerchantAliases:", StringComparison.Ordinal)));
            using var oldJson = JsonDocument.Parse(Assert.Single(before, row => row.StartsWith("MerchantAliases:", StringComparison.Ordinal))["MerchantAliases:".Length..]);
            using var newJson = JsonDocument.Parse(Assert.Single(after, row => row.StartsWith("MerchantAliases:", StringComparison.Ordinal))["MerchantAliases:".Length..]);
            Assert.Equal(oldJson.RootElement.EnumerateObject().Where(p => p.Name is not ("IsActive" or "UpdatedAtUtc")).Select(p => p.ToString()),
                newJson.RootElement.EnumerateObject().Where(p => p.Name is not ("IsActive" or "UpdatedAtUtc")).Select(p => p.ToString()));
            var alias = await context.MerchantAliases.AsNoTracking().SingleAsync();
            Assert.Equal(seed.Alias, alias.Id);
            Assert.Equal(seed.Alias, observedId);
            Assert.False(alias.IsActive);
            Assert.Equal(nowTicks, alias.UpdatedAtUtc.Ticks);
            return;
        }
        Assert.All(before, row => Assert.Contains(row, after)); // Immutable source rows and all unrelated controls survive.
        var expected = route switch
        {
            "import" => new Dictionary<string, int>
            {
                ["Transactions"] = 1,
                ["LedgerEntries"] = 1,
                ["StatementImports"] = 1,
                ["StatementImportRows"] = 1
            },
            "apply" => new Dictionary<string, int>
            {
                ["Transactions"] = 2,
                ["LedgerEntries"] = 2,
                ["TransactionTags"] = 1,
                ["Tags"] = 1,
                ["MerchantAliases"] = 1,
                ["StatementReviewDecisions"] = 1
            },
            "bulk" => new Dictionary<string, int>
            {
                ["Transactions"] = 2,
                ["LedgerEntries"] = 2,
                ["TransactionTags"] = 1,
                ["Tags"] = 1,
                ["StatementReviewDecisions"] = 1
            },
            "dismiss" => new Dictionary<string, int> { ["StatementReviewDecisions"] = 1 },
            "undo" => new Dictionary<string, int>
            {
                ["Transactions"] = 2,
                ["LedgerEntries"] = 2,
                ["TransactionTags"] = 1,
                ["StatementReviewDecisions"] = 1
            },
            _ => throw new ArgumentOutOfRangeException(nameof(route))
        };
        var additions = after.Except(before).GroupBy(row => row[..row.IndexOf(':')])
            .ToDictionary(group => group.Key, group => group.Count());
        Assert.Equal(expected.OrderBy(pair => pair.Key, StringComparer.Ordinal),
            additions.OrderBy(pair => pair.Key, StringComparer.Ordinal));
        if (route == "import")
        {
            Assert.NotNull(importResult);
            Assert.Equal(observedId, importResult!.StatementImportId);
            Assert.Equal(1, importResult.ImportedCount);
            Assert.Equal(0, importResult.MatchedCount);
            Assert.Equal(0, importResult.DuplicateCount);
            var statement = await context.StatementImports.AsNoTracking().SingleAsync();
            Assert.Equal(seed.User, statement.UserId);
            Assert.Equal(seed.Account, statement.AccountId);
            Assert.Equal("boundary.ofx", statement.SourceFileName);
            Assert.Equal("ofx-xml-v2", statement.SchemaVersion);
            Assert.Equal(-40m, statement.ClosingBalance);
            Assert.Equal(nowTicks, statement.ImportedAtUtc.Ticks);
            var row = await context.StatementImportRows.AsNoTracking().SingleAsync();
            Assert.Equal("BOUNDARY-STATEMENT-1", row.SourceReference);
            Assert.Equal(StatementImportRowResolution.Imported, row.Resolution);
            Assert.Equal("other", row.Category);
            var transaction = await context.Transactions.AsNoTracking().SingleAsync();
            Assert.Equal(row.TransactionId, transaction.Id);
            Assert.Equal(40m, transaction.Amount);
            Assert.Equal(TransactionType.Expense, transaction.TransactionType);
            Assert.Equal("Fresh Market weekly order", transaction.Note);
            var posting = await context.LedgerEntries.AsNoTracking().SingleAsync();
            Assert.Equal(transaction.Id, posting.TransactionId);
            Assert.Equal(LedgerDirection.Debit, posting.Direction);
            Assert.Equal(40m, posting.Amount);
        }
        else
        {
            var decision = await context.StatementReviewDecisions.AsNoTracking().SingleAsync(item => item.Id == observedId);
            Assert.Equal(seed.User, decision.UserId);
            Assert.Equal(seed.Row, decision.StatementImportRowId);
            Assert.True(decision.RecordedAtUtc.Ticks > seed.PriorTicks);
            if (route == "dismiss")
            {
                Assert.Equal(StatementReviewAction.Dismissed, decision.Action);
                Assert.Equal(seed.ActiveTransaction, decision.TransactionId);
                Assert.Equal(decision.PreviousCategory, decision.SelectedCategory);
                Assert.Equal(decision.PreviousLabels, decision.SelectedLabels);
            }
            else
            {
                var undo = route == "undo";
                Assert.Equal(undo ? StatementReviewAction.Undone : StatementReviewAction.Applied, decision.Action);
                Assert.Equal(undo ? seed.PriorDecision : (Guid?)null, decision.ReversesDecisionId);
                Assert.Equal(undo ? "other" : "groceries", decision.SelectedCategory);
                Assert.Equal(undo ? "" : "reviewed", decision.SelectedLabels);
                var replacement = await context.Transactions.AsNoTracking().SingleAsync(item => item.Id == decision.TransactionId);
                var reversal = await context.Transactions.AsNoTracking().SingleAsync(item => item.ReversalOfTransactionId == seed.ActiveTransaction);
                Assert.Equal(seed.ActiveTransaction, replacement.SupersedesTransactionId);
                Assert.Equal(decision.SelectedCategory, replacement.Category);
                Assert.Equal(40m, replacement.Amount);
                Assert.Equal(40m, reversal.Amount);
                Assert.Equal(reversal.CorrectionRecordedAtUtc?.Ticks, replacement.CorrectionRecordedAtUtc?.Ticks);
                var reversalPosting = await context.LedgerEntries.AsNoTracking().SingleAsync(item => item.TransactionId == reversal.Id);
                var replacementPosting = await context.LedgerEntries.AsNoTracking().SingleAsync(item => item.TransactionId == replacement.Id);
                Assert.Equal(LedgerDirection.Credit, reversalPosting.Direction);
                Assert.Equal(LedgerDirection.Debit, replacementPosting.Direction);
                Assert.Equal(40m, reversalPosting.Amount);
                Assert.Equal(40m, replacementPosting.Amount);
                var labels = await context.TransactionTags.AsNoTracking().Where(link => link.TransactionId == replacement.Id)
                    .Select(link => link.Tag.Name).OrderBy(name => name).ToArrayAsync();
                Assert.Equal(undo ? Array.Empty<string>() : new[] { "reviewed" }, labels);
            }
        }
        await DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None);
    }

    private sealed record StatementSaveBoundarySeed(Guid User, Guid Account, Guid Preview, Guid Row,
        Guid ActiveTransaction, Guid Alias, Guid PriorDecision, long PriorTicks);
}
