using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.UI.Tests;

public sealed class NavCustomizationLifetimeTests
{
    [Theory]
    [InlineData("cancel")]
    [InlineData("io")]
    public async Task CurrentSaveFailure_IsHandledWithoutFalseSuccess(string failure)
    {
        var saved = Completion();
        var preferences = Preferences(saved.Task, out var recording);
        using var provider = new ServiceCollection().BuildServiceProvider();
        var shell = new DashboardViewModel(provider, preferences);
        var dialog = new NavCustomizationViewModel(shell); // Direct construction remains legitimately active.
        var original = shell.GetCurrentSlotFeatureIds().ToArray();
        var saving = dialog.SaveCommand.ExecuteAsync(null);
        Fail(saved, failure);
        await saving;

        Assert.StartsWith("Unable to save or refresh", dialog.Status);
        Assert.False(dialog.IsSaving);
        Assert.Equal(0, recording.Reads);
        Assert.Equal(original, shell.GetCurrentSlotFeatureIds());
    }

    [Theory]
    [InlineData("success")]
    [InlineData("cancel")]
    [InlineData("io")]
    public async Task OldSave_AfterTabDepartureCannotOverwriteReturningCustomizationSession(string outcome)
    {
        var saved = Completion();
        var preferences = Preferences(saved.Task, out var recording);
        using var provider = new ServiceCollection().BuildServiceProvider();
        var shell = new DashboardViewModel(provider, preferences);
        shell.OpenFeature(FeatureIds.Customization);
        var dialog = Assert.IsType<NavCustomizationViewModel>(shell.ActiveTab);
        var original = shell.GetCurrentSlotFeatureIds().ToArray();
        var saving = dialog.SaveCommand.ExecuteAsync(null);

        shell.OpenFeature(FeatureIds.More);
        shell.OpenFeature(FeatureIds.Customization);
        Assert.Same(dialog, shell.ActiveTab);
        dialog.Slot1 = UiFeatureCatalog.Get(FeatureIds.Accounts);
        dialog.Status = "Current customization choices";
        if (outcome == "success") saved.SetResult();
        else Fail(saved, outcome);
        await saving;

        Assert.Same(dialog, shell.ActiveTab);
        Assert.Equal(FeatureIds.Customization, shell.SelectedFeatureId);
        Assert.Equal("Current customization choices", dialog.Status);
        Assert.Equal(FeatureIds.Accounts, dialog.Slot1!.FeatureId);
        Assert.False(dialog.IsSaving);
        Assert.Equal(0, recording.Reads);
        Assert.Equal(original, shell.GetCurrentSlotFeatureIds());
    }

    [Fact]
    public async Task ResetDraft_WhileSaveWaitsRetainsItsOwnStatusAndSelections()
    {
        var saved = Completion();
        var preferences = Preferences(saved.Task, out _);
        using var provider = new ServiceCollection().BuildServiceProvider();
        var shell = new DashboardViewModel(provider, preferences);
        var dialog = new NavCustomizationViewModel(shell);
        var saving = dialog.SaveCommand.ExecuteAsync(null);
        dialog.ResetDefaultsCommand.Execute(null); // Even unchanged defaults express a newer draft intent.
        saved.SetResult();
        await saving;

        Assert.Equal("Default layout restored. Save to apply.", dialog.Status);
        Assert.Equal(FeatureIds.Dashboard, dialog.Slot1!.FeatureId);
        Assert.False(dialog.IsSaving);
    }

    [Fact]
    public async Task DirectCurrentSave_PublishesSuccessOnlyAfterLayoutRefresh()
    {
        var preferences = Preferences(Task.CompletedTask, out var recording);
        using var provider = new ServiceCollection().BuildServiceProvider();
        var shell = new DashboardViewModel(provider, preferences);
        var dialog = new NavCustomizationViewModel(shell)
        {
            Slot1 = UiFeatureCatalog.Get(FeatureIds.Accounts),
            Slot2 = UiFeatureCatalog.Get(FeatureIds.Transactions),
            Slot3 = UiFeatureCatalog.Get(FeatureIds.Budgets),
            Slot4 = UiFeatureCatalog.Get(FeatureIds.Goals),
        };
        await dialog.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Bottom navigation updated locally.", dialog.Status);
        Assert.Equal(1, recording.Reads);
        Assert.Equal(recording.Requested, shell.GetCurrentSlotFeatureIds());
        Assert.False(dialog.IsSaving);
    }

