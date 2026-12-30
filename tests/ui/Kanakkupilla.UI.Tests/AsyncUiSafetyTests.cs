using System.Reflection;
using Avalonia.Automation;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Controls;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class AsyncUiSafetyTests : IAsyncLifetime
{
    // Each existing fixture implements IAsyncLifetime and supplies this SAME receiver to its VMs.
    // New held-task cases release and join their original tasks in their own finally blocks.
    private readonly Kanakkupilla.Infrastructure.Services.Operations.AppWorkLifetime _work = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        var failures = new List<Exception>();
        var drain = _work.CloseAdmission();
        try { await _work.RequestStop(); }
        catch (Exception failure) { failures.Add(failure); }
        try { await drain; }
        catch (Exception failure) { failures.Add(failure); }
        try { _work.Dispose(); }
        catch (Exception failure) { failures.Add(failure); }
        if (failures.Count == 1)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Original fixture work retirement failed.", failures);
    }

    [Fact]
    public async Task PlanGoalEdit_ExposesCreationLockAndRestoresCreationModeAfterCancel()
    {
        var id = Guid.NewGuid();
        var goal = new GoalProgressDto(id, "Emergency reserve", 100m, 20m, 80m, Currency.INR,
            0.2, null, null, true, null, false, ManualSavedAmount: 20m, StartDate: new DateOnly(2026, 1, 1));
        var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, _) =>
            method.Name == nameof(IPhaseOnePlanService.GetGoalsAsync)
                ? Task.FromResult<IReadOnlyList<GoalProgressDto>>([goal])
                : throw new NotSupportedException(method.Name));
        var viewModel = new PlanViewModel(plan, null!, null!, null!);
        var noOp = new AsyncRelayCommand<PlanItemViewModel?>(_ => Task.CompletedTask);
        var item = new PlanItemViewModel(id, goal.Name, "", "", noOp, noOp, null);

        await viewModel.EditGoalCommand.ExecuteAsync(item);
        Assert.True(viewModel.IsGoalEditing);
        Assert.Equal(goal.Name, viewModel.GoalName);
        Assert.Equal("20", viewModel.GoalManualSavedAmountText);
        viewModel.CancelGoalEditCommand.Execute(null);
        Assert.False(viewModel.IsGoalEditing);
    }

    [Fact]
    public async Task IncompleteAccountFunding_DoesNotPresentPartialAmountsAsFundedOrTopUpAdvice()
    {
        var plan = RecordingServiceProxy.Create<IPhaseOnePlanService>((method, _) => method.Name switch
        {
            nameof(IPhaseOnePlanService.GetPlanSummaryAsync) => Task.FromResult(new PlanSummaryDto(0m, 0m, 0m, 0, 0, 0, [])),
            nameof(IPhaseOnePlanService.GetAccountFundingAsync) => Task.FromResult<IReadOnlyList<AccountFundingRowDto>>(
                [new(Guid.NewGuid(), "Foreign account", 100m, 0m, 100m, 0m, false, [Currency.EUR])]),
            _ => throw new NotSupportedException(method.Name),
        });
        var viewModel = new FinanceFeatureViewModel(Kanakkupilla.Application.Services.FeatureIds.AccountFunding, null!, plan, null!, _work);

        await viewModel.OnNavigatedToAsync();

        var row = Assert.Single(viewModel.Rows);
        Assert.Equal("Unavailable", row.Amount);
        Assert.Contains("EUR to INR", row.Subtitle);
        Assert.DoesNotContain("100", row.Subtitle);
        Assert.True(viewModel.IsCurrencyWarningVisible);
    }
    [Fact]
    public async Task ArchivedFilterChangedDuringLoad_EventuallyDisplaysRequestedWorkspace()
    {
        await RunAccountUiAsync(async () =>
        {
            var first = new TaskCompletionSource<AccountWorkspaceDto>(TaskCreationOptions.RunContinuationsAsynchronously);
            var filters = new List<bool>();
            var workspace = RecordingServiceProxy.Create<IAccountWorkspaceService>((method, args) =>
            {
                Assert.Equal(nameof(IAccountWorkspaceService.GetWorkspaceAsync), method.Name);
                var archived = (bool)args![0]!;
                filters.Add(archived);
                return filters.Count == 1
                    ? first.Task
                    : Task.FromResult(new AccountWorkspaceDto(Currency.INR, 0m, [], 0, archived ? 3 : 0, []));
            });
            var viewModel = new AccountListViewModel(null!, null!, null!, workspace);

            var initial = viewModel.OnNavigatedToAsync();
            viewModel.ShowArchived = true;
            var refresh = viewModel.RefreshCommand.ExecuteAsync(null);
            first.TrySetResult(new AccountWorkspaceDto(Currency.INR, 0m, [], 0, 0, []));
            await Task.WhenAll(initial, refresh).WaitAsync(TimeSpan.FromSeconds(2));

            Assert.True(filters[^1]);
            Assert.Equal("0 active · 3 archived", viewModel.SummaryText);
            Assert.False(viewModel.IsLoading);

        });
    }

    [Fact]
    public async Task OwnerChoicesHydrateRowsAddedAndRemovedWhileMembersAreLoading()
    {
        var members = new TaskCompletionSource<IReadOnlyList<HouseholdMemberDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var setup = RecordingServiceProxy.Create<IWorkbookSetupService>((method, _) =>
            method.Name == nameof(IWorkbookSetupService.GetMembersAsync)
                ? members.Task : throw new NotSupportedException(method.Name));
        var viewModel = new AssetEditorViewModel(null!, setup, _ => Task.CompletedTask);
        viewModel.BeginCreate();
        var removed = Assert.Single(viewModel.Ownerships);

        var hydration = viewModel.LoadOwnerChoicesAsync();
        viewModel.AddOwnerCommand.Execute(null);
        removed.RemoveCommand.Execute(null);
        var memberId = Guid.NewGuid();
        members.TrySetResult([new HouseholdMemberDto(memberId, "Partner", 0)]);
        await hydration.WaitAsync(TimeSpan.FromSeconds(2));

        var row = Assert.Single(viewModel.Ownerships);
        Assert.Contains(row.OwnerChoices, choice => choice.MemberId == memberId);
        Assert.Null(row.SelectedOwner?.MemberId);
    }

    [Fact]
    public async Task CommandSummaryAndHistory_MaskAmountsAndAccessibilityWhileKeepingTipsReadable()
    {
        await using var session = Avalonia.Headless.HeadlessUnitTestSession.StartNew(typeof(LocalAssistantChatHostTests));
        await session.Dispatch<bool>(async () =>
        {
            const string summary = "Main account needs about INR 12,345 for this selected month.";
            using var host = new LocalAssistantChatTestHost((_, _, _) =>
                Task.FromResult(new LocalAssistantResultDto(summary, null, false, false, false)));
            host.Show();
            var viewModel = host.Actor;
            await viewModel.OnNavigatedToAsync();
            viewModel.InputText = "top-up 12345";
            await viewModel.SendCommand.ExecuteAsync(null);
            Assert.Equal(1, host.ServiceCalls);
            Assert.True(viewModel.IsStatusSensitive);
            Assert.All(viewModel.Messages.Take(3), tip => Assert.False(tip.IsSensitive));
            Assert.All(viewModel.Messages.Skip(3), message => Assert.True(message.IsSensitive));
            var control = new SensitiveTextBlock { SensitiveText = viewModel.Status, MaskWhenHidden = viewModel.IsStatusSensitive };
            PrivacyPresentation.SetAreAmountsHidden(control, true);
            Assert.Equal("Amount hidden", control.Text);
            Assert.Equal("Amount hidden", control.GetValue(AutomationProperties.NameProperty));
            Assert.Equal(summary, control.SensitiveText);
            return true;
        }, CancellationToken.None);
    }

    private static async Task RunAccountUiAsync(Func<Task> body)
    {
        await using var session = Avalonia.Headless.HeadlessUnitTestSession.StartNew(typeof(DatePickerAccessibilityTests));
        await session.Dispatch<bool>(async () => { await body(); return true; }, CancellationToken.None);
    }
}

public class RecordingServiceProxy : DispatchProxy
{
    private Func<MethodInfo, object?[]?, object?> _handler = null!;

    public static T Create<T>(Func<MethodInfo, object?[]?, object?> handler) where T : class
    {
        var service = DispatchProxy.Create<T, RecordingServiceProxy>();
        ((RecordingServiceProxy)(object)service)._handler = handler;
        return service;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        => _handler(targetMethod ?? throw new InvalidOperationException("Missing proxy method."), args);
}
