using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.DTOs;

public sealed record IncomeSourceDto(
    Guid Id,
    string Name,
    decimal Amount,
    Currency Currency,
    Frequency Frequency,
    bool IsActive,
    string? OwnerName = null,
    string? CreditAccountName = null,
    int EveryNMonths = 1,
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    decimal AmountInInr = 0m,
    decimal MonthlyAmountInInr = 0m,
    bool HasExchangeRate = true,
    Guid? OwnerId = null,
    Guid? CreditAccountId = null,
    int? ExpectedDayOfMonth = null,
    decimal? GrossAmount = null,
    decimal? TaxWithheldAmount = null,
    DateOnly? NextOccurrenceDate = null,
    ValuationExchangeRateProvenanceDto? ExchangeRateProvenance = null);

public sealed record LoanEmiDto(
    Guid Id,
    string Name,
    decimal OutstandingAmount,
    decimal EmiAmount,
    int RemainingMonths,
    int DueDayOfMonth,
    Currency Currency,
    bool IsActive,
    string? DebitAccountName = null,
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    DateOnly? NextDueDate = null,
    decimal MonthlyAmountInInr = 0m,
    decimal RemainingAmountInInr = 0m,
    bool HasExchangeRate = true,
    bool IsArchived = false,
    decimal AnnualInterestRate = 0m,
    Guid? DebitAccountId = null,
    RecurringOccurrenceSkipStatusDto? SkipStatus = null,
    decimal PrincipalAmount = 0m,
    int OriginalTenureMonths = 0,
    DateOnly? ClosureDate = null,
    LoanClosureKind? ClosureKind = null,
    string? ClosureReason = null,
    IReadOnlyList<LoanEmiServicingEventDto>? ServicingHistory = null,
    LoanAmortizationSummaryDto? Amortization = null,
    ValuationExchangeRateProvenanceDto? ExchangeRateProvenance = null);

public sealed record LoanEmiServicingEventDto(
    Guid Id,
    Guid? TransactionId,
    LoanEmiEventType EventType,
    DateOnly EffectiveDate,
    decimal? PaymentAmount,
    decimal? PrincipalComponent,
    decimal? InterestComponent,
    LoanPrepaymentStrategy? PrepaymentStrategy,
    LoanRateChangeStrategy? RateChangeStrategy,
    decimal PreviousOutstandingAmount,
    decimal NewOutstandingAmount,
    decimal PreviousAnnualInterestRate,
    decimal NewAnnualInterestRate,
    decimal PreviousEmiAmount,
    decimal NewEmiAmount,
    int PreviousRemainingMonths,
    int NewRemainingMonths,
    string Note,
    DateTime RecordedAtUtc);

public sealed record LoanAmortizationRowDto(
    int InstallmentNumber,
    DateOnly DueDate,
    decimal OpeningBalance,
    decimal PaymentAmount,
    decimal PrincipalComponent,
    decimal InterestComponent,
    decimal ClosingBalance,
    decimal CumulativeInterest);

public sealed record LoanAmortizationDto(
    IReadOnlyList<LoanAmortizationRowDto> Rows,
    decimal RemainingBalance,
    decimal TotalInterest,
    bool IsFullyAmortized,
    string? Warning = null);

public sealed record LoanAmortizationSummaryDto(
    int InstallmentCount,
    decimal ProjectedInterest,
    decimal RemainingBalance,
    bool IsFullyAmortized,
    DateOnly? ProjectedPayoffDate,
    string? Warning = null);

public sealed record LoanPrepaymentDto(
    decimal Amount,
    DateOnly EffectiveDate,
    LoanPrepaymentStrategy Strategy,
    string? Note = null);

public sealed record LoanRateChangeDto(
    decimal NewAnnualInterestRate,
    DateOnly EffectiveDate,
    LoanRateChangeStrategy Strategy,
    string Reason);

public sealed record LoanExternalClosureDto(DateOnly EffectiveDate, string Reason);

