using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class SetupWizardProgressTests
{
    [Fact]
    public async Task NavigationActivation_RestoresFirstIncompleteDecisionWithoutFinanceValues()
    {
        var progress = new QuickStartProgressDto(
            2,
            SetupState.InProgress,
            QuickStartStepFlags.BaseCurrency | QuickStartStepFlags.StartMethod,
            (int)QuickStartStep.AppLock,
            Currency.EUR,
            QuickStartMethod.Import,
            new SecuritySettingsDto(false, false, false));
        var viewModel = CreateViewModel(new RecordingSetupService { Progress = progress });

        await viewModel.OnNavigatedToAsync();

        Assert.Equal((int)QuickStartStep.AppLock, viewModel.CurrentStepIndex);
        Assert.Equal(Currency.EUR, viewModel.SelectedCurrency);
        Assert.Equal(QuickStartMethod.Import, viewModel.SelectedStartMethod);
        Assert.True(viewModel.HasPartialProgress);
        Assert.Empty(viewModel.Pin);
    }

    [Fact]
    public void StartMethodCommands_AreMutuallyExclusive()
    {
        var viewModel = CreateViewModel(new RecordingSetupService());

        viewModel.SelectStartEmptyCommand.Execute(null);
        Assert.True(viewModel.IsStartEmpty);
        Assert.False(viewModel.IsStartImport);

        viewModel.SelectStartRestoreCommand.Execute(null);
        Assert.True(viewModel.IsStartRestore);
        Assert.False(viewModel.IsStartEmpty);
    }

    [Fact]
    public async Task PartialQuickStartAtRoot_BackRequiresExplicitLeaveConfirmation()
    {
        var setup = new RecordingSetupService
        {
            Progress = new QuickStartProgressDto(
                2,
                SetupState.InProgress,
                QuickStartStepFlags.BaseCurrency,
                (int)QuickStartStep.StartMethod,
                Currency.INR,
                QuickStartMethod.NotSelected,
                new SecuritySettingsDto(false, false, false)),
        };
        var navigation = new RecordingNavigationService { CanPop = true };
        var viewModel = CreateViewModel(setup, navigation);
        await viewModel.OnNavigatedToAsync();
        viewModel.CurrentStepIndex = 0;

        Assert.True(viewModel.HandleBackRequested());
        Assert.True(viewModel.IsAbandonConfirmationVisible);

        viewModel.ConfirmLeaveSetupCommand.Execute(null);
        Assert.Equal(1, navigation.PopCount);
    }

    [Fact]
    public async Task ConcurrentContinueRequests_SaveOneDecision()
    {
        var setup = new RecordingSetupService { DelayCurrencySave = true };
        var viewModel = CreateViewModel(setup);

        var first = viewModel.NextCommand.ExecuteAsync(null);
        await setup.CurrencySaveStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var second = viewModel.NextCommand.ExecuteAsync(null);
        setup.ReleaseCurrencySave.TrySetResult();
        await Task.WhenAll(first, second);

        Assert.Equal(1, setup.CurrencySaveCount);
        Assert.Equal((int)QuickStartStep.StartMethod, viewModel.CurrentStepIndex);
    }

    [Fact]
    public async Task ReadyDecision_CompletesAndRoutesToHomeShell()
    {
        var setup = new RecordingSetupService
        {
            Progress = new QuickStartProgressDto(
                2,
                SetupState.InProgress,
                QuickStartStepFlags.BaseCurrency |
                QuickStartStepFlags.StartMethod |
                QuickStartStepFlags.AppLock,
                (int)QuickStartStep.Home,
                Currency.INR,
                QuickStartMethod.Empty,
                new SecuritySettingsDto(false, false, false)),
        };
        var navigation = new RecordingNavigationService();
        var viewModel = CreateViewModel(setup, navigation);
        await viewModel.OnNavigatedToAsync();

        await viewModel.NextCommand.ExecuteAsync(null);

        Assert.Equal(1, setup.CompleteCount);
        Assert.True(navigation.ClearedToDashboard);
    }

    [Fact]
    public async Task BackDuringPersistedDecision_IsConsumedAndDoesNotChangeTheSavedStep()
    {
        var setup = new RecordingSetupService { DelayMethodSave = true };
        var viewModel = CreateViewModel(setup);
        viewModel.CurrentStepIndex = (int)QuickStartStep.StartMethod;
        viewModel.SelectedStartMethod = QuickStartMethod.Empty;
        var save = viewModel.NextCommand.ExecuteAsync(null);
        await setup.MethodSaveStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.True(viewModel.CanHandleBackRequest);
        Assert.True(viewModel.HandleBackRequested());
        viewModel.BackCommand.Execute(null);
        Assert.Equal((int)QuickStartStep.StartMethod, viewModel.CurrentStepIndex);
        Assert.False(viewModel.IsAbandonConfirmationVisible);

        setup.ReleaseMethodSave.TrySetResult();
        await save.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal((int)QuickStartStep.AppLock, viewModel.CurrentStepIndex);
        Assert.False(viewModel.IsBusy);
    }

    public static IEnumerable<object[]> ContinueCallbackCases()
    {
        foreach (var step in Enum.GetValues<QuickStartStep>())
            foreach (var callback in Enumerable.Range(0, 4))
                yield return new object[] { step, callback };
    }

    [Theory]
    [MemberData(nameof(ContinueCallbackCases))]
    public async Task ContinueCallback_RefusesOriginalEntryAndReusesAcquiredGate(QuickStartStep step, int callback)
    {
        var setup = new CallbackSetupService(step);
        var viewModel = CreateCallbackViewModel(setup);
        await viewModel.OnNavigatedToAsync();
        viewModel.EnablePin = true;
        viewModel.Pin = "2468";
        viewModel.ErrorText = "clear original message";
        var failure = new InvalidOperationException("original setup publisher failure");
        var armed = true;
        Task? command = null, departure = null, nextVisit = null, probe = null;
        Exception? observation = null;
        void Observe()
        {
            if (!armed) return;
            armed = false;
            if (callback < 2) throw failure;
            departure = viewModel.OnNavigatedFromAsync();
            nextVisit = viewModel.OnNavigatedToAsync();
        }
        System.ComponentModel.PropertyChangedEventHandler property = (_, args) =>
        {
            if (callback == 1) return;
            if (callback == 3)
            {
                if (args.PropertyName == nameof(viewModel.ErrorText) && viewModel.ErrorText.Length == 0) Observe();
            }
            else if (args.PropertyName == nameof(viewModel.IsBusy) && viewModel.IsBusy) Observe();
        };
        Action back = () => { if (callback == 1 && viewModel.IsBusy) Observe(); };
        viewModel.PropertyChanged += property;
        viewModel.BackNavigationStateChanged += back;
        try
        {
            command = viewModel.NextCommand.ExecuteAsync(null);
            await command.WaitAsync(TimeSpan.FromSeconds(2));
            if (nextVisit is not null) await nextVisit.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(armed);
            Assert.Equal(0, setup.MutationCount);
            Assert.False(viewModel.IsBusy);
            if (callback < 2) Assert.Equal(failure.Message, viewModel.ErrorText);
            viewModel.PropertyChanged -= property;
            viewModel.BackNavigationStateChanged -= back;
            viewModel.EnablePin = true;
            viewModel.Pin = "2468";
            probe = viewModel.NextCommand.ExecuteAsync(null);
            await probe.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(1, setup.MutationCount);
            Assert.Equal(step, setup.SavedStep);
        }
        catch (Exception error) { observation = error; }
        finally
        {
            viewModel.PropertyChanged -= property;
            viewModel.BackNavigationStateChanged -= back;
            setup.Completion?.TrySetResult();
        }
        await SettleContinueCallbackTestAsync(viewModel, observation,
            setup.OriginalMutationTasks.Concat(new[] { command, departure, nextVisit, probe }));
    }

    [Theory]
    [InlineData(QuickStartStep.BaseCurrency)]
    [InlineData(QuickStartStep.StartMethod)]
    [InlineData(QuickStartStep.AppLock)]
    [InlineData(QuickStartStep.Home)]
    public async Task ContinueCallback_SubmitsOriginalStepAndArguments(QuickStartStep step)
    {
        var setup = new CallbackSetupService(step);
        var navigation = new RecordingNavigationService();
        var viewModel = CreateCallbackViewModel(setup, navigation);
        await viewModel.OnNavigatedToAsync();
        viewModel.SelectedCurrency = Currency.EUR;
        viewModel.SelectedStartMethod = QuickStartMethod.Import;
        viewModel.EnablePin = true;
        viewModel.Pin = " 2468 ";
        var armed = true;
        Task? command = null;
        Exception? observation = null;
        System.ComponentModel.PropertyChangedEventHandler property = (_, args) =>
        {
            if (!armed || args.PropertyName != nameof(viewModel.IsBusy) || !viewModel.IsBusy) return;
            armed = false;
            viewModel.CurrentStepIndex = (int)(step == QuickStartStep.Home ? QuickStartStep.BaseCurrency : QuickStartStep.Home);
            viewModel.SelectedCurrency = Currency.USD;
            viewModel.SelectedStartMethod = QuickStartMethod.Restore;
            viewModel.EnablePin = false;
            viewModel.Pin = "9";
            viewModel.EnableBiometric = true;
        };
        viewModel.PropertyChanged += property;
        try
        {
            command = viewModel.NextCommand.ExecuteAsync(null);
            await command.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(armed);
            Assert.Equal(1, setup.MutationCount);
            Assert.Equal(step, setup.SavedStep);
            if (step == QuickStartStep.BaseCurrency) Assert.Equal(Currency.EUR, setup.SavedCurrency);
            if (step == QuickStartStep.StartMethod) Assert.Equal(QuickStartMethod.Import, setup.SavedMethod);
            if (step == QuickStartStep.AppLock)
            {
                Assert.True(setup.SavedPinEnabled);
                Assert.Equal("2468", setup.SavedPin);
                Assert.False(setup.SavedBiometric);
            }
            if (step == QuickStartStep.Home) Assert.True(navigation.ClearedToDashboard);
        }
        catch (Exception error) { observation = error; }
        finally { viewModel.PropertyChanged -= property; }
        await SettleContinueCallbackTestAsync(viewModel, observation,
            setup.OriginalMutationTasks.Concat(new[] { command }));
    }

    [Theory]
    [InlineData(QuickStartStep.BaseCurrency)]
    [InlineData(QuickStartStep.StartMethod)]
    public async Task ContinueHeldOriginalDecision_RetainsItsProducerAcrossNewVisit(QuickStartStep step)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var setup = new CallbackSetupService(step) { Completion = completion };
        var viewModel = CreateCallbackViewModel(setup);
        await viewModel.OnNavigatedToAsync();
        Task? command = null, departure = null, nextVisit = null;
        Exception? observation = null;
        try
        {
            command = viewModel.NextCommand.ExecuteAsync(null);
            Assert.Same(completion.Task, Assert.Single(setup.OriginalMutationTasks));
            Assert.False(command.IsCompleted);
            departure = viewModel.OnNavigatedFromAsync();
            await departure;
            nextVisit = viewModel.OnNavigatedToAsync();
            Assert.False(nextVisit.IsCompleted);
            completion.SetResult();
            await command.WaitAsync(TimeSpan.FromSeconds(2));
            await nextVisit.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(1, setup.MutationCount);
            Assert.Equal((int)step, viewModel.CurrentStepIndex);
            Assert.False(viewModel.IsBusy);
            Assert.Empty(viewModel.ErrorText);
        }
        catch (Exception error) { observation = error; }
        finally { completion.TrySetResult(); }
        await SettleContinueCallbackTestAsync(viewModel, observation,
            setup.OriginalMutationTasks.Concat(new[] { command, departure, nextVisit }));
    }

    private static SetupWizardViewModel CreateCallbackViewModel(
        CallbackSetupService setup, RecordingNavigationService? navigation = null)
        => new(setup, new UnavailableBiometricUnlockService(),
            navigation ?? new RecordingNavigationService(), new AppLockState(TimeProvider.System));

    private static async Task SettleContinueCallbackTestAsync(
        SetupWizardViewModel viewModel, Exception? observation, IEnumerable<Task?> tasks)
    {
        var failures = new List<Exception>();
        if (observation is not null) failures.Add(observation);
        Task? retirement = null;
        Exception? retirementFailure = null;
        // Retire the current read token first, so a failed gate-reuse assertion cannot strand an activation.
        try { retirement = viewModel.OnNavigatedFromAsync(); }
        catch (Exception error) { retirementFailure = error; }
        foreach (var task in tasks.Append(retirement).Where(task => task is not null).Distinct())
        {
            try { await task!; }
            catch (Exception error)
            {
                if (!failures.Any(prior => ReferenceEquals(prior, error))) failures.Add(error);
            }
        }
        if (retirementFailure is not null) failures.Add(retirementFailure);
        if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Setup observation and ordered original cleanup.", failures);
    }

    private sealed class CallbackSetupService(QuickStartStep step) : SetupServiceStub
    {
        public int MutationCount { get; private set; }
        public QuickStartStep? SavedStep { get; private set; }
        public Currency? SavedCurrency { get; private set; }
        public QuickStartMethod? SavedMethod { get; private set; }
        public bool SavedPinEnabled { get; private set; }
        public string? SavedPin { get; private set; }
        public bool SavedBiometric { get; private set; }
        public TaskCompletionSource? Completion { get; init; }
        public List<Task> OriginalMutationTasks { get; } = [];

        public override Task<QuickStartProgressDto> GetQuickStartProgressAsync(CancellationToken ct = default)
            => Task.FromResult(new QuickStartProgressDto(2, SetupState.InProgress,
                QuickStartStepFlags.BaseCurrency | QuickStartStepFlags.StartMethod,
                (int)step, Currency.EUR, QuickStartMethod.Import, new SecuritySettingsDto(false, false, false)));

        private Task Enter(QuickStartStep selected)
        {
            MutationCount++;
            SavedStep = selected;
            var original = Completion?.Task ?? Task.CompletedTask;
            OriginalMutationTasks.Add(original);
            return original;
        }

        public override Task SaveQuickStartCurrencyAsync(Currency currency, CancellationToken ct = default)
        {
            SavedCurrency = currency;
            return Enter(QuickStartStep.BaseCurrency);
        }

        public override Task SaveQuickStartMethodAsync(QuickStartMethod method, CancellationToken ct = default)
        {
            SavedMethod = method;
            return Enter(QuickStartStep.StartMethod);
        }

        public override Task SaveQuickStartLockAsync(bool enabled, string? pin, bool enableBiometric, CancellationToken ct = default)
        {
            SavedPinEnabled = enabled;
            SavedPin = pin;
            SavedBiometric = enableBiometric;
            return Enter(QuickStartStep.AppLock);
        }

        public override Task CompleteQuickStartAsync(CancellationToken ct = default)
            => Enter(QuickStartStep.Home);
    }

    private static SetupWizardViewModel CreateViewModel(
        RecordingSetupService setupService,
        RecordingNavigationService? navigationService = null)
        => new(
            setupService,
            new UnavailableBiometricUnlockService(),
            navigationService ?? new RecordingNavigationService(),
            new AppLockState(TimeProvider.System));

    private sealed class RecordingSetupService : SetupServiceStub
    {
        public QuickStartProgressDto Progress { get; set; } = new(
            2,
            SetupState.NotStarted,
            QuickStartStepFlags.None,
            (int)QuickStartStep.BaseCurrency,
            Currency.INR,
            QuickStartMethod.NotSelected,
            new SecuritySettingsDto(false, false, false));

        public int CurrencySaveCount { get; private set; }
        public int CompleteCount { get; private set; }
        public bool DelayCurrencySave { get; init; }
        public bool DelayMethodSave { get; init; }
        public TaskCompletionSource CurrencySaveStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseCurrencySave { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource MethodSaveStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseMethodSave { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override Task<QuickStartProgressDto> GetQuickStartProgressAsync(CancellationToken ct = default)
            => Task.FromResult(Progress);

        public override async Task SaveQuickStartCurrencyAsync(Currency currency, CancellationToken ct = default)
        {
            CurrencySaveCount++;
            CurrencySaveStarted.TrySetResult();
            if (DelayCurrencySave)
                await ReleaseCurrencySave.Task.WaitAsync(ct);
        }

        public override async Task SaveQuickStartMethodAsync(QuickStartMethod method, CancellationToken ct = default)
        {
            MethodSaveStarted.TrySetResult();
            if (DelayMethodSave)
                await ReleaseMethodSave.Task.WaitAsync(ct);
        }

        public override Task SaveQuickStartLockAsync(
            bool enabled,
            string? pin,
            bool enableBiometric,
            CancellationToken ct = default)
            => Task.CompletedTask;

        public override Task CompleteQuickStartAsync(CancellationToken ct = default)
        {
            CompleteCount++;
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingNavigationService : INavigationService
    {
        public bool CanPop { get; init; }
        public int PopCount { get; private set; }
        public bool ClearedToDashboard { get; private set; }
        public ViewModelBase? CurrentView => null;
        public bool CanGoBack => CanPop;
        public bool CanHandleBackRequest => CanPop;
        public event Action<ViewModelBase>? CurrentViewChanged { add { } remove { } }
        public event Action<bool>? BackRequestAvailabilityChanged { add { } remove { } }
        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase { }
        public void NavigateTo<TViewModel>(Action<TViewModel> configure) where TViewModel : ViewModelBase { }
        public void NavigateTo(ViewModelBase viewModel) { }
        public bool TryHandleBackRequest() => false;

        public bool TryGoBack()
        {
            if (!CanPop) return false;
            PopCount++;
            return true;
        }

        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase
        {
            ClearedToDashboard = typeof(TViewModel) == typeof(DashboardViewModel);
        }
    }
}
