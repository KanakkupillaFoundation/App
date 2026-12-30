using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// Single-user profile for the personal finance app.
/// Stores local display preferences, app-lock credential/settings, and creation metadata.
/// The independent single-user app uses optional local PIN/biometric verification.
/// Profile and linked financial records remain on-device unless explicitly exported.
/// </summary>
public sealed class User
{
    public Guid Id { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public Currency PreferredCurrency { get; set; } = Currency.INR;
    public string PreferredLanguage { get; set; } = "en";
    public ThemePreference ThemePreference { get; set; } = ThemePreference.System;
    public bool HasCompletedSetup { get; set; }
    public bool IsPinEnabled { get; set; }
    public string? PinHash { get; set; }
    public int FailedPinAttempts { get; set; }
    public DateTime? LastFailedPinAttemptUtc { get; set; }
    public DateTime? PinLockedUntilUtc { get; set; }
    public bool IsBiometricEnabled { get; set; }
    public bool AreLocalNotificationsEnabled { get; set; }
    public bool AreAmountsHidden { get; set; }
    public double FontScale { get; set; } = 1.0;
    public string BottomNavigationLayout { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastModifiedAtUtc { get; set; }

    // Navigation properties
    public ICollection<Account> Accounts { get; set; } = new List<Account>();
    public ICollection<StatementImport> StatementImports { get; set; } = new List<StatementImport>();
    public ICollection<Budget> Budgets { get; set; } = new List<Budget>();
    public ICollection<Goal> Goals { get; set; } = new List<Goal>();
    public ICollection<IncomeSource> IncomeSources { get; set; } = new List<IncomeSource>();
    public ICollection<LoanEmi> LoanEmis { get; set; } = new List<LoanEmi>();
    public ICollection<Subscription> Subscriptions { get; set; } = new List<Subscription>();
    public ICollection<RecurringExpense> RecurringExpenses { get; set; } = new List<RecurringExpense>();
    public ICollection<HouseholdMember> HouseholdMembers { get; set; } = new List<HouseholdMember>();
    public ICollection<ExchangeRate> ExchangeRates { get; set; } = new List<ExchangeRate>();
    public ICollection<RecurringInvestment> RecurringInvestments { get; set; } = new List<RecurringInvestment>();
    public ICollection<RecurringSaving> RecurringSavings { get; set; } = new List<RecurringSaving>();
    public ICollection<FinancialAlert> FinancialAlerts { get; set; } = new List<FinancialAlert>();
    public ICollection<WhatIfScenario> WhatIfScenarios { get; set; } = new List<WhatIfScenario>();
    public ICollection<AuditLogEntry> AuditLogEntries { get; set; } = new List<AuditLogEntry>();
    public ICollection<TransactionCaptureDefault> TransactionCaptureDefaults { get; set; } = new List<TransactionCaptureDefault>();
    public ICollection<TransactionCaptureTemplate> TransactionCaptureTemplates { get; set; } = new List<TransactionCaptureTemplate>();
    public ICollection<MerchantAlias> MerchantAliases { get; set; } = new List<MerchantAlias>();
    public ICollection<CategoryPresentationPreference> CategoryPresentationPreferences { get; set; } =
        new List<CategoryPresentationPreference>();
    public ICollection<StatementReviewDecision> StatementReviewDecisions { get; set; } =
        new List<StatementReviewDecision>();
    public ICollection<Asset> Assets { get; set; } = new List<Asset>();
    public ICollection<Liability> Liabilities { get; set; } = new List<Liability>();
    public SetupProgress? SetupProgress { get; set; }
}
