using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.UI.Tests;

internal abstract class SetupServiceStub : IPhaseOneSetupService
{
    public virtual Task<QuickStartProgressDto> GetQuickStartProgressAsync(CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task SaveQuickStartCurrencyAsync(Currency currency, CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task SaveQuickStartMethodAsync(QuickStartMethod method, CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task SaveQuickStartLockAsync(bool enabled, string? pin, bool enableBiometric, CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task CompleteQuickStartAsync(CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task<PhaseOneSetupStatusDto> GetStatusAsync(CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task<SetupProgressDto> GetProgressAsync(CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task SaveProfileAsync(LocalProfileSetupDto profile, CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task SaveSetupIncomeSourceAsync(IncomeSourceSetupDto income, CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task SaveSetupAccountAsync(AccountSetupDto account, CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task SaveSetupRecurringExpenseAsync(RecurringExpenseSetupDto expense, CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task SaveSetupLoanEmiAsync(LoanEmiSetupDto emi, CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task SaveSetupSubscriptionAsync(SubscriptionSetupDto subscription, CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task SaveSetupGoalAsync(GoalSetupDto goal, CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task SkipSetupStepAsync(SetupStep step, CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task AddIncomeSourceAsync(IncomeSourceSetupDto income, CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task AddAccountAsync(AccountSetupDto account, CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task AddRecurringExpenseAsync(RecurringExpenseSetupDto expense, CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task AddLoanEmiAsync(LoanEmiSetupDto emi, CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task AddSubscriptionAsync(SubscriptionSetupDto subscription, CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task AddGoalAsync(GoalSetupDto goal, CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task<string> GetPreferredLanguageAsync(CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task SetPreferredLanguageAsync(string language, CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task<ThemePreference> GetThemePreferenceAsync(CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task SetThemePreferenceAsync(ThemePreference preference, CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task<bool> GetLocalNotificationsEnabledAsync(CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task SetLocalNotificationsEnabledAsync(bool enabled, CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task<AppStartupPreferencesDto> GetStartupPreferencesAsync(CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task<SecuritySettingsDto> GetSecuritySettingsAsync(CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task SetPinLockAsync(bool enabled, string? pin, bool enableBiometric, CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task<PinVerificationResultDto> VerifyPinAsync(string pin, CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task MarkSetupCompleteAsync(CancellationToken ct = default) => throw new NotSupportedException();
}
