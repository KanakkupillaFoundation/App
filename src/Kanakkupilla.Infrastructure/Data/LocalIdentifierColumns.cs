namespace Kanakkupilla.Infrastructure.Data;

/// <summary>Reviewed current-schema Guid columns; no runtime reflection or CLR scanning.</summary>
internal static class LocalIdentifierColumns
{
    internal sealed record Table(string Name, string[] Columns);

    internal static readonly Table[] Tables =
    [
        new("Users", ["Id"]),
        new("Accounts", ["Id", "UserId", "OwnerId"]),
        new("Transactions", ["Id", "AccountId", "TransferToAccountId", "RecurringTransactionId", "ReversalOfTransactionId", "SupersedesTransactionId"]),
        new("TransactionSplits", ["Id", "TransactionId"]),
        new("StatementImports", ["Id", "UserId", "AccountId"]),
        new("StatementImportRows", ["Id", "StatementImportId", "AccountId", "TransactionId"]),
        new("LedgerEntries", ["Id", "TransactionId", "AccountId"]),
        new("Budgets", ["Id", "UserId"]),
        new("BudgetRevisions", ["Id", "BudgetId", "UserId"]),
        new("RecurringTransactions", ["Id", "AccountId"]),
        new("Goals", ["Id", "UserId"]),
        new("GoalRevisions", ["Id", "GoalId", "UserId"]),
        new("Tags", ["Id"]),
        new("TransactionTags", ["TransactionId", "TagId"]),
        new("TransactionCaptureDefaults", ["UserId", "AccountId", "TransferToAccountId"]),
        new("TransactionCaptureTemplates", ["Id", "UserId", "AccountId", "TransferToAccountId"]),
        new("MerchantAliases", ["Id", "UserId"]),
        new("CategoryPresentationPreferences", ["Id", "UserId"]),
        new("StatementReviewDecisions", ["Id", "UserId", "StatementImportRowId", "TransactionId", "MerchantAliasId", "ReversesDecisionId"]),
        new("IncomeSources", ["Id", "UserId", "OwnerId", "CreditAccountId"]),
        new("LoanEmis", ["Id", "UserId", "DebitAccountId"]),
        new("LoanEmiServicingEvents", ["Id", "UserId", "LoanEmiId", "TransactionId"]),
        new("Subscriptions", ["Id", "UserId", "DebitAccountId"]),
        new("SubscriptionPriceChanges", ["Id", "UserId", "SubscriptionId"]),
        new("SubscriptionLifecycleEvents", ["Id", "UserId", "SubscriptionId"]),
        new("SubscriptionRenewals", ["Id", "UserId", "SubscriptionId", "TransactionId"]),
        new("RecurringExpenses", ["Id", "UserId", "AccountId"]),
        new("HouseholdMembers", ["Id", "UserId"]),
        new("ExchangeRates", ["Id", "UserId"]),
        new("RecurringInvestments", ["Id", "UserId", "DebitAccountId", "AssetId", "GoalId"]),
        new("RecurringSavings", ["Id", "UserId", "SourceAccountId", "BankAccountId", "GoalId"]),
        new("RecurringContributions", ["Id", "UserId", "RecurringInvestmentId", "RecurringSavingId", "TransactionId", "GoalId"]),
        new("RecurringOccurrenceSkips", ["Id", "UserId", "LoanEmiId", "SubscriptionId", "RecurringExpenseId", "RecurringInvestmentId", "RecurringSavingId"]),
        new("FinancialAlerts", ["Id", "UserId", "RelatedEntityId"]),
        new("WhatIfScenarios", ["Id", "UserId"]),
        new("AuditLogEntries", ["Id", "UserId", "EntityId"]),
        new("SetupProgress", ["UserId", "IncomeSourceId", "AccountId", "RecurringExpenseId", "LoanEmiId", "SubscriptionId", "GoalId"]),
        new("Assets", ["Id", "UserId"]),
        new("AssetOwnerships", ["Id", "AssetId", "HouseholdMemberId"]),
        new("AssetValuationSnapshots", ["Id", "AssetId", "SupersedesSnapshotId"]),
        new("Liabilities", ["Id", "UserId", "SecuredAssetId", "LoanEmiId"]),
    ];
}
