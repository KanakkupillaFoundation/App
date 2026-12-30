using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Services.Operations;

namespace Kanakkupilla.Infrastructure.Services.UiFacades;

/// <summary>Runs each presentation operation in its own coordinated scope.</summary>
public sealed class PhaseOneSetupServiceFacade(ScopedDataOperationRunner runner) : IPhaseOneSetupService
{
    public Task<PhaseOneSetupStatusDto> GetStatusAsync(CancellationToken ct = default)
        => runner.RunAsync<IPhaseOneSetupService, PhaseOneSetupStatusDto>(
            (service, operationCt) => service.GetStatusAsync(operationCt), ct);

    public Task<QuickStartProgressDto> GetQuickStartProgressAsync(CancellationToken ct = default)
        => runner.RunAsync<IPhaseOneSetupService, QuickStartProgressDto>(
            (service, operationCt) => service.GetQuickStartProgressAsync(operationCt), ct);

    public Task SaveQuickStartCurrencyAsync(Currency currency, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneSetupService>(
            (service, operationCt) => service.SaveQuickStartCurrencyAsync(currency, operationCt), ct);

    public Task SaveQuickStartMethodAsync(QuickStartMethod method, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneSetupService>(
            (service, operationCt) => service.SaveQuickStartMethodAsync(method, operationCt), ct);

    public Task SaveQuickStartLockAsync(bool enabled, string? pin, bool enableBiometric, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneSetupService>(
            (service, operationCt) => service.SaveQuickStartLockAsync(enabled, pin, enableBiometric, operationCt), ct);

    public Task CompleteQuickStartAsync(CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneSetupService>(
            (service, operationCt) => service.CompleteQuickStartAsync(operationCt), ct);

    public Task<SetupProgressDto> GetProgressAsync(CancellationToken ct = default)
        => runner.RunAsync<IPhaseOneSetupService, SetupProgressDto>(
            (service, operationCt) => service.GetProgressAsync(operationCt), ct);

    public Task SaveProfileAsync(LocalProfileSetupDto profile, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneSetupService>(
            (service, operationCt) => service.SaveProfileAsync(profile, operationCt), ct);

    public Task SaveSetupIncomeSourceAsync(IncomeSourceSetupDto income, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneSetupService>(
            (service, operationCt) => service.SaveSetupIncomeSourceAsync(income, operationCt), ct);

    public Task SaveSetupAccountAsync(AccountSetupDto account, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneSetupService>(
            (service, operationCt) => service.SaveSetupAccountAsync(account, operationCt), ct);

    public Task SaveSetupRecurringExpenseAsync(RecurringExpenseSetupDto expense, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneSetupService>(
            (service, operationCt) => service.SaveSetupRecurringExpenseAsync(expense, operationCt), ct);

    public Task SaveSetupLoanEmiAsync(LoanEmiSetupDto emi, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneSetupService>(
            (service, operationCt) => service.SaveSetupLoanEmiAsync(emi, operationCt), ct);

    public Task SaveSetupSubscriptionAsync(SubscriptionSetupDto subscription, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneSetupService>(
            (service, operationCt) => service.SaveSetupSubscriptionAsync(subscription, operationCt), ct);

    public Task SaveSetupGoalAsync(GoalSetupDto goal, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneSetupService>(
            (service, operationCt) => service.SaveSetupGoalAsync(goal, operationCt), ct);

    public Task SkipSetupStepAsync(SetupStep step, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneSetupService>(
            (service, operationCt) => service.SkipSetupStepAsync(step, operationCt), ct);

    public Task AddIncomeSourceAsync(IncomeSourceSetupDto income, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneSetupService>(
            (service, operationCt) => service.AddIncomeSourceAsync(income, operationCt), ct);

    public Task AddAccountAsync(AccountSetupDto account, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneSetupService>(
            (service, operationCt) => service.AddAccountAsync(account, operationCt), ct);

    public Task AddRecurringExpenseAsync(RecurringExpenseSetupDto expense, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneSetupService>(
            (service, operationCt) => service.AddRecurringExpenseAsync(expense, operationCt), ct);

    public Task AddLoanEmiAsync(LoanEmiSetupDto emi, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneSetupService>(
            (service, operationCt) => service.AddLoanEmiAsync(emi, operationCt), ct);

    public Task AddSubscriptionAsync(SubscriptionSetupDto subscription, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneSetupService>(
            (service, operationCt) => service.AddSubscriptionAsync(subscription, operationCt), ct);

    public Task AddGoalAsync(GoalSetupDto goal, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneSetupService>(
            (service, operationCt) => service.AddGoalAsync(goal, operationCt), ct);

    public Task<string> GetPreferredLanguageAsync(CancellationToken ct = default)
        => runner.RunAsync<IPhaseOneSetupService, string>(
            (service, operationCt) => service.GetPreferredLanguageAsync(operationCt), ct);

    public Task SetPreferredLanguageAsync(string language, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneSetupService>(
            (service, operationCt) => service.SetPreferredLanguageAsync(language, operationCt), ct);

    public Task<ThemePreference> GetThemePreferenceAsync(CancellationToken ct = default)
        => runner.RunAsync<IPhaseOneSetupService, ThemePreference>(
            (service, operationCt) => service.GetThemePreferenceAsync(operationCt), ct);

    public Task SetThemePreferenceAsync(ThemePreference preference, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneSetupService>(
            (service, operationCt) => service.SetThemePreferenceAsync(preference, operationCt), ct);

    public Task<bool> GetLocalNotificationsEnabledAsync(CancellationToken ct = default)
        => runner.RunAsync<IPhaseOneSetupService, bool>(
            (service, operationCt) => service.GetLocalNotificationsEnabledAsync(operationCt), ct);

    public Task SetLocalNotificationsEnabledAsync(bool enabled, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneSetupService>(
            (service, operationCt) => service.SetLocalNotificationsEnabledAsync(enabled, operationCt), ct);

    public Task<AppStartupPreferencesDto> GetStartupPreferencesAsync(CancellationToken ct = default)
        => runner.RunAsync<IPhaseOneSetupService, AppStartupPreferencesDto>(
            (service, operationCt) => service.GetStartupPreferencesAsync(operationCt), ct);

    public Task<SecuritySettingsDto> GetSecuritySettingsAsync(CancellationToken ct = default)
        => runner.RunAsync<IPhaseOneSetupService, SecuritySettingsDto>(
            (service, operationCt) => service.GetSecuritySettingsAsync(operationCt), ct);

    public Task SetPinLockAsync(bool enabled, string? pin, bool enableBiometric, CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneSetupService>(
            (service, operationCt) => service.SetPinLockAsync(enabled, pin, enableBiometric, operationCt), ct);

    public Task<PinVerificationResultDto> VerifyPinAsync(string pin, CancellationToken ct = default)
        => runner.RunAsync<IPhaseOneSetupService, PinVerificationResultDto>(
            (service, operationCt) => service.VerifyPinAsync(pin, operationCt), ct);

    public Task MarkSetupCompleteAsync(CancellationToken ct = default)
        => runner.RunForCurrentLifecycleAsync<IPhaseOneSetupService>(
            (service, operationCt) => service.MarkSetupCompleteAsync(operationCt), ct);
}
