using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.Features.Onboarding;
using Kanakkupilla.UI.ViewModels;
#if INNVT_FRAMEWORK_OPENSOURCE
using Avalonia.Layout;
#else
using Innvt.Framework.Avalonia.Controls;
#endif

namespace Kanakkupilla.UI.Views;

public partial class SettingsView : UserControl
{
    private SettingsViewModel? _currentVm;
#if !INNVT_FRAMEWORK_OPENSOURCE
    private InnvtBackupPreferenceStep? _backupPreferenceStep;
    private InnvtExpandableAgreementCard? _termsCard;
#endif

    public SettingsView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);
        DataContextChanged -= OnDataContextChanged;
        DetachHosts();
        if (_currentVm is not null)
        {
            _currentVm.PropertyChanged -= OnViewModelPropertyChanged;
            _currentVm = null;
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_currentVm is not null)
        {
            _currentVm.PropertyChanged -= OnViewModelPropertyChanged;
            _currentVm = null;
        }

        if (DataContext is SettingsViewModel vm)
        {
            _currentVm = vm;
            vm.PropertyChanged += OnViewModelPropertyChanged;
            EnsureHosts();
            SyncHosts();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SettingsViewModel.DetectedBackupLocations)
            or nameof(SettingsViewModel.PreferredBackupProvider)
            or nameof(SettingsViewModel.PreferredBackupCustomPath)
            or nameof(SettingsViewModel.PreferredBackupCadence))
        {
            SyncHosts();
        }
    }

    private void EnsureHosts()
    {
#if INNVT_FRAMEWORK_OPENSOURCE
        if (SettingsBackupPreferenceHost.Content is null)
            SettingsBackupPreferenceHost.Content = BuildOssBackupPanel();
        if (SettingsTermsHost.Content is null)
            SettingsTermsHost.Content = new Expander
            {
                Header = "Terms & Privacy Agreement",
                IsExpanded = false,
                Content = new TextBlock
                {
                    Text = KanakkupillaOnboardingContent.FullTermsAndPrivacyText,
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                },
            };
#else
        if (_backupPreferenceStep is null)
        {
            var step = new InnvtBackupPreferenceStep
            {
                ShowBackButton = false,
                ContinueButtonText = "Save backup destination",
                SetupLaterButtonText = "Use This Device Only",
            };
            step.BrowseFolderRequested += OnBrowseFolderRequested;
            step.ContinueRequested += OnContinueRequested;
            step.SetupLaterRequested += OnSetupLaterRequested;
            _backupPreferenceStep = step;
            SettingsBackupPreferenceHost.Content = step;
        }

        if (_termsCard is null)
        {
            var card = new InnvtExpandableAgreementCard
            {
                SummaryText = KanakkupillaOnboardingContent.TermsSummary,
                FullAgreementText = KanakkupillaOnboardingContent.FullTermsAndPrivacyText,
                FullTermsBody = KanakkupillaOnboardingContent.FullTermsAndPrivacyText,
                FullTermsUrl = KanakkupillaOnboardingContent.LegalTermsUrl,
                TermsHighlights = KanakkupillaOnboardingContent.ToFrameworkTermsHighlights(),
                IsExpanded = false,
            };
            card.ReadFullTermsRequested += OnReadFullTermsRequested;
            _termsCard = card;
            SettingsTermsHost.Content = card;
        }
#endif
    }

    private void OnReadFullTermsRequested(object? sender, EventArgs e)
        => _currentVm?.OpenTermsAgreementCommand.Execute(null);

    private void DetachHosts()
    {
#if !INNVT_FRAMEWORK_OPENSOURCE
        if (_termsCard is not null)
        {
            _termsCard.ReadFullTermsRequested -= OnReadFullTermsRequested;
            _termsCard = null;
        }

        if (_backupPreferenceStep is not null)
        {
            _backupPreferenceStep.BrowseFolderRequested -= OnBrowseFolderRequested;
            _backupPreferenceStep.ContinueRequested -= OnContinueRequested;
            _backupPreferenceStep.SetupLaterRequested -= OnSetupLaterRequested;
            _backupPreferenceStep = null;
        }

        _termsCard = null;
#endif
        SettingsBackupPreferenceHost.Content = null;
        SettingsTermsHost.Content = null;
    }

    private void SyncHosts()
    {
        if (_currentVm is null)
            return;

#if !INNVT_FRAMEWORK_OPENSOURCE
        if (_backupPreferenceStep is null)
            return;

        _backupPreferenceStep.DetectedLocations = Wave33FrameworkBridge.ToFrameworkLocations(
            _currentVm.DetectedBackupLocations);
        _backupPreferenceStep.SelectedProvider = Wave33FrameworkBridge.ToFrameworkProvider(
            _currentVm.PreferredBackupProvider);
        _backupPreferenceStep.CustomFolderPath = _currentVm.PreferredBackupCustomPath;
        _backupPreferenceStep.SelectedCadence = Wave33FrameworkBridge.ToFrameworkCadence(
            _currentVm.PreferredBackupCadence);
#endif
    }

#if INNVT_FRAMEWORK_OPENSOURCE
    private Control BuildOssBackupPanel()
    {
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new Button
        {
            Content = "Choose Custom Folder...",
            Command = _currentVm?.BrowseBackupDestinationFolderCommand,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        });
        panel.Children.Add(new TextBlock
        {
            Text = "Innvt One Cloud Sync — Coming Soon (Paid Subscription)",
            FontSize = 12,
        });
        return panel;
    }
#else
    private async void OnBrowseFolderRequested(object? sender, EventArgs e)
    {
        if (_currentVm is null || _backupPreferenceStep is null)
            return;

        var picked = await _currentVm.PickBackupFolderAsync();
        if (!string.IsNullOrWhiteSpace(picked))
            _backupPreferenceStep.CustomFolderPath = picked;
    }

    private void OnContinueRequested(object? sender, EventArgs e)
    {
        if (_currentVm is null || _backupPreferenceStep is null)
            return;

        _currentVm.SaveBackupDestinationSelection(
            Wave33FrameworkBridge.FromFrameworkProvider(_backupPreferenceStep.SelectedProvider),
            _backupPreferenceStep.CustomFolderPath,
            Wave33FrameworkBridge.FromFrameworkCadence(_backupPreferenceStep.SelectedCadence));
    }

    private void OnSetupLaterRequested(object? sender, EventArgs e)
        => _currentVm?.ResetBackupDestinationToLocal();
#endif
}
