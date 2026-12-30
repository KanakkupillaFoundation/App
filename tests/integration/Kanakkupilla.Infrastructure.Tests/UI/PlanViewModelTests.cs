using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.Infrastructure.Tests.UI;

public sealed class PlanViewModelTests
{
    [Fact]
    public async Task OnNavigatedToAsync_LoadsPlanSnapshot()
    {
        var planService = new FakePlanService();
        var viewModel = CreateViewModel(planService);

        await viewModel.OnNavigatedToAsync();

        Assert.Equal("1 active · ₹24,000.00/mo", viewModel.EmiSummary);
        Assert.Single(viewModel.EmiItems);
        Assert.Single(viewModel.SubscriptionItems);
        Assert.Single(viewModel.RecurringExpenseItems);
        Assert.False(Assert.Single(viewModel.GoalItems).CanDelete);
        Assert.NotEmpty(viewModel.ProjectionPoints);
    }

    [Fact]
    public async Task EditGoalCommand_HydratesManualProgressAndNativeTargetDate()
    {
        var viewModel = CreateViewModel(new FakePlanService());
        await viewModel.OnNavigatedToAsync();

        await viewModel.EditGoalCommand.ExecuteAsync(Assert.Single(viewModel.GoalItems));

        Assert.Equal("50000", viewModel.GoalManualSavedAmountText);
        Assert.True(viewModel.GoalHasTargetDate);
        Assert.Equal(new DateTime(2027, 5, 24), viewModel.GoalTargetDate.Date);
    }

    [Fact]
    public async Task EditLoanEmiCommand_PopulatesFormAndUpdateCommandPersists()
    {
        var planService = new FakePlanService();
        var viewModel = CreateViewModel(planService);
        await viewModel.OnNavigatedToAsync();

        await viewModel.EditLoanEmiCommand.ExecuteAsync(viewModel.EmiItems[0]);
        Assert.Equal("Save EMI", viewModel.LoanActionButtonText);
        viewModel.LoanEmiAmountText = "25000";

        await viewModel.AddLoanEmiCommand.ExecuteAsync(null);

        Assert.Equal(25000m, planService.UpdatedLoan?.EmiAmount);
        Assert.Equal("Add EMI", viewModel.LoanActionButtonText);
    }

    [Fact]
    public async Task OnNavigatedToAsync_ShowsMissingManualRateWarning()
    {
        var viewModel = CreateViewModel(new FakePlanService { CurrencyComplete = false });

        await viewModel.OnNavigatedToAsync();

        Assert.True(viewModel.IsCurrencyWarningVisible);
        Assert.Contains("EUR", viewModel.CurrencyWarningText, StringComparison.Ordinal);
        Assert.Equal("Projection unavailable until manual exchange rates are complete.", Assert.Single(viewModel.ProjectionPoints));
    }

    [Fact]
    public async Task PauseCommand_UsesExplicitLifecycleMutation()
    {
        var planService = new FakePlanService();
        var viewModel = CreateViewModel(planService);
        await viewModel.OnNavigatedToAsync();
        var item = Assert.Single(viewModel.EmiItems);

        Assert.True(item.CanPause);
        Assert.False(item.CanResume);
        await item.ToggleActiveCommand!.ExecuteAsync(item);

        Assert.Equal(item.Id, planService.LastActiveItemId);
        Assert.False(planService.LastRequestedActiveState);
    }

    private static PlanViewModel CreateViewModel(FakePlanService planService)
        => new(
            planService,
            new FakeSetupService(),
            new FakeDashboardService(),
            new FakeLiteracyContentService());

    private sealed class FakePlanService : IPhaseOnePlanService
    {
        private readonly Guid _loanId = Guid.NewGuid();
        private readonly Guid _subscriptionId = Guid.NewGuid();
        private readonly Guid _recurringId = Guid.NewGuid();
        private readonly Guid _goalId = Guid.NewGuid();

        public LoanEmiSetupDto? UpdatedLoan { get; private set; }
        public Guid? LastActiveItemId { get; private set; }
        public bool? LastRequestedActiveState { get; private set; }
        public bool CurrencyComplete { get; init; } = true;

        public Task<PlanSummaryDto> GetPlanSummaryAsync(CancellationToken ct = default)
            => Task.FromResult(new PlanSummaryDto(
                24000m,
                999m,
                25000m,
                1,
                1,
                1,
                [new ProjectionPointDto(1, 136001m), new ProjectionPointDto(2, 147002m)],
                IsCurrencyComplete: CurrencyComplete,
                MissingExchangeRates: CurrencyComplete ? [] : [Currency.EUR]));

        public Task<IReadOnlyList<LoanEmiDto>> GetLoanEmisAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<LoanEmiDto>>([
                new(_loanId, "Home loan", 1800000m, 24000m, 96, 7, Currency.INR, true),
            ]);

