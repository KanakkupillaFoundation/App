using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class LockNavigationTests
{
    [Theory]
    [InlineData(true, typeof(SetupWizardViewModel))]
    [InlineData(false, typeof(DashboardViewModel))]
    public async Task SuccessfulPinUnlock_RespectsCurrentSetupStatus(
        bool needsSetup,
        Type expectedDestination)
    {
        var setup = new SuccessfulSetupService(needsSetup);
        var navigation = new RecordingNavigationService();
        var lockState = new AppLockState(TimeProvider.System);
        lockState.Configure(isLockRequired: true);
        var viewModel = new LockViewModel(
            setup,
            new UnavailableBiometricService(),
            lockState,
            navigation,
            new NullAppReadinessReporter())
        {
            Pin = "2649",
        };

        await viewModel.UnlockCommand.ExecuteAsync(null);

        Assert.True(lockState.IsUnlocked);
        Assert.Equal(expectedDestination, navigation.ClearedTo);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task LateSuccessfulAuthentication_CannotUnlockAfterDepartureOrLifecycleReplacement(
        bool useBiometrics,
        bool changeGeneration)
    {
        var pinCompletion = new TaskCompletionSource<PinVerificationResultDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var biometricCompletion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken authenticationToken = default;
        Task? enteredAuthentication = null;
        long generation = 1;
        var operations = RecordingServiceProxy.Create<ILocalDataOperationCoordinator>((method, _) =>
            method.Name == "get_Generation" ? generation : throw new NotSupportedException(method.Name));
        var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, args) =>
        {
            Assert.Equal(nameof(IPhaseOneSetupService.VerifyPinAsync), method.Name);
            authenticationToken = (CancellationToken)args![1]!;
            return enteredAuthentication = pinCompletion.Task;
        });
        var biometrics = RecordingServiceProxy.Create<IBiometricUnlockService>((method, args) =>
        {
            Assert.Equal(nameof(IBiometricUnlockService.AuthenticateAsync), method.Name);
            authenticationToken = (CancellationToken)args![0]!;
            return enteredAuthentication = biometricCompletion.Task;
        });
        var navigation = new RecordingNavigationService();
        var lockState = new AppLockState(TimeProvider.System);
        lockState.Configure(true);
        var viewModel = new LockViewModel(setup, biometrics, lockState, navigation,
            new NullAppReadinessReporter(), localDataOperations: operations)
        {
            Pin = "2649",
            IsBiometricVisible = true,
        };
        Task? unlock = null;
        var tasks = new List<Task>();
        Exception? observation = null;
        var failures = new List<Exception>();
        try
        {
            unlock = useBiometrics
                ? viewModel.UnlockWithBiometricCommand.ExecuteAsync(null)
                : viewModel.UnlockCommand.ExecuteAsync(null);

            if (changeGeneration)
                generation++;
            else
            {
                var departure = viewModel.OnNavigatedFromAsync();
                tasks.Add(departure);
                await departure.WaitAsync(TimeSpan.FromSeconds(2));
            }
            biometricCompletion.TrySetResult(true);
            pinCompletion.TrySetResult(new PinVerificationResultDto(true, false, 0, 0));
            tasks.Add(unlock);
            await unlock.WaitAsync(TimeSpan.FromSeconds(2));

            Assert.False(lockState.IsUnlocked);
            Assert.Null(navigation.ClearedTo);
            Assert.Empty(viewModel.Pin);
            Assert.False(viewModel.IsBusy);
            if (!changeGeneration) Assert.True(authenticationToken.IsCancellationRequested);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            biometricCompletion.TrySetResult(true);
            pinCompletion.TrySetResult(new PinVerificationResultDto(true, false, 0, 0));
            if (unlock is not null) tasks.Add(unlock);
            if (enteredAuthentication is not null) tasks.Add(enteredAuthentication);
            Exception? departureFailure = null;
            try { tasks.Add(viewModel.OnNavigatedFromAsync()); }
            catch (Exception failure) { departureFailure = failure; }
            await SettleAuthenticationTasksAsync(tasks, observation, failures);
            if (departureFailure is not null) AddAuthenticationFailure(failures, departureFailure, observation);
        }
        ThrowAuthenticationFailures(observation, failures);
    }

    [Fact]
    public async Task SecurityGenerationChangedDuringDestinationRead_DoesNotUnlockOrRouteOldProfile()
    {
        var status = new TaskCompletionSource<PhaseOneSetupStatusDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        long generation = 1;
        Task<PhaseOneSetupStatusDto>? enteredStatus = null;
        var operations = RecordingServiceProxy.Create<ILocalDataOperationCoordinator>((method, _) =>
            method.Name == "get_Generation" ? generation : throw new NotSupportedException(method.Name));
        var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, _) => method.Name switch
        {
            nameof(IPhaseOneSetupService.VerifyPinAsync) => Task.FromResult(new PinVerificationResultDto(true, false, 0, 0)),
            nameof(IPhaseOneSetupService.GetStatusAsync) => enteredStatus = status.Task,
            _ => throw new NotSupportedException(method.Name),
        });
        var navigation = new RecordingNavigationService();
        var lockState = new AppLockState(TimeProvider.System);
        lockState.Configure(true);
        var viewModel = new LockViewModel(setup, new UnavailableBiometricService(), lockState,
            navigation, new NullAppReadinessReporter(), localDataOperations: operations)
        { Pin = "2649" };

        Task? unlock = null;
        var tasks = new List<Task>();
        Exception? observation = null;
        var failures = new List<Exception>();
        try
        {
            unlock = viewModel.UnlockCommand.ExecuteAsync(null);
            Assert.False(lockState.IsUnlocked);
            generation++;
            status.TrySetResult(new PhaseOneSetupStatusDto(true, true, 0, 0, 0, 0, 0, 0, SetupState.Completed));
            await unlock.WaitAsync(TimeSpan.FromSeconds(2));

            Assert.False(lockState.IsUnlocked);
            Assert.Null(navigation.ClearedTo);
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            status.TrySetResult(new PhaseOneSetupStatusDto(true, true, 0, 0, 0, 0, 0, 0, SetupState.Completed));
            if (unlock is not null) tasks.Add(unlock);
            if (enteredStatus is not null) tasks.Add(enteredStatus);
            Exception? departureFailure = null;
            try { tasks.Add(viewModel.OnNavigatedFromAsync()); }
            catch (Exception failure) { departureFailure = failure; }
            await SettleAuthenticationTasksAsync(tasks, observation, failures);
            if (departureFailure is not null) AddAuthenticationFailure(failures, departureFailure, observation);
        }
        ThrowAuthenticationFailures(observation, failures);
    }

    [Fact]
    public async Task BiometricAuthenticationWithinCurrentVisitAndGeneration_CanUnlockNormally()
    {
        var biometrics = RecordingServiceProxy.Create<IBiometricUnlockService>((method, _) =>
            method.Name == nameof(IBiometricUnlockService.AuthenticateAsync)
                ? Task.FromResult(true) : throw new NotSupportedException(method.Name));
        var operations = RecordingServiceProxy.Create<ILocalDataOperationCoordinator>((method, _) =>
            method.Name == "get_Generation" ? 1L : throw new NotSupportedException(method.Name));
        var navigation = new RecordingNavigationService();
        var lockState = new AppLockState(TimeProvider.System);
        lockState.Configure(true);
        var viewModel = new LockViewModel(new SuccessfulSetupService(false), biometrics, lockState,
            navigation, new NullAppReadinessReporter(), localDataOperations: operations)
        { IsBiometricVisible = true };

        await viewModel.UnlockWithBiometricCommand.ExecuteAsync(null);

        Assert.True(lockState.IsUnlocked);
        Assert.Equal(typeof(DashboardViewModel), navigation.ClearedTo);
    }

    [Theory]
    [InlineData(false, "throw")]
    [InlineData(true, "throw")]
    [InlineData(false, "leave")]
    [InlineData(true, "leave")]
    [InlineData(false, "reenter")]
    [InlineData(true, "reenter")]
    [InlineData(false, "generation")]
    [InlineData(true, "generation")]
    [InlineData(false, "new-request")]
    [InlineData(true, "new-request")]
    [InlineData(false, "valid")]
    [InlineData(true, "valid")]
    public async Task BusyCallback_UsesOriginalAuthenticationOwnerAndPrivacyCleanup(bool biometric, string callback)
    {
        var setup = new CallbackSetupService();
        var biometrics = new CallbackBiometricService();
        var navigation = new RecordingNavigationService();
        var state = new AppLockState(TimeProvider.System);
        state.Configure(true);
        long generation = 1;
        var operations = RecordingServiceProxy.Create<ILocalDataOperationCoordinator>((method, _) =>
            method.Name == "get_Generation" ? generation : throw new NotSupportedException(method.Name));
        var viewModel = new LockViewModel(setup, biometrics, state, navigation,
            new NullAppReadinessReporter(), localDataOperations: operations);
        var tasks = new List<Task>();
        Exception? observation = null;
        var failures = new List<Exception>();
        var armed = false;
        Task? newer = null;
        System.ComponentModel.PropertyChangedEventHandler handler = (_, args) =>
        {
            if (!armed || args.PropertyName != nameof(viewModel.IsBusy) || !viewModel.IsBusy) return;
            armed = false;
            if (callback == "throw") throw new InvalidOperationException("authentication publication failed");
            if (callback is "leave" or "reenter")
            {
                tasks.Add(viewModel.OnNavigatedFromAsync());
                if (callback == "reenter")
                {
                    tasks.Add(viewModel.OnNavigatedToAsync());
                    viewModel.Pin = "new-visit-pin";
                }
            }
            else if (callback == "generation") ++generation;
            else if (callback == "new-request")
            {
                viewModel.IsBusy = false;
                viewModel.Pin = "new-request-pin";
                newer = biometric ? viewModel.UnlockCommand.ExecuteAsync(null)
                    : viewModel.UnlockWithBiometricCommand.ExecuteAsync(null);
                tasks.Add(newer);
            }
        };
        try
        {
            var entry = viewModel.OnNavigatedToAsync();
            tasks.Add(entry);
            await entry.WaitAsync(TimeSpan.FromSeconds(2));
            viewModel.Pin = "2649";
            armed = true;
            viewModel.PropertyChanged += handler;
            var command = biometric ? viewModel.UnlockWithBiometricCommand.ExecuteAsync(null)
                : viewModel.UnlockCommand.ExecuteAsync(null);
            tasks.Add(command);
            if (callback is "valid" or "new-request")
            {
                var entersPin = callback == "valid" ? !biometric : biometric;
                await (entersPin ? setup.Entered.Task : biometrics.Entered.Task).WaitAsync(TimeSpan.FromSeconds(2));
                Assert.Equal(entersPin ? 1 : 0, setup.Pins.Count);
                Assert.Equal(entersPin ? 0 : 1, biometrics.Calls);
                if (entersPin) Assert.Equal(callback == "valid" ? "2649" : "new-request-pin", Assert.Single(setup.Pins));
                Assert.False(state.IsUnlocked);
                Assert.Null(navigation.ClearedTo);
                Assert.True(viewModel.IsBusy);
                if (callback == "new-request") Assert.Equal("new-request-pin", viewModel.Pin);
                var child = entersPin ? (Task)setup.Completion.Task : biometrics.Completion.Task;
                Assert.Same(child, entersPin ? setup.Children.Single() : biometrics.Children.Single());
                Assert.False(child.IsCompleted);
                setup.Completion.TrySetResult(new PinVerificationResultDto(true, false, 0, 0));
                biometrics.Completion.TrySetResult(true);
                await command.WaitAsync(TimeSpan.FromSeconds(2));
                if (newer is not null) await newer.WaitAsync(TimeSpan.FromSeconds(2));
                Assert.True(state.IsUnlocked);
                Assert.Equal(typeof(DashboardViewModel), navigation.ClearedTo);
                Assert.Empty(viewModel.Pin);
                Assert.False(viewModel.IsBusy);
            }
            else
            {
                await command.WaitAsync(TimeSpan.FromSeconds(2));
                Assert.Empty(setup.Pins);
                Assert.Equal(0, biometrics.Calls);
                Assert.False(state.IsUnlocked);
                Assert.Null(navigation.ClearedTo);
                Assert.False(viewModel.IsBusy);
                if (callback == "reenter") Assert.Equal("new-visit-pin", viewModel.Pin);
                else Assert.Empty(viewModel.Pin);
                if (callback == "throw") Assert.Equal(biometric
                    ? "Biometric unlock could not be completed. Use PIN to continue."
                    : "Unlock could not be completed. Try again.", viewModel.StatusText);
            }
        }
        catch (Exception failure) { observation = failure; }
        finally
        {
            viewModel.PropertyChanged -= handler;
            setup.Completion.TrySetResult(new PinVerificationResultDto(true, false, 0, 0));
            biometrics.Completion.TrySetResult(true);
            tasks.AddRange(setup.Children);
            tasks.AddRange(biometrics.Children);
            Exception? departureFailure = null;
            try { tasks.Add(viewModel.OnNavigatedFromAsync()); }
            catch (Exception failure) { departureFailure = failure; }
            await SettleAuthenticationTasksAsync(tasks, observation, failures);
            if (departureFailure is not null) AddAuthenticationFailure(failures, departureFailure, observation);
        }
        ThrowAuthenticationFailures(observation, failures);
    }

    private static async Task SettleAuthenticationTasksAsync(IEnumerable<Task> tasks, Exception? observation, List<Exception> failures)
    {
        var distinct = new List<Task>();
        foreach (var task in tasks)
            if (!distinct.Any(prior => ReferenceEquals(prior, task))) distinct.Add(task);
        foreach (var task in distinct)
        {
            try { await task; }
            catch (Exception failure) { AddAuthenticationFailure(failures, failure, observation); }
        }
    }
    private static void AddAuthenticationFailure(List<Exception> failures, Exception failure, Exception? observation)
    {
        if (!ReferenceEquals(failure, observation) && !failures.Any(prior => ReferenceEquals(prior, failure))) failures.Add(failure);
    }
    private static void ThrowAuthenticationFailures(Exception? observation, List<Exception> failures)
    {
        if (observation is not null) failures.Insert(0, observation);
        if (failures.Count == 1) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException(failures);
    }
    private sealed class CallbackSetupService : SetupServiceStub
    {
        public TaskCompletionSource<PinVerificationResultDto> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<string> Pins { get; } = new();
        public List<Task> Children { get; } = new();
        public override Task<SecuritySettingsDto> GetSecuritySettingsAsync(CancellationToken ct = default)
            => Task.FromResult(new SecuritySettingsDto(true, true, true));
        public override Task<PinVerificationResultDto> VerifyPinAsync(string pin, CancellationToken ct = default)
        {
            Pins.Add(pin);
            Children.Add(Completion.Task);
            Entered.TrySetResult();
            return Completion.Task;
        }
        public override Task<PhaseOneSetupStatusDto> GetStatusAsync(CancellationToken ct = default)
            => Task.FromResult(new PhaseOneSetupStatusDto(true, true, 0, 0, 0, 0, 0, 0, SetupState.Completed));
    }
    private sealed class CallbackBiometricService : IBiometricUnlockService
    {
        public bool IsAvailable => true;
        public int Calls { get; private set; }
        public List<Task> Children { get; } = new();
        public TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<bool> AuthenticateAsync(CancellationToken ct = default)
        {
            ++Calls;
            Children.Add(Completion.Task);
            Entered.TrySetResult();
            return Completion.Task;
        }
    }

    private sealed class SuccessfulSetupService(bool needsSetup) : SetupServiceStub
    {
        public override Task<PinVerificationResultDto> VerifyPinAsync(
            string pin,
            CancellationToken ct = default)
            => Task.FromResult(new PinVerificationResultDto(true, false, 0, 0));

        public override Task<PhaseOneSetupStatusDto> GetStatusAsync(CancellationToken ct = default)
            => Task.FromResult(needsSetup
                ? new PhaseOneSetupStatusDto(true, false, 0, 0, 0, 0, 0, 0, SetupState.InProgress)
                : new PhaseOneSetupStatusDto(true, true, 0, 0, 0, 0, 0, 0, SetupState.Completed));
    }

    private sealed class UnavailableBiometricService : IBiometricUnlockService
    {
        public bool IsAvailable => false;
        public Task<bool> AuthenticateAsync(CancellationToken ct = default) => Task.FromResult(false);
    }

    private sealed class RecordingNavigationService : INavigationService
    {
        public Type? ClearedTo { get; private set; }
        public ViewModelBase? CurrentView => null;
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;

        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase
            => throw new NotSupportedException();
        public void NavigateTo<TViewModel>(Action<TViewModel> configure) where TViewModel : ViewModelBase
            => throw new NotSupportedException();
        public void NavigateTo(ViewModelBase viewModel) => throw new NotSupportedException();
        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => false;
        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase => ClearedTo = typeof(TViewModel);

        public event Action<ViewModelBase>? CurrentViewChanged
        {
            add { }
            remove { }
        }

        public event Action<bool>? BackRequestAvailabilityChanged
        {
            add { }
            remove { }
        }
    }
}
