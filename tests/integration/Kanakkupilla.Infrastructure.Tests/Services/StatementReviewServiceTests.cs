using System.Text;
using System.Text.Json;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class StatementReviewServiceTests
{
    private const string PreviousMigration = "20260802123949_AddTransactionFastCapture";

    [Fact]
    public async Task Migration_PreservesLedgerAndAddsEmptyReviewTables()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        var migrator = context.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>();
        await migrator.MigrateAsync(PreviousMigration);
        var (_, accountId) = await SeedProfileAsync(context);
        var transaction = StatementImportServiceTestsAccessor.CreateTransaction(accountId, 10m);
        context.Transactions.Add(transaction);
        await context.SaveChangesAsync();

        await migrator.MigrateAsync();
        context.ChangeTracker.Clear();

        Assert.Equal(transaction.Id, await context.Transactions.Select(item => item.Id).SingleAsync());
        Assert.Empty(await context.MerchantAliases.ToListAsync());
        Assert.Empty(await context.StatementReviewDecisions.ToListAsync());
        await DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None);
    }

    [Fact]
    public async Task ApplyAlias_BulkSuggestionAndUndoUseCanonicalCorrectionHistory()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        await context.Database.MigrateAsync();
        var (_, accountId) = await SeedProfileAsync(context);
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 8, 3, 10, 0, 0, TimeSpan.Zero));
        var import = CreateImportService(context, clock);
        var review = CreateReviewService(context, clock);
        var firstRowId = await ImportOfxAsync(
            context,
            import,
            accountId,
            "20260801",
            "FRESH-1",
            "Fresh Market - weekly order",
            -40m,
            -40m);

        var firstQueue = await review.GetQueueAsync();

        var first = Assert.Single(firstQueue.Items);
        Assert.Equal(firstRowId, first.StatementImportRowId);
        Assert.False(first.HasSuggestion);
        Assert.Contains("No active local alias", first.MatchReason, StringComparison.Ordinal);

        clock.Advance(TimeSpan.FromMinutes(1));
        await review.ApplyAsync(new StatementReviewApplyRequest(
            firstRowId,
            "groceries",
            ["family", "weekly"],
            true,
            "Fresh Market"));
        context.ChangeTracker.Clear();

        var alias = Assert.Single(await context.MerchantAliases.ToListAsync());
        Assert.Equal("FRESH MARKET", alias.NormalizedAlias);
        Assert.Equal("groceries", alias.Category);
        Assert.Equal("family|weekly", alias.Labels);
        Assert.Empty((await review.GetQueueAsync()).Items);
        var firstDecision = Assert.Single(await context.StatementReviewDecisions.ToListAsync());
        Assert.Equal(StatementReviewAction.Applied, firstDecision.Action);
        var firstCurrent = await FindActiveTransactionAsync(context, firstDecision.TransactionId);
        Assert.Equal("groceries", firstCurrent.Category);
        Assert.Equal(["family", "weekly"], firstCurrent.TransactionTags.Select(link => link.Tag.Name).Order().ToArray());
        var history = await CreateTransactionService(context, clock).GetByDateRangeAsync(
            new DateOnly(2026, 8, 1),
            new DateOnly(2026, 8, 1));
        var reviewedHistory = Assert.Single(history, item => item.Id == firstCurrent.Id);
        Assert.True(reviewedHistory.IsStatementImported);
        Assert.Equal("FRESH-1", reviewedHistory.StatementReference);
        await DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None);

        clock.Advance(TimeSpan.FromMinutes(1));
        var secondRowId = await ImportOfxAsync(
            context,
            import,
            accountId,
            "20260802",
            "FRESH-2",
            "UPI Fresh Market Kochi",
            -25m,
            -65m);
        var second = Assert.Single((await review.GetQueueAsync()).Items);
        Assert.Equal(secondRowId, second.StatementImportRowId);
        Assert.True(second.HasSuggestion);
        Assert.Equal("groceries", second.SuggestedCategory);
        Assert.Equal(["family", "weekly"], second.SuggestedLabels);
        Assert.Contains("complete phrase", second.MatchReason, StringComparison.Ordinal);

        clock.Advance(TimeSpan.FromMinutes(1));
        await review.ApplySuggestedBulkAsync([secondRowId]);
        Assert.Empty((await review.GetQueueAsync()).Items);

        clock.Advance(TimeSpan.FromMinutes(1));
        await review.UndoLatestAsync();
        context.ChangeTracker.Clear();

        var reopened = Assert.Single((await review.GetQueueAsync()).Items);
        Assert.Equal(secondRowId, reopened.StatementImportRowId);
        Assert.Equal("other", reopened.CurrentCategory);
        Assert.Empty(reopened.CurrentLabels);
        Assert.True(reopened.HasSuggestion);
        Assert.Equal(3, await context.StatementReviewDecisions.CountAsync());
        Assert.Equal(StatementReviewAction.Undone, await context.StatementReviewDecisions
            .OrderByDescending(item => item.RecordedAtUtc)
            .Select(item => item.Action)
            .FirstAsync());

        clock.Advance(TimeSpan.FromMinutes(1));
        await review.SetAliasActiveAsync(alias.Id, false);
        var withoutAlias = Assert.Single((await review.GetQueueAsync()).Items);
        Assert.False(withoutAlias.HasSuggestion);
        await DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None);
    }

    [Fact]
    public async Task DismissAndUndo_ReopenTheSameRowWithoutFinancialMutation()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        await context.Database.MigrateAsync();
        var (_, accountId) = await SeedProfileAsync(context);
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 8, 3, 10, 0, 0, TimeSpan.Zero));
        var import = CreateImportService(context, clock);
        var review = CreateReviewService(context, clock);
        var rowId = await ImportOfxAsync(
            context,
            import,
            accountId,
            "20260801",
            "DISMISS-1",
            "One-time expense",
            -10m,
            -10m);
        var transactionCount = await context.Transactions.CountAsync();

        clock.Advance(TimeSpan.FromMinutes(1));
        await review.DismissAsync(rowId);

        Assert.Empty((await review.GetQueueAsync()).Items);
        Assert.Equal(transactionCount, await context.Transactions.CountAsync());

        clock.Advance(TimeSpan.FromMinutes(1));
        await review.UndoLatestAsync();

        Assert.Single((await review.GetQueueAsync()).Items);
        Assert.Equal(transactionCount, await context.Transactions.CountAsync());
        await DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None);
    }

    [Fact]
    public async Task BulkApply_WhenOneSuggestionIsMissing_RollsBackEveryCorrection()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        await context.Database.MigrateAsync();
        var (userId, accountId) = await SeedProfileAsync(context);
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 8, 3, 10, 0, 0, TimeSpan.Zero));
        var import = CreateImportService(context, clock);
        var review = CreateReviewService(context, clock);
        var matchedRowId = await ImportOfxAsync(
            context,
            import,
            accountId,
            "20260801",
            "BULK-1",
            "Fresh Market",
            -40m,
            -40m);
        clock.Advance(TimeSpan.FromMinutes(1));
        var unmatchedRowId = await ImportOfxAsync(
            context,
            import,
            accountId,
            "20260802",
            "BULK-2",
            "Unknown shop",
            -25m,
            -65m);
        context.MerchantAliases.Add(new MerchantAlias
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TransactionType = TransactionType.Expense,
            AliasText = "Fresh Market",
            NormalizedAlias = "FRESH MARKET",
            Category = "groceries",
            Labels = "reviewed",
            IsActive = true,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
            UpdatedAtUtc = clock.GetUtcNow().UtcDateTime,
        });
        await context.SaveChangesAsync();
        var transactionCount = await context.Transactions.CountAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            review.ApplySuggestedBulkAsync([matchedRowId, unmatchedRowId]));
        context.ChangeTracker.Clear();

        Assert.Equal(transactionCount, await context.Transactions.CountAsync());
        Assert.Empty(await context.StatementReviewDecisions.ToListAsync());
        Assert.Equal(2, (await review.GetQueueAsync()).Items.Count);
        await DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None);
    }

    [Fact]
    public async Task ReviewDecision_IsDatabaseImmutable()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        await context.Database.MigrateAsync();
        var (_, accountId) = await SeedProfileAsync(context);
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 8, 3, 10, 0, 0, TimeSpan.Zero));
        var import = CreateImportService(context, clock);
        var review = CreateReviewService(context, clock);
        var rowId = await ImportOfxAsync(
            context,
            import,
            accountId,
            "20260801",
            "IMMUTABLE-1",
            "Immutable shop",
            -10m,
            -10m);
        await review.DismissAsync(rowId);
        context.ChangeTracker.Clear();
        var decision = await context.StatementReviewDecisions.SingleAsync();
        decision.MatchReason = "Changed";

        var update = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Contains("append-only", update.InnerException?.Message ?? update.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PersonalExportAndErase_IncludeAndRemoveReviewData()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        await context.Database.MigrateAsync();
        var (_, accountId) = await SeedProfileAsync(context);
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 8, 3, 10, 0, 0, TimeSpan.Zero));
        var import = CreateImportService(context, clock);
        var review = CreateReviewService(context, clock);
        var rowId = await ImportOfxAsync(
            context,
            import,
            accountId,
            "20260801",
            "EXPORT-1",
            "Export Market",
            -10m,
            -10m);
        clock.Advance(TimeSpan.FromMinutes(1));
        await review.ApplyAsync(new StatementReviewApplyRequest(
            rowId,
            "groceries",
            ["reviewed"],
            true,
            "Export Market"));
        await using var destination = new MemoryStream();

        await new PersonalDataExportService(context, clock).ExportJsonAsync(destination);

        using var document = JsonDocument.Parse(destination.ToArray());
        var data = document.RootElement.GetProperty("data");
        var alias = Assert.Single(data.GetProperty("merchantAliases").EnumerateArray());
        var decision = Assert.Single(data.GetProperty("statementReviewDecisions").EnumerateArray());
        Assert.Equal("EXPORT MARKET", alias.GetProperty("normalizedAlias").GetString());
        Assert.Equal("Applied", decision.GetProperty("action").GetString());
        Assert.Equal(rowId, decision.GetProperty("statementImportRowId").GetGuid());

        await new BackupService(context, clock).DeleteLocalDataAsync();

        Assert.Empty(await context.StatementReviewDecisions.ToListAsync());
        Assert.Empty(await context.MerchantAliases.ToListAsync());
        Assert.Empty(await context.StatementImportRows.ToListAsync());
        Assert.Empty(await context.Transactions.ToListAsync());
        Assert.Empty(await context.Users.ToListAsync());
    }

    [Fact]
    public async Task FinanciallyCorrectedSource_IsUnavailableAndReviewCannotMutateIt()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        await context.Database.MigrateAsync();
        var (_, accountId) = await SeedProfileAsync(context);
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 8, 3, 10, 0, 0, TimeSpan.Zero));
        var rowId = await ImportOfxAsync(context, CreateImportService(context, clock), accountId,
            "20260801", "CORRECTED-1", "Lunch", -100m, -100m);
        var source = await context.StatementImportRows.SingleAsync(item => item.Id == rowId);
        await CreateTransactionService(context, clock).CorrectAsync(source.TransactionId, accountId,
            90m, TransactionType.Expense, "food", new DateOnly(2026, 8, 1), "Receipt total corrected", "Lunch");
        context.ChangeTracker.Clear();
        var review = CreateReviewService(context, clock);
        var item = Assert.Single((await review.GetQueueAsync()).Items);
        Assert.False(item.IsReviewEligible);
        Assert.False(item.HasSuggestion);
        Assert.NotNull(item.UnavailableReason);
        await Assert.ThrowsAsync<InvalidOperationException>(() => review.ApplyAsync(
            new StatementReviewApplyRequest(rowId, "groceries", ["family"], true, "Lunch")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => review.DismissAsync(rowId));
        Assert.Empty(await context.StatementReviewDecisions.ToListAsync());
        Assert.Empty(await context.MerchantAliases.ToListAsync());
        await DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None);
    }

    [Fact]
    public async Task BackwardsClock_DecisionsStillUndoInConfirmedOrderAcrossRows()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        await context.Database.MigrateAsync();
        var (_, accountId) = await SeedProfileAsync(context);
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 8, 3, 10, 0, 0, TimeSpan.Zero));
        var import = CreateImportService(context, clock);
        var first = await ImportOfxAsync(context, import, accountId, "20260801", "ORDER-1", "First", -40m, -40m);
        var second = await ImportOfxAsync(context, import, accountId, "20260802", "ORDER-2", "Second", -40m, -80m);
        var review = CreateReviewService(context, clock);
        await review.DismissAsync(first);
        clock.Advance(TimeSpan.FromDays(-1));
        await review.DismissAsync(second);
        var ordered = await context.StatementReviewDecisions.OrderBy(item => item.RecordedAtUtc).ToListAsync();
        Assert.Equal([first, second], ordered.Select(item => item.StatementImportRowId));
        Assert.True(ordered[1].RecordedAtUtc > ordered[0].RecordedAtUtc);
        await review.UndoLatestAsync();
        Assert.Equal(ordered[1].Id, (await context.StatementReviewDecisions.SingleAsync(item => item.Action == StatementReviewAction.Undone)).ReversesDecisionId);
        await DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None);
    }

    private static async Task<Guid> ImportOfxAsync(
        KanakkupillaDbContext context,
        StatementImportService service,
        Guid accountId,
        string date,
        string fitId,
        string name,
        decimal amount,
        decimal closingBalance)
    {
        var ofx = CreateOfx(date, fitId, name, amount, closingBalance);
        var preview = await service.PreviewOfxAsync(
            new MemoryStream(Encoding.UTF8.GetBytes(ofx)),
            $"{fitId}.ofx",
            accountId);
        Assert.True(preview.CanCommit, string.Join(' ', preview.Errors));
        await service.CommitAsync(preview.PreviewId);
        context.ChangeTracker.Clear();
        return await context.StatementImportRows
            .Where(row => row.SourceReference == fitId)
            .Select(row => row.Id)
            .SingleAsync();
    }

    private static string CreateOfx(
        string date,
        string fitId,
        string name,
        decimal amount,
        decimal closingBalance)
    {
        var amountText = amount.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
        var balanceText = closingBalance.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <?OFX OFXHEADER="200" VERSION="220" SECURITY="NONE" OLDFILEUID="NONE" NEWFILEUID="NONE"?>
            <OFX><BANKMSGSRSV1><STMTTRNRS>
              <STATUS><CODE>0</CODE><SEVERITY>INFO</SEVERITY></STATUS>
              <STMTRS><CURDEF>INR</CURDEF>
                <BANKACCTFROM><BANKID>TEST</BANKID><ACCTID>12345678</ACCTID><ACCTTYPE>CHECKING</ACCTTYPE></BANKACCTFROM>
                <BANKTRANLIST><DTSTART>{date}000000.000[0:GMT]</DTSTART><DTEND>{date}235959.000[0:GMT]</DTEND>
                  <STMTTRN><TRNTYPE>DEBIT</TRNTYPE><DTPOSTED>{date}120000.000[0:GMT]</DTPOSTED>
                    <TRNAMT>{amountText}</TRNAMT><FITID>{fitId}</FITID><NAME>{name}</NAME></STMTTRN>
                </BANKTRANLIST>
                <LEDGERBAL><BALAMT>{balanceText}</BALAMT><DTASOF>{date}235959.000[0:GMT]</DTASOF></LEDGERBAL>
              </STMTRS>
            </STMTTRNRS></BANKMSGSRSV1></OFX>
            """;
    }

    private static async Task<Transaction> FindActiveTransactionAsync(
        KanakkupillaDbContext context,
        Guid transactionId)
    {
        var currentId = transactionId;
        while (true)
        {
            var transaction = await context.Transactions.AsNoTracking()
                .Include(item => item.TransactionTags)
                    .ThenInclude(link => link.Tag)
                .Include(item => item.ReplacementTransaction)
                .SingleAsync(item => item.Id == currentId);
            if (transaction.ReplacementTransaction is null)
                return transaction;
            currentId = transaction.ReplacementTransaction.Id;
        }
    }

    private static StatementImportService CreateImportService(
        KanakkupillaDbContext context,
        TimeProvider clock)
        => new(
            context,
            new CurrentUserProvider(new UserRepository(context, clock)),
            new EfUnitOfWork(context),
            clock);

    private static StatementReviewService CreateReviewService(
        KanakkupillaDbContext context,
        TimeProvider clock)
        => new(
            context,
            new CurrentUserProvider(new UserRepository(context, clock)),
            new EfUnitOfWork(context),
            clock);

    private static TransactionService CreateTransactionService(
        KanakkupillaDbContext context,
        TimeProvider clock)
        => new(
            new TransactionRepository(context, clock),
            new AccountRepository(context, clock),
            new TagRepository(context),
            new CurrentUserProvider(new UserRepository(context, clock)),
            new EfUnitOfWork(context),
            clock);

    private static async Task<(Guid UserId, Guid AccountId)> SeedProfileAsync(KanakkupillaDbContext context)
    {
        var userId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        context.Users.Add(new User { Id = userId, DisplayName = "Review user" });
        await context.SaveChangesAsync();
        await LegacyMigrationSeeder.InsertAccountAsync(context, userId, accountId, "Main");
        return (userId, accountId);
    }

    private static KanakkupillaDbContext CreateContext(SqliteConnection connection)
        => new(new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite(connection)
            .Options);

    private sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan duration) => _utcNow += duration;
    }

    private static class StatementImportServiceTestsAccessor
    {
        public static Transaction CreateTransaction(Guid accountId, decimal amount)
        {
            var transaction = new Transaction
            {
                Id = Guid.NewGuid(),
                AccountId = accountId,
                Amount = amount,
                Currency = Currency.INR,
                TransactionType = TransactionType.Expense,
                Category = "other",
                TransactionDate = new DateOnly(2026, 7, 31),
            };
            foreach (var entry in Kanakkupilla.Domain.Services.LedgerEntryFactory.Create(transaction))
                transaction.LedgerEntries.Add(entry);
            return transaction;
        }
    }
}
