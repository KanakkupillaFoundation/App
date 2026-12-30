using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.Interfaces;

public interface IPhaseOneSetupService
{
    Task<PhaseOneSetupStatusDto> GetStatusAsync(CancellationToken ct = default);
    Task<QuickStartProgressDto> GetQuickStartProgressAsync(CancellationToken ct = default);
    Task SaveQuickStartCurrencyAsync(Currency currency, CancellationToken ct = default);
    Task SaveQuickStartMethodAsync(QuickStartMethod method, CancellationToken ct = default);
    Task SaveQuickStartLockAsync(
        bool enabled,
        string? pin,
        bool enableBiometric,
        CancellationToken ct = default);
    Task CompleteQuickStartAsync(CancellationToken ct = default);
    Task<SetupProgressDto> GetProgressAsync(CancellationToken ct = default);
    Task SaveProfileAsync(LocalProfileSetupDto profile, CancellationToken ct = default);
    Task SaveSetupIncomeSourceAsync(IncomeSourceSetupDto income, CancellationToken ct = default);
    Task SaveSetupAccountAsync(AccountSetupDto account, CancellationToken ct = default);
    Task SaveSetupRecurringExpenseAsync(RecurringExpenseSetupDto expense, CancellationToken ct = default);
    Task SaveSetupLoanEmiAsync(LoanEmiSetupDto emi, CancellationToken ct = default);
    Task SaveSetupSubscriptionAsync(SubscriptionSetupDto subscription, CancellationToken ct = default);
    Task SaveSetupGoalAsync(GoalSetupDto goal, CancellationToken ct = default);
    Task SkipSetupStepAsync(SetupStep step, CancellationToken ct = default);
    Task AddIncomeSourceAsync(IncomeSourceSetupDto income, CancellationToken ct = default);
    Task AddAccountAsync(AccountSetupDto account, CancellationToken ct = default);
    Task AddRecurringExpenseAsync(RecurringExpenseSetupDto expense, CancellationToken ct = default);
    Task AddLoanEmiAsync(LoanEmiSetupDto emi, CancellationToken ct = default);
    Task AddSubscriptionAsync(SubscriptionSetupDto subscription, CancellationToken ct = default);
    Task AddGoalAsync(GoalSetupDto goal, CancellationToken ct = default);
    Task<string> GetPreferredLanguageAsync(CancellationToken ct = default);
    Task SetPreferredLanguageAsync(string language, CancellationToken ct = default);
    Task<ThemePreference> GetThemePreferenceAsync(CancellationToken ct = default);
    Task SetThemePreferenceAsync(ThemePreference preference, CancellationToken ct = default);
    Task<bool> GetLocalNotificationsEnabledAsync(CancellationToken ct = default);
    Task SetLocalNotificationsEnabledAsync(bool enabled, CancellationToken ct = default);
    Task<AppStartupPreferencesDto> GetStartupPreferencesAsync(CancellationToken ct = default);
    Task<SecuritySettingsDto> GetSecuritySettingsAsync(CancellationToken ct = default);
    Task SetPinLockAsync(bool enabled, string? pin, bool enableBiometric, CancellationToken ct = default);
    Task<PinVerificationResultDto> VerifyPinAsync(string pin, CancellationToken ct = default);
    Task MarkSetupCompleteAsync(CancellationToken ct = default);
}

public interface IPhaseOneDashboardService
{
    Task<DashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default);
}

public interface IPhaseOneAlertService
{
    Task<IReadOnlyList<FinancialAlertDto>> GetActiveAlertsAsync(CancellationToken ct = default);
    Task DismissAlertAsync(Guid id, CancellationToken ct = default);
}