public sealed record SubscriptionDto(
    Guid Id,
    string Name,
    string Category,
    decimal Amount,
    Currency Currency,
    Frequency BillingFrequency,
    DateOnly NextBillingDate,
    bool IsEssential,
    bool IsActive,
    string? DebitAccountName = null,
    int EveryNMonths = 1,
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    decimal AmountInInr = 0m,
    decimal MonthlyAmountInInr = 0m,
    decimal YearlyAmountInInr = 0m,
    bool HasExchangeRate = true,
    bool IsArchived = false,
    DateOnly? NextOccurrenceDate = null,
    Guid? DebitAccountId = null,
    RecurringOccurrenceSkipStatusDto? SkipStatus = null,
    DateOnly? TrialEndDate = null,
    SubscriptionTrialStatus TrialStatus = SubscriptionTrialStatus.None,
    bool IsAutoRenewing = true,
    DateOnly? CancellationEffectiveDate = null,
    string? CancellationReason = null,
    DateTime? CancellationRequestedAtUtc = null,
    IReadOnlyList<SubscriptionPriceChangeDto>? PriceHistory = null,
    IReadOnlyList<SubscriptionLifecycleEventDto>? LifecycleHistory = null,
    IReadOnlyList<SubscriptionRenewalDto>? RenewalHistory = null,
    ValuationExchangeRateProvenanceDto? ExchangeRateProvenance = null);

public sealed record SubscriptionPriceChangeDto(
    Guid Id,
    decimal? PreviousAmount,
    Currency? PreviousCurrency,
    decimal NewAmount,
    Currency NewCurrency,
    DateOnly EffectiveDate,
    string Reason,
    bool IsInitial,
    DateTime RecordedAtUtc);

public sealed record SubscriptionLifecycleEventDto(
    Guid Id,
    SubscriptionLifecycleEventType EventType,
    DateOnly EffectiveDate,
    string Note,
    DateTime RecordedAtUtc);

public sealed record SubscriptionRenewalDto(
    Guid Id,
    Guid TransactionId,
    Guid SubscriptionId,
    DateOnly OccurrenceDate,
    decimal Amount,
    Currency Currency,
    DateTime RecordedAtUtc);

public sealed record RecurringExpenseDto(
    Guid Id,
    string Name,
    string Category,
    decimal Amount,
    Currency Currency,
    Frequency Frequency,
    int? DueDayOfMonth,
    bool IsActive,
    string? DebitAccountName = null,
    int EveryNMonths = 1,
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    decimal AmountInInr = 0m,
    decimal MonthlyAmountInInr = 0m,
    bool HasExchangeRate = true,
    bool IsArchived = false,
    DateOnly? NextOccurrenceDate = null,
    Guid? DebitAccountId = null,
    RecurringOccurrenceSkipStatusDto? SkipStatus = null,
    ValuationExchangeRateProvenanceDto? ExchangeRateProvenance = null);

public sealed record HouseholdMemberDto(
    Guid Id,
    string Name,
    int SortOrder);

public sealed record ExchangeRateDto(
    Guid Id,
    Currency Currency,
    decimal RateToInr,
    string Notes,
    DateTime UpdatedAtUtc);

public sealed record RecurringInvestmentDto(
    Guid Id,
    string Name,
    string AssetClass,
    decimal Amount,
    Currency Currency,
    int EveryNMonths,
    string? DebitAccountName,
    DateOnly? StartDate,
    DateOnly? EndDate,
    bool IsActive,
    decimal AmountInInr,
    decimal MonthlyAmountInInr,
    bool HasExchangeRate = true,
    Guid? DebitAccountId = null,
    bool IsArchived = false,
    DateOnly? NextOccurrenceDate = null,
    InvestmentInstrumentType InstrumentType = InvestmentInstrumentType.Other,
    string? InstrumentName = null,
    Guid? AssetId = null,
    string? AssetName = null,
    Guid? GoalId = null,
    string? GoalName = null,
    decimal? ExpectedAnnualReturnPercent = null,
    ContributionProjectionDto? Projection = null,
    RecurringContributionStatusDto? ContributionStatus = null,
    RecurringOccurrenceSkipStatusDto? SkipStatus = null,
    ValuationExchangeRateProvenanceDto? ExchangeRateProvenance = null);

