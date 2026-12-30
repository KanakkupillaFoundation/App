using System.Globalization;
using System.Text.Json;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Services;

public sealed class PersonalDataExportService : IPersonalDataExportService
{
    private const int CurrentPersonalDataExportFormatVersion = 1;
    private readonly KanakkupillaDbContext _db;
    private readonly TimeProvider _timeProvider;

    public PersonalDataExportService(
        KanakkupillaDbContext db,
        TimeProvider timeProvider)
    {
        _db = db;
        _timeProvider = timeProvider;
    }

    public async Task<PersonalDataExportMetadata> ExportJsonAsync(
        Stream destination,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (!destination.CanWrite)
            throw new ArgumentException("The personal-data export destination must be writable.", nameof(destination));

        var exportedAt = _timeProvider.GetUtcNow();
        var appVersion = AppVersionReader.Get();
        var recordCount = 0;
        using var writer = new Utf8JsonWriter(destination, new JsonWriterOptions
        {
            Indented = true,
            SkipValidation = false,
        });

        writer.WriteStartObject();
        writer.WriteNumber("formatVersion", CurrentPersonalDataExportFormatVersion);
        writer.WriteString("exportedAtUtc", exportedAt);
        writer.WriteString("appVersion", appVersion);
        writer.WriteString(
            "securityNotice",
            "This JSON file is not encrypted. Store or share it only where you trust the recipient and storage provider.");

        var profile = await _db.Users.AsNoTracking().SingleOrDefaultAsync(ct);
        writer.WritePropertyName("profile");
        if (profile is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            WriteProfile(writer, profile);
            recordCount++;
        }

        writer.WritePropertyName("data");
        writer.WriteStartObject();
        recordCount += await WriteRowsAsync(
            writer,
            "householdMembers",
            _db.HouseholdMembers.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteHouseholdMember,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "accounts",
            _db.Accounts.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteAccount,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "incomeSources",
            _db.IncomeSources.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteIncomeSource,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "loanEmis",
            _db.LoanEmis.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteLoanEmi,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "loanEmiServicingHistory",
            _db.LoanEmiServicingEvents.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteLoanEmiServicingEvent,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "subscriptions",
            _db.Subscriptions.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteSubscription,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "subscriptionPriceHistory",
            _db.SubscriptionPriceChanges.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteSubscriptionPriceChange,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "subscriptionLifecycleHistory",
            _db.SubscriptionLifecycleEvents.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteSubscriptionLifecycleEvent,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "subscriptionRenewals",
            _db.SubscriptionRenewals.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteSubscriptionRenewal,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "recurringExpenses",
            _db.RecurringExpenses.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteRecurringExpense,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "recurringInvestments",
            _db.RecurringInvestments.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteRecurringInvestment,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "recurringSavings",
            _db.RecurringSavings.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteRecurringSaving,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "recurringContributions",
            _db.RecurringContributions.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteRecurringContribution,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "recurringOccurrenceSkips",
            _db.RecurringOccurrenceSkips.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteRecurringOccurrenceSkip,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "budgets",
            _db.Budgets.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteBudget,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "budgetRevisions",
            _db.BudgetRevisions.AsNoTracking()
                .OrderBy(row => row.BudgetId)
                .ThenBy(row => row.Sequence)
                .AsAsyncEnumerable(),
            WriteBudgetRevision,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "goals",
            _db.Goals.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteGoal,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "goalRevisions",
            _db.GoalRevisions.AsNoTracking()
                .OrderBy(row => row.GoalId)
                .ThenBy(row => row.Sequence)
                .AsAsyncEnumerable(),
            WriteGoalRevision,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "recurringTransactions",
            _db.RecurringTransactions.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteRecurringTransaction,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "transactions",
            _db.Transactions.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteTransaction,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "transactionSplits",
            _db.TransactionSplits.AsNoTracking()
                .OrderBy(row => row.TransactionId)
                .ThenBy(row => row.SortOrder)
                .AsAsyncEnumerable(),
            WriteTransactionSplit,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "statementImports",
            _db.StatementImports.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteStatementImport,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "statementImportRows",
            _db.StatementImportRows.AsNoTracking()
                .OrderBy(row => row.StatementImportId)
                .ThenBy(row => row.RowNumber)
                .AsAsyncEnumerable(),
            WriteStatementImportRow,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "merchantAliases",
            _db.MerchantAliases.AsNoTracking()
                .OrderBy(row => row.UserId)
                .ThenBy(row => row.TransactionType)
                .ThenBy(row => row.NormalizedAlias)
                .AsAsyncEnumerable(),
            WriteMerchantAlias,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "categoryPresentationPreferences",
            _db.CategoryPresentationPreferences.AsNoTracking()
                .OrderBy(row => row.UserId)
                .ThenBy(row => row.TransactionType)
                .ThenBy(row => row.SortOrder)
                .ThenBy(row => row.CanonicalCategoryKey)
                .AsAsyncEnumerable(),
            WriteCategoryPresentationPreference,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "statementReviewDecisions",
            _db.StatementReviewDecisions.AsNoTracking()
                .OrderBy(row => row.StatementImportRowId)
                .ThenBy(row => row.RecordedAtUtc)
                .ThenBy(row => row.Id)
                .AsAsyncEnumerable(),
            WriteStatementReviewDecision,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "ledgerEntries",
            _db.LedgerEntries.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteLedgerEntry,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "tags",
            _db.Tags.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteTag,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "transactionTags",
            _db.TransactionTags
                .AsNoTracking()
                .OrderBy(row => row.TransactionId)
                .ThenBy(row => row.TagId)
                .AsAsyncEnumerable(),
            WriteTransactionTag,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "transactionCaptureDefaults",
            _db.TransactionCaptureDefaults
                .AsNoTracking()
                .OrderBy(row => row.UserId)
                .ThenBy(row => row.TransactionType)
                .AsAsyncEnumerable(),
            WriteTransactionCaptureDefault,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "transactionCaptureTemplates",
            _db.TransactionCaptureTemplates
                .AsNoTracking()
                .OrderBy(row => row.UserId)
                .ThenBy(row => row.Name)
                .ThenBy(row => row.Id)
                .AsAsyncEnumerable(),
            WriteTransactionCaptureTemplate,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "assets",
            _db.Assets.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteAsset,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "assetOwnerships",
            _db.AssetOwnerships.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteAssetOwnership,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "assetValuationSnapshots",
            _db.AssetValuationSnapshots.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteAssetValuation,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "liabilities",
            _db.Liabilities.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteLiability,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "exchangeRates",
            _db.ExchangeRates.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteExchangeRate,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "financialAlerts",
            _db.FinancialAlerts.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteFinancialAlert,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "whatIfScenarios",
            _db.WhatIfScenarios.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteWhatIfScenario,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "auditLogEntries",
            _db.AuditLogEntries.AsNoTracking().OrderBy(row => row.Id).AsAsyncEnumerable(),
            WriteAuditLogEntry,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "setupProgress",
            _db.SetupProgress.AsNoTracking().OrderBy(row => row.UserId).AsAsyncEnumerable(),
            WriteSetupProgress,
            ct);
        recordCount += await WriteRowsAsync(
            writer,
            "financialTipHistory",
            _db.FinancialTips
                .AsNoTracking()
                .Where(row => row.IsShown || row.ShownDate != null)
                .OrderBy(row => row.Id)
                .AsAsyncEnumerable(),
            WriteFinancialTipHistory,
            ct);
        writer.WriteEndObject();
        writer.WriteNumber("recordCount", recordCount);
        writer.WriteEndObject();
        await writer.FlushAsync(ct);

        return new PersonalDataExportMetadata(
            CurrentPersonalDataExportFormatVersion,
            exportedAt,
            appVersion,
            recordCount);
    }

