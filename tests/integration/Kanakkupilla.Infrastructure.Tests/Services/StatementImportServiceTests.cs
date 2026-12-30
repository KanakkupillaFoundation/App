using System.Text;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class StatementImportServiceTests
{
    private const string PreviousMigration = "20260719223347_AddTransactionCategorySplits";
    private const string Header =
        "date,reference,type,amount,currency,category,note,tags,running_balance\n";

    [Fact]
    public async Task Preview_SurvivesFreshOperationScopeAndConsumesOnlyOnce()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var initial = CreateContext(connection);
        await initial.Database.MigrateAsync();
        var (_, accountId) = await SeedProfileAsync(initial);
        var store = new StatementImportPreviewStore();
        var first = new StatementImportService(initial,
            new CurrentUserProvider(new UserRepository(initial, TimeProvider.System)),
            new EfUnitOfWork(initial), TimeProvider.System, store);
        var preview = await PreviewAsync(first,
            Header + "2026-07-01,SCOPE-1,expense,25.00,INR,food,Lunch,,-25.00\n", accountId, 0m, -25m);
        await using var confirming = CreateContext(connection);
        var second = new StatementImportService(confirming,
            new CurrentUserProvider(new UserRepository(confirming, TimeProvider.System)),
            new EfUnitOfWork(confirming), TimeProvider.System, store);
        await second.CommitAsync(preview.PreviewId);
        Assert.Single(await confirming.StatementImports.ToListAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => second.CommitAsync(preview.PreviewId));
    }

    [Fact]
    public async Task LifecycleInvalidation_RejectsOutstandingPreviewBeforeAnyWrite()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        await context.Database.MigrateAsync();
        var (_, accountId) = await SeedProfileAsync(context);
        var store = new StatementImportPreviewStore();
        var service = new StatementImportService(context,
            new CurrentUserProvider(new UserRepository(context, TimeProvider.System)),
            new EfUnitOfWork(context), TimeProvider.System, store);
        var preview = await PreviewAsync(service,
            Header + "2026-07-01,LOCK-1,expense,25.00,INR,food,Lunch,,-25.00\n", accountId, 0m, -25m);
        store.Invalidate();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CommitAsync(preview.PreviewId));
        Assert.Empty(await context.StatementImports.ToListAsync());
        Assert.Empty(await context.Transactions.ToListAsync());
    }

    [Fact]
    public async Task Migration_PreservesExistingLedgerAndInstallsStatementSchema()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        var migrator = context.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>();
        await migrator.MigrateAsync(PreviousMigration);
        var (_, accountId) = await SeedProfileAsync(context);
        var existing = CreateTransaction(
            accountId,
            25m,
            TransactionType.Expense,
            "food",
            new DateOnly(2026, 6, 30),
            "Before migration");
        context.Transactions.Add(existing);
        await context.SaveChangesAsync();

        await migrator.MigrateAsync();
        context.ChangeTracker.Clear();

        Assert.Equal(existing.Id, await context.Transactions.Select(item => item.Id).SingleAsync());
        Assert.Empty(await context.StatementImports.ToListAsync());
        Assert.Empty(await context.StatementImportRows.ToListAsync());
        await DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None);
    }

    [Fact]
    public async Task PreviewAndCommit_ReconcilesAndCreatesCanonicalTransactionsAtomically()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        await context.Database.MigrateAsync();
        var (_, accountId) = await SeedProfileAsync(context);
        var service = CreateService(context);
        var csv = Header +
                  "2026-07-01,SAL-1,income,100.00,INR,salary,Salary,shared,100.00\n" +
                  "2026-07-02,SHOP-1,expense,40.00,INR,shopping,Shop,shared,60.00\n";

        var preview = await PreviewAsync(service, csv, accountId, 0m, 60m);

        Assert.True(preview.CanCommit);
        Assert.Equal(2, preview.ImportCount);
        Assert.Equal(0, preview.MatchCount);
        Assert.Equal(0m, preview.OpeningDifference);
        Assert.Equal(0m, preview.ClosingDifference);
        Assert.Empty(context.StatementImports);
        Assert.Empty(context.StatementImportRows);
        Assert.Empty(context.Transactions);

        var result = await service.CommitAsync(preview.PreviewId);
        context.ChangeTracker.Clear();

        Assert.Equal(2, result.ImportedCount);
        Assert.Equal(2, await context.Transactions.CountAsync());
        Assert.Equal(2, await context.LedgerEntries.CountAsync());
        Assert.Single(await context.Tags.ToListAsync());
        Assert.Equal(2, await context.TransactionTags.CountAsync());
        var statement = await context.StatementImports.Include(item => item.Rows).SingleAsync();
        Assert.Equal(60m, statement.ClosingBalance);
        Assert.All(statement.Rows, row => Assert.Equal(StatementImportRowResolution.Imported, row.Resolution));
        var transactionService = CreateTransactionService(context);
        var history = await transactionService.GetByDateRangeAsync(
            new DateOnly(2026, 7, 1),
            new DateOnly(2026, 7, 31));
        Assert.All(history, transaction => Assert.True(transaction.IsStatementImported));
        Assert.Contains(history, transaction => transaction.StatementReference == "SAL-1");
        await DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None);
    }

    [Fact]
    public async Task Preview_MatchesOneExistingTransactionWithoutDuplicatingMovement()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        await context.Database.MigrateAsync();
        var (_, accountId) = await SeedProfileAsync(context);
        var existing = CreateTransaction(
            accountId,
            100m,
            TransactionType.Expense,
            "food",
            new DateOnly(2026, 7, 1),
            "Lunch");
        context.Transactions.Add(existing);
        await context.SaveChangesAsync();
        var service = CreateService(context);
        var csv = Header + "2026-07-01,MEAL-1,expense,100.00,INR,food,Lunch,,-100.00\n";

        var preview = await PreviewAsync(service, csv, accountId, 0m, -100m);

        Assert.True(preview.CanCommit);
        Assert.Equal(0, preview.ImportCount);
        Assert.Equal(1, preview.MatchCount);
        Assert.Equal(existing.Id, Assert.Single(preview.Rows).MatchedTransactionId);

        await service.CommitAsync(preview.PreviewId);

        Assert.Single(context.Transactions);
        Assert.Equal(existing.Id, Assert.Single(context.StatementImportRows).TransactionId);
        Assert.Equal(StatementImportRowResolution.MatchedExisting, Assert.Single(context.StatementImportRows).Resolution);
    }

    [Fact]
    public async Task Preview_RejectsPreviouslyImportedFileAndDetectsReferenceConflict()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        await context.Database.MigrateAsync();
        var (_, accountId) = await SeedProfileAsync(context);
        var service = CreateService(context);
        var firstCsv = Header + "2026-07-01,REF-1,income,100.00,INR,salary,Salary,,100.00\n";
        var first = await PreviewAsync(service, firstCsv, accountId, 0m, 100m);
        await service.CommitAsync(first.PreviewId);
        context.ChangeTracker.Clear();

        var duplicate = await PreviewAsync(service, firstCsv, accountId, 0m, 100m);

        Assert.True(duplicate.IsPreviouslyImported);
        Assert.False(duplicate.CanCommit);
        Assert.Equal(StatementImportPreviewResolution.SkipDuplicate, Assert.Single(duplicate.Rows).Resolution);

        var conflictCsv = Header + "2026-07-01,REF-1,income,90.00,INR,salary,Salary,,90.00\n";
        var conflict = await PreviewAsync(service, conflictCsv, accountId, 0m, 90m);

        Assert.False(conflict.CanCommit);
        Assert.Equal(StatementImportPreviewResolution.Conflict, Assert.Single(conflict.Rows).Resolution);
    }

    [Fact]
    public async Task Preview_RejectsMalformedAndAmbiguousHostileInputWithoutWriting()
    {
        await using var context = TestDbContextFactory.Create();
        var (_, accountId) = await SeedProfileAsync(context);
        var service = CreateService(context);
        var request = CreateRequest(accountId, 0m, 10m);

        await Assert.ThrowsAsync<InvalidDataException>(() => PreviewAsync(
            service,
            "date,date,type,amount,currency,category,note,tags,running_balance\n" +
            "2026-07-01,X,income,10.00,INR,salary,Salary,,10.00\n",
            accountId,
            0m,
            10m));
        await Assert.ThrowsAsync<InvalidDataException>(() => PreviewAsync(
            service,
            Header +
            "2026-07-01,DUP,income,5.00,INR,salary,A,,5.00\n" +
            "2026-07-02,DUP,income,5.00,INR,salary,B,,10.00\n",
            accountId,
            0m,
            10m));
        await Assert.ThrowsAsync<InvalidDataException>(() => PreviewAsync(
            service,
            Header + "2026-07-01,X,transfer,10.00,INR,transfer,Move,,10.00\n",
            accountId,
            0m,
            10m));
        await Assert.ThrowsAsync<InvalidDataException>(() => PreviewAsync(
            service,
            Header + "2026-07-01,X,income,10.00,INR,food,Wrong category,,10.00\n",
            accountId,
            0m,
            10m));
        await Assert.ThrowsAsync<InvalidDataException>(() => service.PreviewAsync(
            new MemoryStream([0xff, 0xfe, 0xfd]),
            "invalid.csv",
            request));
        await Assert.ThrowsAsync<InvalidDataException>(() => service.PreviewAsync(
            new MemoryStream(Encoding.Unicode.GetPreamble()
                .Concat(Encoding.Unicode.GetBytes(
                    Header + "2026-07-01,X,income,10.00,INR,salary,Salary,,10.00\n"))
                .ToArray()),
            "utf16.csv",
            request));

        Assert.Empty(context.StatementImports);
        Assert.Empty(context.Transactions);
    }

    [Fact]
    public async Task OfxXml_PreviewsAndCommitsThroughCanonicalReconciliation()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        await context.Database.MigrateAsync();
        var (_, accountId) = await SeedProfileAsync(context);
        var service = CreateService(context);
        var bytes = Encoding.UTF8.GetBytes(CreateOfxXml());

        var preview = await service.PreviewOfxAsync(
            new MemoryStream(bytes),
            "bank.ofx",
            accountId);

        Assert.True(preview.CanCommit);
        Assert.Equal(StatementImportSourceFormat.OfxXml, preview.SourceFormat);
        Assert.Equal("ofx-xml-v2", preview.SchemaVersion);
        Assert.Equal("Bank account ending 5678", preview.SourceAccountDisplay);
        Assert.True(preview.UsesFallbackCategories);
        Assert.Equal(new DateOnly(2026, 7, 1), preview.PeriodStart);
        Assert.Equal(new DateOnly(2026, 7, 31), preview.PeriodEnd);
        Assert.Equal(0m, preview.StatementOpeningBalance);
        Assert.Equal(60m, preview.StatementClosingBalance);
        Assert.Equal(100m, preview.StatementCredits);
        Assert.Equal(40m, preview.StatementDebits);
        Assert.Equal(["other_income", "other"], preview.Rows.Select(row => row.Category));
        Assert.Empty(context.Transactions);

        var result = await service.CommitAsync(preview.PreviewId);
        context.ChangeTracker.Clear();

        Assert.Equal(2, result.ImportedCount);
        Assert.Equal(2, await context.Transactions.CountAsync());
        Assert.Equal(60m, await context.LedgerEntries.SumAsync(entry =>
            entry.Direction == LedgerDirection.Credit ? entry.Amount : -entry.Amount));
        Assert.Equal("ofx-xml-v2", await context.StatementImports.Select(row => row.SchemaVersion).SingleAsync());
        Assert.Equal(["FIT-SALARY", "FIT-SHOP"], await context.StatementImportRows
            .OrderBy(row => row.RowNumber)
            .Select(row => row.SourceReference)
            .ToListAsync());
        await DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None);
    }

    [Fact]
    public async Task OfxSgml_AcceptsLegacyUnclosedLeafTagsAndWindows1252Text()
    {
        await using var context = TestDbContextFactory.Create();
        var (_, accountId) = await SeedProfileAsync(context);
        var service = CreateService(context);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var bytes = Encoding.GetEncoding(1252).GetBytes(CreateOfxSgml());

        var preview = await service.PreviewOfxAsync(
            new MemoryStream(bytes),
            "card.qfx",
            accountId);

        Assert.True(preview.CanCommit);
        Assert.Equal(StatementImportSourceFormat.OfxSgml, preview.SourceFormat);
        Assert.Equal("ofx-sgml-v1", preview.SchemaVersion);
        Assert.Equal("Credit card ending 4321", preview.SourceAccountDisplay);
        var row = Assert.Single(preview.Rows);
        Assert.Equal("Café purchase & tea", row.Note);
        Assert.Equal("other", row.Category);
        Assert.Equal(-25m, preview.StatementClosingBalance);
    }

    [Fact]
    public async Task OfxXml_HonorsUnicodeBomAndRequiresAnOfxFileExtension()
    {
        await using var context = TestDbContextFactory.Create();
        var (_, accountId) = await SeedProfileAsync(context);
        var service = CreateService(context);
        var xml = CreateOfxXml().Replace("encoding=\"UTF-8\"", "encoding=\"UTF-16\"", StringComparison.Ordinal);
        var bytes = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(xml)).ToArray();

        var preview = await service.PreviewOfxAsync(new MemoryStream(bytes), "unicode.ofx", accountId);

        Assert.True(preview.CanCommit);
        Assert.Equal(StatementImportSourceFormat.OfxXml, preview.SourceFormat);
        await Assert.ThrowsAsync<ArgumentException>(() => service.PreviewOfxAsync(
            new MemoryStream(bytes),
            "renamed.csv",
            accountId));
    }

    [Fact]
    public async Task Ofx_RejectsExternalEntitiesMultipleAccountsDuplicateFitidsAndTransfersWithoutWriting()
    {
        await using var context = TestDbContextFactory.Create();
        var (_, accountId) = await SeedProfileAsync(context);
        var service = CreateService(context);
        var valid = CreateOfxXml();
        var externalEntity = valid.Replace(
            "<OFX>",
            "<!DOCTYPE OFX [<!ENTITY xxe SYSTEM \"file:///etc/passwd\">]><OFX>",
            StringComparison.Ordinal);
        var statementBlock = Between(valid, "<STMTTRNRS>", "</STMTTRNRS>");
        var multipleAccounts = valid.Replace(
            "</BANKMSGSRSV1>",
            $"<STMTTRNRS>{statementBlock}</STMTTRNRS></BANKMSGSRSV1>",
            StringComparison.Ordinal);
        var duplicateFitid = valid.Replace("FIT-SHOP", "FIT-SALARY", StringComparison.Ordinal);
        var transfer = valid.Replace("<TRNTYPE>DEBIT</TRNTYPE>", "<TRNTYPE>XFER</TRNTYPE>", StringComparison.Ordinal);

        await Assert.ThrowsAsync<InvalidDataException>(() => PreviewOfxAsync(service, externalEntity, accountId));
        await Assert.ThrowsAsync<InvalidDataException>(() => PreviewOfxAsync(service, multipleAccounts, accountId));
        await Assert.ThrowsAsync<InvalidDataException>(() => PreviewOfxAsync(service, duplicateFitid, accountId));
        await Assert.ThrowsAsync<InvalidDataException>(() => PreviewOfxAsync(service, transfer, accountId));

        Assert.Empty(context.StatementImports);
        Assert.Empty(context.StatementImportRows);
        Assert.Empty(context.Transactions);
        Assert.Empty(context.LedgerEntries);
    }

    [Fact]
    public async Task OfxCommit_RecomputesAgainstCurrentLedgerAndConsumesPreviewOnce()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        await context.Database.MigrateAsync();
        var (_, accountId) = await SeedProfileAsync(context);
        var service = CreateService(context);
        var preview = await PreviewOfxAsync(service, CreateOfxXml(), accountId);
        var intervening = CreateTransaction(
            accountId,
            1m,
            TransactionType.Income,
            "other_income",
            new DateOnly(2026, 7, 15),
            "Intervening local entry");
        context.Transactions.Add(intervening);
        await context.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CommitAsync(preview.PreviewId));
        Assert.Contains("closing balance", exception.Message, StringComparison.OrdinalIgnoreCase);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CommitAsync(preview.PreviewId));

        Assert.Single(context.Transactions);
        Assert.Empty(context.StatementImports);
        Assert.Empty(context.StatementImportRows);
    }

    [Fact]
    public async Task Preview_RejectsOversizedInputBeforeParsing()
    {
        await using var context = TestDbContextFactory.Create();
        var (_, accountId) = await SeedProfileAsync(context);
        var service = CreateService(context);
        var bytes = new byte[5 * 1024 * 1024 + 1];

        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => service.PreviewAsync(
            new MemoryStream(bytes),
            "oversized.csv",
            CreateRequest(accountId, 0m, 0m)));

        Assert.Contains("5 MiB", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "Scale")]
    public async Task PreviewAndCommit_AcceptsMaximumRowCountWithoutLosingLedgerIntegrity()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        await context.Database.MigrateAsync();
        var (_, accountId) = await SeedProfileAsync(context);
        var csv = new StringBuilder(Header);
        for (var index = 1; index <= 10_000; index++)
        {
            csv.Append("2026-07-01,R")
                .Append(index.ToString("D5", System.Globalization.CultureInfo.InvariantCulture))
                .Append(",income,1.00,INR,salary,,,\n");
        }
        var service = CreateService(context);

        var preview = await PreviewAsync(service, csv.ToString(), accountId, 0m, 10_000m);
        var result = await service.CommitAsync(preview.PreviewId);
        context.ChangeTracker.Clear();

        Assert.True(preview.CanCommit);
        Assert.Equal(10_000, result.ImportedCount);
        Assert.Equal(10_000, await context.Transactions.CountAsync());
        Assert.Equal(10_000m, await context.LedgerEntries.SumAsync(entry => entry.Amount));
        Assert.Equal(10_000, await context.StatementImportRows.CountAsync());
        await DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None);
    }

    [Fact]
    public async Task LatestSchema_MakesStatementEvidenceImmutableAndGuardsRowShape()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        await context.Database.MigrateAsync();
        var (_, accountId) = await SeedProfileAsync(context);
        var service = CreateService(context);
        var preview = await PreviewAsync(
            service,
            Header + "2026-07-01,REF-1,income,100.00,INR,salary,Salary,,100.00\n",
            accountId,
            0m,
            100m);
        await service.CommitAsync(preview.PreviewId);
        context.ChangeTracker.Clear();
        var statement = await context.StatementImports.SingleAsync();
        var row = await context.StatementImportRows.SingleAsync();

        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"StatementImports\" SET \"SourceFileName\" = 'changed.csv' WHERE \"Id\" = {statement.Id}"));
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM \"StatementImportRows\" WHERE \"Id\" = {row.Id}"));
        await Assert.ThrowsAsync<SqliteException>(() => context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "StatementImportRows"
                ("Id", "StatementImportId", "AccountId", "TransactionId", "RowNumber",
                 "SourceReference", "ReferenceKey", "DeduplicationKey", "TransactionDate",
                 "TransactionType", "Amount", "Currency", "Category", "Tags", "Resolution", "CreatedAtUtc")
            VALUES
                ({Guid.NewGuid()}, {statement.Id}, {accountId}, {row.TransactionId}, 3,
                 {"BAD"}, {new string('a', 64)}, {new string('b', 64)}, {row.TransactionDate},
                 {"Expense"}, 999, {"INR"}, {"food"}, {string.Empty}, {"Imported"}, {DateTime.UtcNow});
            """));
    }

    [Fact]
    public async Task Commit_WhenStatementRowPersistenceFails_RollsBackEveryTransactionAndPosting()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        await context.Database.MigrateAsync();
        var (_, accountId) = await SeedProfileAsync(context);
        var service = CreateService(context);
        var preview = await PreviewAsync(
            service,
            Header + "2026-07-01,ROLLBACK-1,income,100.00,INR,salary,Salary,,100.00\n",
            accountId,
            0m,
            100m);
        await context.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER "TRG_Test_Abort_Statement_Row"
            BEFORE INSERT ON "StatementImportRows"
            BEGIN
                SELECT RAISE(ABORT, 'Injected statement row failure');
            END;
            """);

        await Assert.ThrowsAsync<DbUpdateException>(() => service.CommitAsync(preview.PreviewId));

        context.ChangeTracker.Clear();
        Assert.Empty(await context.Transactions.ToListAsync());
        Assert.Empty(await context.LedgerEntries.ToListAsync());
        Assert.Empty(await context.StatementImports.ToListAsync());
        Assert.Empty(await context.StatementImportRows.ToListAsync());
    }

    [Fact]
    public async Task CorrectImportedTransaction_AppendsCorrectionWithoutRewritingStatementEvidence()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        await context.Database.MigrateAsync();
        var (_, accountId) = await SeedProfileAsync(context);
        var importService = CreateService(context);
        var preview = await PreviewAsync(
            importService,
            Header + "2026-07-01,RECEIPT-1,expense,100.00,INR,food,Lunch,,-100.00\n",
            accountId,
            0m,
            -100m);
        await importService.CommitAsync(preview.PreviewId);
        context.ChangeTracker.Clear();
        var importedRow = await context.StatementImportRows.SingleAsync();
        var transactionService = CreateTransactionService(context);

        await transactionService.CorrectAsync(
            importedRow.TransactionId,
            accountId,
            90m,
            TransactionType.Expense,
            "food",
            new DateOnly(2026, 7, 1),
            "Receipt total corrected",
            "Lunch");
        context.ChangeTracker.Clear();

        Assert.Equal(100m, await context.Transactions
            .Where(item => item.Id == importedRow.TransactionId)
            .Select(item => item.Amount)
            .SingleAsync());
        Assert.Equal(importedRow.TransactionId, await context.StatementImportRows
            .Select(item => item.TransactionId)
            .SingleAsync());
        Assert.Equal(90m, await context.Transactions
            .Where(item => item.SupersedesTransactionId == importedRow.TransactionId)
            .Select(item => item.Amount)
            .SingleAsync());
        await DatabaseInvariantValidator.ValidateAsync(context, CancellationToken.None);
    }

    private static async Task<StatementImportPreviewDto> PreviewAsync(
        StatementImportService service,
        string csv,
        Guid accountId,
        decimal openingBalance,
        decimal closingBalance)
        => await service.PreviewAsync(
            new MemoryStream(Encoding.UTF8.GetBytes(csv)),
            "statement.csv",
            CreateRequest(accountId, openingBalance, closingBalance));

    private static async Task<StatementImportPreviewDto> PreviewOfxAsync(
        StatementImportService service,
        string ofx,
        Guid accountId)
        => await service.PreviewOfxAsync(
            new MemoryStream(Encoding.UTF8.GetBytes(ofx)),
            "statement.ofx",
            accountId);

    private static string CreateOfxXml()
        => """
           <?xml version="1.0" encoding="UTF-8"?>
           <?OFX OFXHEADER="200" VERSION="220" SECURITY="NONE" OLDFILEUID="NONE" NEWFILEUID="NONE"?>
           <OFX>
             <BANKMSGSRSV1>
               <STMTTRNRS>
                 <STATUS><CODE>0</CODE><SEVERITY>INFO</SEVERITY></STATUS>
                 <STMTRS>
                   <CURDEF>INR</CURDEF>
                   <BANKACCTFROM><BANKID>TEST</BANKID><ACCTID>12345678</ACCTID><ACCTTYPE>CHECKING</ACCTTYPE></BANKACCTFROM>
                   <BANKTRANLIST>
                     <DTSTART>20260701000000.000[0:GMT]</DTSTART>
                     <DTEND>20260731235959.000[0:GMT]</DTEND>
                     <STMTTRN>
                       <TRNTYPE>CREDIT</TRNTYPE><DTPOSTED>20260701120000.000[0:GMT]</DTPOSTED>
                       <TRNAMT>100.00</TRNAMT><FITID>FIT-SALARY</FITID><NAME>Salary</NAME>
                     </STMTTRN>
                     <STMTTRN>
                       <TRNTYPE>DEBIT</TRNTYPE><DTPOSTED>20260702120000.000[0:GMT]</DTPOSTED>
                       <TRNAMT>-40.00</TRNAMT><FITID>FIT-SHOP</FITID><NAME>Shop</NAME>
                     </STMTTRN>
                   </BANKTRANLIST>
                   <LEDGERBAL><BALAMT>60.00</BALAMT><DTASOF>20260731235959.000[0:GMT]</DTASOF></LEDGERBAL>
                 </STMTRS>
               </STMTTRNRS>
             </BANKMSGSRSV1>
           </OFX>
           """;

    private static string CreateOfxSgml()
        => """
           OFXHEADER:100
           DATA:OFXSGML
           VERSION:160
           SECURITY:NONE
           ENCODING:USASCII
           CHARSET:1252
           COMPRESSION:NONE
           OLDFILEUID:NONE
           NEWFILEUID:NONE

           <OFX>
           <CREDITCARDMSGSRSV1>
           <CCSTMTTRNRS>
           <STATUS><CODE>0<SEVERITY>INFO</STATUS>
           <CCSTMTRS>
           <CURDEF>INR
           <CCACCTFROM><ACCTID>87654321</CCACCTFROM>
           <BANKTRANLIST>
           <DTSTART>20260701000000.000[0:GMT]
           <DTEND>20260731235959.000[0:GMT]
           <STMTTRN><TRNTYPE>DEBIT<DTPOSTED>20260702120000.000[0:GMT]<TRNAMT>-25.00<FITID>CARD-1<NAME>Café purchase &amp; tea</STMTTRN>
           </BANKTRANLIST>
           <LEDGERBAL><BALAMT>-25.00<DTASOF>20260731235959.000[0:GMT]</LEDGERBAL>
           </CCSTMTRS>
           </CCSTMTTRNRS>
           </CREDITCARDMSGSRSV1>
           </OFX>
           """;

    private static string Between(string value, string startMarker, string endMarker)
    {
        var start = value.IndexOf(startMarker, StringComparison.Ordinal) + startMarker.Length;
        var end = value.IndexOf(endMarker, start, StringComparison.Ordinal);
        return value[start..end];
    }

    private static StatementImportRequest CreateRequest(
        Guid accountId,
        decimal openingBalance,
        decimal closingBalance)
        => new(
            accountId,
            new DateOnly(2026, 7, 1),
            new DateOnly(2026, 7, 31),
            openingBalance,
            closingBalance);

    private static StatementImportService CreateService(KanakkupillaDbContext context)
        => new(
            context,
            new CurrentUserProvider(new UserRepository(context, TimeProvider.System)),
            context.Database.IsRelational() ? new EfUnitOfWork(context) : new InlineUnitOfWork(),
            TimeProvider.System);

    private static TransactionService CreateTransactionService(KanakkupillaDbContext context)
        => new(
            new TransactionRepository(context, TimeProvider.System),
            new AccountRepository(context, TimeProvider.System),
            new TagRepository(context),
            new CurrentUserProvider(new UserRepository(context, TimeProvider.System)),
            context.Database.IsRelational() ? new EfUnitOfWork(context) : new InlineUnitOfWork(),
            TimeProvider.System);

    private static async Task<(Guid UserId, Guid AccountId)> SeedProfileAsync(KanakkupillaDbContext context)
    {
        var userId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        context.Users.Add(new User { Id = userId, DisplayName = "Statement user" });
        await context.SaveChangesAsync();
        await LegacyMigrationSeeder.InsertAccountAsync(context, userId, accountId, "Main");
        return (userId, accountId);
    }

    private static Transaction CreateTransaction(
        Guid accountId,
        decimal amount,
        TransactionType type,
        string category,
        DateOnly date,
        string? note)
    {
        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            Amount = amount,
            Currency = Currency.INR,
            TransactionType = type,
            Category = category,
            TransactionDate = date,
            Note = note,
        };
        foreach (var entry in LedgerEntryFactory.Create(transaction))
            transaction.LedgerEntries.Add(entry);
        return transaction;
    }

    private static KanakkupillaDbContext CreateContext(SqliteConnection connection)
    {
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite(connection)
            .Options;
        return new KanakkupillaDbContext(options);
    }
}