public sealed record RecurringSavingDto(
    Guid Id,
    string Name,
    decimal Amount,
    Currency Currency,
    int EveryNMonths,
    string? BankAccountName,
    DateOnly? StartDate,
    DateOnly? EndDate,
    bool IsActive,
    decimal AmountInInr,
    decimal MonthlyAmountInInr,
    bool HasExchangeRate = true,
    Guid? BankAccountId = null,
    bool IsArchived = false,
    DateOnly? NextOccurrenceDate = null,
    Guid? SourceAccountId = null,
    string? SourceAccountName = null,
    SavingInstrumentType InstrumentType = SavingInstrumentType.SavingsAccount,
    Guid? GoalId = null,
    string? GoalName = null,
    decimal? ExpectedAnnualReturnPercent = null,
    ContributionProjectionDto? Projection = null,
    RecurringContributionStatusDto? ContributionStatus = null,
    RecurringOccurrenceSkipStatusDto? SkipStatus = null,
    ValuationExchangeRateProvenanceDto? ExchangeRateProvenance = null);

public sealed record ContributionProjectionDto(
    decimal PlannedContributions,
    decimal ProjectedValue,
    int HorizonMonths,
    string MethodVersion);

public sealed record RecurringContributionStatusDto(
    int RecordedCount,
    decimal RecordedTotal,
    DateOnly? LatestOccurrenceDate,
    DateOnly? NextOutstandingDate,
    IReadOnlyList<DateOnly>? RecordedOccurrenceDates = null);

public sealed record RecurringOccurrenceSkipStatusDto(
    int SkippedCount,
    DateOnly? LatestSkippedDate,
    IReadOnlyList<DateOnly>? SkippedOccurrenceDates = null);

public sealed record AccountFundingRowDto(
    Guid? AccountId,
    string AccountName,
    decimal InflowInInr,
    decimal OutflowInInr,
    decimal NetInInr,
    decimal RequiredTopUpInInr,
    bool IsCurrencyComplete = true,
    IReadOnlyList<Currency>? MissingExchangeRates = null,
    string MethodVersion = "calendar-account-funding-v1",
    ValuationExchangeRateProvenanceDto? ExchangeRateProvenance = null);

public sealed record OutflowBreakdownDto(
    string Category,
    decimal MonthlyAmount);

public sealed record FinancialAlertDto(
    Guid Id,
    AlertType AlertType,
    AlertSeverity Severity,
    string Title,
    string Message,
    DateOnly? DueDate,
    bool IsRead,
    Guid? RelatedEntityId = null,
    DateTime? CreatedAtUtc = null);

public sealed record WhatIfScenarioDto(
    Guid Id,
    string Name,
    decimal MonthlyIncomeChange,
    decimal MonthlyExpenseChange,
    decimal OneTimeExpense,
    decimal ExtraEmiPayment,
    decimal ExtraSavings,
    int ProjectionMonths);

public sealed record LocalProfileSetupDto(
    string DisplayName,
    string PreferredLanguage,
    bool EnablePin,
    string? Pin,
    bool EnableBiometric);

public sealed record SecuritySettingsDto(
    bool IsPinEnabled,
    bool IsBiometricEnabled,
    bool HasPin);

public sealed record AppStartupPreferencesDto(
    ThemePreference ThemePreference,
    string LanguageCode,
    SecuritySettingsDto SecuritySettings);

public sealed record PinVerificationResultDto(
    bool Succeeded,
    bool IsLockedOut,
    int RetryAfterSeconds,
    int FailedAttempts,
    bool CredentialUpgraded = false);

public sealed record IncomeSourceSetupDto(
    string Name,
    decimal Amount,
    Frequency Frequency,
    int? ExpectedDayOfMonth,
    Guid? OwnerId = null,
    Guid? CreditAccountId = null,
    Currency? Currency = null,
    int? EveryNMonths = null,
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    decimal? GrossAmount = null,
    decimal? TaxWithheldAmount = null);