        public Task<IReadOnlyList<SubscriptionDto>> GetSubscriptionsAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<SubscriptionDto>>([
                new(_subscriptionId, "Mobile + OTT", "Utilities", 999m, Currency.INR, Frequency.Monthly, new DateOnly(2026, 5, 30), true, true),
            ]);

        public Task<IReadOnlyList<RecurringExpenseDto>> GetRecurringExpensesAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<RecurringExpenseDto>>([
                new(_recurringId, "Rent", "Housing", 25000m, Currency.INR, Frequency.Monthly, 5, true),
            ]);

        public Task<IReadOnlyList<IncomeSourceDto>> GetIncomeSourcesAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<IncomeSourceDto>>([
                new(Guid.NewGuid(), "Salary", 85000m, Currency.INR, Frequency.Monthly, true),
            ]);

        public Task<IReadOnlyList<RecurringInvestmentDto>> GetRecurringInvestmentsAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<RecurringInvestmentDto>>([]);

        public Task<IReadOnlyList<RecurringSavingDto>> GetRecurringSavingsAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<RecurringSavingDto>>([]);

        public Task<IReadOnlyList<AccountFundingRowDto>> GetAccountFundingAsync(DateOnly? selectedMonth = null, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AccountFundingRowDto>>([]);

        public Task<IReadOnlyList<GoalProgressDto>> GetGoalsAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<GoalProgressDto>>([
                new(
                    _goalId,
                    "Emergency fund",
                    300000m,
                    50000m,
                    250000m,
                    Currency.INR,
                    0.1667,
                    new DateOnly(2027, 5, 24),
                    null,
                    true,
                    20833m,
                    false,
                    ManualSavedAmount: 50000m,
                    StartDate: new DateOnly(2026, 5, 24)),
            ]);

        public Task UpdateIncomeSourceAsync(Guid id, IncomeSourceSetupDto income, CancellationToken ct = default) => Task.CompletedTask;
        public Task ArchiveIncomeSourceAsync(Guid id, CancellationToken ct = default) => Task.CompletedTask;
        public Task DeleteIncomeSourceAsync(Guid id, CancellationToken ct = default) => Task.CompletedTask;

        public Task UpdateLoanEmiAsync(Guid id, LoanEmiSetupDto emi, CancellationToken ct = default)
        {
            UpdatedLoan = emi;
            return Task.CompletedTask;
        }

        public Task ArchiveLoanEmiAsync(Guid id, CancellationToken ct = default) => Task.CompletedTask;
        public Task SetLoanEmiActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
        {
            LastActiveItemId = id;
            LastRequestedActiveState = isActive;
            return Task.CompletedTask;
        }
        public Task DeleteLoanEmiAsync(Guid id, CancellationToken ct = default) => Task.CompletedTask;
        public Task UpdateSubscriptionAsync(Guid id, SubscriptionSetupDto subscription, CancellationToken ct = default) => Task.CompletedTask;
        public Task SetSubscriptionActiveAsync(Guid id, bool isActive, CancellationToken ct = default) => Task.CompletedTask;
        public Task CancelSubscriptionAsync(Guid id, SubscriptionCancellationDto cancellation, CancellationToken ct = default) => Task.CompletedTask;
        public Task UndoSubscriptionCancellationAsync(Guid id, CancellationToken ct = default) => Task.CompletedTask;
        public Task ArchiveSubscriptionAsync(Guid id, CancellationToken ct = default) => Task.CompletedTask;
        public Task DeleteSubscriptionAsync(Guid id, CancellationToken ct = default) => Task.CompletedTask;
        public Task UpdateRecurringExpenseAsync(Guid id, RecurringExpenseSetupDto expense, CancellationToken ct = default) => Task.CompletedTask;
        public Task SetRecurringExpenseActiveAsync(Guid id, bool isActive, CancellationToken ct = default) => Task.CompletedTask;
        public Task ArchiveRecurringExpenseAsync(Guid id, CancellationToken ct = default) => Task.CompletedTask;
        public Task DeleteRecurringExpenseAsync(Guid id, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddRecurringInvestmentAsync(RecurringInvestmentSetupDto investment, CancellationToken ct = default) => Task.CompletedTask;
        public Task UpdateRecurringInvestmentAsync(Guid id, RecurringInvestmentSetupDto investment, CancellationToken ct = default) => Task.CompletedTask;
        public Task SetRecurringInvestmentActiveAsync(Guid id, bool isActive, CancellationToken ct = default) => Task.CompletedTask;
        public Task ArchiveRecurringInvestmentAsync(Guid id, CancellationToken ct = default) => Task.CompletedTask;
        public Task DeleteRecurringInvestmentAsync(Guid id, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddRecurringSavingAsync(RecurringSavingSetupDto saving, CancellationToken ct = default) => Task.CompletedTask;
        public Task UpdateRecurringSavingAsync(Guid id, RecurringSavingSetupDto saving, CancellationToken ct = default) => Task.CompletedTask;
        public Task SetRecurringSavingActiveAsync(Guid id, bool isActive, CancellationToken ct = default) => Task.CompletedTask;
        public Task ArchiveRecurringSavingAsync(Guid id, CancellationToken ct = default) => Task.CompletedTask;
        public Task DeleteRecurringSavingAsync(Guid id, CancellationToken ct = default) => Task.CompletedTask;
        public Task SkipNextOccurrenceAsync(
            RecurringPlanKind kind,
            Guid scheduleId,
            string? reason = null,
            CancellationToken ct = default) => Task.CompletedTask;
        public Task UndoLatestSkippedOccurrenceAsync(
            RecurringPlanKind kind,
            Guid scheduleId,
            CancellationToken ct = default) => Task.CompletedTask;
        public Task UpdateGoalAsync(Guid id, GoalSetupDto goal, CancellationToken ct = default) => Task.CompletedTask;
        public Task ArchiveGoalAsync(Guid id, CancellationToken ct = default) => Task.CompletedTask;

        public Task<IReadOnlyList<ProjectionPointDto>> RunProjectionAsync(WhatIfScenarioDto? scenario = null, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<ProjectionPointDto>>([
                new(1, 136001m),
                new(2, 147002m),
            ]);
    }

    private sealed class FakeSetupService : IPhaseOneSetupService
    {
        public Task<QuickStartProgressDto> GetQuickStartProgressAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task SaveQuickStartCurrencyAsync(Currency currency, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SaveQuickStartMethodAsync(QuickStartMethod method, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SaveQuickStartLockAsync(bool enabled, string? pin, bool enableBiometric, CancellationToken ct = default) => throw new NotSupportedException();
        public Task CompleteQuickStartAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<PhaseOneSetupStatusDto> GetStatusAsync(CancellationToken ct = default)
            => Task.FromResult(new PhaseOneSetupStatusDto(true, true, 1, 1, 1, 1, 1, 1));
        public Task<SetupProgressDto> GetProgressAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task SaveSetupIncomeSourceAsync(IncomeSourceSetupDto income, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SaveSetupAccountAsync(AccountSetupDto account, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SaveSetupRecurringExpenseAsync(RecurringExpenseSetupDto expense, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SaveSetupLoanEmiAsync(LoanEmiSetupDto emi, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SaveSetupSubscriptionAsync(SubscriptionSetupDto subscription, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SaveSetupGoalAsync(GoalSetupDto goal, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SkipSetupStepAsync(SetupStep step, CancellationToken ct = default) => throw new NotSupportedException();

        public Task SaveProfileAsync(LocalProfileSetupDto profile, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddIncomeSourceAsync(IncomeSourceSetupDto income, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddAccountAsync(AccountSetupDto account, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddRecurringExpenseAsync(RecurringExpenseSetupDto expense, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddLoanEmiAsync(LoanEmiSetupDto emi, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddSubscriptionAsync(SubscriptionSetupDto subscription, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddGoalAsync(GoalSetupDto goal, CancellationToken ct = default) => Task.CompletedTask;
        public Task<string> GetPreferredLanguageAsync(CancellationToken ct = default) => Task.FromResult("en");
        public Task SetPreferredLanguageAsync(string language, CancellationToken ct = default) => Task.CompletedTask;
        public Task<ThemePreference> GetThemePreferenceAsync(CancellationToken ct = default) => Task.FromResult(ThemePreference.Light);
        public Task SetThemePreferenceAsync(ThemePreference preference, CancellationToken ct = default) => Task.CompletedTask;
        public Task<bool> GetLocalNotificationsEnabledAsync(CancellationToken ct = default) => Task.FromResult(false);
        public Task SetLocalNotificationsEnabledAsync(bool enabled, CancellationToken ct = default) => Task.CompletedTask;
        public Task<AppStartupPreferencesDto> GetStartupPreferencesAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<SecuritySettingsDto> GetSecuritySettingsAsync(CancellationToken ct = default) => Task.FromResult(new SecuritySettingsDto(false, false, false));
        public Task SetPinLockAsync(bool enabled, string? pin, bool enableBiometric, CancellationToken ct = default) => Task.CompletedTask;
        public Task<PinVerificationResultDto> VerifyPinAsync(string pin, CancellationToken ct = default)
            => Task.FromResult(new PinVerificationResultDto(true, false, 0, 0));
        public Task MarkSetupCompleteAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeDashboardService : IPhaseOneDashboardService
    {
        public Task<DashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default)
            => Task.FromResult(new DashboardSummaryDto(
                Currency.INR,
                125000m,
                85000m,
                49999m,
                35001m,
                63,
                1,
                1,
                24000m,
                1,
                999m,
                [],
                new PhaseOneSetupStatusDto(true, true, 1, 1, 1, 1, 1, 1)));
    }

    private sealed class FakeLiteracyContentService : ILiteracyContentService
    {
        public string GetInlineGuidance(string key) => "Projection guidance.";
    }
}
