using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class PlanLifetimeTests
{
    [Fact]
    public async Task LoanMetadataEditor_HydratesEstablishedAnnualRateWithoutResettingIt()
    {
        var id = Guid.NewGuid();
        var loan = new LoanEmiDto(id, "Existing loan", 15000m, 1500m, 12, 7,
            Currency.INR, true, AnnualInterestRate: 8.75m);
        var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, _) =>
            method.Name == nameof(IPhaseOnePlanService.GetLoanEmisAsync)
                ? Task.FromResult<IReadOnlyList<LoanEmiDto>>([loan])
                : throw new NotSupportedException(method.Name));
        var viewModel = new PlanViewModel(plan, null!, null!, null!);
        var noOp = new AsyncRelayCommand<PlanItemViewModel?>(_ => Task.CompletedTask);
        var item = new PlanItemViewModel(id, loan.Name, "", "", noOp, noOp, null);

        await viewModel.EditLoanEmiCommand.ExecuteAsync(item);

        Assert.Equal("8.75", viewModel.LoanInterestRateText);
        Assert.Equal("15000", viewModel.LoanOutstandingText);
        Assert.Equal("1500", viewModel.LoanEmiAmountText);
    }

    [Fact]
    public async Task DepartureDuringSnapshot_CancelsFurtherReadsAndLeavesFinancialStateCleared()
    {
        var started = Completion();
        var release = new TaskCompletionSource<DashboardSummaryDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken requestedToken = default;
        var dashboard = RecordingServiceProxy.Create<IPhaseOneDashboardService>((_, args) =>
        {
            requestedToken = (CancellationToken)args![0]!;
            started.TrySetResult();
            return release.Task;
        });
        var planRequests = 0;
        var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, _) =>
        {
            planRequests++;
            throw new InvalidOperationException($"Departed snapshot must not request {method.Name}.");
        });
        var viewModel = new PlanViewModel(plan, null!, dashboard, null!);

        var visit = viewModel.OnNavigatedToAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await viewModel.OnNavigatedFromAsync();
        release.TrySetResult(Summary());
        await visit.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.True(requestedToken.IsCancellationRequested);
        Assert.Equal(0, planRequests);
        Assert.Empty(viewModel.ProjectionPoints);
        Assert.Empty(viewModel.GoalItems);
        Assert.Equal("No EMIs tracked", viewModel.EmiSummary);
    }

    [Fact]
    public async Task DepartureDuringScenario_DiscardsLateProjectionAndCancelsItsToken()
    {
        var started = Completion();
        var release = new TaskCompletionSource<IReadOnlyList<ProjectionPointDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken requestedToken = default;
        var dashboard = RecordingServiceProxy.Create<IPhaseOneDashboardService>((_, _) => Task.FromResult(Summary()));
        var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, args) =>
        {
            Assert.Equal(nameof(IPhaseOnePlanService.RunProjectionAsync), method.Name);
            requestedToken = (CancellationToken)args![1]!;
            started.TrySetResult();
            return release.Task;
        });
        var viewModel = new PlanViewModel(plan, null!, dashboard, null!);

        var scenario = viewModel.RunScenarioCommand.ExecuteAsync(null);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await viewModel.OnNavigatedFromAsync();
        var clearedStatus = viewModel.ScenarioStatus;
        release.TrySetResult([new ProjectionPointDto(1, 123_456m)]);
        await scenario.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.True(requestedToken.IsCancellationRequested);
        Assert.Empty(viewModel.ProjectionPoints);
        Assert.Equal(clearedStatus, viewModel.ScenarioStatus);
    }

    [Fact]
    public async Task LateGoalEditor_DoesNotRestoreCreationFieldsAfterDeparture()
    {
        var release = new TaskCompletionSource<IReadOnlyList<GoalProgressDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((_, _) => release.Task);
        var viewModel = new PlanViewModel(plan, null!, null!, null!);
        var id = Guid.NewGuid();
        var noOp = new AsyncRelayCommand<PlanItemViewModel?>(_ => Task.CompletedTask);
        var item = new PlanItemViewModel(id, "Reserve", "", "", noOp, noOp, null);
        var edit = viewModel.EditGoalCommand.ExecuteAsync(item);

        await viewModel.OnNavigatedFromAsync();
        release.TrySetResult([new GoalProgressDto(id, "Reserve", 100m, 20m, 80m,
            Currency.INR, 0.2, null, null, true, null, false, ManualSavedAmount: 20m)]);
        await edit.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.False(viewModel.IsGoalEditing);
        Assert.Empty(viewModel.GoalName);
        Assert.Equal("0", viewModel.GoalManualSavedAmountText);
    }

    [Fact]
    public async Task AlreadyRequestedGoalWrite_CanFinishWithoutPublishingOrReloadingDepartedView()
    {
        var release = Completion();
        var writeCount = 0;
        var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, _) =>
        {
            Assert.Equal(nameof(IPhaseOneSetupService.AddGoalAsync), method.Name);
            writeCount++;
            return release.Task;
        });
        var viewModel = new PlanViewModel(null!, setup, null!, null!)
        {
            GoalName = "Reserve",
            GoalTargetAmountText = "100",
        };
        var write = viewModel.AddGoalCommand.ExecuteAsync(null);
        await viewModel.OnNavigatedFromAsync();
        release.TrySetResult();
        await write.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(1, writeCount);
        Assert.Empty(viewModel.GoalStatus);
        Assert.Empty(viewModel.GoalName);
    }

    [Fact]
    public async Task CashMovingMutations_SurfaceDomainErrorsWithoutCrashingUiCommand()
    {
        const string missingAccountError = "Create an active account before saving a cash-moving item.";
        var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((_, _) =>
            Task.FromException(new InvalidOperationException(missingAccountError)));
        var viewModel = new PlanViewModel(null!, setup, null!, null!)
        {
            LoanName = "Wave44Loan",
            LoanOutstandingText = "10000",
            LoanEmiAmountText = "500",
            LoanRemainingMonthsText = "12",
            LoanDueDayText = "1",
            LoanInterestRateText = "8",
            SubscriptionName = "CloudBackup",
            SubscriptionAmountText = "200",
            SubscriptionNextBillingDateText = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            RecurringExpenseName = "Power",
            RecurringExpenseAmountText = "1500",
            RecurringExpenseDueDayText = "5",
        };

        await viewModel.AddLoanEmiCommand.ExecuteAsync(null);
        await viewModel.AddSubscriptionCommand.ExecuteAsync(null);
        await viewModel.AddRecurringExpenseCommand.ExecuteAsync(null);

        Assert.Equal(missingAccountError, viewModel.LoanStatus);
        Assert.Equal("Wave44Loan", viewModel.LoanName);
        Assert.Equal(missingAccountError, viewModel.SubscriptionStatus);
        Assert.Equal("CloudBackup", viewModel.SubscriptionName);
        Assert.Equal(missingAccountError, viewModel.RecurringExpenseStatus);
        Assert.Equal("Power", viewModel.RecurringExpenseName);
    }

    [Fact]
    public async Task LoanEmiSave_SurvivesNotificationCoordinatorRefreshFailure()
    {
        var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, _) =>
            method.Name == nameof(IPhaseOneSetupService.AddLoanEmiAsync)
                ? Task.CompletedTask
                : throw new NotSupportedException(method.Name));
        var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, _) => method.Name switch
        {
            nameof(IPhaseOnePlanService.GetPlanSummaryAsync) => Task.FromResult(new PlanSummaryDto(0m, 0m, 0m, 0, 0, 0, [])),
            nameof(IPhaseOnePlanService.GetLoanEmisAsync) => Task.FromResult<IReadOnlyList<LoanEmiDto>>([]),
            nameof(IPhaseOnePlanService.GetSubscriptionsAsync) => Task.FromResult<IReadOnlyList<SubscriptionDto>>([]),
            nameof(IPhaseOnePlanService.GetRecurringExpensesAsync) => Task.FromResult<IReadOnlyList<RecurringExpenseDto>>([]),
            nameof(IPhaseOnePlanService.GetGoalsAsync) => Task.FromResult<IReadOnlyList<GoalProgressDto>>([]),
            _ => throw new NotSupportedException(method.Name),
        });
        var dashboard = RecordingServiceProxy.Create<IPhaseOneDashboardService>((_, _) => Task.FromResult(Summary()));
        var literacy = RecordingServiceProxy.Create<ILiteracyContentService>((_, _) => "Projection guidance");
        var notifications = RecordingServiceProxy.Create<ILocalNotificationCoordinator>((_, _) =>
            Task.FromException<LocalNotificationRefreshResult>(new InvalidOperationException("Alarm permission denied.")));
        var viewModel = new PlanViewModel(plan, setup, dashboard, literacy, notifications)
        {
            LoanName = "Wave44Loan",
            LoanOutstandingText = "10000",
            LoanEmiAmountText = "500",
            LoanRemainingMonthsText = "12",
            LoanDueDayText = "1",
            LoanInterestRateText = "8",
        };

        await viewModel.AddLoanEmiCommand.ExecuteAsync(null);

        Assert.Contains("Alarm permission denied.", viewModel.LoanStatus);
        Assert.Empty(viewModel.LoanName);
    }

    private static TaskCompletionSource Completion() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static DashboardSummaryDto Summary() => new(Currency.INR, 100m, 10m, 5m, 5m,
        0, 0, 0, 0m, 0, 0m, [], new PhaseOneSetupStatusDto(true, true, 0, 0, 0, 0, 0, 0));
}