    [Fact]
    public async Task CommittedSave_WithFailedRefreshDoesNotClaimVisibleSuccess()
    {
        var preferences = RecordingServiceProxy.Create<INavigationPreferenceService>((method, _) =>
            method.Name == nameof(INavigationPreferenceService.SaveLayoutAsync)
                ? Task.CompletedTask
                : Task.FromException<NavigationLayoutDto>(new IOException("Local layout refresh is unavailable.")));
        using var provider = new ServiceCollection().BuildServiceProvider();
        var shell = new DashboardViewModel(provider, preferences);
        var dialog = new NavCustomizationViewModel(shell);
        var original = shell.GetCurrentSlotFeatureIds().ToArray();
        await dialog.SaveCommand.ExecuteAsync(null);

        Assert.StartsWith("Unable to save or refresh", dialog.Status);
        Assert.Equal(original, shell.GetCurrentSlotFeatureIds());
        Assert.False(dialog.IsSaving);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task NavigationBusyCallback_ChecksOriginalVisitDraftAndSaveBeforePreferenceEntry(int callback)
    {
        var preferences = Preferences(Task.CompletedTask, out var recording);
        var provider = new ServiceCollection().BuildServiceProvider();
        var shell = new DashboardViewModel(provider, preferences);
        var dialog = new NavCustomizationViewModel(shell);
        var original = shell.GetCurrentSlotFeatureIds().ToArray();
        var armed = true;
        Task? command = null, departure = null, nextVisit = null, probe = null;
        Exception? observation = null;
        System.ComponentModel.PropertyChangedEventHandler handler = (_, args) =>
        {
            if (!armed || args.PropertyName != nameof(dialog.IsSaving) || !dialog.IsSaving) return;
            armed = false;
            if (callback == 0) throw new InvalidOperationException("original navigation busy publisher");
            if (callback == 1) dialog.ResetDefaultsCommand.Execute(null);
            if (callback == 2) dialog.Slot1 = UiFeatureCatalog.Get(FeatureIds.Income);
            if (callback == 3)
            {
                departure = dialog.OnNavigatedFromAsync();
                nextVisit = dialog.OnNavigatedToAsync();
            }
        };
        dialog.PropertyChanged += handler;
        try
        {
            command = dialog.SaveCommand.ExecuteAsync(null);
            await command.WaitAsync(TimeSpan.FromSeconds(2));
            if (nextVisit is not null) await nextVisit.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(armed);
            Assert.False(dialog.IsSaving);
            if (callback == 4)
            {
                Assert.Equal(1, recording.SaveCalls);
                Assert.Equal(original, recording.Requested);
                Assert.Equal("Bottom navigation updated locally.", dialog.Status);
            }
            else
            {
                Assert.Equal(0, recording.SaveCalls);
                Assert.Equal(0, recording.Reads);
                if (callback == 0) Assert.StartsWith("Unable to save bottom navigation", dialog.Status);
                dialog.PropertyChanged -= handler;
                probe = dialog.SaveCommand.ExecuteAsync(null);
                await probe.WaitAsync(TimeSpan.FromSeconds(2));
                Assert.Equal(1, recording.SaveCalls);
            }
        }
        catch (Exception error) { observation = error; }
        finally { dialog.PropertyChanged -= handler; }
        await SettleNavigationCallbackTestAsync(dialog, shell, provider, observation,
            recording.OriginalSaveTasks.Concat(new[] { command, departure, nextVisit, probe }).Concat(recording.OriginalReadTasks));
    }

    [Fact]
    public async Task NavigationCallback_NewerSaveOwnsEntryWhileOuterObsoleteSaveIsRefused()
    {
        var completion = Completion();
        var preferences = Preferences(completion.Task, out var recording);
        var provider = new ServiceCollection().BuildServiceProvider();
        var shell = new DashboardViewModel(provider, preferences);
        var dialog = new NavCustomizationViewModel(shell);
        var armed = true;
        Task? oldCommand = null, newCommand = null;
        Exception? observation = null;
        System.ComponentModel.PropertyChangedEventHandler handler = (_, args) =>
        {
            if (!armed || args.PropertyName != nameof(dialog.IsSaving) || !dialog.IsSaving) return;
            armed = false;
            dialog.ResetDefaultsCommand.Execute(null);
            dialog.Slot1 = UiFeatureCatalog.Get(FeatureIds.Income);
            newCommand = dialog.SaveCommand.ExecuteAsync(null);
        };
        dialog.PropertyChanged += handler;
        try
        {
            oldCommand = dialog.SaveCommand.ExecuteAsync(null);
            await oldCommand.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(armed);
            Assert.NotNull(newCommand);
            Assert.False(newCommand!.IsCompleted);
            Assert.Equal(1, recording.SaveCalls);
            Assert.Equal(FeatureIds.Income, recording.Requested[0]);
            Assert.True(dialog.IsSaving);
            Assert.Same(completion.Task, Assert.Single(recording.OriginalSaveTasks));
            completion.SetResult();
            await newCommand!.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(dialog.IsSaving);
            Assert.Equal(recording.Requested, shell.GetCurrentSlotFeatureIds());
        }
        catch (Exception error) { observation = error; }
        finally
        {
            dialog.PropertyChanged -= handler;
            completion.TrySetResult();
        }
        await SettleNavigationCallbackTestAsync(dialog, shell, provider, observation,
            recording.OriginalSaveTasks.Concat(new[] { oldCommand, newCommand }).Concat(recording.OriginalReadTasks));
    }

    [Fact]
    public async Task NavigationEnteredOldCompletion_CannotClearNewerSaveBusy()
    {
        var oldCompletion = Completion();
        var newCompletion = Completion();
        var gates = new Queue<Task>(new[] { oldCompletion.Task, newCompletion.Task });
        var recording = new Recording();
        var preferences = RecordingServiceProxy.Create<INavigationPreferenceService>((method, args) =>
        {
            if (method.Name == nameof(INavigationPreferenceService.SaveLayoutAsync))
            {
                recording.SaveCalls++;
                recording.Requested = ((IReadOnlyList<string>)args![0]!).ToArray();
                var original = gates.Dequeue();
                recording.OriginalSaveTasks.Add(original);
                return original;
            }
            Assert.Equal(nameof(INavigationPreferenceService.GetLayoutAsync), method.Name);
            recording.Reads++;
            var read = Task.FromResult(new NavigationLayoutDto(recording.Requested));
            recording.OriginalReadTasks.Add(read);
            return read;
        });
        var provider = new ServiceCollection().BuildServiceProvider();
        var shell = new DashboardViewModel(provider, preferences);
        var dialog = new NavCustomizationViewModel(shell);
        Task? oldCommand = null, newCommand = null;
        Exception? observation = null;
        try
        {
            oldCommand = dialog.SaveCommand.ExecuteAsync(null);
            Assert.Same(oldCompletion.Task, Assert.Single(recording.OriginalSaveTasks));
            dialog.Slot1 = UiFeatureCatalog.Get(FeatureIds.Income);
            newCommand = dialog.SaveCommand.ExecuteAsync(null);
            Assert.Equal(2, recording.SaveCalls);
            Assert.Same(newCompletion.Task, recording.OriginalSaveTasks[1]);
            oldCompletion.SetResult();
            await oldCommand.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(newCommand.IsCompleted);
            Assert.True(dialog.IsSaving);
            Assert.Equal(0, recording.Reads);
            newCompletion.SetResult();
            await newCommand.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(dialog.IsSaving);
            Assert.Equal("Bottom navigation updated locally.", dialog.Status);
            Assert.Equal(recording.Requested, shell.GetCurrentSlotFeatureIds());
        }
        catch (Exception error) { observation = error; }
        finally
        {
            oldCompletion.TrySetResult();
            newCompletion.TrySetResult();
        }
        await SettleNavigationCallbackTestAsync(dialog, shell, provider, observation,
            recording.OriginalSaveTasks.Concat(new[] { oldCommand, newCommand }).Concat(recording.OriginalReadTasks));
    }

    private static async Task SettleNavigationCallbackTestAsync(
        NavCustomizationViewModel dialog, DashboardViewModel shell, ServiceProvider provider,
        Exception? observation, IEnumerable<Task?> tasks)
    {
        var failures = new List<Exception>();
        if (observation is not null) failures.Add(observation);
        Task? dialogDeparture = null, shellDeparture = null;
        var departureFailures = new List<Exception>();
        try { dialogDeparture = dialog.OnNavigatedFromAsync(); }
        catch (Exception error) { departureFailures.Add(error); }
        try { shellDeparture = shell.OnNavigatedFromAsync(); }
        catch (Exception error) { departureFailures.Add(error); }
        foreach (var task in tasks.Concat(new[] { dialogDeparture, shellDeparture }).Where(task => task is not null).Distinct())
        {
            try { await task!; }
            catch (Exception error)
            {
                if (!failures.Any(prior => ReferenceEquals(prior, error))) failures.Add(error);
            }
        }
        failures.AddRange(departureFailures);
        try { provider.Dispose(); }
        catch (Exception error) { failures.Add(error); }
        if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Navigation observation and ordered original cleanup.", failures);
    }

    private static TaskCompletionSource Completion() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static void Fail(TaskCompletionSource saved, string failure)
        => saved.SetException(failure == "cancel"
            ? new OperationCanceledException("The queued profile changed.")
            : new IOException("Local layout storage is unavailable."));

    private static INavigationPreferenceService Preferences(Task completion, out Recording recording)
    {
        var state = new Recording();
        recording = state;
        return RecordingServiceProxy.Create<INavigationPreferenceService>((method, args) =>
        {
            if (method.Name == nameof(INavigationPreferenceService.SaveLayoutAsync))
            {
                state.Requested = ((IReadOnlyList<string>)args![0]!).ToArray();
                state.SaveCalls++;
                state.OriginalSaveTasks.Add(completion);
                return completion;
            }
            Assert.Equal(nameof(INavigationPreferenceService.GetLayoutAsync), method.Name);
            state.Reads++;
            var original = Task.FromResult(new NavigationLayoutDto(state.Requested));
            state.OriginalReadTasks.Add(original);
            return original;
        });
    }

    private sealed class Recording
    {
        public int SaveCalls { get; set; }
        public List<Task> OriginalSaveTasks { get; } = [];
        public List<Task> OriginalReadTasks { get; } = [];
        public int Reads { get; set; }
        public IReadOnlyList<string> Requested { get; set; } = [];
    }
}
