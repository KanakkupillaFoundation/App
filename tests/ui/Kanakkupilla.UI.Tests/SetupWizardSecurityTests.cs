using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class SetupWizardSecurityTests
{
    [Fact]
    public async Task SavingOptionalLock_EnablesLifecycleLockImmediately()
    {
        var setup = new RecordingSetupService();
        var lockState = new AppLockState(TimeProvider.System);
        var viewModel = new SetupWizardViewModel(
            setup,
            new UnavailableBiometricUnlockService(),
            new RecordingNavigationService(),
            lockState);

        await viewModel.OnNavigatedToAsync();
        viewModel.EnablePin = true;
        viewModel.Pin = "2468";
        await viewModel.NextCommand.ExecuteAsync(null);

        Assert.True(setup.Enabled);
        Assert.Equal("2468", setup.Pin);
        Assert.True(lockState.IsLockRequired);
        Assert.True(lockState.IsUnlocked);
        Assert.Equal((int)QuickStartStep.Home, viewModel.CurrentStepIndex);
        Assert.Empty(viewModel.Pin);

        lockState.Lock();
        Assert.False(lockState.IsUnlocked);
    }

    [Fact]
    public async Task LockDecision_RejectsShortPinWithoutPersisting()
    {
        var setup = new RecordingSetupService();
        var viewModel = new SetupWizardViewModel(
            setup,
            new UnavailableBiometricUnlockService(),
            new RecordingNavigationService(),
            new AppLockState(TimeProvider.System));

        await viewModel.OnNavigatedToAsync();
        viewModel.EnablePin = true;
        viewModel.Pin = "12";
        await viewModel.NextCommand.ExecuteAsync(null);

        Assert.False(setup.WasSaved);
        Assert.Contains("at least 4", viewModel.ErrorText, StringComparison.Ordinal);
        Assert.Equal((int)QuickStartStep.AppLock, viewModel.CurrentStepIndex);
    }

    [Theory]
    [InlineData(" 2468 ", true)]
    [InlineData("12", false)]
    public async Task LockDecision_ValidatesTheOriginalPinBeforeBusyCallbackChangesInput(string submitted, bool valid)
    {
        var setup = new RecordingSetupService();
        var lockState = new AppLockState(TimeProvider.System);
        var viewModel = new SetupWizardViewModel(setup, new UnavailableBiometricUnlockService(),
            new RecordingNavigationService(), lockState);
        await viewModel.OnNavigatedToAsync();
        viewModel.EnablePin = true;
        viewModel.Pin = submitted;
        var armed = true;
        Task? command = null;
        Exception? observation = null;
        System.ComponentModel.PropertyChangedEventHandler handler = (_, args) =>
        {
            if (!armed || args.PropertyName != nameof(viewModel.IsBusy) || !viewModel.IsBusy) return;
            armed = false;
            viewModel.EnablePin = false;
            viewModel.Pin = "9876";
        };
        viewModel.PropertyChanged += handler;
        try
        {
            command = viewModel.NextCommand.ExecuteAsync(null);
            await command.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(armed);
            Assert.Equal(valid, setup.WasSaved);
            if (valid)
            {
                Assert.True(setup.Enabled);
                Assert.Equal("2468", setup.Pin);
                Assert.True(lockState.IsLockRequired);
                Assert.True(lockState.IsUnlocked);
                Assert.Empty(viewModel.Pin);
            }
            else
            {
                Assert.Contains("at least 4", viewModel.ErrorText, StringComparison.Ordinal);
                Assert.Equal((int)QuickStartStep.AppLock, viewModel.CurrentStepIndex);
            }
        }
        catch (Exception error) { observation = error; }
        finally { viewModel.PropertyChanged -= handler; }
        await SettleSecurityCallbackTestAsync(viewModel, observation, null,
            new[] { setup.OriginalLockTask, command });
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task EnteredLockDecision_OriginalCompletionCannotGrantDepartedVisitAccess(bool enabled, bool fail)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var setup = new RecordingSetupService { LockCompletion = completion };
        var navigation = new RecordingNavigationService();
        var lockState = new AppLockState(TimeProvider.System);
        var viewModel = new SetupWizardViewModel(setup, new UnavailableBiometricUnlockService(),
            navigation, lockState);
        await viewModel.OnNavigatedToAsync();
        viewModel.EnablePin = enabled;
        viewModel.Pin = "2468";
        var failure = new InvalidOperationException("original held setup lock child");
        Task? command = null, departure = null;
        Exception? observation = null;
        try
        {
            command = viewModel.NextCommand.ExecuteAsync(null);
            Assert.Same(completion.Task, setup.OriginalLockTask);
            Assert.False(command.IsCompleted);
            departure = viewModel.OnNavigatedFromAsync();
            await departure;
            lockState.Configure(true);
            lockState.Lock();
            if (fail) completion.SetException(failure); else completion.SetResult();
            await command.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(lockState.IsUnlocked);
            Assert.Empty(viewModel.Pin);
            Assert.Empty(viewModel.ErrorText);
            if (fail)
            {
                Assert.Same(failure, await Record.ExceptionAsync(() => completion.Task));
                Assert.Null(navigation.ClearedTo);
            }
            else
            {
                Assert.True(lockState.IsLockRequired);
                Assert.Equal(typeof(OnboardingViewModel), navigation.ClearedTo);
                Assert.Equal(enabled, setup.Enabled);
            }
        }
        catch (Exception error) { observation = error; }
        finally { completion.TrySetResult(); }
        await SettleSecurityCallbackTestAsync(viewModel, observation, fail ? failure : null,
            new[] { setup.OriginalLockTask, command, departure });
    }

    private static async Task SettleSecurityCallbackTestAsync(
        SetupWizardViewModel viewModel, Exception? observation, Exception? expectedChildFailure,
        IEnumerable<Task?> tasks)
    {
        var failures = new List<Exception>();
        if (observation is not null) failures.Add(observation);
        Task? retirement = null;
        Exception? retirementFailure = null;
        try { retirement = viewModel.OnNavigatedFromAsync(); }
        catch (Exception error) { retirementFailure = error; }
        foreach (var task in tasks.Append(retirement).Where(task => task is not null).Distinct())
        {
            try { await task!; }
            catch (Exception error)
            {
                if (observation is null && ReferenceEquals(error, expectedChildFailure)) continue;
                if (!failures.Any(prior => ReferenceEquals(prior, error))) failures.Add(error);
            }
        }
        if (retirementFailure is not null) failures.Add(retirementFailure);
        if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException("Security observation and ordered original cleanup.", failures);
    }

    private sealed class RecordingSetupService : SetupServiceStub
    {
        public TaskCompletionSource? LockCompletion { get; init; }
        public Task? OriginalLockTask { get; private set; }
        public bool WasSaved { get; private set; }
        public bool Enabled { get; private set; }
        public string? Pin { get; private set; }

        public override Task<QuickStartProgressDto> GetQuickStartProgressAsync(CancellationToken ct = default)
            => Task.FromResult(new QuickStartProgressDto(
                2,
                SetupState.InProgress,
                QuickStartStepFlags.BaseCurrency | QuickStartStepFlags.StartMethod,
                (int)QuickStartStep.AppLock,
                Currency.INR,
                QuickStartMethod.Empty,
                new SecuritySettingsDto(false, false, false)));

        public override Task SaveQuickStartLockAsync(
            bool enabled,
            string? pin,
            bool enableBiometric,
            CancellationToken ct = default)
        {
            WasSaved = true;
            Enabled = enabled;
            Pin = pin;
            OriginalLockTask = LockCompletion?.Task ?? Task.CompletedTask;
            return OriginalLockTask;
        }
    }

    private sealed class RecordingNavigationService : INavigationService
    {
        public Type? ClearedTo { get; private set; }
        public ViewModelBase? CurrentView => null;
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;
        public event Action<ViewModelBase>? CurrentViewChanged { add { } remove { } }
        public event Action<bool>? BackRequestAvailabilityChanged { add { } remove { } }
        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase { }
        public void NavigateTo<TViewModel>(Action<TViewModel> configure) where TViewModel : ViewModelBase { }
        public void NavigateTo(ViewModelBase viewModel) { }
        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => false;
        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase
            => ClearedTo = typeof(TViewModel);
    }
}
