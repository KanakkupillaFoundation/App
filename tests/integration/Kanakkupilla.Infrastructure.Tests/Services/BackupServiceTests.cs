using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Innvt.Framework.Contracts.Crypto;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class BackupServiceDeleteTests : IDisposable
{
    private readonly KanakkupillaDbContext _context = TestDbContextFactory.Create();

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task DeleteLocalDataAsync_RemovesUserDataButPreservesFinancialTips()
    {
        var userId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        _context.FinancialTips.Add(new FinancialTip
        {
            Id = 1,
            Category = "saving",
            Title = "Save first",
            Content = "Move money to savings before spending.",
            IsShown = true,
            ShownDate = new DateOnly(2026, 7, 18),
        });
        _context.Users.Add(new User
        {
            Id = userId,
            DisplayName = "Local user",
        });
        _context.Accounts.Add(new Account
        {
            Id = accountId,
            UserId = userId,
            Name = "Savings",
        });
        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            Amount = 10m,
            TransactionType = TransactionType.Expense,
            Category = "split",
            TransactionDate = new DateOnly(2026, 7, 18),
        };
        transaction.Splits.Add(new TransactionSplit
        {
            Id = Guid.NewGuid(),
            TransactionId = transaction.Id,
            Category = "food",
            Amount = 6m,
            SortOrder = 0,
            CreatedAtUtc = transaction.CreatedAtUtc,
        });
        transaction.Splits.Add(new TransactionSplit
        {
            Id = Guid.NewGuid(),
            TransactionId = transaction.Id,
            Category = "transport",
            Amount = 4m,
            SortOrder = 1,
            CreatedAtUtc = transaction.CreatedAtUtc,
        });
        foreach (var entry in LedgerEntryFactory.Create(transaction))
            transaction.LedgerEntries.Add(entry);
        _context.Transactions.Add(transaction);
        var subscription = new Subscription
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            DebitAccountId = accountId,
            Name = "Storage",
            Amount = 25m,
            NextBillingDate = new DateOnly(2026, 7, 18),
        };
        var renewalTransaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            Amount = subscription.Amount,
            TransactionType = TransactionType.Expense,
            Category = "subscription",
            TransactionDate = subscription.NextBillingDate,
        };
        foreach (var entry in LedgerEntryFactory.Create(renewalTransaction))
            renewalTransaction.LedgerEntries.Add(entry);
        _context.Subscriptions.Add(subscription);
        _context.Transactions.Add(renewalTransaction);
        _context.SubscriptionRenewals.Add(new SubscriptionRenewal
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            SubscriptionId = subscription.Id,
            TransactionId = renewalTransaction.Id,
            OccurrenceDate = renewalTransaction.TransactionDate,
            Amount = renewalTransaction.Amount,
            Currency = renewalTransaction.Currency,
        });
        var loan = new LoanEmi
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            DebitAccountId = accountId,
            Name = "Local loan",
            PrincipalAmount = 1000m,
            OutstandingAmount = 900m,
            EmiAmount = 100m,
            OriginalTenureMonths = 10,
            RemainingMonths = 9,
            DueDayOfMonth = 18,
            StartDate = new DateOnly(2026, 7, 18),
        };
        var loanTransaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            Amount = 100m,
            TransactionType = TransactionType.Expense,
            Category = "loan-emi",
            TransactionDate = loan.StartDate,
        };
        foreach (var entry in LedgerEntryFactory.Create(loanTransaction))
            loanTransaction.LedgerEntries.Add(entry);
        _context.LoanEmis.Add(loan);
        _context.Transactions.Add(loanTransaction);
        _context.LoanEmiServicingEvents.Add(new LoanEmiServicingEvent
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            LoanEmiId = loan.Id,
            TransactionId = loanTransaction.Id,
            EventType = LoanEmiEventType.ScheduledPayment,
            EffectiveDate = loan.StartDate,
            PaymentAmount = 100m,
            PrincipalComponent = 100m,
            InterestComponent = 0m,
            PreviousOutstandingAmount = 1000m,
            NewOutstandingAmount = 900m,
            PreviousEmiAmount = 100m,
            NewEmiAmount = 100m,
            PreviousRemainingMonths = 10,
            NewRemainingMonths = 9,
            PreviousIsActive = true,
            NewIsActive = true,
            Note = "Local EMI payment",
        });
        _context.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Action = "Seeded",
            EntityType = nameof(User),
            Summary = "Seeded test user.",
        });
        var asset = Asset.Create(
            userId,
            "Family home",
            AssetCategory.RealEstate,
            null,
            DateTime.UtcNow);
        _context.Assets.Add(asset);
        _context.AssetOwnerships.Add(AssetOwnership.Create(
            asset.Id,
            null,
            100m,
            DateTime.UtcNow));
        _context.AssetValuationSnapshots.Add(AssetValuationSnapshot.Create(
            asset.Id,
            2_500_000m,
            Currency.INR,
            new DateOnly(2026, 7, 18),
            AssetValuationMethod.ManualEstimate,
            "Owner estimate",
            ValuationConfidence.Medium,
            null,
            null,
            DateTime.UtcNow));
        _context.Liabilities.Add(Liability.Create(
            userId,
            "Mortgage",
            LiabilityCategory.Mortgage,
            900_000m,
            Currency.INR,
            8.5m,
            asset.Id,
            null,
            null,
            DateTime.UtcNow));
        var budget = new Budget
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Category = "food",
            LimitAmount = 1_000m,
            Currency = Currency.INR,
            Frequency = Frequency.Monthly,
            StartDate = new DateOnly(2026, 7, 1),
        };
        _context.Budgets.Add(budget);
        _context.BudgetRevisions.Add(new BudgetRevision
        {
            Id = Guid.NewGuid(),
            BudgetId = budget.Id,
            UserId = userId,
            Sequence = 1,
            RevisionKind = BudgetRevisionKind.Created,
            Category = budget.Category,
            LimitAmount = budget.LimitAmount,
            Currency = budget.Currency,
            Frequency = budget.Frequency,
            StartDate = budget.StartDate,
            IsActive = true,
            EffectiveFromDate = budget.StartDate,
            RecordedAtUtc = budget.CreatedAtUtc,
        });
        _context.CategoryPresentationPreferences.Add(new CategoryPresentationPreference
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TransactionType = TransactionType.Expense,
            CanonicalCategoryKey = "food",
            DisplayNameOverride = "Meals",
            GroupKey = "lifestyle",
            IconKey = "IconFood",
            ColorHex = "#D84315",
            IsVisible = true,
            Nature = SpendingNature.Need,
            SearchAliasesJson = "[\"Lunch\"]",
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow,
        });
        await _context.SaveChangesAsync();

        var service = new BackupService(_context, TimeProvider.System);

        await service.DeleteLocalDataAsync();

        var retainedTip = await _context.FinancialTips.SingleAsync();
        Assert.False(retainedTip.IsShown);
        Assert.Null(retainedTip.ShownDate);
        Assert.Empty(await _context.Users.ToListAsync());
        Assert.Empty(await _context.Accounts.ToListAsync());
        Assert.Empty(await _context.Transactions.ToListAsync());
        Assert.Empty(await _context.TransactionSplits.ToListAsync());
        Assert.Empty(await _context.LedgerEntries.ToListAsync());
        Assert.Empty(await _context.LoanEmiServicingEvents.ToListAsync());
        Assert.Empty(await _context.SubscriptionRenewals.ToListAsync());
        Assert.Empty(await _context.AuditLogEntries.ToListAsync());
        Assert.Empty(await _context.Budgets.ToListAsync());
        Assert.Empty(await _context.BudgetRevisions.ToListAsync());
        Assert.Empty(await _context.Assets.ToListAsync());
        Assert.Empty(await _context.AssetOwnerships.ToListAsync());
        Assert.Empty(await _context.AssetValuationSnapshots.ToListAsync());
        Assert.Empty(await _context.Liabilities.ToListAsync());
        Assert.Empty(await _context.CategoryPresentationPreferences.ToListAsync());
    }
}