public sealed record AccountSetupDto(
    string Name,
    AccountType AccountType,
    decimal InitialBalance,
    Guid? OwnerId = null);

public sealed record RecurringExpenseSetupDto(
    string Name,
    string Category,
    decimal Amount,
    Frequency Frequency,
    int? DueDayOfMonth,
    Guid? DebitAccountId = null,
    Currency? Currency = null,
    int? EveryNMonths = null,
    DateOnly? StartDate = null,
    DateOnly? EndDate = null);

public sealed record LoanEmiSetupDto(
    string Name,
    decimal OutstandingAmount,
    decimal EmiAmount,
    int RemainingMonths,
    int DueDayOfMonth,
    decimal AnnualInterestRate,
    Guid? DebitAccountId = null,
    Currency? Currency = null,
    DateOnly? StartDate = null,
    DateOnly? EndDate = null);

public sealed record SubscriptionSetupDto(
    string Name,
    string Category,
    decimal Amount,
    Frequency BillingFrequency,
    DateOnly NextBillingDate,
    bool IsEssential,
    Guid? DebitAccountId = null,
    Currency? Currency = null,
    int? EveryNMonths = null,
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    DateOnly? TrialEndDate = null,
    bool IsAutoRenewing = true,
    DateOnly? PriceChangeEffectiveDate = null,
    string? PriceChangeReason = null);

public sealed record SubscriptionCancellationDto(
    DateOnly EffectiveDate,
    string? Reason = null);

public sealed record HouseholdMemberSetupDto(string Name);

public sealed record ExchangeRateSetupDto(
    Currency Currency,
    decimal RateToInr,
    string Notes);

public sealed record RecurringInvestmentSetupDto(
    string Name,
    string AssetClass,
    decimal Amount,
    Currency Currency,
    int EveryNMonths,
    Guid? DebitAccountId = null,
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    InvestmentInstrumentType InstrumentType = InvestmentInstrumentType.Other,
    string? InstrumentName = null,
    Guid? AssetId = null,
    Guid? GoalId = null,
    decimal? ExpectedAnnualReturnPercent = null);

public sealed record RecurringSavingSetupDto(
    string Name,
    decimal Amount,
    Currency Currency,
    int EveryNMonths,
    Guid? BankAccountId = null,
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    Guid? SourceAccountId = null,
    SavingInstrumentType InstrumentType = SavingInstrumentType.SavingsAccount,
    Guid? GoalId = null,
    decimal? ExpectedAnnualReturnPercent = null);

public sealed record GoalSetupDto(
    string Name,
    decimal TargetAmount,
    decimal SavedAmount,
    DateOnly? TargetDate);

public sealed record QuickStartProgressDto(
    int SchemaVersion,
    SetupState State,
    QuickStartStepFlags CompletedSteps,
    int ResumeStepIndex,
    Currency BaseCurrency,
    QuickStartMethod StartMethod,
    SecuritySettingsDto SecuritySettings)
{
    public bool HasPartialProgress =>
        State == SetupState.InProgress && CompletedSteps != QuickStartStepFlags.None;

    public bool IsCompleted(QuickStartStep step)
        => (CompletedSteps & (QuickStartStepFlags)(1 << (int)step)) != 0;
}

public sealed record SetupProgressDto(
    int SchemaVersion,
    SetupState State,
    SetupStepFlags CompletedSteps,
    SetupStepFlags SkippedSteps,
    int ResumeStepIndex,
    LocalProfileSetupDto? Profile,
    IncomeSourceSetupDto? Income,
    AccountSetupDto? Account,
    RecurringExpenseSetupDto? RecurringExpense,
    LoanEmiSetupDto? LoanEmi,
    SubscriptionSetupDto? Subscription,
    GoalSetupDto? Goal)
{
    public SetupStepFlags ResolvedSteps => CompletedSteps | SkippedSteps;
    public bool HasPartialProgress => State == SetupState.InProgress && ResolvedSteps != SetupStepFlags.None;
    public bool IsCompleted(SetupStep step) => (CompletedSteps & ToFlag(step)) != 0;
    public bool IsSkipped(SetupStep step) => (SkippedSteps & ToFlag(step)) != 0;

    private static SetupStepFlags ToFlag(SetupStep step)
    {
        if (!Enum.IsDefined(step))
            throw new ArgumentOutOfRangeException(nameof(step));

        return (SetupStepFlags)(1 << (int)step);
    }
}

