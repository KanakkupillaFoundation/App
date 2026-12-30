using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class BiometricRationaleTests
{
    [Fact]
    public async Task SettingsOptIn_RequiresExplanationAndCancellationLeavesItOff()
    {
        var rationale = CreateRationale();
        var viewModel = CreateSettings(rationale);
        var toggleUpdates = 0;
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SettingsViewModel.IsBiometricEnabled))
                toggleUpdates++;
        };

        var toggle = viewModel.ToggleBiometricCommand.ExecuteAsync(null);
        Assert.True(rationale.IsVisible);
        Assert.False(viewModel.IsBiometricEnabled);
        rationale.CancelCommand.Execute(null);
        await toggle;

        Assert.False(viewModel.IsBiometricEnabled);
        Assert.True(toggleUpdates > 0);
        Assert.Contains("remains off", viewModel.BiometricAvailabilityText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SettingsOptIn_AcceptsOnceAndExplicitToggleCanDisableIt()
    {
        var rationale = CreateRationale();
        var viewModel = CreateSettings(rationale);

        var enable = viewModel.ToggleBiometricCommand.ExecuteAsync(null);
        rationale.ContinueCommand.Execute(null);
        await enable;

        Assert.True(viewModel.IsBiometricEnabled);
        Assert.False(rationale.IsVisible);

        await viewModel.ToggleBiometricCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsBiometricEnabled);
        Assert.False(rationale.IsVisible);
    }

    [Fact]
    public async Task QuickStartOptIn_UsesTheSameSharedExplanation()
    {
        var rationale = CreateRationale();
        var viewModel = new SetupWizardViewModel(
            new TestSetupService(),
            new AvailableBiometricService(),
            new NullNavigationService(),
            new AppLockState(TimeProvider.System),
            rationale);

        var toggle = viewModel.ToggleBiometricCommand.ExecuteAsync(null);
        Assert.Equal(NativeAccessPurpose.BiometricUnlock, rationale.CurrentPurpose);
        rationale.ContinueCommand.Execute(null);
        await toggle;

        Assert.True(viewModel.EnableBiometric);
        Assert.Contains("prompt appears only", viewModel.BiometricAvailabilityText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task QuickStartCancellation_RepaintsToggleOff()
    {
        var rationale = CreateRationale();
        var viewModel = new SetupWizardViewModel(
            new TestSetupService(),
            new AvailableBiometricService(),
            new NullNavigationService(),
            new AppLockState(TimeProvider.System),
            rationale);
        var toggleUpdates = 0;
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SetupWizardViewModel.EnableBiometric))
                toggleUpdates++;
        };

        var toggle = viewModel.ToggleBiometricCommand.ExecuteAsync(null);
        rationale.CancelCommand.Execute(null);
        await toggle;

        Assert.False(viewModel.EnableBiometric);
        Assert.True(toggleUpdates > 0);
        Assert.Contains("remains off", viewModel.BiometricAvailabilityText, StringComparison.Ordinal);
    }

    private static SettingsViewModel CreateSettings(INativeAccessRationaleState rationale)
    {
        var viewModel = new SettingsViewModel(
            null!, null!, null!, null!, null!, new AvailableBiometricService(), null!, null!, null!,
            null!, null!, TimeProvider.System, null!, nativeAccessRationale: rationale)
        {
            IsBiometricAvailable = true,
        };
        return viewModel;
    }

    private static NativeAccessRationaleState CreateRationale()
        => new(new FallbackLocalizationService());

    private sealed class AvailableBiometricService : IBiometricUnlockService
    {
        public bool IsAvailable => true;
        public Task<bool> AuthenticateAsync(CancellationToken ct = default)
            => Task.FromResult(true);
    }

    private sealed class TestSetupService : SetupServiceStub;

    private sealed class FallbackLocalizationService : ILocalizationService
    {
        public AppLanguage CurrentLanguage => AppLanguage.English;
        public event Action<AppLanguage>? LanguageChanged { add { } remove { } }
        public string GetString(string key, string englishFallback) => englishFallback;
        public void SetLanguage(AppLanguage language) { }
    }

    private sealed class NullNavigationService : INavigationService
    {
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
        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase { }
    }
}
