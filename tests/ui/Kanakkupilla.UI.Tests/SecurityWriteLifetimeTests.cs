using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class SecurityWriteLifetimeTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SettingsPolicyCommittedAfterBackground_RemainsLockedAndStartsFreshPolicyRead(bool enabled)
    {
        var fixture = new Fixture();
        fixture.Lock.Configure(true);
        fixture.Lock.Unlock();
        var settings = fixture.Settings();
        settings.PinText = "2468";
        var command = enabled ? settings.SavePinLockCommand : settings.DisablePinLockCommand;
        var write = command.ExecuteAsync(null);
        Assert.Equal(enabled, fixture.RequestedEnabled);
        if (enabled) Assert.Equal("2468", fixture.RequestedPin);
        fixture.Generation++;
        fixture.Lock.Lock();
        await settings.OnNavigatedFromAsync();

        fixture.Write.SetResult();
        await write;

        Assert.True(fixture.Lock.IsLockRequired);
        Assert.False(fixture.Lock.IsUnlocked);
        Assert.Equal(typeof(OnboardingViewModel), fixture.ClearedTo);
        Assert.Empty(settings.PinText);
        Assert.Empty(settings.SecurityStatus);
    }

    [Fact]
    public async Task SettingsLifecycleCancellationBeforeMutation_DoesNotUnlockOrPublishOldError()
    {
        var fixture = new Fixture();
        fixture.Lock.Configure(true);
        fixture.Lock.Unlock();
        var settings = fixture.Settings();
        settings.PinText = "2468";
        var write = settings.SavePinLockCommand.ExecuteAsync(null);
        fixture.Generation++;
        fixture.Lock.Lock();
        fixture.Write.SetException(new OperationCanceledException("Ownership changed before acquiring local-data gate."));
        await write;

        Assert.False(fixture.Lock.IsUnlocked);
        Assert.DoesNotContain("failed", settings.SecurityStatus, StringComparison.OrdinalIgnoreCase);
        Assert.Null(fixture.ClearedTo);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SetupPolicyCommittedAfterDeparture_CannotAdvanceOrGrantAccess(bool enabled)
    {
        var fixture = new Fixture();
        fixture.Lock.Configure(false);
        var setup = fixture.Setup();
        await setup.OnNavigatedToAsync();
        setup.EnablePin = enabled;
        setup.Pin = "2468";
        var write = setup.NextCommand.ExecuteAsync(null);
        fixture.Generation++;
        await setup.OnNavigatedFromAsync();
        fixture.Write.SetResult();
        await write;

        Assert.True(fixture.Lock.IsLockRequired);
        Assert.False(fixture.Lock.IsUnlocked);
        Assert.Equal(typeof(OnboardingViewModel), fixture.ClearedTo);
        Assert.Equal((int)QuickStartStep.AppLock, setup.CurrentStepIndex);
        Assert.Empty(setup.Pin);
        Assert.Empty(setup.StatusText);
        Assert.False(setup.IsBusy);
    }

    [Fact]
    public async Task SetupCompletionAfterDeparture_CannotNavigateToHome()
    {
        var fixture = new Fixture { ResumeStep = QuickStartStep.Home };
        var setup = fixture.Setup();
        await setup.OnNavigatedToAsync();
        var finish = setup.NextCommand.ExecuteAsync(null);
        await setup.OnNavigatedFromAsync();
        fixture.Write.SetResult();
        await finish;

        Assert.Null(fixture.ClearedTo);
        Assert.Empty(setup.StatusText);
        Assert.False(setup.IsBusy);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BiometricRationaleAfterLifecycleChange_DoesNotEnableEitherDraft(bool inSetup)
    {
        var fixture = new Fixture();
        if (inSetup)
        {
            var setup = fixture.Setup();
            var toggle = setup.ToggleBiometricCommand.ExecuteAsync(null);
            fixture.Generation++;
            fixture.Approval.SetResult(true);
            await toggle;
            Assert.False(setup.EnableBiometric);
        }
        else
        {
            var settings = fixture.Settings();
            settings.IsBiometricAvailable = true;
            var toggle = settings.ToggleBiometricCommand.ExecuteAsync(null);
            fixture.Generation++;
            fixture.Approval.SetResult(true);
            await toggle;
            Assert.False(settings.IsBiometricEnabled);
        }
    }

    private sealed class Fixture
    {
        public long Generation { get; set; }
        public QuickStartStep ResumeStep { get; init; } = QuickStartStep.AppLock;
        public AppLockState Lock { get; } = new(TimeProvider.System);
        public TaskCompletionSource Write { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Approval { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool? RequestedEnabled { get; private set; }
        public string? RequestedPin { get; private set; }
        public Type? ClearedTo { get; private set; }

        private IPhaseOneSetupService Data => RecordingServiceProxy.Create<IPhaseOneSetupService>((method, args) =>
        {
            if (method.Name == nameof(IPhaseOneSetupService.GetQuickStartProgressAsync))
                return Task.FromResult(new QuickStartProgressDto(2, SetupState.InProgress,
                    QuickStartStepFlags.BaseCurrency | QuickStartStepFlags.StartMethod, (int)ResumeStep,
                    Currency.INR, QuickStartMethod.Empty, new(false, false, false)));
            if (method.Name == nameof(IPhaseOneSetupService.SetPinLockAsync) ||
                method.Name == nameof(IPhaseOneSetupService.SaveQuickStartLockAsync))
            {
                RequestedEnabled = (bool)args![0]!;
                RequestedPin = (string?)args[1];
            }
            else Assert.Equal(nameof(IPhaseOneSetupService.CompleteQuickStartAsync), method.Name);
            return Write.Task;
        });

        private ILocalDataOperationCoordinator Lifecycle => RecordingServiceProxy.Create<ILocalDataOperationCoordinator>((method, _) =>
        {
            Assert.Equal("get_Generation", method.Name);
            return Generation;
        });

        private INavigationService Navigation => RecordingServiceProxy.Create<INavigationService>((method, _) =>
        {
            Assert.Equal(nameof(INavigationService.NavigateAndClear), method.Name);
            ClearedTo = method.GetGenericArguments()[0];
            return null;
        });

        private IBiometricUnlockService Biometrics => RecordingServiceProxy.Create<IBiometricUnlockService>((method, _) =>
        {
            Assert.Equal("get_IsAvailable", method.Name);
            return true;
        });

        private INativeAccessRationaleState Rationale => RecordingServiceProxy.Create<INativeAccessRationaleState>((method, _) =>
            method.Name == nameof(INativeAccessRationaleState.RequestAsync) ? Approval.Task : false);

        public SetupWizardViewModel Setup() => new(Data, Biometrics, Navigation, Lock, Rationale, Lifecycle);

        public SettingsViewModel Settings() => new(null!, Data, null!, null!, null!, Biometrics, null!,
            null!, null!, null!, Navigation, TimeProvider.System, Lock,
            nativeAccessRationale: Rationale, localDataOperations: Lifecycle);
    }
}
