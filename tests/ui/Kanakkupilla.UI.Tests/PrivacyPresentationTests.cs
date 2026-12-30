using Avalonia.Automation;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.Controls;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class PrivacyPresentationTests
{
    [Fact]
    public void SensitiveTextBlock_ReplacesVisualAndAccessibilityTextWithoutMutatingSource()
    {
        const string source = "INR 12,345.67";
        var control = new SensitiveTextBlock { SensitiveText = source };

        Assert.Equal(source, control.Text);

        PrivacyPresentation.SetAreAmountsHidden(control, true);

        Assert.Equal(source, control.SensitiveText);
        Assert.Equal("Amount hidden", control.Text);
        Assert.Equal("Amount hidden", control.GetValue(AutomationProperties.NameProperty));

        PrivacyPresentation.SetAreAmountsHidden(control, false);
        Assert.Equal(source, control.Text);
    }

    [Fact]
    public void SensitiveTextBlock_PreservesNonAmountContextWhenMaskingIsDisabled()
    {
        const string source = "No subscriptions tracked";
        var control = new SensitiveTextBlock
        {
            SensitiveText = source,
            MaskWhenHidden = false,
        };

        PrivacyPresentation.SetAreAmountsHidden(control, true);

        Assert.Equal(source, control.Text);
        Assert.Equal(source, control.GetValue(AutomationProperties.NameProperty));
    }

    [Fact]
    public async Task SettingsToggle_PersistsAndUpdatesSharedPresentationStateImmediately()
    {
        var preferences = new RecordingPrivacyPreferences();
        var state = new PrivacyPresentationState();
        var viewModel = new SettingsViewModel(
            themeService: null!,
            setupService: null!,
            backupService: null!,
            personalDataExportService: null!,
            userFileService: null!,
            biometricUnlockService: null!,
            localizationService: null!,
            fontScalePreferences: null!,
            fontScaleService: null!,
            preferenceResetService: null!,
            navigationService: null!,
            timeProvider: TimeProvider.System,
            lockState: null!,
            privacyPresentationPreferences: preferences,
            privacyPresentationState: state);

        await viewModel.ToggleAmountVisibilityCommand.ExecuteAsync(null);

        Assert.True(preferences.AreAmountsHidden);
        Assert.True(viewModel.AreAmountsHidden);
        Assert.True(state.AreAmountsHidden);
        Assert.Contains("Stored data and exports are unchanged", viewModel.PrivacyPresentationStatus);

        await viewModel.ToggleAmountVisibilityCommand.ExecuteAsync(null);

        Assert.False(preferences.AreAmountsHidden);
        Assert.False(viewModel.AreAmountsHidden);
        Assert.False(state.AreAmountsHidden);
    }

    private sealed class RecordingPrivacyPreferences : IPrivacyPresentationPreferenceService
    {
        public bool AreAmountsHidden { get; private set; }

        public Task<bool> GetAmountsHiddenAsync(CancellationToken ct = default)
            => Task.FromResult(AreAmountsHidden);

        public Task SetAmountsHiddenAsync(bool hidden, CancellationToken ct = default)
        {
            AreAmountsHidden = hidden;
            return Task.CompletedTask;
        }
    }
}