    private static async Task<int> WriteRowsAsync<T>(
        Utf8JsonWriter writer,
        string propertyName,
        IAsyncEnumerable<T> rows,
        Action<Utf8JsonWriter, T> writeRow,
        CancellationToken ct)
    {
        writer.WritePropertyName(propertyName);
        writer.WriteStartArray();
        var count = 0;
        await foreach (var row in rows.WithCancellation(ct))
        {
            writeRow(writer, row);
            count++;
        }
        writer.WriteEndArray();
        return count;
    }

    private static void WriteProfile(Utf8JsonWriter writer, User row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("displayName", row.DisplayName);
        WriteEnum(writer, "preferredCurrency", row.PreferredCurrency);
        writer.WriteString("preferredLanguage", row.PreferredLanguage);
        WriteEnum(writer, "themePreference", row.ThemePreference);
        writer.WriteBoolean("hasCompletedSetup", row.HasCompletedSetup);
        writer.WriteBoolean("isPinEnabled", row.IsPinEnabled);
        writer.WriteBoolean("hasPinCredential", !string.IsNullOrWhiteSpace(row.PinHash));
        writer.WriteBoolean("isBiometricEnabled", row.IsBiometricEnabled);
        writer.WriteBoolean("areLocalNotificationsEnabled", row.AreLocalNotificationsEnabled);
        writer.WriteBoolean("areAmountsHidden", row.AreAmountsHidden);
        writer.WriteNumber("fontScale", row.FontScale);
        writer.WriteString("bottomNavigationLayout", row.BottomNavigationLayout);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        WriteDateTime(writer, "lastModifiedAtUtc", row.LastModifiedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteAccount(Utf8JsonWriter writer, Account row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        WriteGuid(writer, "ownerId", row.OwnerId);
        writer.WriteString("name", row.Name);
        WriteEnum(writer, "accountType", row.AccountType);
        WriteEnum(writer, "currency", row.Currency);
        writer.WriteNumber("initialBalance", row.InitialBalance);
        WriteString(writer, "iconKey", row.IconKey);
        WriteNumber(writer, "minimumBalanceThreshold", row.MinimumBalanceThreshold);
        WriteNumber(writer, "maximumBalanceThreshold", row.MaximumBalanceThreshold);
        writer.WriteBoolean("isArchived", row.IsArchived);
        writer.WriteNumber("sortOrder", row.SortOrder);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        WriteDateTime(writer, "lastModifiedAtUtc", row.LastModifiedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteHouseholdMember(Utf8JsonWriter writer, HouseholdMember row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        writer.WriteString("name", row.Name);
        writer.WriteNumber("sortOrder", row.SortOrder);
        writer.WriteBoolean("isArchived", row.IsArchived);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        WriteDateTime(writer, "lastModifiedAtUtc", row.LastModifiedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteIncomeSource(Utf8JsonWriter writer, IncomeSource row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        WriteGuid(writer, "ownerId", row.OwnerId);
        WriteGuid(writer, "creditAccountId", row.CreditAccountId);
        writer.WriteString("name", row.Name);
        writer.WriteNumber("amount", row.Amount);
        WriteNumber(writer, "grossAmount", row.GrossAmount);
        WriteNumber(writer, "taxWithheldAmount", row.TaxWithheldAmount);
        WriteEnum(writer, "currency", row.Currency);
        WriteEnum(writer, "frequency", row.Frequency);
        writer.WriteNumber("everyNMonths", row.EveryNMonths);
        WriteNumber(writer, "expectedDayOfMonth", row.ExpectedDayOfMonth);
        WriteDate(writer, "startDate", row.StartDate);
        WriteDate(writer, "endDate", row.EndDate);
        writer.WriteBoolean("isActive", row.IsActive);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        WriteDateTime(writer, "lastModifiedAtUtc", row.LastModifiedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteLoanEmi(Utf8JsonWriter writer, LoanEmi row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        WriteGuid(writer, "debitAccountId", row.DebitAccountId);
        writer.WriteString("name", row.Name);
        writer.WriteNumber("principalAmount", row.PrincipalAmount);
        writer.WriteNumber("outstandingAmount", row.OutstandingAmount);
        writer.WriteNumber("emiAmount", row.EmiAmount);
        writer.WriteNumber("annualInterestRate", row.AnnualInterestRate);
        writer.WriteNumber("originalTenureMonths", row.OriginalTenureMonths);
        writer.WriteNumber("remainingMonths", row.RemainingMonths);
        writer.WriteNumber("dueDayOfMonth", row.DueDayOfMonth);
        WriteEnum(writer, "currency", row.Currency);
        WriteDate(writer, "startDate", row.StartDate);
        WriteDate(writer, "endDate", row.EndDate);
        WriteDate(writer, "closureDate", row.ClosureDate);
        WriteEnum(writer, "closureKind", row.ClosureKind);
        WriteString(writer, "closureReason", row.ClosureReason);
        WriteDateTime(writer, "closedAtUtc", row.ClosedAtUtc);
        writer.WriteBoolean("isActive", row.IsActive);
        writer.WriteBoolean("isArchived", row.IsArchived);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        WriteDateTime(writer, "lastModifiedAtUtc", row.LastModifiedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteLoanEmiServicingEvent(Utf8JsonWriter writer, LoanEmiServicingEvent row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        writer.WriteString("loanEmiId", row.LoanEmiId);
        WriteGuid(writer, "transactionId", row.TransactionId);
        WriteEnum(writer, "eventType", row.EventType);
        WriteDate(writer, "effectiveDate", row.EffectiveDate);
        WriteNumber(writer, "paymentAmount", row.PaymentAmount);
        WriteNumber(writer, "principalComponent", row.PrincipalComponent);
        WriteNumber(writer, "interestComponent", row.InterestComponent);
        WriteEnum(writer, "prepaymentStrategy", row.PrepaymentStrategy);
        WriteEnum(writer, "rateChangeStrategy", row.RateChangeStrategy);
        writer.WriteNumber("previousOutstandingAmount", row.PreviousOutstandingAmount);
        writer.WriteNumber("newOutstandingAmount", row.NewOutstandingAmount);
        writer.WriteNumber("previousAnnualInterestRate", row.PreviousAnnualInterestRate);
        writer.WriteNumber("newAnnualInterestRate", row.NewAnnualInterestRate);
        writer.WriteNumber("previousEmiAmount", row.PreviousEmiAmount);
        writer.WriteNumber("newEmiAmount", row.NewEmiAmount);
        writer.WriteNumber("previousRemainingMonths", row.PreviousRemainingMonths);
        writer.WriteNumber("newRemainingMonths", row.NewRemainingMonths);
        writer.WriteBoolean("previousIsActive", row.PreviousIsActive);
        writer.WriteBoolean("newIsActive", row.NewIsActive);
        writer.WriteString("note", row.Note);
        WriteDateTime(writer, "recordedAtUtc", row.RecordedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteSubscription(Utf8JsonWriter writer, Subscription row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        WriteGuid(writer, "debitAccountId", row.DebitAccountId);
        writer.WriteString("name", row.Name);
        writer.WriteString("category", row.Category);
        writer.WriteNumber("amount", row.Amount);
        WriteEnum(writer, "currency", row.Currency);
        WriteEnum(writer, "billingFrequency", row.BillingFrequency);
        writer.WriteNumber("everyNMonths", row.EveryNMonths);
        WriteDate(writer, "nextBillingDate", row.NextBillingDate);
        WriteDate(writer, "startDate", row.StartDate);
        WriteDate(writer, "endDate", row.EndDate);
        WriteDate(writer, "trialEndDate", row.TrialEndDate);
        writer.WriteBoolean("isEssential", row.IsEssential);
        writer.WriteBoolean("isAutoRenewing", row.IsAutoRenewing);
        WriteDate(writer, "cancellationEffectiveDate", row.CancellationEffectiveDate);
        writer.WriteString("cancellationReason", row.CancellationReason);
        WriteDateTime(writer, "cancellationRequestedAtUtc", row.CancellationRequestedAtUtc);
        if (row.WasActiveBeforeCancellation.HasValue)
            writer.WriteBoolean("wasActiveBeforeCancellation", row.WasActiveBeforeCancellation.Value);
        else
            writer.WriteNull("wasActiveBeforeCancellation");
        if (row.WasAutoRenewingBeforeCancellation.HasValue)
            writer.WriteBoolean("wasAutoRenewingBeforeCancellation", row.WasAutoRenewingBeforeCancellation.Value);
        else
            writer.WriteNull("wasAutoRenewingBeforeCancellation");
        writer.WriteBoolean("isActive", row.IsActive);
        writer.WriteBoolean("isArchived", row.IsArchived);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        WriteDateTime(writer, "lastModifiedAtUtc", row.LastModifiedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteSubscriptionPriceChange(Utf8JsonWriter writer, SubscriptionPriceChange row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        writer.WriteString("subscriptionId", row.SubscriptionId);
        if (row.PreviousAmount.HasValue)
            writer.WriteNumber("previousAmount", row.PreviousAmount.Value);
        else
            writer.WriteNull("previousAmount");
        WriteEnum(writer, "previousCurrency", row.PreviousCurrency);
        writer.WriteNumber("newAmount", row.NewAmount);
        WriteEnum(writer, "newCurrency", row.NewCurrency);
        WriteDate(writer, "effectiveDate", row.EffectiveDate);
        writer.WriteString("reason", row.Reason);
        writer.WriteBoolean("isInitial", row.IsInitial);
        WriteDateTime(writer, "recordedAtUtc", row.RecordedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteSubscriptionLifecycleEvent(Utf8JsonWriter writer, SubscriptionLifecycleEvent row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        writer.WriteString("subscriptionId", row.SubscriptionId);
        WriteEnum(writer, "eventType", row.EventType);
        WriteDate(writer, "effectiveDate", row.EffectiveDate);
        writer.WriteString("note", row.Note);
        WriteDateTime(writer, "recordedAtUtc", row.RecordedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteSubscriptionRenewal(Utf8JsonWriter writer, SubscriptionRenewal row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        writer.WriteString("subscriptionId", row.SubscriptionId);
        writer.WriteString("transactionId", row.TransactionId);
        WriteDate(writer, "occurrenceDate", row.OccurrenceDate);
        writer.WriteNumber("amount", row.Amount);
        WriteEnum(writer, "currency", row.Currency);
        WriteDateTime(writer, "recordedAtUtc", row.RecordedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteRecurringExpense(Utf8JsonWriter writer, RecurringExpense row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        WriteGuid(writer, "accountId", row.AccountId);
        writer.WriteString("name", row.Name);
        writer.WriteString("category", row.Category);
        writer.WriteNumber("amount", row.Amount);
        WriteEnum(writer, "currency", row.Currency);
        WriteEnum(writer, "frequency", row.Frequency);
        writer.WriteNumber("everyNMonths", row.EveryNMonths);
        WriteNumber(writer, "dueDayOfMonth", row.DueDayOfMonth);
        WriteDate(writer, "startDate", row.StartDate);
        WriteDate(writer, "endDate", row.EndDate);
        writer.WriteBoolean("isActive", row.IsActive);
        writer.WriteBoolean("isArchived", row.IsArchived);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        WriteDateTime(writer, "lastModifiedAtUtc", row.LastModifiedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteRecurringInvestment(Utf8JsonWriter writer, RecurringInvestment row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        WriteGuid(writer, "debitAccountId", row.DebitAccountId);
        writer.WriteString("name", row.Name);
        writer.WriteString("assetClass", row.AssetClass);
        WriteEnum(writer, "instrumentType", row.InstrumentType);
        writer.WriteString("instrumentName", row.InstrumentName);
        WriteGuid(writer, "assetId", row.AssetId);
        WriteGuid(writer, "goalId", row.GoalId);
        WriteNumber(writer, "expectedAnnualReturnPercent", row.ExpectedAnnualReturnPercent);
        writer.WriteNumber("amount", row.Amount);
        WriteEnum(writer, "currency", row.Currency);
        writer.WriteNumber("everyNMonths", row.EveryNMonths);
        WriteDate(writer, "startDate", row.StartDate);
        WriteDate(writer, "endDate", row.EndDate);
        writer.WriteBoolean("isActive", row.IsActive);
        writer.WriteBoolean("isArchived", row.IsArchived);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        WriteDateTime(writer, "lastModifiedAtUtc", row.LastModifiedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteRecurringSaving(Utf8JsonWriter writer, RecurringSaving row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        WriteGuid(writer, "sourceAccountId", row.SourceAccountId);
        WriteGuid(writer, "bankAccountId", row.BankAccountId);
        writer.WriteString("name", row.Name);
        WriteEnum(writer, "instrumentType", row.InstrumentType);
        WriteGuid(writer, "goalId", row.GoalId);
        WriteNumber(writer, "expectedAnnualReturnPercent", row.ExpectedAnnualReturnPercent);
        writer.WriteNumber("amount", row.Amount);
        WriteEnum(writer, "currency", row.Currency);
        writer.WriteNumber("everyNMonths", row.EveryNMonths);
        WriteDate(writer, "startDate", row.StartDate);
        WriteDate(writer, "endDate", row.EndDate);
        writer.WriteBoolean("isActive", row.IsActive);
        writer.WriteBoolean("isArchived", row.IsArchived);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        WriteDateTime(writer, "lastModifiedAtUtc", row.LastModifiedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteRecurringContribution(Utf8JsonWriter writer, RecurringContribution row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        WriteGuid(writer, "recurringInvestmentId", row.RecurringInvestmentId);
        WriteGuid(writer, "recurringSavingId", row.RecurringSavingId);
        writer.WriteString("transactionId", row.TransactionId);
        WriteDate(writer, "occurrenceDate", row.OccurrenceDate);
        writer.WriteNumber("amount", row.Amount);
        WriteEnum(writer, "currency", row.Currency);
        WriteGuid(writer, "goalId", row.GoalId);
        WriteString(writer, "goalName", row.GoalName);
        WriteNumber(writer, "goalAmount", row.GoalAmount);
        WriteEnum(writer, "goalCurrency", row.GoalCurrency);
        WriteNumber(writer, "sourceRateToInr", row.SourceRateToInr);
        WriteNumber(writer, "goalRateToInr", row.GoalRateToInr);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteRecurringOccurrenceSkip(Utf8JsonWriter writer, RecurringOccurrenceSkip row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        WriteDate(writer, "occurrenceDate", row.OccurrenceDate);
        writer.WriteString("reason", row.Reason);
        WriteDateTime(writer, "skippedAtUtc", row.SkippedAtUtc);
        WriteGuid(writer, "loanEmiId", row.LoanEmiId);
        WriteGuid(writer, "subscriptionId", row.SubscriptionId);
        WriteGuid(writer, "recurringExpenseId", row.RecurringExpenseId);
        WriteGuid(writer, "recurringInvestmentId", row.RecurringInvestmentId);
        WriteGuid(writer, "recurringSavingId", row.RecurringSavingId);
        writer.WriteEndObject();
    }

    private static void WriteBudget(Utf8JsonWriter writer, Budget row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        writer.WriteString("category", row.Category);
        writer.WriteNumber("limitAmount", row.LimitAmount);
        WriteEnum(writer, "currency", row.Currency);
        WriteEnum(writer, "frequency", row.Frequency);
        WriteDate(writer, "startDate", row.StartDate);
        WriteDate(writer, "endDate", row.EndDate);
        writer.WriteBoolean("isActive", row.IsActive);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        WriteDateTime(writer, "lastModifiedAtUtc", row.LastModifiedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteBudgetRevision(Utf8JsonWriter writer, BudgetRevision row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("budgetId", row.BudgetId);
        writer.WriteString("userId", row.UserId);
        writer.WriteNumber("sequence", row.Sequence);
        WriteEnum(writer, "revisionKind", row.RevisionKind);
        writer.WriteString("category", row.Category);
        writer.WriteNumber("limitAmount", row.LimitAmount);
        WriteEnum(writer, "currency", row.Currency);
        WriteEnum(writer, "frequency", row.Frequency);
        WriteDate(writer, "startDate", row.StartDate);
        WriteDate(writer, "endDate", row.EndDate);
        writer.WriteBoolean("isActive", row.IsActive);
        WriteDate(writer, "effectiveFromDate", row.EffectiveFromDate);
        WriteDateTime(writer, "recordedAtUtc", row.RecordedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteGoal(Utf8JsonWriter writer, Goal row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        writer.WriteString("name", row.Name);
        writer.WriteNumber("targetAmount", row.TargetAmount);
        writer.WriteNumber("savedAmount", row.SavedAmount);
        writer.WriteNumber("manualSavedAmount", row.ManualSavedAmount);
        WriteEnum(writer, "currency", row.Currency);
        WriteDate(writer, "startDate", row.StartDate);
        WriteDate(writer, "targetDate", row.TargetDate);
        WriteString(writer, "iconKey", row.IconKey);
        writer.WriteBoolean("isCompleted", row.IsCompleted);
        writer.WriteBoolean("isArchived", row.IsArchived);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        WriteDateTime(writer, "lastModifiedAtUtc", row.LastModifiedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteGoalRevision(Utf8JsonWriter writer, GoalRevision row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("goalId", row.GoalId);
        writer.WriteString("userId", row.UserId);
        writer.WriteNumber("sequence", row.Sequence);
        WriteEnum(writer, "revisionKind", row.RevisionKind);
        writer.WriteString("name", row.Name);
        writer.WriteNumber("targetAmount", row.TargetAmount);
        writer.WriteNumber("manualSavedAmount", row.ManualSavedAmount);
        WriteEnum(writer, "currency", row.Currency);
        WriteDate(writer, "startDate", row.StartDate);
        WriteDate(writer, "targetDate", row.TargetDate);
        WriteString(writer, "iconKey", row.IconKey);
        writer.WriteBoolean("isArchived", row.IsArchived);
        WriteDate(writer, "effectiveFromDate", row.EffectiveFromDate);
        WriteDateTime(writer, "recordedAtUtc", row.RecordedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteRecurringTransaction(Utf8JsonWriter writer, RecurringTransaction row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("accountId", row.AccountId);
        writer.WriteNumber("amount", row.Amount);
        WriteEnum(writer, "currency", row.Currency);
        WriteEnum(writer, "transactionType", row.TransactionType);
        writer.WriteString("category", row.Category);
        WriteString(writer, "note", row.Note);
        WriteEnum(writer, "frequency", row.Frequency);
        WriteDate(writer, "startDate", row.StartDate);
        WriteDate(writer, "endDate", row.EndDate);
        WriteDate(writer, "lastGeneratedDate", row.LastGeneratedDate);
        WriteNumber(writer, "dayOfMonth", row.DayOfMonth);
        writer.WriteBoolean("isActive", row.IsActive);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        WriteDateTime(writer, "lastModifiedAtUtc", row.LastModifiedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteTransaction(Utf8JsonWriter writer, Transaction row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("accountId", row.AccountId);
        writer.WriteNumber("amount", row.Amount);
        WriteEnum(writer, "currency", row.Currency);
        WriteEnum(writer, "transactionType", row.TransactionType);
        writer.WriteString("category", row.Category);
        WriteString(writer, "note", row.Note);
        WriteDate(writer, "transactionDate", row.TransactionDate);
        WriteGuid(writer, "transferToAccountId", row.TransferToAccountId);
        WriteGuid(writer, "recurringTransactionId", row.RecurringTransactionId);
        writer.WriteBoolean("isOpeningBalance", row.IsOpeningBalance);
        WriteGuid(writer, "reversalOfTransactionId", row.ReversalOfTransactionId);
        WriteGuid(writer, "supersedesTransactionId", row.SupersedesTransactionId);
        WriteString(writer, "correctionReason", row.CorrectionReason);
        WriteDateTime(writer, "correctionRecordedAtUtc", row.CorrectionRecordedAtUtc);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        WriteDateTime(writer, "lastModifiedAtUtc", row.LastModifiedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteLedgerEntry(Utf8JsonWriter writer, LedgerEntry row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("transactionId", row.TransactionId);
        writer.WriteString("accountId", row.AccountId);
        WriteEnum(writer, "direction", row.Direction);
        writer.WriteNumber("amount", row.Amount);
        WriteEnum(writer, "currency", row.Currency);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteTransactionSplit(Utf8JsonWriter writer, TransactionSplit row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("transactionId", row.TransactionId);
        writer.WriteString("category", row.Category);
        writer.WriteNumber("amount", row.Amount);
        writer.WriteNumber("sortOrder", row.SortOrder);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteStatementImport(Utf8JsonWriter writer, StatementImport row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        writer.WriteString("accountId", row.AccountId);
        writer.WriteString("sourceFileName", row.SourceFileName);
        writer.WriteString("contentSha256", row.ContentSha256);
        writer.WriteString("schemaVersion", row.SchemaVersion);
        WriteEnum(writer, "currency", row.Currency);
        WriteDate(writer, "periodStart", row.PeriodStart);
        WriteDate(writer, "periodEnd", row.PeriodEnd);
        writer.WriteNumber("openingBalance", row.OpeningBalance);
        writer.WriteNumber("closingBalance", row.ClosingBalance);
        writer.WriteNumber("statementCredits", row.StatementCredits);
        writer.WriteNumber("statementDebits", row.StatementDebits);
        WriteDateTime(writer, "importedAtUtc", row.ImportedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteStatementImportRow(Utf8JsonWriter writer, StatementImportRow row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("statementImportId", row.StatementImportId);
        writer.WriteString("accountId", row.AccountId);
        writer.WriteString("transactionId", row.TransactionId);
        writer.WriteNumber("rowNumber", row.RowNumber);
        writer.WriteString("sourceReference", row.SourceReference);
        writer.WriteString("referenceKey", row.ReferenceKey);
        writer.WriteString("deduplicationKey", row.DeduplicationKey);
        WriteDate(writer, "transactionDate", row.TransactionDate);
        WriteEnum(writer, "transactionType", row.TransactionType);
        writer.WriteNumber("amount", row.Amount);
        WriteEnum(writer, "currency", row.Currency);
        writer.WriteString("category", row.Category);
        WriteString(writer, "note", row.Note);
        writer.WriteString("tags", row.Tags);
        WriteNumber(writer, "runningBalance", row.RunningBalance);
        WriteEnum(writer, "resolution", row.Resolution);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteMerchantAlias(Utf8JsonWriter writer, MerchantAlias row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        WriteEnum(writer, "transactionType", row.TransactionType);
        writer.WriteString("aliasText", row.AliasText);
        writer.WriteString("normalizedAlias", row.NormalizedAlias);
        writer.WriteString("category", row.Category);
        writer.WriteString("labels", row.Labels);
        writer.WriteBoolean("isActive", row.IsActive);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        WriteDateTime(writer, "updatedAtUtc", row.UpdatedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteCategoryPresentationPreference(
        Utf8JsonWriter writer,
        CategoryPresentationPreference row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        WriteEnum(writer, "transactionType", row.TransactionType);
        writer.WriteString("canonicalCategoryKey", row.CanonicalCategoryKey);
        WriteString(writer, "displayNameOverride", row.DisplayNameOverride);
        writer.WriteString("groupKey", row.GroupKey);
        writer.WriteString("iconKey", row.IconKey);
        writer.WriteString("colorHex", row.ColorHex);
        writer.WriteBoolean("isVisible", row.IsVisible);
        WriteEnum(writer, "nature", row.Nature);
        writer.WritePropertyName("searchAliases");
        writer.WriteStartArray();
        foreach (var alias in CategoryPresentationAliasSerializer.Deserialize(row.SearchAliasesJson))
            writer.WriteStringValue(alias);
        writer.WriteEndArray();
        writer.WriteNumber("sortOrder", row.SortOrder);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        WriteDateTime(writer, "updatedAtUtc", row.UpdatedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteStatementReviewDecision(
        Utf8JsonWriter writer,
        StatementReviewDecision row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        writer.WriteString("statementImportRowId", row.StatementImportRowId);
        writer.WriteString("transactionId", row.TransactionId);
        WriteEnum(writer, "action", row.Action);
        WriteGuid(writer, "merchantAliasId", row.MerchantAliasId);
        WriteGuid(writer, "reversesDecisionId", row.ReversesDecisionId);
        writer.WriteString("previousCategory", row.PreviousCategory);
        writer.WriteString("previousLabels", row.PreviousLabels);
        writer.WriteString("selectedCategory", row.SelectedCategory);
        writer.WriteString("selectedLabels", row.SelectedLabels);
        writer.WriteString("matchReason", row.MatchReason);
        WriteDateTime(writer, "recordedAtUtc", row.RecordedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteTag(Utf8JsonWriter writer, Tag row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("name", row.Name);
        WriteString(writer, "colorHex", row.ColorHex);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteTransactionTag(Utf8JsonWriter writer, TransactionTag row)
    {
        writer.WriteStartObject();
        writer.WriteString("transactionId", row.TransactionId);
        writer.WriteString("tagId", row.TagId);
        writer.WriteEndObject();
    }

    private static void WriteTransactionCaptureDefault(
        Utf8JsonWriter writer,
        TransactionCaptureDefault row)
    {
        writer.WriteStartObject();
        writer.WriteString("userId", row.UserId);
        WriteEnum(writer, "transactionType", row.TransactionType);
        writer.WriteString("accountId", row.AccountId);
        writer.WriteString("category", row.Category);
        WriteGuid(writer, "transferToAccountId", row.TransferToAccountId);
        WriteDateTime(writer, "updatedAtUtc", row.UpdatedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteTransactionCaptureTemplate(
        Utf8JsonWriter writer,
        TransactionCaptureTemplate row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        writer.WriteString("name", row.Name);
        writer.WriteNumber("amount", row.Amount);
        WriteEnum(writer, "transactionType", row.TransactionType);
        writer.WriteString("accountId", row.AccountId);
        writer.WriteString("category", row.Category);
        WriteGuid(writer, "transferToAccountId", row.TransferToAccountId);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        WriteDateTime(writer, "lastModifiedAtUtc", row.LastModifiedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteAsset(Utf8JsonWriter writer, Asset row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        writer.WriteString("name", row.Name);
        WriteEnum(writer, "category", row.Category);
        WriteString(writer, "notes", row.Notes);
        writer.WriteBoolean("isArchived", row.IsArchived);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        WriteDateTime(writer, "lastModifiedAtUtc", row.LastModifiedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteAssetOwnership(Utf8JsonWriter writer, AssetOwnership row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("assetId", row.AssetId);
        WriteGuid(writer, "householdMemberId", row.HouseholdMemberId);
        writer.WriteNumber("sharePercentage", row.SharePercentage);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteAssetValuation(Utf8JsonWriter writer, AssetValuationSnapshot row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("assetId", row.AssetId);
        writer.WriteNumber("amount", row.Amount);
        WriteEnum(writer, "currency", row.Currency);
        WriteDate(writer, "asOfDate", row.AsOfDate);
        WriteEnum(writer, "method", row.Method);
        writer.WriteString("source", row.Source);
        WriteEnum(writer, "confidence", row.Confidence);
        WriteString(writer, "notes", row.Notes);
        WriteGuid(writer, "supersedesSnapshotId", row.SupersedesSnapshotId);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteLiability(Utf8JsonWriter writer, Liability row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        WriteGuid(writer, "securedAssetId", row.SecuredAssetId);
        WriteGuid(writer, "loanEmiId", row.LoanEmiId);
        writer.WriteString("name", row.Name);
        WriteEnum(writer, "category", row.Category);
        writer.WriteNumber("outstandingAmount", row.OutstandingAmount);
        WriteEnum(writer, "currency", row.Currency);
        writer.WriteNumber("annualInterestRate", row.AnnualInterestRate);
        WriteString(writer, "notes", row.Notes);
        writer.WriteBoolean("isArchived", row.IsArchived);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        WriteDateTime(writer, "lastModifiedAtUtc", row.LastModifiedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteExchangeRate(Utf8JsonWriter writer, ExchangeRate row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        WriteEnum(writer, "currency", row.Currency);
        writer.WriteNumber("rateToInr", row.RateToInr);
        writer.WriteString("notes", row.Notes);
        writer.WriteBoolean("isActive", row.IsActive);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        WriteDateTime(writer, "updatedAtUtc", row.UpdatedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteFinancialAlert(Utf8JsonWriter writer, FinancialAlert row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        WriteEnum(writer, "alertType", row.AlertType);
        WriteEnum(writer, "severity", row.Severity);
        writer.WriteString("title", row.Title);
        writer.WriteString("message", row.Message);
        WriteDate(writer, "dueDate", row.DueDate);
        WriteGuid(writer, "relatedEntityId", row.RelatedEntityId);
        writer.WriteBoolean("isRead", row.IsRead);
        writer.WriteBoolean("isDismissed", row.IsDismissed);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteWhatIfScenario(Utf8JsonWriter writer, WhatIfScenario row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        writer.WriteString("userId", row.UserId);
        writer.WriteString("name", row.Name);
        writer.WriteNumber("monthlyIncomeChange", row.MonthlyIncomeChange);
        writer.WriteNumber("monthlyExpenseChange", row.MonthlyExpenseChange);
        writer.WriteNumber("oneTimeExpense", row.OneTimeExpense);
        writer.WriteNumber("extraEmiPayment", row.ExtraEmiPayment);
        writer.WriteNumber("extraSavings", row.ExtraSavings);
        writer.WriteNumber("projectionMonths", row.ProjectionMonths);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        WriteDateTime(writer, "lastModifiedAtUtc", row.LastModifiedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteAuditLogEntry(Utf8JsonWriter writer, AuditLogEntry row)
    {
        writer.WriteStartObject();
        writer.WriteString("id", row.Id);
        WriteGuid(writer, "userId", row.UserId);
        writer.WriteString("action", row.Action);
        writer.WriteString("entityType", row.EntityType);
        WriteGuid(writer, "entityId", row.EntityId);
        writer.WriteString("summary", row.Summary);
        WriteDateTime(writer, "createdAtUtc", row.CreatedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteSetupProgress(Utf8JsonWriter writer, SetupProgress row)
    {
        writer.WriteStartObject();
        writer.WriteString("userId", row.UserId);
        writer.WriteNumber("schemaVersion", row.SchemaVersion);
        WriteEnum(writer, "state", row.State);
        WriteEnum(writer, "completedSteps", row.CompletedSteps);
        WriteEnum(writer, "skippedSteps", row.SkippedSteps);
        WriteEnum(writer, "quickStartState", row.QuickStartState);
        WriteEnum(writer, "quickStartCompletedSteps", row.QuickStartCompletedSteps);
        WriteEnum(writer, "quickStartMethod", row.QuickStartMethod);
        WriteDateTime(writer, "quickStartStartedAtUtc", row.QuickStartStartedAtUtc);
        WriteDateTime(writer, "quickStartCompletedAtUtc", row.QuickStartCompletedAtUtc);
        writer.WriteString("incomeSourceId", row.IncomeSourceId);
        writer.WriteString("accountId", row.AccountId);
        writer.WriteString("recurringExpenseId", row.RecurringExpenseId);
        writer.WriteString("loanEmiId", row.LoanEmiId);
        writer.WriteString("subscriptionId", row.SubscriptionId);
        writer.WriteString("goalId", row.GoalId);
        WriteDateTime(writer, "startedAtUtc", row.StartedAtUtc);
        WriteDateTime(writer, "completedAtUtc", row.CompletedAtUtc);
        WriteDateTime(writer, "lastModifiedAtUtc", row.LastModifiedAtUtc);
        writer.WriteEndObject();
    }

    private static void WriteFinancialTipHistory(Utf8JsonWriter writer, FinancialTip row)
    {
        writer.WriteStartObject();
        writer.WriteNumber("tipId", row.Id);
        writer.WriteBoolean("isShown", row.IsShown);
        WriteDate(writer, "shownDate", row.ShownDate);
        writer.WriteEndObject();
    }

    private static void WriteEnum<T>(Utf8JsonWriter writer, string propertyName, T value)
        where T : struct, Enum
        => writer.WriteString(propertyName, value.ToString());

    private static void WriteEnum<T>(Utf8JsonWriter writer, string propertyName, T? value)
        where T : struct, Enum
    {
        if (value.HasValue)
            writer.WriteString(propertyName, value.Value.ToString());
        else
            writer.WriteNull(propertyName);
    }

    private static void WriteGuid(Utf8JsonWriter writer, string propertyName, Guid? value)
    {
        if (value.HasValue)
            writer.WriteString(propertyName, value.Value);
        else
            writer.WriteNull(propertyName);
    }

    private static void WriteString(Utf8JsonWriter writer, string propertyName, string? value)
    {
        if (value is null)
            writer.WriteNull(propertyName);
        else
            writer.WriteString(propertyName, value);
    }

    private static void WriteNumber(Utf8JsonWriter writer, string propertyName, int? value)
    {
        if (value.HasValue)
            writer.WriteNumber(propertyName, value.Value);
        else
            writer.WriteNull(propertyName);
    }

    private static void WriteNumber(Utf8JsonWriter writer, string propertyName, decimal? value)
    {
        if (value.HasValue)
            writer.WriteNumber(propertyName, value.Value);
        else
            writer.WriteNull(propertyName);
    }

    private static void WriteDate(Utf8JsonWriter writer, string propertyName, DateOnly value)
        => writer.WriteString(propertyName, value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    private static void WriteDate(Utf8JsonWriter writer, string propertyName, DateOnly? value)
    {
        if (value.HasValue)
            WriteDate(writer, propertyName, value.Value);
        else
            writer.WriteNull(propertyName);
    }

    private static void WriteDateTime(Utf8JsonWriter writer, string propertyName, DateTime value)
        => writer.WriteString(propertyName, NormalizeUtc(value));

    private static void WriteDateTime(Utf8JsonWriter writer, string propertyName, DateTime? value)
    {
        if (value.HasValue)
            WriteDateTime(writer, propertyName, value.Value);
        else
            writer.WriteNull(propertyName);
    }

    private static DateTime NormalizeUtc(DateTime value)
        => value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        };
}
