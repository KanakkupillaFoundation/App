using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.ExceptionServices;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Threading;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Controls;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Views;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class AccountWorkspaceDetailPublicationTests
{
    [Theory]
    [InlineData("clear")]
    [InlineData("configure")]
    [InlineData("request")]
    public Task AccountNameChanging_RetiresTheOriginalBackingBeforeTheOldDtoCanCommit(string action)
        => RunAsync(async scene =>
        {
            await scene.LoadAsync();
            var old = scene.Vm.Presentation;
            scene.Workspace.Name = "Unpublished old DTO";
            var entered = false;
            scene.Vm.PropertyChanging += (_, args) =>
            {
                if (entered || args.PropertyName != nameof(scene.Vm.AccountName)) return;
                entered = true;
                if (action == "clear") scene.Keep(scene.Vm.ClearForDepartureAsync());
                else
                {
                    scene.Workspace.Name = "Replacement";
                    scene.Keep(action == "configure"
                        ? scene.Vm.ConfigureAndLoadAsync(scene.SecondId)
                        : scene.Vm.LoadAsync());
                }
            };

            await scene.Keep(scene.Vm.LoadAsync());
            await scene.JoinAsync();

            Assert.True(entered);
            Assert.DoesNotContain("Unpublished", scene.Vm.AccountName);
            if (action == "clear") scene.AssertSafe();
            else
            {
                Assert.Equal("Replacement", scene.Vm.AccountName);
                Assert.Equal(action == "configure" ? scene.SecondId : scene.FirstId, scene.Vm.AccountId);
                scene.AssertBound();
            }
            Assert.NotSame(old, scene.Vm.Presentation);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TwoResetListeners_ObserveTheCurrentBoundCollectionsAfterReentrantDeparture(bool configure)
        => RunAsync(async scene =>
        {
            await scene.LoadAsync();
            var oldTrend = scene.Vm.TrendBalances;
            var oldActivity = scene.Vm.RecentActivity;
            var events = new List<string>();
            ((INotifyCollectionChanged)oldTrend).CollectionChanged += (_, args) =>
            {
                Assert.Equal(NotifyCollectionChangedAction.Reset, args.Action);
                events.Add("first");
                scene.Keep(configure ? scene.Vm.ConfigureAndLoadAsync(scene.SecondId) : scene.Vm.ClearForDepartureAsync());
            };
            ((INotifyCollectionChanged)oldTrend).CollectionChanged += (_, _) =>
            {
                events.Add("second");
                Assert.NotSame(oldTrend, scene.Vm.TrendBalances);
                Assert.NotSame(oldActivity, scene.Vm.RecentActivity);
                scene.AssertBound();
                Assert.DoesNotContain("Unpublished", scene.Vm.AccountName);
            };
            scene.Workspace.Name = "Updated";

            await scene.Keep(scene.Vm.LoadAsync());
            await scene.JoinAsync();

            Assert.Equal(["first", "second"], events);
            Assert.Empty(oldTrend);
            Assert.Empty(oldActivity);
            if (!configure) scene.AssertSafe();
            else Assert.Equal(scene.SecondId, scene.Vm.AccountId);
        });

    [Theory]
    [InlineData("range")]
    [InlineData("minimumOn")]
    [InlineData("minimumText")]
    [InlineData("maximumOn")]
    [InlineData("maximumText")]
    public Task RealTwoWayInputRoute_CannotCommitIntoAReplacementAccount(string input)
        => RunAsync(async scene =>
        {
            await scene.LoadAsync();
            var old = scene.Vm.Presentation;
            var entered = false;
            var property = input switch
            {
                "range" => nameof(scene.Vm.SelectedRangeChoice),
                "minimumOn" => nameof(scene.Vm.MinimumThresholdEnabled),
                "minimumText" => nameof(scene.Vm.MinimumThresholdText),
                "maximumOn" => nameof(scene.Vm.MaximumThresholdEnabled),
                _ => nameof(scene.Vm.MaximumThresholdText),
            };
            scene.Vm.PropertyChanging += (_, args) =>
            {
                if (entered || args.PropertyName != property) return;
                entered = true;
                scene.Keep(scene.Vm.ConfigureAndLoadAsync(scene.SecondId));
            };

            scene.ChangeControl(input);
            await scene.JoinAsync();

            Assert.True(entered);
            Assert.Equal(scene.SecondId, scene.Vm.AccountId);
            Assert.Equal("", scene.Vm.MinimumThresholdText);
            Assert.Equal("", scene.Vm.MaximumThresholdText);
            Assert.False(scene.Vm.MinimumThresholdEnabled);
            Assert.False(scene.Vm.MaximumThresholdEnabled);
            Assert.Same(scene.Vm.RangeChoices[1], scene.Vm.SelectedRangeChoice);
            scene.AssertBound();
            // A retained actual source root is also a refused old input receiver.
            old.MinimumThresholdText = "stale";
            old.SelectedRangeChoice = scene.Vm.RangeChoices[0];
            Assert.Equal("", scene.Vm.MinimumThresholdText);
            Assert.All(scene.Workspace.Reads.Skip(1), read => Assert.Equal(scene.SecondId, read.Id));
        });

    [Fact]
    public Task NormalBoundInputsAndStatusCommits_ReachTheOriginalFinancialWriteAndReload()
        => RunAsync(async scene =>
        {
            await scene.LoadAsync();
            scene.Control<ToggleSwitch>("MinimumThresholdToggle").SetCurrentValue(ToggleButton.IsCheckedProperty, true);
            scene.Control<TextBox>("MinimumThresholdInput").SetCurrentValue(TextBox.TextProperty, "250.50");
            scene.Control<ToggleSwitch>("MaximumThresholdToggle").SetCurrentValue(ToggleButton.IsCheckedProperty, true);
            scene.Control<TextBox>("MaximumThresholdInput").SetCurrentValue(TextBox.TextProperty, "2000");
            var command = scene.Vm.Presentation.SaveThresholdsCommand;

            await scene.Keep(command.ExecuteAsync(null));

            var saved = Assert.Single(scene.Workspace.Writes);
            Assert.Equal(scene.FirstId, saved.Id);
            Assert.Equal(250.50m, saved.Minimum);
            Assert.Equal(2000m, saved.Maximum);
            Assert.Contains("saved", scene.Vm.ThresholdStatusText);
            Assert.False(scene.Vm.IsLoading);
            Assert.Equal(2, scene.Workspace.Reads.Count);
            scene.AssertBound();
        });

    [Fact]
    public Task AThresholdChangedDuringStatusChanging_RefusesTheCapturedWrite()
        => RunAsync(async scene =>
        {
            await scene.LoadAsync();
            scene.Vm.MinimumThresholdEnabled = true;
            scene.Vm.MinimumThresholdText = "invalid";
            await scene.Keep(scene.Vm.SaveThresholdsCommand.ExecuteAsync(null));
            scene.Vm.MinimumThresholdText = "250";
            var entered = false;
            scene.Vm.PropertyChanging += (_, args) =>
            {
                if (entered || args.PropertyName != nameof(scene.Vm.ThresholdStatusText)) return;
                entered = true;
                scene.Vm.MinimumThresholdText = "375";
            };

            await scene.Keep(scene.Vm.Presentation.SaveThresholdsCommand.ExecuteAsync(null));

            Assert.True(entered);
            Assert.Empty(scene.Workspace.Writes);
            Assert.Equal("375", scene.Vm.MinimumThresholdText);
            scene.AssertBound();
        });

    [Fact]
    public Task DetachedCommandInput_CannotWriteAfterItsStatusCallbackChangesTheBinding()
        => RunAsync(async scene =>
        {
            await scene.LoadAsync();
            scene.Vm.MinimumThresholdEnabled = true;
            scene.Vm.MinimumThresholdText = "invalid";
            await scene.Keep(scene.Vm.SaveThresholdsCommand.ExecuteAsync(null));
            scene.Vm.MinimumThresholdText = "100";
            var original = scene.Vm.Presentation.SaveThresholdsCommand;
            var entered = false;
            scene.Vm.PropertyChanging += (_, args) =>
            {
                if (entered || args.PropertyName != nameof(scene.Vm.ThresholdStatusText)) return;
                entered = true;
                scene.View.DataContext = null;
            };

            await scene.Keep(original.ExecuteAsync(null));

            Assert.True(entered);
            Assert.Empty(scene.Workspace.Writes);
            Assert.Null(scene.Inner.DataContext);
            Assert.Null(scene.Chart.Values);
            Assert.Null(scene.Activity.ItemsSource);
        });

    [Fact]
    public Task PreferredFxRefresh_PreservesExactDraftRangeAndNativeCollectionReferences()
        => RunAsync(async scene =>
        {
            await scene.LoadAsync();
            scene.Vm.MinimumThresholdEnabled = true;
            scene.Vm.MinimumThresholdText = "0012.5000";
            scene.Vm.MaximumThresholdText = "unfinished .";
            var range = scene.Vm.SelectedRangeChoice;
            var trend = scene.Vm.TrendBalances;
            var activity = scene.Vm.RecentActivity;
            var native = scene.Vm.CurrentBalanceText;
            scene.Workspace.Preferred = 999m;

            scene.Rates.PublishRatesChanged();
            await Dispatcher.UIThread.InvokeAsync(() => { });

            Assert.Contains("999", scene.Vm.PreferredBalanceText);
            Assert.Equal("0012.5000", scene.Vm.MinimumThresholdText);
            Assert.Equal("unfinished .", scene.Vm.MaximumThresholdText);
            Assert.Same(range, scene.Vm.SelectedRangeChoice);
            Assert.Same(trend, scene.Vm.TrendBalances);
            Assert.Same(activity, scene.Vm.RecentActivity);
            Assert.Same(trend, scene.Chart.Values);
            Assert.Same(activity, scene.Activity.ItemsSource);
            Assert.Equal(native, scene.Vm.CurrentBalanceText);
            Assert.Empty(scene.Workspace.Writes);
            Assert.Empty(scene.Workspace.Restores);
            scene.AssertBound();
        });

    [Theory]
    [InlineData("success")]
    [InlineData("fault")]
    [InlineData("cancel")]
    public Task AReturnedOldRead_IsJoinedAfterAccountAbaWithoutRepublishing(string outcome)
        => RunAsync(async scene =>
        {
            await scene.LoadAsync();
            var held = scene.HoldRead();
            var original = scene.Keep(scene.Vm.LoadAsync());
            var middle = scene.Keep(scene.Vm.ConfigureAndLoadAsync(scene.SecondId));
            var latest = scene.Keep(scene.Vm.ConfigureAndLoadAsync(scene.FirstId));
            var departure = scene.Keep(scene.Vm.ClearForDepartureAsync());
            Assert.False(departure.IsCompleted);
            var error = new InvalidOperationException("original read failure");
            if (outcome == "success") held.TrySetResult(scene.Workspace.Dto(scene.FirstId, "Late A"));
            else if (outcome == "fault") held.TrySetException(error);
            else held.TrySetCanceled();
            await scene.ObserveAsync(original, allowExpected: true);
            await scene.ObserveAsync(middle, allowExpected: true);
            await scene.ObserveAsync(latest, allowExpected: true);
            await scene.ObserveAsync(departure, allowExpected: true);

            scene.AssertSafe();
            Assert.DoesNotContain("Late", scene.Vm.AccountName);
            Assert.True(original.IsCompletedSuccessfully); // Original service errors remain handled by that stale visit.
        });

    [Fact]
    public Task RangeAbaAndAnotherRequest_RejectTheHeldOriginalEvenWhenTheSameChoiceReturns()
        => RunAsync(async scene =>
        {
            await scene.LoadAsync();
            var held = scene.HoldRead();
            var original = scene.Keep(scene.Vm.LoadAsync());
            var choice = scene.Vm.SelectedRangeChoice;
            scene.Control<ComboBox>("AccountRange").SetCurrentValue(SelectingItemsControl.SelectedItemProperty, scene.Vm.RangeChoices[2]);
            scene.Control<ComboBox>("AccountRange").SetCurrentValue(SelectingItemsControl.SelectedItemProperty, choice);
            scene.Workspace.Name = "Latest request";
            var latest = scene.Keep(scene.Vm.LoadAsync());

            held.TrySetResult(scene.Workspace.Dto(scene.FirstId, "Held original"));
            await original;
            await latest;

            Assert.Same(choice, scene.Vm.SelectedRangeChoice);
            Assert.Equal("Latest request", scene.Vm.AccountName);
            Assert.Equal(AccountTrendRange.NinetyDays, scene.Workspace.Reads.Last().Range);
            scene.AssertBound();
        });

    [Fact]
    public Task BoundFacades_ShareTheSameOriginalBusyFamilyAndActualTaskAcrossFxCopies()
        => RunAsync(async scene =>
        {
            await scene.LoadAsync();
            var held = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            scene.ReleaseOnFinish(() => held.TrySetResult(true));
            scene.Workspace.Save = (_, _, _) => held.Task;
            var originalRoot = scene.Vm.Presentation;
            var original = scene.Keep(originalRoot.SaveThresholdsCommand.ExecuteAsync(null));
            Assert.Same(original, scene.Vm.SaveThresholdsCommand.ExecutionTask);
            Assert.True(scene.Vm.SaveThresholdsCommand.IsRunning);
            scene.Workspace.Preferred = 555m;
            scene.Rates.PublishRatesChanged();
            Assert.NotSame(originalRoot, scene.Vm.Presentation);
            Assert.False(originalRoot.SaveThresholdsCommand.CanExecute(null));
            Assert.False(scene.Vm.Presentation.SaveThresholdsCommand.CanExecute(null));
            var departure = scene.Keep(scene.Vm.ClearForDepartureAsync());
            Assert.False(departure.IsCompleted);

            held.TrySetResult(true);
            await original;
            await departure;

            Assert.Single(scene.Workspace.Writes);
            Assert.False(scene.Vm.SaveThresholdsCommand.IsRunning);
            scene.AssertSafe();
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TerminalDepartureNotification_ReentrantClearRetainsTheLaterCallbackFailure(bool configure)
        => RunAsync(async scene =>
        {
            await scene.LoadAsync();
            var failure = new InvalidOperationException("notification B");
            Task? inner = null;
            var entered = false;
            scene.Vm.PropertyChanged += (_, args) =>
            {
                if (entered || args.PropertyName != nameof(scene.Vm.AccountName)) return;
                entered = true;
                inner = scene.Keep(scene.Vm.ClearForDepartureAsync());
                Assert.False(inner.IsCompleted);
                scene.Expect(failure);
                throw failure;
            };

            var outer = scene.Keep(configure ? scene.Vm.ConfigureAndLoadAsync(scene.SecondId) : scene.Vm.ClearForDepartureAsync());
            await scene.ObserveAsync(outer, allowExpected: true);
            Assert.NotNull(inner);
            await scene.ObserveAsync(inner!, allowExpected: true);
            Assert.Contains(failure, scene.ObservedLeaves);
            if (!configure) Assert.Same(inner, outer);
            scene.AssertSafe();
        });

    [Fact]
    public Task ReentrantConfigure_AttachesTheOriginalRetirementBeforeTheNextVisitCanDepart()
        => RunAsync(async scene =>
        {
            await scene.LoadAsync();
            var held = scene.HoldRead();
            var original = scene.Keep(scene.Vm.LoadAsync());
            Task? replacement = null;
            var entered = false;
            scene.Vm.PropertyChanged += (_, args) =>
            {
                if (entered || args.PropertyName != nameof(scene.Vm.AccountName)) return;
                entered = true;
                replacement = scene.Keep(scene.Vm.ConfigureAndLoadAsync(scene.FirstId));
            };
            _ = scene.Keep(scene.Vm.ConfigureAndLoadAsync(scene.SecondId));
            var departure = scene.Keep(scene.Vm.ClearForDepartureAsync());
            Assert.True(entered);
            Assert.NotNull(replacement);
            Assert.False(departure.IsCompleted);

            held.TrySetResult(scene.Workspace.Dto(scene.FirstId, "Old original"));
            await scene.ObserveAsync(original, allowExpected: true);
            await scene.ObserveAsync(departure, allowExpected: true);

            scene.AssertSafe();
            Assert.DoesNotContain("Old original", scene.Vm.AccountName);
        });

    [Theory]
    [InlineData("save")]
    [InlineData("restore")]
    public Task BoundCommand_TerminalTaskAndThrowingToolkitTailStayInTheOriginalDeparture(string action)
        => RunAsync(async scene =>
        {
            await scene.LoadAsync();
            var failure = new InvalidOperationException("Toolkit tail B");
            Task? departure = null;
            var shared = action == "save" ? scene.Vm.SaveThresholdsCommand : scene.Vm.RestoreCommand;
            var command = action == "save" ? scene.Vm.Presentation.SaveThresholdsCommand : scene.Vm.Presentation.RestoreCommand;
            var entered = false;
            shared.CanExecuteChanged += (_, _) =>
            {
                if (entered) return;
                entered = true;
                departure = scene.Keep(scene.Vm.ClearForDepartureAsync());
                Assert.False(departure.IsCompleted);
                scene.Expect(failure);
                throw failure;
            };

            var returned = Record.Exception(() => { _ = scene.Keep(command.ExecuteAsync(null)); });
            Assert.Same(failure, returned);
            Assert.True(entered);
            Assert.NotNull(shared.ExecutionTask);
            _ = scene.Keep(shared.ExecutionTask!);
            await scene.ObserveAsync(departure!, allowExpected: true);

            Assert.Contains(failure, scene.ObservedLeaves);
            Assert.Equal(action == "save" ? 1 : 0, scene.Workspace.Writes.Count);
            Assert.Equal(action == "restore" ? 1 : 0, scene.Workspace.Restores.Count);
            scene.AssertSafe();
        });

    [Theory]
    [InlineData("root")]
    [InlineData("trend")]
    [InlineData("activity")]
    public Task NativeSetterFailure_RetiresSafeAndRefusesReplacementOverUnreturnedSlots(string slot)
        => RunAsync(async scene =>
        {
            await scene.LoadAsync();
            var failure = new InvalidOperationException("original native setter B");
            var original = scene.Vm.Presentation;
            var shouldThrow = true;
            EventHandler<Avalonia.AvaloniaPropertyChangedEventArgs> handler = (_, args) =>
            {
                var target = slot switch { "root" => (object)scene.Inner, "trend" => scene.Chart, _ => scene.Activity };
                var property = slot switch { "root" => "DataContext", "trend" => "Values", _ => "ItemsSource" };
                if (ReferenceEquals(args.Sender, target) && args.Property.Name == property && shouldThrow)
                { scene.Expect(failure); throw failure; }
            };
            if (slot == "root") scene.Inner.PropertyChanged += handler;
            else if (slot == "trend") scene.Chart.PropertyChanged += handler;
            else scene.Activity.PropertyChanged += handler;
            try
            {
                scene.Workspace.Name = "Must not survive";
                await scene.ObserveAsync(scene.Keep(scene.Vm.LoadAsync()), allowExpected: true);
                Assert.Contains(failure, scene.ObservedLeaves);
                Assert.Equal(Guid.Empty, scene.Vm.AccountId);
                Assert.Empty(scene.Vm.TrendBalances);
                Assert.Empty(scene.Vm.RecentActivity);
                Assert.False(original.SaveThresholdsCommand.CanExecute(null));
                var reads = scene.Workspace.Reads.Count;
                await scene.Keep(scene.Vm.ConfigureAndLoadAsync(scene.SecondId));
                Assert.Equal(reads, scene.Workspace.Reads.Count);
            }
            finally
            {
                shouldThrow = false;
                if (slot == "root") scene.Inner.PropertyChanged -= handler;
                else if (slot == "trend") scene.Chart.PropertyChanged -= handler;
                else scene.Activity.PropertyChanged -= handler;
                // A genuine later binding turn retries retained exact native cleanup slots.
                scene.View.DataContext = null;
                Assert.Null(scene.Inner.DataContext);
                Assert.Null(scene.Chart.Values);
                Assert.Null(scene.Activity.ItemsSource);
            }
        });

    [Theory]
    [InlineData("load", false)]
    [InlineData("save", false)]
    [InlineData("restore", false)]
    [InlineData("load", true)]
    [InlineData("save", true)]
    [InlineData("restore", true)]
    public Task ThrowingVirtualMessage_KeepsServiceFirstAndSafeBackingBeforeFailureCleanup(string action, bool reenter)
        => RunAsync(async scene =>
        {
            await scene.LoadAsync();
            var getter = new InvalidOperationException("virtual Message B");
            var service = new ThrowingMessageException(() =>
            {
                if (reenter) scene.Keep(scene.Vm.ClearForDepartureAsync());
                throw getter;
            });
            scene.Expect(service); scene.Expect(getter);
            if (action == "load") scene.Workspace.Read = (_, _, _) => Task.FromException<AccountWorkspaceDetailDto?>(service);
            else if (action == "save") scene.Workspace.Save = (_, _, _) => Task.FromException(service);
            else scene.Workspace.Restore = _ => Task.FromException(service);

            var task = scene.Keep(action switch
            {
                "load" => scene.Vm.LoadAsync(),
                "save" => scene.Vm.Presentation.SaveThresholdsCommand.ExecuteAsync(null),
                _ => scene.Vm.Presentation.RestoreCommand.ExecuteAsync(null),
            });
            var error = await Record.ExceptionAsync(() => task);
            Assert.NotNull(error);
            var leaves = Scene.Leaves(error!).ToArray();
            Assert.Same(service, leaves[0]);
            Assert.Contains(getter, leaves);
            scene.AcceptObserved(error!);
            scene.AssertSafe();
        });

    [Theory]
    [InlineData("load")]
    [InlineData("save")]
    [InlineData("restore")]
    public Task OrdinaryServiceMessage_RemainsHandledAndCurrent(string action)
        => RunAsync(async scene =>
        {
            await scene.LoadAsync();
            var failure = new InvalidOperationException("expected local service status");
            if (action == "load") scene.Workspace.Read = (_, _, _) => Task.FromException<AccountWorkspaceDetailDto?>(failure);
            else if (action == "save") scene.Workspace.Save = (_, _, _) => Task.FromException(failure);
            else scene.Workspace.Restore = _ => Task.FromException(failure);

            await scene.Keep(action switch
            {
                "load" => scene.Vm.LoadAsync(),
                "save" => scene.Vm.SaveThresholdsCommand.ExecuteAsync(null),
                _ => scene.Vm.RestoreCommand.ExecuteAsync(null),
            });

            Assert.Equal(scene.FirstId, scene.Vm.AccountId);
            Assert.Equal(failure.Message, action == "load" ? scene.Vm.ActivityStatusText : scene.Vm.ThresholdStatusText);
            Assert.False(scene.Vm.IsLoading);
            scene.AssertBound();
        });

    [Theory]
    [InlineData("busy")]
    [InlineData("preferredFX")]
    [InlineData("load-error-status")]
    [InlineData("successful-mutation-status")]
    public Task DetailPublicationBoundaries_RetireCurrentBoundStateBeforeTheOriginalCommit(string boundary)
        => RunAsync(async scene =>
        {
            await scene.LoadAsync();
            var originalRoot = scene.Vm.Presentation;
            var readsBefore = scene.Workspace.Reads.Count;
            var property = boundary switch
            {
                "busy" => nameof(scene.Vm.IsLoading),
                "preferredFX" => nameof(scene.Vm.PreferredBalanceText),
                "load-error-status" => nameof(scene.Vm.ActivityStatusText),
                _ => nameof(scene.Vm.ThresholdStatusText),
            };
            Task? departure = null;
            var entered = false;
            void AssertCurrentSafe()
            {
                scene.AssertSafe();
                Assert.False(scene.Vm.IsLoading);
                Assert.False(scene.Vm.HasPreferredBalanceText);
                Assert.Equal("", scene.Vm.PreferredBalanceText);
                Assert.Equal("", scene.Vm.ExchangeRateProvenanceText);
                Assert.Equal("", scene.Vm.ActivityStatusText);
                Assert.Equal("", scene.Vm.ThresholdStatusText);
                Assert.Equal("", scene.Vm.MinimumThresholdText);
                Assert.Equal("", scene.Vm.MaximumThresholdText);
            }
            scene.Vm.PropertyChanging += (_, args) =>
            {
                if (entered || args.PropertyName != property) return;
                entered = true;
                if (boundary == "successful-mutation-status")
                {
                    var write = Assert.Single(scene.Workspace.Writes);
                    Assert.Equal(scene.FirstId, write.Id); // This actual write already entered.
                }
                departure = scene.Keep(scene.Vm.ClearForDepartureAsync());
                Assert.False(departure.IsCompleted); // Original producer/wrapper must still return.
                AssertCurrentSafe();
            };

            Task original;
            if (boundary == "preferredFX")
            {
                var read = scene.HoldRead();
                _ = scene.Keep(read.Task);
                scene.Workspace.Preferred = 999m;
                scene.Rates.PublishRatesChanged();
                Assert.False(read.Task.IsCompleted);
                // Observe the SAME wrapper Task already retained by the actual original Work.
                // No producer is invoked through reflection and no substitute Task is created.
                const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var work = typeof(AccountWorkspaceDetailViewModel).GetField("_work", fields)!.GetValue(scene.Vm)!;
                var operations = (System.Collections.IEnumerable)work.GetType().GetField("_operations", fields)!.GetValue(work)!;
                original = scene.Keep(Assert.Single(operations.Cast<object>()
                    .Select(operation => operation.GetType().GetField("Actual", fields)!.GetValue(operation))
                    .OfType<Task>(), task => !task.IsCompleted));
                Assert.NotSame(read.Task, original); // Complete handled FX wrapper, not only its IO child.
                read.TrySetResult(scene.Workspace.Dto(scene.FirstId, "Preferred refresh"));
            }
            else
            {
                if (boundary == "load-error-status")
                    scene.Workspace.Read = (_, _, _) => Task.FromException<AccountWorkspaceDetailDto?>(
                        new InvalidOperationException("original service status must not republish"));
                original = scene.Keep(boundary == "successful-mutation-status"
                    ? scene.Vm.Presentation.SaveThresholdsCommand.ExecuteAsync(null)
                    : scene.Vm.LoadAsync());
            }

            await original;
            Assert.True(entered);
            Assert.NotNull(departure);
            await departure!;
            AssertCurrentSafe();
            var expectedReads = readsBefore + (boundary is "preferredFX" or "load-error-status" ? 1 : 0);
            Assert.Equal(expectedReads, scene.Workspace.Reads.Count);
            Assert.Equal(boundary == "successful-mutation-status" ? 1 : 0, scene.Workspace.Writes.Count);
            Assert.Empty(scene.Workspace.Restores);
            Assert.All(scene.Workspace.Reads, read => Assert.Equal(scene.FirstId, read.Id));
            Assert.All(scene.Workspace.Writes, write => Assert.Equal(scene.FirstId, write.Id));

            // Neither the retired UI inputs nor an old rate notification may enter new work.
            await scene.Keep(originalRoot.SaveThresholdsCommand.ExecuteAsync(null));
            await scene.Keep(originalRoot.RestoreCommand.ExecuteAsync(null));
            await scene.Keep(scene.Vm.LoadAsync());
            scene.Rates.PublishRatesChanged();
            Assert.Equal(expectedReads, scene.Workspace.Reads.Count);
            Assert.Equal(boundary == "successful-mutation-status" ? 1 : 0, scene.Workspace.Writes.Count);
            Assert.Empty(scene.Workspace.Restores);
            AssertCurrentSafe();
        });

    private static async Task RunAsync(Func<Scene, Task> body)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(DatePickerAccessibilityTests));
        await session.Dispatch<bool>(async () =>
        {
            var scene = new Scene();
            Exception? first = null;
            var cleanup = new List<Exception>();
            try { await body(scene); }
            catch (Exception failure) { first = failure; }
            finally
            {
                try { await scene.FinishAsync(); } catch (Exception failure) { cleanup.Add(failure); }
            }
            if (first is not null)
            {
                if (cleanup.Count != 0) throw new AggregateException(new[] { first }.Concat(cleanup));
                ExceptionDispatchInfo.Capture(first).Throw();
            }
            if (cleanup.Count == 1) ExceptionDispatchInfo.Capture(cleanup[0]).Throw();
            if (cleanup.Count > 1) throw new AggregateException(cleanup);
            return true;
        }, CancellationToken.None);
    }

    private sealed class Scene
    {
        public Guid FirstId { get; } = Guid.NewGuid();
        public Guid SecondId { get; } = Guid.NewGuid();
        public Workspace Workspace { get; } = new();
        public RecordingLiveRateSession Rates { get; } = new();
        public AccountWorkspaceDetailViewModel Vm { get; }
        public AccountWorkspaceDetailView View { get; }
        public Window Window { get; }
        public StackPanel Inner => Control<StackPanel>("AccountPresentationRoot");
        public BalanceTrendChart Chart => Control<BalanceTrendChart>("AccountTrend");
        public ItemsControl Activity => Control<ItemsControl>("AccountActivity");
        private readonly List<Task> _tasks = [];
        private readonly List<TaskCompletionSource<AccountWorkspaceDetailDto?>> _held = [];
        private readonly List<Action> _releases = [];
        private readonly HashSet<Exception> _expected = new(ReferenceEqualityComparer.Instance);
        public List<Exception> ObservedLeaves { get; } = [];

        public Scene()
        {
            Vm = new(Workspace, new LiveRateNavigation(), Rates);
            View = new() { DataContext = Vm };
            Window = new() { Content = View, Width = 900, Height = 1000 };
            Window.Show();
            Window.UpdateLayout();
        }
        public T Control<T>(string name) where T : Control => View.FindControl<T>(name)!;
        public Task LoadAsync() => Keep(Vm.ConfigureAndLoadAsync(FirstId));
        public Task Keep(Task original) { if (!_tasks.Contains(original)) _tasks.Add(original); return original; }
        public void Expect(Exception failure) => _expected.Add(failure);
        public void ReleaseOnFinish(Action release) => _releases.Add(release);
        public void AcceptObserved(Exception failure)
        {
            foreach (var leaf in Leaves(failure)) { _expected.Add(leaf); ObservedLeaves.Add(leaf); }
        }
        public async Task ObserveAsync(Task task, bool allowExpected)
        {
            try { await task; }
            catch (Exception failure)
            {
                if (!allowExpected || Leaves(failure).Any(leaf => !_expected.Contains(leaf))) throw;
                ObservedLeaves.AddRange(Leaves(failure));
            }
        }
        public async Task JoinAsync()
        {
            for (var i = 0; i < _tasks.Count; ++i) await _tasks[i];
        }
        public TaskCompletionSource<AccountWorkspaceDetailDto?> HoldRead()
        {
            var held = new TaskCompletionSource<AccountWorkspaceDetailDto?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _held.Add(held);
            var first = true;
            Workspace.Read = (id, range, _) =>
            {
                if (first) { first = false; return held.Task; }
                return Task.FromResult<AccountWorkspaceDetailDto?>(Workspace.Dto(id, Workspace.Name, range));
            };
            return held;
        }
        public void ChangeControl(string input)
        {
            switch (input)
            {
                case "range": Control<ComboBox>("AccountRange").SetCurrentValue(SelectingItemsControl.SelectedItemProperty, Vm.RangeChoices[0]); break;
                case "minimumOn": Control<ToggleSwitch>("MinimumThresholdToggle").SetCurrentValue(ToggleButton.IsCheckedProperty, true); break;
                case "minimumText": Control<TextBox>("MinimumThresholdInput").SetCurrentValue(TextBox.TextProperty, "stale input"); break;
                case "maximumOn": Control<ToggleSwitch>("MaximumThresholdToggle").SetCurrentValue(ToggleButton.IsCheckedProperty, true); break;
                default: Control<TextBox>("MaximumThresholdInput").SetCurrentValue(TextBox.TextProperty, "stale input"); break;
            }
        }
        public void AssertBound()
        {
            Assert.Same(Vm.Presentation, Inner.DataContext);
            Assert.Same(Vm.TrendBalances, Chart.Values);
            Assert.Same(Vm.RecentActivity, Activity.ItemsSource);
        }
        public void AssertSafe()
        {
            Assert.Equal(Guid.Empty, Vm.AccountId);
            Assert.Equal("Account", Vm.AccountName);
            Assert.Empty(Vm.TrendBalances);
            Assert.Empty(Vm.RecentActivity);
            Assert.Equal("", Vm.CurrentBalanceText);
            AssertBound();
        }
        public async Task FinishAsync()
        {
            var failures = new List<Exception>();
            foreach (var held in _held) held.TrySetResult(Workspace.Dto(FirstId, "released original"));
            foreach (var release in _releases)
                try { release(); } catch (Exception failure) { failures.Add(failure); }
            try { Window.Close(); } catch (Exception failure) { failures.Add(failure); }
            try { _ = Keep(Vm.ClearForDepartureAsync()); } catch (Exception failure) { failures.Add(failure); }
            // Reentrant calls may add an original Task; enumerate by index until all returned.
            for (var i = 0; i < _tasks.Count; ++i)
                try { await _tasks[i]; }
                catch (Exception failure) { if (Leaves(failure).Any(leaf => !_expected.Contains(leaf))) failures.Add(failure); }
            if (failures.Count == 1) ExceptionDispatchInfo.Capture(failures[0]).Throw();
            if (failures.Count > 1) throw new AggregateException(failures);
        }
        public static IEnumerable<Exception> Leaves(Exception failure)
            => failure is AggregateException aggregate ? aggregate.InnerExceptions.SelectMany(Leaves) : [failure];
    }

    private sealed class Workspace : IAccountWorkspaceService
    {
        public string Name { get; set; } = "Main account";
        public decimal Preferred { get; set; } = 100m;
        public List<(Guid Id, AccountTrendRange Range)> Reads { get; } = [];
        public List<(Guid Id, decimal? Minimum, decimal? Maximum)> Writes { get; } = [];
        public List<Guid> Restores { get; } = [];
        public Func<Guid, AccountTrendRange, CancellationToken, Task<AccountWorkspaceDetailDto?>>? Read { get; set; }
        public Func<Guid, decimal?, decimal?, Task>? Save { get; set; }
        public Func<Guid, Task>? Restore { get; set; }
        public Task<AccountWorkspaceDto> GetWorkspaceAsync(bool includeArchived = false, CancellationToken ct = default)
            => throw new InvalidOperationException("Detail does not read the Account list.");
        public Task<AccountWorkspaceDetailDto?> GetDetailAsync(Guid id, AccountTrendRange range = AccountTrendRange.NinetyDays, CancellationToken ct = default)
        {
            Reads.Add((id, range));
            return Read?.Invoke(id, range, ct) ?? Task.FromResult<AccountWorkspaceDetailDto?>(Dto(id, Name, range));
        }
        public Task SaveThresholdsAsync(Guid id, decimal? minimum, decimal? maximum, CancellationToken ct = default)
        {
            Writes.Add((id, minimum, maximum));
            return Save?.Invoke(id, minimum, maximum) ?? Task.CompletedTask;
        }
        public Task RestoreArchivedAsync(Guid id, CancellationToken ct = default)
        {
            Restores.Add(id);
            return Restore?.Invoke(id) ?? Task.CompletedTask;
        }
        public AccountWorkspaceDetailDto Dto(Guid id, string name, AccountTrendRange range = AccountTrendRange.NinetyDays)
            => new(new(id, name, AccountType.Savings, Currency.USD, 10m, Preferred, null, false, 0,
                AccountWorkspaceGroup.Everyday, AccountReportRole.LiquidAsset, null, null, AccountBalanceThresholdState.Disabled),
                Currency.INR, range, new(2026, 1, 1), new(2026, 1, 2), 9m, 10m, 1m, 9m, 10m, 0,
                [new(new(2026, 1, 1), 9m), new(new(2026, 1, 2), 10m)],
                [new(Guid.NewGuid(), new(2026, 1, 2), TransactionType.Income, "Salary", "Salary", "canonical", 1m,
                    Currency.USD, false, false, false, false, false, null, null, false, null)]);
    }

    private sealed class ThrowingMessageException(Action read) : Exception
    {
        public override string Message { get { read(); return "unreachable"; } }
    }
}