public sealed partial class BackupServicePortableTests : IAsyncLifetime
{
    private const string RecoveryPassword = "correct horse battery staple";

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        $"kanakkupilla-backup-{Guid.NewGuid():N}");
    private readonly TimeProvider _timeProvider = new FixedTimeProvider(
        new DateTimeOffset(2026, 7, 18, 12, 30, 0, TimeSpan.Zero));
    private KanakkupillaDbContext _context = null!;
    private string DatabasePath => Path.Combine(_directory, "kanakkupilla.db");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        _context = CreateContext();
        await _context.Database.MigrateAsync();
        await SeedValidDataAsync();
    }

    public async Task DisposeAsync()
    {
        await _context.DisposeAsync();
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public async Task DeleteLocalDataAsync_RealDatabaseErasesAllUserTablesAndResetsTips()
    {
        await SeedSplitAsync();
        await SeedStatementImportAsync();
        await SeedCorrectionAsync();
        await SeedSubscriptionRenewalAsync(isScheduledOccurrence: true);
        await SeedLoanPaymentAsync(isScheduledOccurrence: true);
        var userId = await _context.Users.Select(user => user.Id).SingleAsync();
        var asset = Asset.Create(
            userId,
            "Family home",
            AssetCategory.RealEstate,
            null,
            _timeProvider.GetUtcNow().UtcDateTime);
        _context.Assets.Add(asset);
        _context.AssetOwnerships.Add(AssetOwnership.Create(
            asset.Id,
            null,
            100m,
            _timeProvider.GetUtcNow().UtcDateTime));
        _context.AssetValuationSnapshots.Add(AssetValuationSnapshot.Create(
            asset.Id,
            2_500_000m,
            Currency.INR,
            new DateOnly(2026, 7, 18),
            AssetValuationMethod.ManualEstimate,
            "Owner estimate",
            ValuationConfidence.Medium,
            null,
            null,
            _timeProvider.GetUtcNow().UtcDateTime));
        _context.Liabilities.Add(Liability.Create(
            userId,
            "Mortgage",
            LiabilityCategory.Mortgage,
            900_000m,
            Currency.INR,
            8.5m,
            asset.Id,
            null,
            null,
            _timeProvider.GetUtcNow().UtcDateTime));
        _context.FinancialTips.Add(new FinancialTip
        {
            Id = 1,
            Category = "saving",
            Title = "Save first",
            Content = "Move money to savings before spending.",
            IsShown = true,
            ShownDate = new DateOnly(2026, 7, 18),
        });
        _context.CategoryPresentationPreferences.Add(new CategoryPresentationPreference
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TransactionType = TransactionType.Expense,
            CanonicalCategoryKey = "food",
            DisplayNameOverride = "Meals",
            GroupKey = "lifestyle",
            IconKey = "IconFood",
            ColorHex = "#D84315",
            IsVisible = true,
            Nature = SpendingNature.Need,
            SearchAliasesJson = "[\"Lunch\"]",
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
            UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        });
        await _context.SaveChangesAsync();

        await CreateService().DeleteLocalDataAsync();

        _context.ChangeTracker.Clear();
        var retainedTip = await _context.FinancialTips.SingleAsync();
        Assert.False(retainedTip.IsShown);
        Assert.Null(retainedTip.ShownDate);
        Assert.Empty(await _context.Users.ToListAsync());
        Assert.Empty(await _context.Accounts.ToListAsync());
        Assert.Empty(await _context.Transactions.ToListAsync());
        Assert.Empty(await _context.TransactionSplits.ToListAsync());
        Assert.Empty(await _context.StatementImportRows.ToListAsync());
        Assert.Empty(await _context.StatementImports.ToListAsync());
        Assert.Empty(await _context.LedgerEntries.ToListAsync());
        Assert.Empty(await _context.LoanEmiServicingEvents.ToListAsync());
        Assert.Empty(await _context.SubscriptionRenewals.ToListAsync());
        Assert.Empty(await _context.Budgets.ToListAsync());
        Assert.Empty(await _context.BudgetRevisions.ToListAsync());
        Assert.Empty(await _context.Assets.ToListAsync());
        Assert.Empty(await _context.AssetOwnerships.ToListAsync());
        Assert.Empty(await _context.AssetValuationSnapshots.ToListAsync());
        Assert.Empty(await _context.Liabilities.ToListAsync());
        Assert.Empty(await _context.CategoryPresentationPreferences.ToListAsync());
        var valuationDeleteTriggerCount = await _context.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS "Value"
            FROM "sqlite_master"
            WHERE "type" = 'trigger'
              AND "name" = 'TRG_AssetValuationSnapshots_Immutable_Delete'
            """).SingleAsync();
        Assert.Equal(1, valuationDeleteTriggerCount);
        var transactionTriggerCount = await _context.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS "Value"
            FROM "sqlite_master"
            WHERE "type" = 'trigger'
              AND "name" IN ('TRG_Transactions_Immutable_Update', 'TRG_Transactions_Immutable_Delete')
            """).SingleAsync();
        Assert.Equal(2, transactionTriggerCount);
        var budgetRevisionTriggerCount = await _context.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS "Value"
            FROM "sqlite_master"
            WHERE "type" = 'trigger'
              AND "name" IN ('TRG_BudgetRevisions_Immutable_Update', 'TRG_BudgetRevisions_Immutable_Delete')
            """).SingleAsync();
        Assert.Equal(2, budgetRevisionTriggerCount);
        var budgetIdentityTriggerCount = await _context.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS "Value"
            FROM "sqlite_master"
            WHERE "type" = 'trigger'
              AND "name" = 'TRG_Budgets_Immutable_Identity_Update'
            """).SingleAsync();
        Assert.Equal(1, budgetIdentityTriggerCount);
        var transactionSplitTriggerCount = await _context.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS "Value"
            FROM "sqlite_master"
            WHERE "type" = 'trigger'
              AND "name" IN ('TRG_TransactionSplits_Immutable_Update', 'TRG_TransactionSplits_Immutable_Delete')
            """).SingleAsync();
        Assert.Equal(2, transactionSplitTriggerCount);
        var statementImportTriggerCount = await _context.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS "Value"
            FROM "sqlite_master"
            WHERE "type" = 'trigger'
              AND "name" IN (
                  'TRG_StatementImports_Validate_Insert',
                  'TRG_StatementImportRows_Validate_Insert',
                  'TRG_StatementImports_Immutable_Update',
                  'TRG_StatementImports_Immutable_Delete',
                  'TRG_StatementImportRows_Immutable_Update',
                  'TRG_StatementImportRows_Immutable_Delete')
            """).SingleAsync();
        Assert.Equal(6, statementImportTriggerCount);
    }

    [Fact]
    public async Task ExportAsync_WritesPortableAuthenticatedContainerAndMetadata()
    {
        var backup = await ExportAsync();
        var bytes = backup.ToArray();

        Assert.Equal("KNKPBAK2", System.Text.Encoding.ASCII.GetString(bytes, 0, 8));
        Assert.True(bytes.AsSpan().IndexOf("INNVTKE1"u8) > 0, "Expected INNVTKE1 hybrid KEM envelope header.");
        Assert.DoesNotContain("SQLite format 3", System.Text.Encoding.ASCII.GetString(bytes));
        Assert.DoesNotContain("Original profile", System.Text.Encoding.UTF8.GetString(bytes));

        backup.Position = 0;
        var metadata = await CreateService().ReadMetadataAsync(backup);

        Assert.Equal(2, metadata.FormatVersion);
        Assert.Equal(_timeProvider.GetUtcNow(), metadata.CreatedAtUtc);
        Assert.Equal(
            _context.Database.GetMigrations().Last(),
            metadata.DatabaseSchemaVersion);
        Assert.True(metadata.DatabaseSize >= 512);
    }

    [Fact]
    public async Task ExportJsonAsync_WritesCompleteReadableDataWithoutPinSecrets()
    {
        var user = await _context.Users.SingleAsync();
        user.IsPinEnabled = true;
        user.PinHash = "secret-pin-hash-must-not-leak";
        user.FailedPinAttempts = 7;
        user.PinLockedUntilUtc = _timeProvider.GetUtcNow().UtcDateTime.AddMinutes(15);
        user.AreAmountsHidden = true;
        _context.FinancialTips.Add(new FinancialTip
        {
            Id = 1,
            Category = "saving",
            Title = "Save first",
            Content = "Move money to savings before spending.",
            IsShown = true,
            ShownDate = new DateOnly(2026, 7, 18),
        });
        _context.IncomeSources.Add(new IncomeSource
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            CreditAccountId = _context.Accounts.Single().Id,
            Name = "Salary",
            Amount = 80_000m,
            GrossAmount = 100_000m,
            TaxWithheldAmount = 15_000m,
        });
        var subscription = new Subscription
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            DebitAccountId = _context.Accounts.Single().Id,
            Name = "Storage",
            Category = "subscription",
            Amount = 99m,
            Currency = Currency.INR,
            BillingFrequency = Frequency.Monthly,
            NextBillingDate = new DateOnly(2026, 7, 18),
        };
        var renewalTransaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = subscription.DebitAccountId.Value,
            Amount = subscription.Amount,
            Currency = subscription.Currency,
            TransactionType = TransactionType.Expense,
            Category = subscription.Category,
            Note = "Storage renewal",
            TransactionDate = subscription.NextBillingDate,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        };
        foreach (var entry in LedgerEntryFactory.Create(renewalTransaction))
            renewalTransaction.LedgerEntries.Add(entry);
        _context.Subscriptions.Add(subscription);
        _context.Transactions.Add(renewalTransaction);
        _context.SubscriptionRenewals.Add(new SubscriptionRenewal
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            SubscriptionId = subscription.Id,
            TransactionId = renewalTransaction.Id,
            OccurrenceDate = renewalTransaction.TransactionDate,
            Amount = renewalTransaction.Amount,
            Currency = renewalTransaction.Currency,
            RecordedAtUtc = renewalTransaction.CreatedAtUtc,
        });
        _context.CategoryPresentationPreferences.Add(new CategoryPresentationPreference
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TransactionType = TransactionType.Expense,
            CanonicalCategoryKey = "food",
            DisplayNameOverride = "Meals",
            GroupKey = "lifestyle",
            IconKey = "IconFood",
            ColorHex = "#D84315",
            IsVisible = true,
            Nature = SpendingNature.Need,
            SearchAliasesJson = "[\"Lunch\",\"Dining out\"]",
            SortOrder = 2,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
            UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        });
        await _context.SaveChangesAsync();
        var loanEventId = await SeedLoanPaymentAsync(isScheduledOccurrence: true);
        var correction = await SeedCorrectionAsync();
        await using var destination = new MemoryStream();

        var metadata = await CreatePersonalDataExportService().ExportJsonAsync(destination);

        var json = System.Text.Encoding.UTF8.GetString(destination.ToArray());
        Assert.DoesNotContain("secret-pin-hash-must-not-leak", json, StringComparison.Ordinal);
        Assert.DoesNotContain("failedPinAttempts", json, StringComparison.Ordinal);
        Assert.DoesNotContain("pinLockedUntilUtc", json, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.Equal(1, root.GetProperty("formatVersion").GetInt32());
        Assert.Equal(metadata.RecordCount, root.GetProperty("recordCount").GetInt32());
        Assert.Contains(
            "not encrypted",
            root.GetProperty("securityNotice").GetString() ?? string.Empty,
            StringComparison.OrdinalIgnoreCase);
        var profile = root.GetProperty("profile");
        Assert.Equal("Original profile", profile.GetProperty("displayName").GetString());
        Assert.True(profile.GetProperty("hasPinCredential").GetBoolean());
        Assert.True(profile.GetProperty("areAmountsHidden").GetBoolean());
        Assert.False(profile.TryGetProperty("pinHash", out _));
        var data = root.GetProperty("data");
        Assert.Single(data.GetProperty("accounts").EnumerateArray());
        Assert.Equal(5, data.GetProperty("transactions").EnumerateArray().Count());
        Assert.Equal(5, data.GetProperty("ledgerEntries").EnumerateArray().Count());
        var reversal = data.GetProperty("transactions").EnumerateArray().Single(item =>
            item.GetProperty("id").GetGuid() == correction.ReversalId);
        Assert.Equal(
            correction.OriginalId,
            reversal.GetProperty("reversalOfTransactionId").GetGuid());
        Assert.Equal(
            "Receipt total was corrected.",
            reversal.GetProperty("correctionReason").GetString());
        var replacement = data.GetProperty("transactions").EnumerateArray().Single(item =>
            item.GetProperty("id").GetGuid() == correction.ReplacementId);
        Assert.Equal(
            correction.OriginalId,
            replacement.GetProperty("supersedesTransactionId").GetGuid());
        var loanEvent = Assert.Single(data.GetProperty("loanEmiServicingHistory").EnumerateArray());
        Assert.Equal(loanEventId, loanEvent.GetProperty("id").GetGuid());
        Assert.Equal("ScheduledPayment", loanEvent.GetProperty("eventType").GetString());
        Assert.Equal(100m, loanEvent.GetProperty("paymentAmount").GetDecimal());
        var renewal = Assert.Single(data.GetProperty("subscriptionRenewals").EnumerateArray());
        Assert.Equal(renewalTransaction.Id, renewal.GetProperty("transactionId").GetGuid());
        Assert.Equal(99m, renewal.GetProperty("amount").GetDecimal());
        var budgetRevision = Assert.Single(data.GetProperty("budgetRevisions").EnumerateArray());
        Assert.Equal("Created", budgetRevision.GetProperty("revisionKind").GetString());
        Assert.Equal(1, budgetRevision.GetProperty("sequence").GetInt32());
        Assert.Empty(data.GetProperty("goalRevisions").EnumerateArray());
        Assert.Single(data.GetProperty("financialTipHistory").EnumerateArray());
        var income = Assert.Single(data.GetProperty("incomeSources").EnumerateArray());
        Assert.Equal(80_000m, income.GetProperty("amount").GetDecimal());
        Assert.Equal(100_000m, income.GetProperty("grossAmount").GetDecimal());
        Assert.Equal(15_000m, income.GetProperty("taxWithheldAmount").GetDecimal());
        Assert.Empty(data.GetProperty("transactionSplits").EnumerateArray());
        Assert.Empty(data.GetProperty("transactionCaptureDefaults").EnumerateArray());
        Assert.Empty(data.GetProperty("transactionCaptureTemplates").EnumerateArray());
        Assert.Empty(data.GetProperty("statementImports").EnumerateArray());
        Assert.Empty(data.GetProperty("statementImportRows").EnumerateArray());
        Assert.Empty(data.GetProperty("merchantAliases").EnumerateArray());
        var categoryPreference = Assert.Single(
            data.GetProperty("categoryPresentationPreferences").EnumerateArray());
        Assert.Equal("Expense", categoryPreference.GetProperty("transactionType").GetString());
        Assert.Equal("food", categoryPreference.GetProperty("canonicalCategoryKey").GetString());
        Assert.Equal("Meals", categoryPreference.GetProperty("displayNameOverride").GetString());
        Assert.Collection(
            categoryPreference.GetProperty("searchAliases").EnumerateArray(),
            alias => Assert.Equal("Lunch", alias.GetString()),
            alias => Assert.Equal("Dining out", alias.GetString()));
        Assert.False(categoryPreference.TryGetProperty("searchAliasesJson", out _));
        Assert.Empty(data.GetProperty("statementReviewDecisions").EnumerateArray());
        Assert.Equal(41, data.EnumerateObject().Count());
        Assert.Equal(
            _context.Model.GetEntityTypes().Count(),
            data.EnumerateObject().Count() + 1);
    }

    [Fact]
    public async Task ExportJsonAsync_PreservesTransactionSplitEvidence()
    {
        var transactionId = await SeedSplitAsync();
        await using var destination = new MemoryStream();

        await CreatePersonalDataExportService().ExportJsonAsync(destination);

        using var document = JsonDocument.Parse(destination.ToArray());
        var splits = document.RootElement.GetProperty("data")
            .GetProperty("transactionSplits")
            .EnumerateArray()
            .Where(row => row.GetProperty("transactionId").GetGuid() == transactionId)
            .OrderBy(row => row.GetProperty("sortOrder").GetInt32())
            .ToList();
        Assert.Equal(2, splits.Count);
        Assert.Equal(("food", 650m), (
            splits[0].GetProperty("category").GetString(),
            splits[0].GetProperty("amount").GetDecimal()));
        Assert.Equal(("transport", 350m), (
            splits[1].GetProperty("category").GetString(),
            splits[1].GetProperty("amount").GetDecimal()));
    }

    [Fact]
    public async Task ImportAsync_RestoresValidatedTransactionSplitEvidence()
    {
        var transactionId = await SeedSplitAsync();
        var backup = await ExportAsync();
        await CreateService().DeleteLocalDataAsync();

        backup.Position = 0;
        await CreateService().ImportAsync(backup, RecoveryPassword);
        _context.ChangeTracker.Clear();

        var restored = await _context.TransactionSplits
            .Where(split => split.TransactionId == transactionId)
            .OrderBy(split => split.SortOrder)
            .ToListAsync();
        Assert.Equal([650m, 350m], restored.Select(split => split.Amount));
    }

    [Fact]
    public async Task ExportJsonAsync_PreservesStatementReconciliationEvidence()
    {
        var statementId = await SeedStatementImportAsync();
        await using var destination = new MemoryStream();

        await CreatePersonalDataExportService().ExportJsonAsync(destination);

        using var document = JsonDocument.Parse(destination.ToArray());
        var data = document.RootElement.GetProperty("data");
        var statement = Assert.Single(data.GetProperty("statementImports").EnumerateArray());
        var row = Assert.Single(data.GetProperty("statementImportRows").EnumerateArray());
        Assert.Equal(statementId, statement.GetProperty("id").GetGuid());
        Assert.Equal("BACKUP-STMT-1", row.GetProperty("sourceReference").GetString());
        Assert.Equal("Imported", row.GetProperty("resolution").GetString());
    }

    [Fact]
    public async Task ImportAsync_RestoresValidatedStatementReconciliationEvidence()
    {
        var statementId = await SeedStatementImportAsync();
        var backup = await ExportAsync();
        await CreateService().DeleteLocalDataAsync();

        backup.Position = 0;
        await CreateService().ImportAsync(backup, RecoveryPassword);
        _context.ChangeTracker.Clear();

        Assert.Equal(statementId, await _context.StatementImports.Select(item => item.Id).SingleAsync());
        Assert.Equal("BACKUP-STMT-1", await _context.StatementImportRows
            .Select(item => item.SourceReference)
            .SingleAsync());
    }

    [Fact]
    public async Task ImportAsync_RestoresDataAndCreatesEncryptedSafetyBackup()
    {
        var backup = await ExportAsync();
        await ChangeProfileAfterBackupAsync();

        backup.Position = 0;
        var metadata = await CreateService().ImportAsync(backup, RecoveryPassword);

        _context.ChangeTracker.Clear();
        var restoredUser = await _context.Users.SingleAsync();
        Assert.Equal("Original profile", restoredUser.DisplayName);
        Assert.Equal(ThemePreference.Dark, restoredUser.ThemePreference);
        Assert.Equal("ta", restoredUser.PreferredLanguage);
        Assert.Equal(1.3, restoredUser.FontScale);
        Assert.True(restoredUser.AreAmountsHidden);
        Assert.Equal(
            "accounts|transactions|dashboard|reports",
            restoredUser.BottomNavigationLayout);
        Assert.Single(await _context.Transactions.ToListAsync());
        Assert.Equal(2, metadata.FormatVersion);

        var safetyDirectory = Path.Combine(_directory, "SafetyBackups");
        var safetyBackup = Assert.Single(Directory.EnumerateFiles(safetyDirectory, "*.db"));
        var header = new byte[16];
        await using var safetyStream = File.OpenRead(safetyBackup);
        await safetyStream.ReadExactlyAsync(header);
        Assert.NotEqual("SQLite format 3\0", System.Text.Encoding.ASCII.GetString(header));
    }

    [Fact]
    public async Task ImportAsync_RestoresValidatedSubscriptionRenewalEvidence()
    {
        var renewalId = await SeedSubscriptionRenewalAsync(isScheduledOccurrence: true);
        var backup = await ExportAsync();
        await ChangeProfileAfterBackupAsync();

        backup.Position = 0;
        await CreateService().ImportAsync(backup, RecoveryPassword);

        _context.ChangeTracker.Clear();
        var renewal = await _context.SubscriptionRenewals
            .Include(item => item.Transaction)
                .ThenInclude(transaction => transaction.LedgerEntries)
            .SingleAsync(item => item.Id == renewalId);
        Assert.Equal(TransactionType.Expense, renewal.Transaction.TransactionType);
        Assert.Single(renewal.Transaction.LedgerEntries);
    }

    [Fact]
    public async Task ImportAsync_RestoresValidatedLoanServicingEvidence()
    {
        var servicingEventId = await SeedLoanPaymentAsync(isScheduledOccurrence: true);
        var backup = await ExportAsync();
        await ChangeProfileAfterBackupAsync();

        backup.Position = 0;
        await CreateService().ImportAsync(backup, RecoveryPassword);

        _context.ChangeTracker.Clear();
        var servicingEvent = await _context.LoanEmiServicingEvents
            .Include(item => item.Transaction)
                .ThenInclude(transaction => transaction!.LedgerEntries)
            .SingleAsync(item => item.Id == servicingEventId);
        Assert.Equal(LoanEmiEventType.ScheduledPayment, servicingEvent.EventType);
        Assert.Equal(TransactionType.Expense, servicingEvent.Transaction!.TransactionType);
        Assert.Single(servicingEvent.Transaction.LedgerEntries);
        var loan = await _context.LoanEmis.SingleAsync(item => item.Id == servicingEvent.LoanEmiId);
        Assert.Equal(servicingEvent.NewOutstandingAmount, loan.OutstandingAmount);
    }

    [Fact]
    public async Task ImportAsync_RestoresValidatedTransactionCorrectionEvidence()
    {
        var correction = await SeedCorrectionAsync();
        var backup = await ExportAsync();
        await ChangeProfileAfterBackupAsync();

        backup.Position = 0;
        await CreateService().ImportAsync(backup, RecoveryPassword);

        _context.ChangeTracker.Clear();
        var original = await _context.Transactions
            .Include(transaction => transaction.ReversalTransaction)
            .Include(transaction => transaction.ReplacementTransaction)
            .SingleAsync(transaction => transaction.Id == correction.OriginalId);
        Assert.Equal(correction.ReversalId, original.ReversalTransaction?.Id);
        Assert.Equal(correction.ReplacementId, original.ReplacementTransaction?.Id);
        await DatabaseInvariantValidator.ValidateAsync(_context, CancellationToken.None);
    }

    [Fact]
    public async Task ImportAsync_RejectsOffCadenceSubscriptionRenewalAndPreservesActiveDatabase()
    {
        await SeedSubscriptionRenewalAsync(isScheduledOccurrence: false);
        var backup = await ExportAsync();
        await RenameProfileAsync("Keep after invalid renewal");

        backup.Position = 0;
        var exception = await Assert.ThrowsAsync<BackupException>(() =>
            CreateService().ImportAsync(backup, RecoveryPassword));

        Assert.Equal(BackupFailureReason.IncompatibleSchema, exception.Reason);
        _context.ChangeTracker.Clear();
        Assert.Equal("Keep after invalid renewal", (await _context.Users.SingleAsync()).DisplayName);
    }

    [Fact]
    public async Task ImportAsync_RejectsOffCadenceLoanPaymentAndPreservesActiveDatabase()
    {
        await SeedLoanPaymentAsync(isScheduledOccurrence: false);
        var backup = await ExportAsync();
        await RenameProfileAsync("Keep after invalid EMI date");

        backup.Position = 0;
        var exception = await Assert.ThrowsAsync<BackupException>(() =>
            CreateService().ImportAsync(backup, RecoveryPassword));

        Assert.Equal(BackupFailureReason.IncompatibleSchema, exception.Reason);
        _context.ChangeTracker.Clear();
        Assert.Equal("Keep after invalid EMI date", (await _context.Users.SingleAsync()).DisplayName);
    }

    [Fact]
    public async Task ImportAsync_RejectsBrokenLoanSnapshotChainAndPreservesActiveDatabase()
    {
        await SeedLoanPaymentAsync(isScheduledOccurrence: true, addBrokenRateChange: true);
        var backup = await ExportAsync();
        await RenameProfileAsync("Keep after invalid EMI history");

        backup.Position = 0;
        var exception = await Assert.ThrowsAsync<BackupException>(() =>
            CreateService().ImportAsync(backup, RecoveryPassword));

        Assert.Equal(BackupFailureReason.IncompatibleSchema, exception.Reason);
        _context.ChangeTracker.Clear();
        Assert.Equal("Keep after invalid EMI history", (await _context.Users.SingleAsync()).DisplayName);
    }

    [Fact]
    public async Task ImportAsync_WithWrongPassword_PreservesActiveDatabase()
    {
        var backup = await ExportAsync();
        await RenameProfileAsync("Keep this profile");

        backup.Position = 0;
        var exception = await Assert.ThrowsAsync<BackupException>(() =>
            CreateService().ImportAsync(backup, "this password is wrong"));

        Assert.Equal(BackupFailureReason.AuthenticationFailed, exception.Reason);
        _context.ChangeTracker.Clear();
        Assert.Equal("Keep this profile", (await _context.Users.SingleAsync()).DisplayName);
    }

    [Fact]
    public async Task ImportAsync_WithTruncatedPayload_PreservesActiveDatabase()
    {
        var backup = await ExportAsync();
        var bytes = backup.ToArray()[..^17];
        await RenameProfileAsync("Keep after truncation");

        var exception = await Assert.ThrowsAsync<BackupException>(() =>
            CreateService().ImportAsync(new MemoryStream(bytes), RecoveryPassword));

        Assert.Equal(BackupFailureReason.CorruptData, exception.Reason);
        _context.ChangeTracker.Clear();
        Assert.Equal("Keep after truncation", (await _context.Users.SingleAsync()).DisplayName);
    }

    [Fact]
    public async Task ImportAsync_WithPayloadBitFlip_PreservesActiveDatabase()
    {
        var backup = await ExportAsync();
        var bytes = backup.ToArray();
        bytes[^32] ^= 0x40;
        await RenameProfileAsync("Keep after tamper");

        var exception = await Assert.ThrowsAsync<BackupException>(() =>
            CreateService().ImportAsync(new MemoryStream(bytes), RecoveryPassword));

        Assert.Equal(BackupFailureReason.CorruptData, exception.Reason);
        _context.ChangeTracker.Clear();
        Assert.Equal("Keep after tamper", (await _context.Users.SingleAsync()).DisplayName);
    }

    [Fact]
    public async Task ReadMetadataAsync_WithUnsupportedVersion_RejectsFile()
    {
        var backup = await ExportAsync();
        var bytes = backup.ToArray();
        const int bodyOffset = 12;
        const int versionOffset = bodyOffset + sizeof(int);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(versionOffset, sizeof(ushort)), 99);
        var bodyLength = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8, sizeof(int)));
        var checksum = SHA512.HashData(bytes.AsSpan(bodyOffset, bodyLength));
        checksum.CopyTo(bytes, bodyOffset + bodyLength);

        var exception = await Assert.ThrowsAsync<BackupException>(() =>
            CreateService().ReadMetadataAsync(new MemoryStream(bytes)));

        Assert.Equal(BackupFailureReason.UnsupportedVersion, exception.Reason);
    }

    [Fact]
    public async Task ReadMetadataAsync_AndImportAsync_WithTamperedMlDsa87SignatureAfterChecksumRecompute_RejectsFile()
    {
        var backup = await ExportAsync();
        var bytes = backup.ToArray();
        const int bodyOffset = 12;
        var bodyLength = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8, sizeof(int)));
        var signatureOffset = bodyOffset + bodyLength - InnvtPqcConstants.MlDsa87SignatureBytes;
        bytes[signatureOffset] ^= 0x5A;
        SHA512.HashData(bytes.AsSpan(bodyOffset, bodyLength)).CopyTo(bytes, bodyOffset + bodyLength);

        var readFailure = await Assert.ThrowsAsync<BackupException>(() =>
            CreateService().ReadMetadataAsync(new MemoryStream(bytes)));
        var importFailure = await Assert.ThrowsAsync<BackupException>(() =>
            CreateService().ImportAsync(new MemoryStream(bytes), RecoveryPassword));

        Assert.Equal(BackupFailureReason.CorruptData, readFailure.Reason);
        Assert.Equal(BackupFailureReason.CorruptData, importFailure.Reason);
    }

    [Fact]
    public async Task ReadMetadataAsync_AndImportAsync_WithTamperedInnvTke1EnvelopeAfterChecksumRecompute_RejectsFile()
    {
        var backup = await ExportAsync();
        var bytes = backup.ToArray();
        const int bodyOffset = 12;
        var bodyLength = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8, sizeof(int)));
        var envelopeOffset = bytes.AsSpan().IndexOf("INNVTKE1"u8);
        Assert.True(envelopeOffset > bodyOffset);
        bytes[envelopeOffset + 16] ^= 0x3C;
        SHA512.HashData(bytes.AsSpan(bodyOffset, bodyLength)).CopyTo(bytes, bodyOffset + bodyLength);

        var readFailure = await Assert.ThrowsAsync<BackupException>(() =>
            CreateService().ReadMetadataAsync(new MemoryStream(bytes)));
        var importFailure = await Assert.ThrowsAsync<BackupException>(() =>
            CreateService().ImportAsync(new MemoryStream(bytes), RecoveryPassword));

        Assert.Equal(BackupFailureReason.CorruptData, readFailure.Reason);
        Assert.Equal(BackupFailureReason.CorruptData, importFailure.Reason);
    }

    [Fact]
    public async Task ImportAsync_RestoresPrePqcLegacyKnpkbak1Backup()
    {
        var v2Backup = await ExportAsync();
        var v2Bytes = v2Backup.ToArray();
        var pqc = new BouncyCastlePqcCryptoProvider(preferNativeNet10: true);
        var (databaseKey, portableBytes) = UnpackV2PortableDatabase(v2Bytes, RecoveryPassword, pqc);
        var v1Bytes = BuildLegacyKnpkbak1Backup(
            databaseKey,
            portableBytes,
            RecoveryPassword,
            _timeProvider.GetUtcNow(),
            _context.Database.GetMigrations().Last(),
            pqc);
        CryptographicOperations.ZeroMemory(databaseKey);

        await RenameProfileAsync("Profile before legacy restore");

        await using var inspectStream = new MemoryStream(v1Bytes, writable: false);
        var v1Metadata = await CreateService().ReadMetadataAsync(inspectStream);
        Assert.Equal(1, v1Metadata.FormatVersion);

        await using var restoreStream = new MemoryStream(v1Bytes, writable: false);
        var restoredMetadata = await CreateService().ImportAsync(restoreStream, RecoveryPassword);
        Assert.Equal(1, restoredMetadata.FormatVersion);

        _context.ChangeTracker.Clear();
        var restoredUser = await _context.Users.SingleAsync();
        Assert.Equal("Original profile", restoredUser.DisplayName);
        Assert.Equal(ThemePreference.Dark, restoredUser.ThemePreference);
        Assert.Single(await _context.Transactions.ToListAsync());
    }

    private static (byte[] DatabaseKey, byte[] PortableBytes) UnpackV2PortableDatabase(
        byte[] v2Bytes,
        string recoveryPassword,
        IPqcCryptoProvider pqc)
    {
        Assert.Equal("KNKPBAK2", Encoding.ASCII.GetString(v2Bytes, 0, 8));
        const int bodyOffset = 12;
        var bodyLength = BinaryPrimitives.ReadInt32LittleEndian(v2Bytes.AsSpan(8, sizeof(int)));
        var body = v2Bytes.AsSpan(bodyOffset, bodyLength);
        var coreLength = BinaryPrimitives.ReadInt32LittleEndian(body[..sizeof(int)]);
        var core = body.Slice(sizeof(int), coreLength);
        var envLenOffset = sizeof(int) + coreLength;
        var envLength = BinaryPrimitives.ReadInt32LittleEndian(body.Slice(envLenOffset, sizeof(int)));
        var envelope = body.Slice(envLenOffset + sizeof(int), envLength);

        using var coreStream = new MemoryStream(core.ToArray(), writable: false);
        using var coreReader = new BinaryReader(coreStream, Encoding.UTF8);
        _ = coreReader.ReadUInt16();
        _ = coreReader.ReadInt64();
        _ = coreReader.ReadBytes(coreReader.ReadUInt16());
        _ = coreReader.ReadBytes(coreReader.ReadUInt16());
        var dbSize = coreReader.ReadInt64();
        var chunkSize = coreReader.ReadInt32();
        var chunkCount = coreReader.ReadInt32();
        _ = coreReader.ReadByte();
        _ = coreReader.ReadByte();
        var mem = coreReader.ReadInt32();
        var iter = coreReader.ReadInt32();
        var par = coreReader.ReadInt32();
        var salt = coreReader.ReadBytes(16);
        var noncePrefix = coreReader.ReadBytes(8);

        var masterIkm = pqc.DeriveKeyArgon2id(Encoding.UTF8.GetBytes(recoveryPassword), salt, mem, iter, par, 64);
        var prk = HKDF.Extract(HashAlgorithmName.SHA512, masterIkm, salt);
        var kemSeed = HKDF.Expand(HashAlgorithmName.SHA512, prk, InnvtPqcConstants.MlKem1024SeedBytes, "kanakkupilla-backup-v1\0ml-kem-1024-seed"u8.ToArray());
        var (_, kemPriv) = pqc.ImportMlKem1024FromSeed(kemSeed);
        var headerDigest = pqc.HashSha512(core);
        Assert.True(pqc.TryOpenHybridEnvelope(kemPriv, envelope, headerDigest, out var keyMaterial));

        var dbKey = keyMaterial[..32];
        var payloadKey = keyMaterial[32..64];
        var payloadOffset = bodyOffset + bodyLength + 64;
        using var output = new MemoryStream();
        using var aes = new AesGcm(payloadKey, 16);
        var pos = payloadOffset;
        for (var i = 0; i < chunkCount; i++)
        {
            var expectedLen = (int)Math.Min(chunkSize, dbSize - ((long)i * chunkSize));
            var nonce = new byte[12];
            noncePrefix.CopyTo(nonce, 0);
            BinaryPrimitives.WriteInt32BigEndian(nonce.AsSpan(8), i);
            var ad = new byte[headerDigest.Length + 8];
            headerDigest.CopyTo(ad, 0);
            BinaryPrimitives.WriteInt32BigEndian(ad.AsSpan(headerDigest.Length), i);
            BinaryPrimitives.WriteInt32BigEndian(ad.AsSpan(headerDigest.Length + 4), expectedLen);
            var pt = new byte[expectedLen];
            aes.Decrypt(nonce, v2Bytes.AsSpan(pos, expectedLen), v2Bytes.AsSpan(pos + expectedLen, 16), pt, ad);
            output.Write(pt);
            pos += expectedLen + 16;
        }

        return (dbKey, output.ToArray());
    }

    private static byte[] BuildLegacyKnpkbak1Backup(
        byte[] databaseKey,
        byte[] portableDbBytes,
        string recoveryPassword,
        DateTimeOffset createdAtUtc,
        string schemaVersion,
        IPqcCryptoProvider pqc)
    {
        const int chunkSize = 64 * 1024;
        var chunkCount = (portableDbBytes.Length + chunkSize - 1) / chunkSize;
        var salt = RandomNumberGenerator.GetBytes(16);
        var wrappingNonce = RandomNumberGenerator.GetBytes(12);
        var payloadNoncePrefix = RandomNumberGenerator.GetBytes(8);
        var payloadKey = RandomNumberGenerator.GetBytes(32);
        var payloadChecksum = SHA256.HashData(portableDbBytes);
        var kek = pqc.DeriveKeyArgon2id(Encoding.UTF8.GetBytes(recoveryPassword), salt, 19 * 1024, 2, 1, 32);

        using var coreStream = new MemoryStream();
        using (var writer = new BinaryWriter(coreStream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write((ushort)1);
            writer.Write(createdAtUtc.ToUnixTimeSeconds());
            var appBytes = Encoding.UTF8.GetBytes("0.2.2");
            writer.Write((ushort)appBytes.Length);
            writer.Write(appBytes);
            var schemaBytes = Encoding.UTF8.GetBytes(schemaVersion);
            writer.Write((ushort)schemaBytes.Length);
            writer.Write(schemaBytes);
            writer.Write((long)portableDbBytes.Length);
            writer.Write(chunkSize);
            writer.Write(chunkCount);
            writer.Write((byte)1);
            writer.Write((byte)19);
            writer.Write(19 * 1024);
            writer.Write(2);
            writer.Write(1);
            writer.Write(salt);
            writer.Write(wrappingNonce);
            writer.Write(payloadNoncePrefix);
            writer.Write(payloadChecksum);
            writer.Flush();
        }

        var core = coreStream.ToArray();
        var keyMaterial = new byte[64];
        databaseKey.CopyTo(keyMaterial, 0);
        payloadKey.CopyTo(keyMaterial, 32);
        var wrappedKeys = new byte[64];
        var wrappingTag = new byte[16];
        using (var wrapAes = new AesGcm(kek, 16))
            wrapAes.Encrypt(wrappingNonce, keyMaterial, wrappedKeys, wrappingTag, core);

        using var bodyStream = new MemoryStream();
        using (var writer = new BinaryWriter(bodyStream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(core.Length);
            writer.Write(core);
            writer.Write(wrappedKeys);
            writer.Write(wrappingTag);
            writer.Flush();
        }

        var body = bodyStream.ToArray();
        var bodyChecksum = SHA256.HashData(body);

        using var output = new MemoryStream();
        output.Write("KNKPBAK1"u8);
        output.Write(BitConverter.GetBytes(body.Length));
        output.Write(body);
        output.Write(bodyChecksum);

        var adPrefix = SHA256.HashData(core);
        using var payloadAes = new AesGcm(payloadKey, 16);
        var ct = new byte[chunkSize];
        var tag = new byte[16];
        for (var i = 0; i < chunkCount; i++)
        {
            var offset = i * chunkSize;
            var len = Math.Min(chunkSize, portableDbBytes.Length - offset);
            var nonce = new byte[12];
            payloadNoncePrefix.CopyTo(nonce, 0);
            BinaryPrimitives.WriteInt32BigEndian(nonce.AsSpan(8), i);
            var ad = new byte[adPrefix.Length + 8];
            adPrefix.CopyTo(ad, 0);
            BinaryPrimitives.WriteInt32BigEndian(ad.AsSpan(adPrefix.Length), i);
            BinaryPrimitives.WriteInt32BigEndian(ad.AsSpan(adPrefix.Length + 4), len);
            payloadAes.Encrypt(nonce, portableDbBytes.AsSpan(offset, len), ct.AsSpan(0, len), tag, ad);
            output.Write(ct.AsSpan(0, len));
            output.Write(tag);
        }

        return output.ToArray();
    }

    [Fact]
    public async Task ExportAsync_WithInsufficientStorage_FailsBeforeWriting()
    {
        await using var destination = new MemoryStream();
        var service = new BackupService(_context, _timeProvider, _ => 0);

        var exception = await Assert.ThrowsAsync<BackupException>(() =>
            service.ExportAsync(destination, RecoveryPassword));

        Assert.Equal(BackupFailureReason.InsufficientStorage, exception.Reason);
        Assert.Equal(0, destination.Length);
    }

    [Fact]
    public async Task ImportAsync_WithInsufficientStorage_PreservesActiveDatabase()
    {
        var backup = await ExportAsync();
        await RenameProfileAsync("Keep when storage is low");
        var service = new BackupService(_context, _timeProvider, _ => 0);

        backup.Position = 0;
        var exception = await Assert.ThrowsAsync<BackupException>(() =>
            service.ImportAsync(backup, RecoveryPassword));

        Assert.Equal(BackupFailureReason.InsufficientStorage, exception.Reason);
        _context.ChangeTracker.Clear();
        Assert.Equal("Keep when storage is low", (await _context.Users.SingleAsync()).DisplayName);
    }

    [Theory]
    [InlineData("20260521143648_InitialPhaseOneLocalCore")]
    [InlineData("20260525180909_WorkbookFinanceModel")]
    [InlineData("20260717115155_HardenPinCredentials")]
    [InlineData("20260718000705_PersistSetupProgress")]
    [InlineData("20260718032418_EnforceLedgerIntegrity")]
    [InlineData("20260718041948_ProtectLedgerAccountHistory")]
    public async Task ImportAsync_FromHistoricalSchema_MigratesBeforeReplacement(
        string migrationId)
    {
        var historicalPath = Path.Combine(_directory, $"historical-{Guid.NewGuid():N}.db");
        SqlCipherTestRuntime.EnsureInitialized();
        var historicalOptions = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite($"Data Source={historicalPath};Password=historical-device-key")
            .Options;
        await using var historicalContext = new KanakkupillaDbContext(historicalOptions);
        await historicalContext.Database.MigrateAsync(migrationId);
        var historicalService = new BackupService(historicalContext, _timeProvider);
        await using var backup = new MemoryStream();
        var exportedMetadata = await historicalService.ExportAsync(backup, RecoveryPassword);

        backup.Position = 0;
        await CreateService().ImportAsync(backup, RecoveryPassword);

        _context.ChangeTracker.Clear();
        Assert.Equal(migrationId, exportedMetadata.DatabaseSchemaVersion);
        Assert.Empty(await _context.Database.GetPendingMigrationsAsync());
        Assert.Empty(await _context.Users.ToListAsync());
    }

    [Fact]
    public async Task ImportAsync_Twice_ReplacesInsteadOfDuplicatingData()
    {
        var backup = await ExportAsync();
        var service = CreateService();

        backup.Position = 0;
        await service.ImportAsync(backup, RecoveryPassword);
        backup.Position = 0;
        await service.ImportAsync(backup, RecoveryPassword);

        _context.ChangeTracker.Clear();
        Assert.Single(await _context.Users.ToListAsync());
        Assert.Single(await _context.Accounts.ToListAsync());
        Assert.Single(await _context.Transactions.ToListAsync());
    }

    [Fact]
    public async Task ImportAsync_WithInvalidTransferCurrencyInvariant_PreservesActiveDatabase()
    {
        var accountId = await _context.Accounts.Select(account => account.Id).SingleAsync();
        var userId = await _context.Users.Select(user => user.Id).SingleAsync();
        var destinationId = Guid.NewGuid();
        _context.Accounts.Add(new Account
        {
            Id = destinationId,
            UserId = userId,
            Name = "USD account",
            AccountType = AccountType.Savings,
            Currency = Currency.USD,
        });
        var invalidTransfer = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            Amount = 10m,
            Currency = Currency.INR,
            TransactionType = TransactionType.Transfer,
            Category = "transfer",
            TransactionDate = new DateOnly(2026, 7, 18),
            TransferToAccountId = destinationId,
        };
        foreach (var entry in LedgerEntryFactory.Create(invalidTransfer))
            invalidTransfer.LedgerEntries.Add(entry);
        _context.Transactions.Add(invalidTransfer);
        await _context.SaveChangesAsync();
        var backup = await ExportAsync();

        await CreateService().DeleteLocalDataAsync();
        await SeedValidDataAsync();
        await RenameProfileAsync("Valid active profile");

        backup.Position = 0;
        var exception = await Assert.ThrowsAsync<BackupException>(() =>
            CreateService().ImportAsync(backup, RecoveryPassword));

        Assert.Equal(BackupFailureReason.IncompatibleSchema, exception.Reason);
        _context.ChangeTracker.Clear();
        Assert.Equal("Valid active profile", (await _context.Users.SingleAsync()).DisplayName);
        Assert.DoesNotContain(
            await _context.Transactions.ToListAsync(),
            transaction => transaction.TransactionType == TransactionType.Transfer);
    }

    [Fact]
    public async Task ImportAsync_WithCancellation_PreservesActiveDatabase()
    {
        var backup = await ExportAsync();
        await RenameProfileAsync("Keep after cancellation");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        backup.Position = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CreateService().ImportAsync(backup, RecoveryPassword, cts.Token));

        _context.ChangeTracker.Clear();
        Assert.Equal("Keep after cancellation", (await _context.Users.SingleAsync()).DisplayName);
    }

    [Fact]
    public async Task ImportAsync_WithNonContiguousKnownHistory_PreservesActiveProfile()
    {
        var first = _context.Database.GetMigrations().Order(StringComparer.Ordinal).First();
        await _context.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM __EFMigrationsHistory WHERE MigrationId={first};");
        await using var backup = await ExportAsync();
        await _context.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO __EFMigrationsHistory(MigrationId,ProductVersion) VALUES({first},'10.0.0');");
        await RenameProfileAsync("Keep the current profile");
        backup.Position = 0;

        var failure = await Assert.ThrowsAsync<BackupException>(() => CreateService().ImportAsync(backup, RecoveryPassword));

        Assert.Equal(BackupFailureReason.IncompatibleSchema, failure.Reason);
        Assert.Contains("incomplete or out of order", failure.Message);
        _context.ChangeTracker.Clear();
        Assert.Equal("Keep the current profile", (await _context.Users.SingleAsync()).DisplayName);
        Assert.False(DatabaseFileRecovery.HasPendingBoundary(DatabasePath));
    }

    [Fact]
    public async Task ImportAsync_WithDuplicateKnownHistory_PreservesActiveDataAndHistory()
    {
        KanakkupillaDbContext? sourceContext = null;
        MemoryStream? backupStream = null;
        var failures = new List<Exception>();
        try
        {
            await RenameProfileAsync("Keep after duplicate history");
            var activeHistory = await _context.Database.SqlQueryRaw<string>(
                "SELECT MigrationId AS Value FROM __EFMigrationsHistory ORDER BY MigrationId").ToArrayAsync();
            var sourcePath = Path.Combine(_directory, "duplicate-history-source.db");
            var sourceOptions = new DbContextOptionsBuilder<KanakkupillaDbContext>()
                .UseSqlite(new SqliteConnectionStringBuilder
                {
                    DataSource = sourcePath,
                    Password = "duplicate-history-test-device-key",
                }.ToString())
                .Options;
            var originalSource = new KanakkupillaDbContext(sourceOptions);
            sourceContext = originalSource;
            var originalBackup = new MemoryStream();
            backupStream = originalBackup;
            await originalSource.Database.MigrateAsync();
            originalSource.Users.Add(new User { Id = Guid.NewGuid(), DisplayName = "Malformed backup source" });
            await originalSource.SaveChangesAsync();
            var originalHistory = (await originalSource.Database.GetAppliedMigrationsAsync()).ToArray();
            var duplicateId = originalHistory[0];
            await originalSource.Database.ExecuteSqlRawAsync("""
                CREATE TABLE __DuplicateHistory AS
                    SELECT MigrationId, ProductVersion FROM __EFMigrationsHistory;
                DROP TABLE __EFMigrationsHistory;
                ALTER TABLE __DuplicateHistory RENAME TO __EFMigrationsHistory;
                """);
            await originalSource.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO __EFMigrationsHistory(MigrationId, ProductVersion)
                    SELECT MigrationId, ProductVersion FROM __EFMigrationsHistory WHERE MigrationId={duplicateId};
                """);
            var malformedHistory = await originalSource.Database.SqlQueryRaw<string>(
                "SELECT MigrationId AS Value FROM __EFMigrationsHistory ORDER BY MigrationId").ToArrayAsync();
            Assert.True(originalHistory.ToHashSet(StringComparer.Ordinal).SetEquals(malformedHistory));
            Assert.Equal(originalHistory.Length + 1, malformedHistory.Length);
            Assert.Equal(2, malformedHistory.Count(id => id == duplicateId));
            await new BackupService(originalSource, _timeProvider).ExportAsync(originalBackup, RecoveryPassword);
            originalBackup.Position = 0;

            var failure = await Assert.ThrowsAsync<BackupException>(() =>
                CreateService().ImportAsync(originalBackup, RecoveryPassword));

            Assert.Equal(BackupFailureReason.IncompatibleSchema, failure.Reason);
            var policyFailure = Assert.IsType<InvalidOperationException>(failure.InnerException);
            Assert.Equal("The original migration history contains duplicate entries.", policyFailure.Message);
            _context.ChangeTracker.Clear();
            Assert.Equal("Keep after duplicate history", (await _context.Users.SingleAsync()).DisplayName);
            Assert.Equal(activeHistory, await _context.Database.SqlQueryRaw<string>(
                "SELECT MigrationId AS Value FROM __EFMigrationsHistory ORDER BY MigrationId").ToArrayAsync());
            Assert.Equal(malformedHistory, await originalSource.Database.SqlQueryRaw<string>(
                "SELECT MigrationId AS Value FROM __EFMigrationsHistory ORDER BY MigrationId").ToArrayAsync());
            Assert.False(DatabaseFileRecovery.HasPendingBoundary(DatabasePath));
        }
        catch (Exception failure) { failures.Add(failure); }
        finally
        {
            if (backupStream is not null)
            {
                try { await backupStream.DisposeAsync(); }
                catch (Exception failure) { failures.Add(failure); }
            }
            if (sourceContext is not null)
            {
                try { await sourceContext.DisposeAsync(); }
                catch (Exception failure) { failures.Add(failure); }
            }
        }
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1)
            throw new AggregateException("Duplicate-history backup regression failed.", failures);
    }

    [Fact]
    public async Task Erase_RemovesManagedRecoveryCopiesAndPreservesExternalExports()
    {
        var external = Path.Combine(_directory, "user-export.knkp");
        await File.WriteAllTextAsync(external, "external export");
        foreach (var (folder, file) in new[]
        {
            ("SafetyBackups", "Kanakkupilla-pre-restore-test.db"),
            ("MigrationSafetyBackups", "Kanakkupilla-pre-migration-test.db"),
        })
        {
            Directory.CreateDirectory(Path.Combine(_directory, folder));
            await File.WriteAllTextAsync(Path.Combine(_directory, folder, file), "managed encrypted copy");
        }
        var staged = Path.Combine(_directory, ".kanakkupilla.db.import-staged-test.tmp");
        await File.WriteAllTextAsync(staged, "managed staged copy");
        await CreateService().DeleteLocalDataAsync();
        Assert.Empty(await _context.Users.ToListAsync());
        Assert.False(Directory.Exists(Path.Combine(_directory, "SafetyBackups")));
        Assert.False(Directory.Exists(Path.Combine(_directory, "MigrationSafetyBackups")));
        Assert.False(File.Exists(staged));
        Assert.True(File.Exists(external));
    }

    [Fact]
    public async Task ExportJson_IncludesEveryQuickStartDecisionAndTimestamp()
    {
        var owner = await _context.Users.SingleAsync();
        var progress = new SetupProgress { UserId = owner.Id, QuickStartMethod = QuickStartMethod.Empty };
        var started = new DateTime(2026, 7, 18, 12, 0, 0, DateTimeKind.Utc);
        progress.MarkQuickStartCompleted(QuickStartStep.BaseCurrency, started);
        progress.MarkQuickStartCompleted(QuickStartStep.StartMethod, started.AddMinutes(1));
        progress.MarkQuickStartCompleted(QuickStartStep.AppLock, started.AddMinutes(2));
        progress.MarkQuickStartCompleted(QuickStartStep.Home, started.AddMinutes(3));
        progress.CompleteQuickStart(started.AddMinutes(4));
        _context.SetupProgress.Add(progress);
        await _context.SaveChangesAsync();
        await using var destination = new MemoryStream();
        await CreatePersonalDataExportService().ExportJsonAsync(destination);
        using var document = JsonDocument.Parse(destination.ToArray());
        var exported = Assert.Single(document.RootElement.GetProperty("data").GetProperty("setupProgress").EnumerateArray());
        Assert.Equal("Completed", exported.GetProperty("quickStartState").GetString());
        Assert.Equal(QuickStartStepFlags.All.ToString(), exported.GetProperty("quickStartCompletedSteps").GetString());
        Assert.Equal("Empty", exported.GetProperty("quickStartMethod").GetString());
        Assert.Equal(started, exported.GetProperty("quickStartStartedAtUtc").GetDateTime());
        Assert.Equal(started.AddMinutes(4), exported.GetProperty("quickStartCompletedAtUtc").GetDateTime());
    }

    private KanakkupillaDbContext CreateContext()
    {
        SqlCipherTestRuntime.EnsureInitialized();
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite($"Data Source={DatabasePath};Password=test-device-key")
            .Options;
        return new KanakkupillaDbContext(options);
    }

    private BackupService CreateService()
        => new(_context, _timeProvider);

    private PersonalDataExportService CreatePersonalDataExportService()
        => new(_context, _timeProvider);

    private async Task<MemoryStream> ExportAsync()
    {
        var destination = new MemoryStream();
        await CreateService().ExportAsync(destination, RecoveryPassword);
        return destination;
    }

    private async Task RenameProfileAsync(string displayName)
    {
        _context.ChangeTracker.Clear();
        var user = await _context.Users.SingleAsync();
        user.DisplayName = displayName;
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
    }

    private async Task ChangeProfileAfterBackupAsync()
    {
        _context.ChangeTracker.Clear();
        var user = await _context.Users.SingleAsync();
        user.DisplayName = "Changed after backup";
        user.ThemePreference = ThemePreference.Light;
        user.PreferredLanguage = "en";
        user.FontScale = 0.8;
        user.AreAmountsHidden = false;
        user.BottomNavigationLayout = "income|subscriptions|dashboard|emis";
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
    }

    private async Task SeedValidDataAsync()
    {
        var userId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        _context.Users.Add(new User
        {
            Id = userId,
            DisplayName = "Original profile",
            PreferredCurrency = Currency.INR,
            PreferredLanguage = "ta",
            ThemePreference = ThemePreference.Dark,
            AreAmountsHidden = true,
            FontScale = 1.3,
            BottomNavigationLayout = "accounts|transactions|dashboard|reports",
        });
        _context.Accounts.Add(new Account
        {
            Id = accountId,
            UserId = userId,
            Name = "Everyday account",
            Currency = Currency.INR,
        });
        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            Amount = 250m,
            Currency = Currency.INR,
            TransactionType = TransactionType.Expense,
            Category = "food",
            TransactionDate = new DateOnly(2026, 7, 18),
        };
        foreach (var entry in LedgerEntryFactory.Create(transaction))
            transaction.LedgerEntries.Add(entry);
        _context.Transactions.Add(transaction);
        var budget = new Budget
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Category = "food",
            LimitAmount = 1_000m,
            Currency = Currency.INR,
            Frequency = Frequency.Monthly,
            StartDate = new DateOnly(2026, 7, 1),
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        };
        _context.Budgets.Add(budget);
        _context.BudgetRevisions.Add(new BudgetRevision
        {
            Id = Guid.NewGuid(),
            BudgetId = budget.Id,
            UserId = userId,
            Sequence = 1,
            RevisionKind = BudgetRevisionKind.Created,
            Category = budget.Category,
            LimitAmount = budget.LimitAmount,
            Currency = budget.Currency,
            Frequency = budget.Frequency,
            StartDate = budget.StartDate,
            IsActive = true,
            EffectiveFromDate = budget.StartDate,
            RecordedAtUtc = budget.CreatedAtUtc,
        });
        await _context.SaveChangesAsync();
    }

    private async Task<Guid> SeedSubscriptionRenewalAsync(bool isScheduledOccurrence)
    {
        var userId = await _context.Users.Select(user => user.Id).SingleAsync();
        var accountId = await _context.Accounts.Select(account => account.Id).SingleAsync();
        var anchor = new DateOnly(2026, 7, 18);
        var occurrenceDate = isScheduledOccurrence ? anchor : anchor.AddDays(1);
        var subscription = new Subscription
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            DebitAccountId = accountId,
            Name = "Validated storage",
            Category = "subscription",
            Amount = 199m,
            Currency = Currency.INR,
            BillingFrequency = Frequency.Monthly,
            EveryNMonths = 1,
            NextBillingDate = anchor,
            StartDate = anchor,
            IsActive = true,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        };
        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            Amount = subscription.Amount,
            Currency = subscription.Currency,
            TransactionType = TransactionType.Expense,
            Category = subscription.Category,
            Note = "Validated storage renewal",
            TransactionDate = occurrenceDate,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        };
        foreach (var entry in LedgerEntryFactory.Create(transaction))
            transaction.LedgerEntries.Add(entry);
        var renewalId = Guid.NewGuid();
        _context.Subscriptions.Add(subscription);
        _context.SubscriptionPriceChanges.Add(new SubscriptionPriceChange
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            SubscriptionId = subscription.Id,
            NewAmount = subscription.Amount,
            NewCurrency = subscription.Currency,
            EffectiveDate = anchor,
            Reason = "Initial recorded subscription price.",
            IsInitial = true,
            RecordedAtUtc = subscription.CreatedAtUtc,
        });
        _context.SubscriptionLifecycleEvents.Add(new SubscriptionLifecycleEvent
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            SubscriptionId = subscription.Id,
            EventType = SubscriptionLifecycleEventType.Created,
            EffectiveDate = anchor,
            Note = "Subscription created locally.",
            RecordedAtUtc = subscription.CreatedAtUtc,
        });
        _context.Transactions.Add(transaction);
        _context.SubscriptionRenewals.Add(new SubscriptionRenewal
        {
            Id = renewalId,
            UserId = userId,
            SubscriptionId = subscription.Id,
            TransactionId = transaction.Id,
            OccurrenceDate = occurrenceDate,
            Amount = transaction.Amount,
            Currency = transaction.Currency,
            RecordedAtUtc = transaction.CreatedAtUtc,
        });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        return renewalId;
    }

    private async Task<(Guid OriginalId, Guid ReversalId, Guid ReplacementId)> SeedCorrectionAsync()
    {
        _context.ChangeTracker.Clear();
        var original = await _context.Transactions.SingleAsync(transaction =>
            transaction.Category == "food" &&
            transaction.ReversalOfTransactionId == null &&
            transaction.SupersedesTransactionId == null);
        var accountId = original.AccountId;
        var service = new TransactionService(
            new TransactionRepository(_context, _timeProvider),
            new AccountRepository(_context, _timeProvider),
            new TagRepository(_context),
            new CurrentUserProvider(new UserRepository(_context, _timeProvider)),
            new EfUnitOfWork(_context),
            _timeProvider);
        await service.CorrectAsync(
            original.Id,
            accountId,
            275m,
            TransactionType.Expense,
            "food",
            original.TransactionDate,
            "Receipt total was corrected.");
        _context.ChangeTracker.Clear();
        var reversalId = await _context.Transactions
            .Where(transaction => transaction.ReversalOfTransactionId == original.Id)
            .Select(transaction => transaction.Id)
            .SingleAsync();
        var replacementId = await _context.Transactions
            .Where(transaction => transaction.SupersedesTransactionId == original.Id)
            .Select(transaction => transaction.Id)
            .SingleAsync();
        return (original.Id, reversalId, replacementId);
    }

    private async Task<Guid> SeedSplitAsync()
    {
        _context.ChangeTracker.Clear();
        var accountId = await _context.Accounts.Select(account => account.Id).SingleAsync();
        var service = new TransactionService(
            new TransactionRepository(_context, _timeProvider),
            new AccountRepository(_context, _timeProvider),
            new TagRepository(_context),
            new CurrentUserProvider(new UserRepository(_context, _timeProvider)),
            new EfUnitOfWork(_context),
            _timeProvider);
        var transactionId = await service.AddAsync(
            accountId,
            1_000m,
            TransactionType.Expense,
            "split",
            new DateOnly(2026, 7, 18),
            splits:
            [
                new TransactionSplitInput("food", 650m),
                new TransactionSplitInput("transport", 350m),
            ]);
        _context.ChangeTracker.Clear();
        return transactionId;
    }

    private async Task<Guid> SeedStatementImportAsync()
    {
        _context.ChangeTracker.Clear();
        var accountId = await _context.Accounts.Select(account => account.Id).SingleAsync();
        var openingBalance = await _context.LedgerEntries
            .Where(entry => entry.AccountId == accountId)
            .SumAsync(entry => entry.Direction == LedgerDirection.Credit ? entry.Amount : -entry.Amount);
        var closingBalance = openingBalance + 100m;
        var csv =
            "date,reference,type,amount,currency,category,note,tags,running_balance\n" +
            $"2027-01-01,BACKUP-STMT-1,income,100.00,INR,salary,Imported salary,,{closingBalance.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)}\n";
        var service = new StatementImportService(
            _context,
            new CurrentUserProvider(new UserRepository(_context, _timeProvider)),
            new EfUnitOfWork(_context),
            _timeProvider);
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        var preview = await service.PreviewAsync(
            stream,
            "backup-statement.csv",
            new StatementImportRequest(
                accountId,
                new DateOnly(2027, 1, 1),
                new DateOnly(2027, 1, 31),
                openingBalance,
                closingBalance));
        var result = await service.CommitAsync(preview.PreviewId);
        _context.ChangeTracker.Clear();
        return result.StatementImportId;
    }

    private async Task<Guid> SeedLoanPaymentAsync(
        bool isScheduledOccurrence,
        bool addBrokenRateChange = false)
    {
        var userId = await _context.Users.Select(user => user.Id).SingleAsync();
        var accountId = await _context.Accounts.Select(account => account.Id).SingleAsync();
        var anchor = new DateOnly(2026, 6, 5);
        var occurrenceDate = isScheduledOccurrence ? anchor : anchor.AddDays(1);
        var loan = new LoanEmi
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            DebitAccountId = accountId,
            Name = "Validated loan",
            PrincipalAmount = 1000m,
            OutstandingAmount = addBrokenRateChange ? 850m : 900m,
            EmiAmount = 100m,
            AnnualInterestRate = addBrokenRateChange ? 1m : 0m,
            OriginalTenureMonths = 10,
            RemainingMonths = 9,
            DueDayOfMonth = 5,
            Currency = Currency.INR,
            StartDate = anchor,
            IsActive = true,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        };
        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            Amount = 100m,
            Currency = Currency.INR,
            TransactionType = TransactionType.Expense,
            Category = "loan-emi",
            Note = "Validated EMI payment",
            TransactionDate = occurrenceDate,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        };
        foreach (var entry in LedgerEntryFactory.Create(transaction))
            transaction.LedgerEntries.Add(entry);
        var eventId = Guid.NewGuid();
        _context.LoanEmis.Add(loan);
        _context.Transactions.Add(transaction);
        _context.LoanEmiServicingEvents.Add(new LoanEmiServicingEvent
        {
            Id = eventId,
            UserId = userId,
            LoanEmiId = loan.Id,
            TransactionId = transaction.Id,
            EventType = LoanEmiEventType.ScheduledPayment,
            EffectiveDate = occurrenceDate,
            PaymentAmount = 100m,
            PrincipalComponent = 100m,
            InterestComponent = 0m,
            PreviousOutstandingAmount = 1000m,
            NewOutstandingAmount = 900m,
            PreviousAnnualInterestRate = 0m,
            NewAnnualInterestRate = 0m,
            PreviousEmiAmount = 100m,
            NewEmiAmount = 100m,
            PreviousRemainingMonths = 10,
            NewRemainingMonths = 9,
            PreviousIsActive = true,
            NewIsActive = true,
            Note = "Validated EMI payment",
            RecordedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        });
        if (addBrokenRateChange)
        {
            _context.LoanEmiServicingEvents.Add(new LoanEmiServicingEvent
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                LoanEmiId = loan.Id,
                EventType = LoanEmiEventType.RateChanged,
                EffectiveDate = anchor.AddDays(1),
                RateChangeStrategy = LoanRateChangeStrategy.KeepEmi,
                PreviousOutstandingAmount = 850m,
                NewOutstandingAmount = 850m,
                PreviousAnnualInterestRate = 0m,
                NewAnnualInterestRate = 1m,
                PreviousEmiAmount = 100m,
                NewEmiAmount = 100m,
                PreviousRemainingMonths = 9,
                NewRemainingMonths = 9,
                PreviousIsActive = true,
                NewIsActive = true,
                Note = "Corrupt disconnected rate snapshot",
                RecordedAtUtc = _timeProvider.GetUtcNow().UtcDateTime.AddTicks(1),
            });
        }
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        return eventId;
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