public sealed record PhaseOneSetupStatusDto(
    bool HasProfile,
    bool HasCompletedSetup,
    int IncomeSourceCount,
    int AccountCount,
    int LoanEmiCount,
    int SubscriptionCount,
    int RecurringExpenseCount,
    int GoalCount,
    SetupState SetupState = SetupState.NotStarted)
{
    public bool NeedsSetup => !HasProfile || !HasCompletedSetup || SetupState == SetupState.InProgress;
}

public sealed record FinancialSnapshotFactorDto(
    string Key,
    string Label,
    int Points,
    int MaximumPoints,
    string ObservedValue,
    string Formula,
    string Explanation);

public sealed record FinancialSnapshotDto(
    string Version,
    int? Score,
    bool IsAvailable,
    string Status,
    string Boundary,
    IReadOnlyList<FinancialSnapshotFactorDto> Factors);

public sealed record DashboardSummaryDto(
    Currency Currency,
    decimal NetWorth,
    decimal MonthlyIncome,
    decimal MonthlyCommittedExpense,
    decimal MonthlyCashFlow,
    int? FinancialSnapshotScore,
    int AccountCount,
    int ActiveLoanEmiCount,
    decimal MonthlyEmiTotal,
    int ActiveSubscriptionCount,
    decimal MonthlySubscriptionTotal,
    IReadOnlyList<FinancialAlertDto> Alerts,
    PhaseOneSetupStatusDto SetupStatus,
    DateOnly? SelectedMonth = null,
    decimal TotalMonthlyOutflow = 0m,
    decimal PendingEmiBalance = 0m,
    IReadOnlyList<OutflowBreakdownDto>? OutflowBreakdown = null,
    IReadOnlyList<ProjectionPointDto>? YearlyProjection = null,
    IReadOnlyList<AccountFundingRowDto>? AccountFundingRows = null,
    BalanceSheetSnapshotDto? BalanceSheet = null,
    bool IsCurrencyComplete = true,
    IReadOnlyList<Currency>? MissingExchangeRates = null,
    decimal MonthlyGoalTarget = 0m,
    FinancialSnapshotDto? FinancialSnapshot = null,
    decimal MonthlyRequiredObligations = 0m,
    bool AreRequiredObligationsCurrencyComplete = true,
    ValuationExchangeRateProvenanceDto? ExchangeRateProvenance = null);

public sealed record ProjectionPointDto(int MonthNumber, decimal ProjectedNetWorth);

public sealed record PlanSummaryDto(
    decimal MonthlyEmiTotal,
    decimal MonthlySubscriptionTotal,
    decimal MonthlyRecurringExpenseTotal,
    int ActiveLoanEmiCount,
    int ActiveSubscriptionCount,
    int ActiveRecurringExpenseCount,
    IReadOnlyList<ProjectionPointDto> Projection,
    decimal MonthlyRecurringInvestmentTotal = 0m,
    decimal MonthlyRecurringSavingTotal = 0m,
    bool IsCurrencyComplete = true,
    IReadOnlyList<Currency>? MissingExchangeRates = null,
    ValuationExchangeRateProvenanceDto? ExchangeRateProvenance = null);

public sealed record NavigationLayoutDto(IReadOnlyList<string> SlotFeatureIds);

public sealed record LocalAssistantResultDto(
    string Message,
    string? TargetFeatureId,
    bool RequiresConfirmation,
    bool IsMutation,
    bool WasApplied);
