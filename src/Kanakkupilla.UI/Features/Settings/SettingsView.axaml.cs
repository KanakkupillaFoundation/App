using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.Features.Onboarding;
using Kanakkupilla.UI.ViewModels;
#if INNVT_FRAMEWORK_OPENSOURCE
using Avalonia.Layout;
#else
using Innvt.Framework.Abstractions.Onboarding;
using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Avalonia.Controls.Onboarding;
#endif

namespace Kanakkupilla.UI.Views;

public partial class SettingsView : UserControl
{
    private SettingsViewModel? _currentVm;
#if !INNVT_FRAMEWORK_OPENSOURCE
    private InnvtBackupDestinationSettingsView? _backupSettingsView;
    private InnvtExpandableAgreementCard? _termsCard;
    private AppBackupSwitchRequest? _pendingSwitchRequest;
    private CancellationTokenSource? _migrationCts;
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
            or nameof(SettingsViewModel.PreferredBackupResolvedDirectory)
            or nameof(SettingsViewModel.PreferredBackupCadence)
            or nameof(SettingsViewModel.LastBackupUtc)
            or nameof(SettingsViewModel.LastBackupSizeBytes))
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
        if (_backupSettingsView is null)
        {
            var view = new InnvtBackupDestinationSettingsView
            {
                IsSolid = Kanakkupilla.UI.Controls.SolidSurfaceAdaptation.GetIsSolidEffective(this),
                IsReducedMotion = Kanakkupilla.UI.Controls.SolidSurfaceAdaptation.GetIsReducedMotionEffective(this),
            };
            view.BrowseFolderRequested += OnBrowseFolderRequested;
            view.BackupNowRequested += OnBackupNowRequested;
            view.DestinationChangeRequested += OnDestinationChangeRequested;
            view.MigrationCancelledRequested += OnMigrationCancelledRequested;
            view.ConflictResolutionSelected += OnConflictResolutionSelected;
            _backupSettingsView = view;
            SettingsBackupPreferenceHost.Content = view;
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
                IsReducedMotion = Kanakkupilla.UI.Controls.SolidSurfaceAdaptation.GetIsReducedMotionEffective(this),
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
        CancelPendingMigration();

        if (_termsCard is not null)
        {
            _termsCard.ReadFullTermsRequested -= OnReadFullTermsRequested;
            _termsCard = null;
        }

        if (_backupSettingsView is not null)
        {
            _backupSettingsView.BrowseFolderRequested -= OnBrowseFolderRequested;
            _backupSettingsView.BackupNowRequested -= OnBackupNowRequested;
            _backupSettingsView.DestinationChangeRequested -= OnDestinationChangeRequested;
            _backupSettingsView.MigrationCancelledRequested -= OnMigrationCancelledRequested;
            _backupSettingsView.ConflictResolutionSelected -= OnConflictResolutionSelected;
            _backupSettingsView = null;
        }

        _pendingSwitchRequest = null;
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
        if (_backupSettingsView is null)
            return;

        _backupSettingsView.DetectedLocations = Wave33FrameworkBridge.ToFrameworkLocations(
            _currentVm.DetectedBackupLocations);
        _backupSettingsView.ActiveProvider = Wave33FrameworkBridge.ToFrameworkProvider(
            _currentVm.PreferredBackupProvider);
        _backupSettingsView.ActiveDirectoryPath = string.IsNullOrWhiteSpace(_currentVm.PreferredBackupResolvedDirectory)
            ? (_currentVm.DetectedBackupLocations.FirstOrDefault(l => l.Provider == _currentVm.PreferredBackupProvider)?.ResolvedDirectoryPath)
            : _currentVm.PreferredBackupResolvedDirectory;
        _backupSettingsView.ActiveCadence = Wave33FrameworkBridge.ToFrameworkCadence(
            _currentVm.PreferredBackupCadence);
        _backupSettingsView.LastBackupUtc = _currentVm.LastBackupUtc;
        _backupSettingsView.LastBackupSizeBytes = _currentVm.LastBackupSizeBytes;
        if (!string.IsNullOrWhiteSpace(_currentVm.PreferredBackupCustomPath)
            && string.IsNullOrWhiteSpace(_backupSettingsView.PendingCustomFolderPath))
        {
            _backupSettingsView.PendingCustomFolderPath = _currentVm.PreferredBackupCustomPath;
        }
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
        if (_currentVm is null || _backupSettingsView is null)
            return;

        try
        {
            var picked = await _currentVm.PickBackupFolderAsync();
            if (!string.IsNullOrWhiteSpace(picked))
            {
                _backupSettingsView.PendingProvider = InnvtBackupProvider.CustomFolder;
                _backupSettingsView.PendingCustomFolderPath = picked;
            }
        }
        catch (Exception ex)
        {
            _currentVm.BackupStatus = $"Could not open folder picker: {ex.Message}";
        }
    }

    private async void OnBackupNowRequested(object? sender, EventArgs e)
    {
        if (_currentVm is null || _backupSettingsView is null)
            return;

        try
        {
            var outcome = await _currentVm.RunBackupNowAsync();
            _backupSettingsView.StatusResult = Wave33FrameworkBridge.ToFrameworkMigrationResult(outcome);
            SyncHosts();
        }
        catch (Exception ex)
        {
            _backupSettingsView.StatusResult = new InnvtBackupMigrationResult
            {
                Status = InnvtBackupMigrationStatus.Failed,
                Message = $"Encrypted backup failed: {ex.Message}",
            };
        }
    }

    private async void OnDestinationChangeRequested(object? sender, InnvtBackupDestinationChangeRequestedArgs e)
    {
        if (_currentVm is null || _backupSettingsView is null)
            return;

        var req = new AppBackupSwitchRequest(
            Wave33FrameworkBridge.FromFrameworkProvider(e.TargetProvider),
            e.CustomFolderPath,
            Wave33FrameworkBridge.FromFrameworkCadence(e.Cadence),
            Wave33FrameworkBridge.FromFrameworkOldDisposition(e.OldDisposition),
            AppBackupTargetConflictResolution.Prompt);
        _pendingSwitchRequest = req;

        await RunManagedSwitchAsync(req);
    }

    private void OnMigrationCancelledRequested(object? sender, EventArgs e)
        => CancelPendingMigration();

    private async void OnConflictResolutionSelected(object? sender, InnvtBackupTargetConflictResolution e)
    {
        if (_currentVm is null || _backupSettingsView is null || _pendingSwitchRequest is null)
            return;

        var req = _pendingSwitchRequest with
        {
            ConflictResolution = Wave33FrameworkBridge.FromFrameworkConflictResolution(e),
        };

        if (e == InnvtBackupTargetConflictResolution.Cancel)
        {
            try
            {
                var cancelled = await _currentVm.SwitchBackupDestinationAsync(req);
                _backupSettingsView.MigrationSheet.IsOpen = false;
                _backupSettingsView.StatusResult = Wave33FrameworkBridge.ToFrameworkMigrationResult(cancelled);
                _pendingSwitchRequest = null;
            }
            catch (Exception ex)
            {
                _backupSettingsView.StatusResult = new InnvtBackupMigrationResult
                {
                    Status = InnvtBackupMigrationStatus.Failed,
                    Message = ex.Message,
                };
            }

            return;
        }

        await RunManagedSwitchAsync(req);
    }

    private async Task RunManagedSwitchAsync(AppBackupSwitchRequest req)
    {
        if (_currentVm is null || _backupSettingsView is null)
            return;

        CancelPendingMigration();
        var cts = new CancellationTokenSource();
        _migrationCts = cts;
        var view = _backupSettingsView;

        view.MigrationSheet.Mode = InnvtBackupMigrationSheetMode.Progress;
        view.MigrationSheet.TitleText = $"Moving backups to {FormatProviderTitle(req.TargetProvider)}";
        view.MigrationSheet.StageMessage = "Starting pre-flight safety check…";
        view.MigrationSheet.ProgressPercent = 5d;
        view.MigrationSheet.CanCancel = true;
        view.MigrationSheet.IsOpen = true;

        var progress = new Progress<AppBackupMigrationProgress>(p =>
        {
            if (Dispatcher.UIThread.CheckAccess())
            {
                view.MigrationSheet.StageMessage = p.StatusText;
                view.MigrationSheet.ProgressPercent = p.PercentComplete;
            }
            else
            {
                Dispatcher.UIThread.Post(() =>
                {
                    view.MigrationSheet.StageMessage = p.StatusText;
                    view.MigrationSheet.ProgressPercent = p.PercentComplete;
                });
            }
        });

        try
        {
            var outcome = await _currentVm.SwitchBackupDestinationAsync(req, progress, cts.Token);
            if (!ReferenceEquals(_backupSettingsView, view))
                return;

            if (outcome.Status == AppBackupMigrationStatus.TargetBackupConflict && outcome.Conflict is not null)
            {
                view.MigrationSheet.ConflictInfo = Wave33FrameworkBridge.ToFrameworkConflict(outcome.Conflict);
                view.MigrationSheet.Mode = InnvtBackupMigrationSheetMode.ConflictResolution;
                view.MigrationSheet.IsOpen = true;
                view.StatusResult = Wave33FrameworkBridge.ToFrameworkMigrationResult(outcome);
                return;
            }

            view.MigrationSheet.IsOpen = false;
            view.StatusResult = Wave33FrameworkBridge.ToFrameworkMigrationResult(outcome);
            if (outcome.IsSuccess)
            {
                view.IsDestinationPickerOpen = false;
                _pendingSwitchRequest = null;
            }

            SyncHosts();
        }
        catch (OperationCanceledException)
        {
            if (!ReferenceEquals(_backupSettingsView, view))
                return;

            view.MigrationSheet.IsOpen = false;
            view.StatusResult = new InnvtBackupMigrationResult
            {
                Status = InnvtBackupMigrationStatus.Cancelled,
                Message = "Backup destination switch cancelled.",
                RolledBackCleanly = true,
            };
        }
        catch (Exception ex)
        {
            if (!ReferenceEquals(_backupSettingsView, view))
                return;

            view.MigrationSheet.IsOpen = false;
            view.StatusResult = new InnvtBackupMigrationResult
            {
                Status = InnvtBackupMigrationStatus.Failed,
                Message = $"Could not switch backup destination: {ex.Message}",
            };
        }
        finally
        {
            if (ReferenceEquals(_migrationCts, cts))
                _migrationCts = null;
            cts.Dispose();
        }
    }

    private void CancelPendingMigration()
    {
        var cts = Interlocked.Exchange(ref _migrationCts, null);
        if (cts is null)
            return;

        try { cts.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    private static string FormatProviderTitle(AppBackupProvider provider) => provider switch
    {
        AppBackupProvider.LocalOnly => "This Device Only",
        AppBackupProvider.AppleICloudDrive => "Apple iCloud Drive",
        AppBackupProvider.GoogleDrive => "Google Drive",
        AppBackupProvider.OneDrive => "Microsoft OneDrive",
        AppBackupProvider.CustomFolder => "Custom Folder",
        _ => "Backup Folder",
    };
#endif
}
