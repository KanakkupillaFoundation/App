using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class PlanItemViewModelTests
{
    [Fact]
    public void RequestAndCancelDelete_DoNotRunDestructiveCommand()
    {
        var deleteCalls = 0;
        var item = CreateItem(() => deleteCalls++);

        item.RequestDeleteCommand.Execute(null);

        Assert.True(item.IsDeleteConfirmationVisible);
        Assert.Equal(0, deleteCalls);

        item.CancelDeleteCommand.Execute(null);

        Assert.False(item.IsDeleteConfirmationVisible);
        Assert.Equal(0, deleteCalls);
    }

    [Fact]
    public async Task ConfirmDelete_RunsDestructiveCommandExactlyOnceAndClosesPrompt()
    {
        var deleteCalls = 0;
        var item = CreateItem(() => deleteCalls++);
        item.RequestDeleteCommand.Execute(null);

        await item.ConfirmDeleteCommand.ExecuteAsync(null);

        Assert.Equal(1, deleteCalls);
        Assert.False(item.IsDeleteConfirmationVisible);
    }

    [Fact]
    public async Task HeldSuccessfulDelete_DoesNotCloseNewerSameRowConfirmation()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var originalService = release.Task;
        PlanItemViewModel? entered = null;
        var calls = 0;
        var delete = new AsyncRelayCommand<PlanItemViewModel?>(row =>
        {
            entered = row;
            calls++;
            return originalService;
        });
        var item = CreateHeldItem(delete);
        item.RequestDeleteCommand.Execute(null);
        Task? confirm = null;
        Task? actualDelete = null;
        Exception? observation = null;
        try
        {
            confirm = item.ConfirmDeleteCommand.ExecuteAsync(null);
            actualDelete = delete.ExecutionTask;
            Assert.NotNull(actualDelete);
            Assert.False(confirm.IsCompleted);
            Assert.Same(item, entered);
            Assert.Equal(1, calls);
            item.CancelDeleteCommand.Execute(null);
            Assert.False(item.IsDeleteConfirmationVisible);
            item.RequestDeleteCommand.Execute(null);
            Assert.True(item.IsDeleteConfirmationVisible);

            release.TrySetResult();
            await confirm;
            Assert.True(item.IsDeleteConfirmationVisible);
            Assert.Same(item, entered);
            Assert.Equal(1, calls);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            release.TrySetResult();
            await OriginalUiTaskSettlement.JoinAsync(observation, [confirm, actualDelete, originalService]);
        }
    }

    [Fact]
    public async Task HeldFaultedDelete_PreservesNewerSameRowConfirmationAndOriginalFailure()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var originalService = release.Task;
        var originalFailure = new IOException("original held Plan delete");
        PlanItemViewModel? entered = null;
        var calls = 0;
        var delete = new AsyncRelayCommand<PlanItemViewModel?>(row =>
        {
            entered = row;
            calls++;
            return originalService;
        });
        var item = CreateHeldItem(delete);
        item.RequestDeleteCommand.Execute(null);
        Task? confirm = null;
        Task? actualDelete = null;
        Exception? observation = null;
        HashSet<Task> verifiedFailures = [];
        try
        {
            confirm = item.ConfirmDeleteCommand.ExecuteAsync(null);
            actualDelete = delete.ExecutionTask;
            Assert.NotNull(actualDelete);
            Assert.False(confirm.IsCompleted);
            Assert.Same(item, entered);
            item.CancelDeleteCommand.Execute(null);
            item.RequestDeleteCommand.Execute(null);
            Assert.True(item.IsDeleteConfirmationVisible);

            release.TrySetException(originalFailure);
            foreach (var task in new[] { confirm, actualDelete, originalService }.OfType<Task>().Distinct())
            {
                var failure = await Assert.ThrowsAsync<IOException>(() => task);
                Assert.Same(originalFailure, failure);
                verifiedFailures.Add(task); // Only after the exact original Task failure is verified.
            }
            Assert.True(item.IsDeleteConfirmationVisible);
            Assert.Same(item, entered);
            Assert.Equal(1, calls);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            release.TrySetResult();
            await OriginalUiTaskSettlement.JoinAsync(observation, [confirm, actualDelete, originalService], verifiedFailures);
        }
    }

    [Fact]
    public async Task HeldDelete_LeavesDistinctRowAndABAPromptsWithOriginalEnteredTarget()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var originalService = release.Task;
        PlanItemViewModel? entered = null;
        var aCalls = 0;
        var bCalls = 0;
        var deleteA = new AsyncRelayCommand<PlanItemViewModel?>(row =>
        {
            entered = row;
            aCalls++;
            return originalService;
        });
        var deleteB = new AsyncRelayCommand<PlanItemViewModel?>(_ =>
        {
            bCalls++;
            return Task.CompletedTask;
        });
        var a = CreateHeldItem(deleteA);
        var b = CreateHeldItem(deleteB);
        var originalId = a.Id;
        a.RequestDeleteCommand.Execute(null);
        Task? confirm = null;
        Task? actualDelete = null;
        Exception? observation = null;
        try
        {
            confirm = a.ConfirmDeleteCommand.ExecuteAsync(null);
            actualDelete = deleteA.ExecutionTask;
            Assert.NotNull(actualDelete);
            Assert.False(confirm.IsCompleted);
            Assert.Same(a, entered);
            a.CancelDeleteCommand.Execute(null);
            b.RequestDeleteCommand.Execute(null);
            a.RequestDeleteCommand.Execute(null);
            Assert.True(a.IsDeleteConfirmationVisible);
            Assert.True(b.IsDeleteConfirmationVisible);
            Assert.Equal(0, bCalls);

            release.TrySetResult();
            await confirm;
            Assert.True(a.IsDeleteConfirmationVisible);
            Assert.True(b.IsDeleteConfirmationVisible);
            Assert.Same(a, entered);
            Assert.Equal(originalId, entered!.Id);
            Assert.Equal(1, aCalls);
            Assert.Equal(0, bCalls);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            release.TrySetResult();
            await OriginalUiTaskSettlement.JoinAsync(observation, [confirm, actualDelete, originalService]);
        }
    }

    [Fact]
    public async Task CompletionPropertyChanging_ReentrantSameRowRequestSurvivesBackingCommit()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var originalService = release.Task;
        PlanItemViewModel? entered = null;
        var calls = 0;
        var delete = new AsyncRelayCommand<PlanItemViewModel?>(row =>
        {
            entered = row;
            calls++;
            return originalService;
        });
        var item = CreateHeldItem(delete);
        item.RequestDeleteCommand.Execute(null);
        var callbackCalls = 0;
        var armed = true;
        void Reopen(object? sender, System.ComponentModel.PropertyChangingEventArgs change)
        {
            if (!armed || change.PropertyName != nameof(PlanItemViewModel.IsDeleteConfirmationVisible)) return;
            armed = false;
            callbackCalls++;
            Assert.True(item.IsDeleteConfirmationVisible);
            item.RequestDeleteCommand.Execute(null); // Same-value true still creates a genuinely newer row intent.
            Assert.True(item.IsDeleteConfirmationVisible);
        }
        item.PropertyChanging += Reopen;
        Task? confirm = null;
        Task? actualDelete = null;
        Exception? observation = null;
        try
        {
            confirm = item.ConfirmDeleteCommand.ExecuteAsync(null);
            actualDelete = delete.ExecutionTask;
            Assert.NotNull(actualDelete);
            Assert.False(confirm.IsCompleted);
            Assert.Same(item, entered);
            release.TrySetResult();
            await confirm;
            Assert.Equal(1, callbackCalls);
            Assert.False(armed);
            Assert.True(item.IsDeleteConfirmationVisible);
            Assert.Same(item, entered);
            Assert.Equal(1, calls);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            release.TrySetResult();
            try { await OriginalUiTaskSettlement.JoinAsync(observation, [confirm, actualDelete, originalService]); }
            finally { item.PropertyChanging -= Reopen; }
        }
    }

    private static PlanItemViewModel CreateHeldItem(IAsyncRelayCommand<PlanItemViewModel?> delete)
    {
        var noOp = new AsyncRelayCommand<PlanItemViewModel?>(_ => Task.CompletedTask);
        return new PlanItemViewModel(Guid.NewGuid(), "Item", "Details", "INR 1", noOp, noOp, delete);
    }

    private static PlanItemViewModel CreateItem(Action onDelete)
    {
        var noOp = new AsyncRelayCommand<PlanItemViewModel?>(_ => Task.CompletedTask);
        var delete = new AsyncRelayCommand<PlanItemViewModel?>(_ =>
        {
            onDelete();
            return Task.CompletedTask;
        });
        return new PlanItemViewModel(
            Guid.NewGuid(),
            "Item",
            "Details",
            "INR 1",
            noOp,
            noOp,
            delete);
    }
}