public interface IPhaseOnePlanService
{
    Task<PlanSummaryDto> GetPlanSummaryAsync(CancellationToken ct = default);
    Task<IReadOnlyList<LoanEmiDto>> GetLoanEmisAsync(CancellationToken ct = default);
    Task<IReadOnlyList<SubscriptionDto>> GetSubscriptionsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<RecurringExpenseDto>> GetRecurringExpensesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<IncomeSourceDto>> GetIncomeSourcesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<RecurringInvestmentDto>> GetRecurringInvestmentsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<RecurringSavingDto>> GetRecurringSavingsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<AccountFundingRowDto>> GetAccountFundingAsync(DateOnly? selectedMonth = null, CancellationToken ct = default);
    Task<IReadOnlyList<GoalProgressDto>> GetGoalsAsync(CancellationToken ct = default);
    Task UpdateIncomeSourceAsync(Guid id, IncomeSourceSetupDto income, CancellationToken ct = default);
    Task ArchiveIncomeSourceAsync(Guid id, CancellationToken ct = default);
    Task DeleteIncomeSourceAsync(Guid id, CancellationToken ct = default);
    Task UpdateLoanEmiAsync(Guid id, LoanEmiSetupDto emi, CancellationToken ct = default);
    Task SetLoanEmiActiveAsync(Guid id, bool isActive, CancellationToken ct = default);
    Task ArchiveLoanEmiAsync(Guid id, CancellationToken ct = default);
    Task DeleteLoanEmiAsync(Guid id, CancellationToken ct = default);
    Task UpdateSubscriptionAsync(Guid id, SubscriptionSetupDto subscription, CancellationToken ct = default);
    Task SetSubscriptionActiveAsync(Guid id, bool isActive, CancellationToken ct = default);
    Task CancelSubscriptionAsync(Guid id, SubscriptionCancellationDto cancellation, CancellationToken ct = default);
    Task UndoSubscriptionCancellationAsync(Guid id, CancellationToken ct = default);
    Task ArchiveSubscriptionAsync(Guid id, CancellationToken ct = default);
    Task DeleteSubscriptionAsync(Guid id, CancellationToken ct = default);
    Task UpdateRecurringExpenseAsync(Guid id, RecurringExpenseSetupDto expense, CancellationToken ct = default);
    Task SetRecurringExpenseActiveAsync(Guid id, bool isActive, CancellationToken ct = default);
    Task ArchiveRecurringExpenseAsync(Guid id, CancellationToken ct = default);
    Task DeleteRecurringExpenseAsync(Guid id, CancellationToken ct = default);
    Task AddRecurringInvestmentAsync(RecurringInvestmentSetupDto investment, CancellationToken ct = default);
    Task UpdateRecurringInvestmentAsync(Guid id, RecurringInvestmentSetupDto investment, CancellationToken ct = default);
    Task SetRecurringInvestmentActiveAsync(Guid id, bool isActive, CancellationToken ct = default);
    Task ArchiveRecurringInvestmentAsync(Guid id, CancellationToken ct = default);
    Task DeleteRecurringInvestmentAsync(Guid id, CancellationToken ct = default);
    Task AddRecurringSavingAsync(RecurringSavingSetupDto saving, CancellationToken ct = default);
    Task UpdateRecurringSavingAsync(Guid id, RecurringSavingSetupDto saving, CancellationToken ct = default);
    Task SetRecurringSavingActiveAsync(Guid id, bool isActive, CancellationToken ct = default);
    Task ArchiveRecurringSavingAsync(Guid id, CancellationToken ct = default);
    Task DeleteRecurringSavingAsync(Guid id, CancellationToken ct = default);
    Task SkipNextOccurrenceAsync(
        RecurringPlanKind kind,
        Guid scheduleId,
        string? reason = null,
        CancellationToken ct = default);
    Task UndoLatestSkippedOccurrenceAsync(
        RecurringPlanKind kind,
        Guid scheduleId,
        CancellationToken ct = default);
    Task UpdateGoalAsync(Guid id, GoalSetupDto goal, CancellationToken ct = default);
    Task ArchiveGoalAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<ProjectionPointDto>> RunProjectionAsync(
        WhatIfScenarioDto? scenario = null,
        CancellationToken ct = default);
}

public interface IWorkbookSetupService
{
    Task<IReadOnlyList<HouseholdMemberDto>> GetMembersAsync(CancellationToken ct = default);
    Task AddMemberAsync(HouseholdMemberSetupDto member, CancellationToken ct = default);
    Task<IReadOnlyList<ExchangeRateDto>> GetExchangeRatesAsync(CancellationToken ct = default);
    Task UpsertExchangeRateAsync(ExchangeRateSetupDto rate, CancellationToken ct = default);
}

public interface INavigationPreferenceService
{
    Task<NavigationLayoutDto> GetLayoutAsync(CancellationToken ct = default);
    Task SaveLayoutAsync(IReadOnlyList<string> slotFeatureIds, CancellationToken ct = default);
}

public interface ILocalAssistantService
{
    Task<LocalAssistantResultDto> HandleAsync(
        string input,
        bool confirmed = false,
        CancellationToken ct = default);
}

public interface IPhaseOneReportExportService
{
    Task ExportSummaryCsvAsync(Stream destination, CancellationToken ct = default);
    Task ExportSummaryXlsxAsync(Stream destination, CancellationToken ct = default);
    Task ExportSummaryPdfAsync(Stream destination, CancellationToken ct = default);
}

public interface ILiteracyContentService
{
    string GetInlineGuidance(string key);
}
