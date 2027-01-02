using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.Features.Onboarding;
using Kanakkupilla.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
#if INNVT_FRAMEWORK_OPENSOURCE
using Innvt.Framework.Contracts.Avalonia;
using Innvt.Framework.Contracts.Onboarding;
#else
using Innvt.Framework.Abstractions.Onboarding;
using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Avalonia.Presentation;
#endif

namespace Kanakkupilla.UI.Views;

public partial class OnboardingView : UserControl
{
    private const double GradientStop1 = 0.3;
    private const double GradientStop2 = 0.6;
    private const double CompactLayoutBreakpoint = 600;

    private static readonly Lazy<ILogger?> LazyLogger = new(
        () => App.Services?.GetService<ILogger<OnboardingView>>());
    private static ILogger? Logger => LazyLogger.Value;

    private OnboardingViewModel? _currentVm;
    private bool? _isCompactLayout;
#if INNVT_FRAMEWORK_OPENSOURCE
    private InnvtOssOnboardingView? _ossHost;
#else
    private InnvtOnboardingFlowHost? _flowHost;
#endif

    public OnboardingView()
    {
        InitializeComponent();
#if !INNVT_FRAMEWORK_OPENSOURCE
        InnvtOverlayDragHelper.AttachBackdropWindowDrag(OnboardingRootPanel);
        InnvtOverlayDragHelper.AttachBackdropWindowDrag(LoadingShellScroller);
#endif
        DataContextChanged += OnDataContextChanged;
        SizeChanged += OnSizeChanged;
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);

        DataContextChanged -= OnDataContextChanged;
        SizeChanged -= OnSizeChanged;

        DetachFlowHost();

        if (_currentVm is not null)
        {
            _currentVm.PropertyChanged -= OnViewModelPropertyChanged;
            _currentVm = null;
        }
    }

    private void OnSizeChanged(object? sender, SizeChangedEventArgs e)
        => ApplyResponsiveLayout(e.NewSize.Width);

    internal void ApplyResponsiveLayout(double viewportWidth)
    {
        if (double.IsNaN(viewportWidth) || viewportWidth <= 0)
            return;

        var isCompact = viewportWidth < CompactLayoutBreakpoint;
        if (_isCompactLayout == isCompact)
            return;
        _isCompactLayout = isCompact;

        if (isCompact)
        {
            OnboardingOuterGrid.Margin = new Thickness(12, 20, 12, 24);
            WelcomeHeroCard.Padding = new Thickness(18);
        }
        else
        {
            OnboardingOuterGrid.Margin = new Thickness(24, 44, 24, 32);
            WelcomeHeroCard.Padding = new Thickness(32);
        }

        SyncFlowHostState();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_currentVm is not null)
        {
            _currentVm.PropertyChanged -= OnViewModelPropertyChanged;
            _currentVm = null;
        }

        if (DataContext is OnboardingViewModel vm)
        {
            _currentVm = vm;
            vm.PropertyChanged += OnViewModelPropertyChanged;
            UpdateGradient();
            UpdateIcon();
            EnsureFlowHost();
            SyncFlowHostState();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OnboardingViewModel.CurrentTip))
        {
            UpdateGradient();
            UpdateIcon();
            return;
        }

        if (e.PropertyName is nameof(OnboardingViewModel.IsFirstRunOnboardingActive)
            or nameof(OnboardingViewModel.DetectedBackupLocations)
            or nameof(OnboardingViewModel.SelectedBackupProvider)
            or nameof(OnboardingViewModel.BackupCustomPath)
            or nameof(OnboardingViewModel.SelectedBackupCadence))
        {
            if (_currentVm?.IsFirstRunOnboardingActive == true)
                EnsureFlowHost();
            SyncFlowHostState();
        }
    }

    private void EnsureFlowHost()
    {
#if INNVT_FRAMEWORK_OPENSOURCE
        if (_ossHost is not null)
            return;

        var ossHost = new InnvtOssOnboardingView(
            "Kanakkupilla",
            KanakkupillaOnboardingContent.Headline,
            KanakkupillaOnboardingContent.FullTermsAndPrivacyText);
        ossHost.Completed += OnOssOnboardingCompleted;
        _ossHost = ossHost;
        Wave33OnboardingHost.Content = ossHost;
#else
        if (_flowHost is not null)
            return;

        var host = new InnvtOnboardingFlowHost
        {
            AppDisplayName = "Kanakkupilla",
            LogoContent = OnboardingLogoHelper.CreateLogoBadge(56),
            Headline = KanakkupillaOnboardingContent.Headline,
            Subtitle = KanakkupillaOnboardingContent.Subtitle,
            StoryItems = KanakkupillaOnboardingContent.ToFrameworkStoryItems(),
            TermsSummary = KanakkupillaOnboardingContent.TermsSummary,
            FullAgreementText = KanakkupillaOnboardingContent.FullTermsAndPrivacyText,
            FullTermsBody = KanakkupillaOnboardingContent.FullTermsAndPrivacyText,
            FullTermsUrl = KanakkupillaOnboardingContent.LegalTermsUrl,
            TermsHighlights = KanakkupillaOnboardingContent.ToFrameworkTermsHighlights(),
            ProductQuickStartContent = null,
            FinishButtonText = "Finish Setup",
            IsFinishButtonSecondary = false,
            HideStepBackWhenInlineBackActive = false,
            IsSolid = Kanakkupilla.UI.Controls.SolidSurfaceAdaptation.GetIsSolidEffective(this),
            IsReducedMotion = Kanakkupilla.UI.Controls.SolidSurfaceAdaptation.GetIsReducedMotionEffective(this),
        };
        host.BrowseFolderRequested += OnBrowseFolderRequested;
        host.OnboardingCompleted += OnFlowHostCompleted;
        _flowHost = host;
        Wave33OnboardingHost.Content = host;
#endif
    }

    private void DetachFlowHost()
    {
#if INNVT_FRAMEWORK_OPENSOURCE
        if (_ossHost is not null)
        {
            _ossHost.Completed -= OnOssOnboardingCompleted;
            _ossHost = null;
        }
#else
        if (_flowHost is not null)
        {
            _flowHost.BrowseFolderRequested -= OnBrowseFolderRequested;
            _flowHost.OnboardingCompleted -= OnFlowHostCompleted;
            _flowHost = null;
        }
#endif
        Wave33OnboardingHost.Content = null;
    }

    private void SyncFlowHostState()
    {
        if (_currentVm is null)
            return;

#if !INNVT_FRAMEWORK_OPENSOURCE
        if (_flowHost is null)
            return;

        _flowHost.DetectedLocations = Wave33FrameworkBridge.ToFrameworkLocations(_currentVm.DetectedBackupLocations);
        _flowHost.SelectedBackupProvider = Wave33FrameworkBridge.ToFrameworkProvider(_currentVm.SelectedBackupProvider);
        _flowHost.BackupCustomPath = _currentVm.BackupCustomPath ?? string.Empty;
        _flowHost.SelectedBackupCadence = Wave33FrameworkBridge.ToFrameworkCadence(_currentVm.SelectedBackupCadence);
#endif
    }

#if INNVT_FRAMEWORK_OPENSOURCE
    private void OnOssOnboardingCompleted(object? sender, InnvtContractBackupProvider provider)
    {
        if (_currentVm is null)
            return;

        var mapped = provider switch
        {
            InnvtContractBackupProvider.AppleICloudDrive => AppBackupProvider.AppleICloudDrive,
            InnvtContractBackupProvider.GoogleDrive => AppBackupProvider.GoogleDrive,
            InnvtContractBackupProvider.OneDrive => AppBackupProvider.OneDrive,
            InnvtContractBackupProvider.CustomFolder => AppBackupProvider.CustomFolder,
            _ => AppBackupProvider.LocalOnly,
        };
        _currentVm.CompleteFirstRunOnboarding(mapped, _ossHost?.CustomFolderPath, AppBackupCadence.Daily);
    }
#else
    private async void OnBrowseFolderRequested(object? sender, EventArgs e)
    {
        if (_currentVm is null || _flowHost is null)
            return;

        try
        {
            var picked = await _currentVm.BrowseBackupFolderAsync();
            if (!string.IsNullOrWhiteSpace(picked))
                _flowHost.BackupCustomPath = picked;
        }
        catch (Exception ex)
        {
            Logger?.LogWarning(ex, "Backup folder picker failed during onboarding");
        }
    }

    private void OnFlowHostCompleted(object? sender, InnvtOnboardingCompletionArgs e)
    {
        _currentVm?.CompleteFirstRunOnboarding(
            Wave33FrameworkBridge.FromFrameworkProvider(e.BackupProvider),
            e.BackupCustomPath,
            Wave33FrameworkBridge.FromFrameworkCadence(e.BackupCadence));
    }
#endif

    private void UpdateGradient()
    {
        if (DataContext is not OnboardingViewModel vm || vm.CurrentTip is null)
            return;

        try
        {
            var startColor = Color.Parse(vm.CurrentTip.GradientStart);
            var endColor = Color.Parse(vm.CurrentTip.GradientEnd);

            var midColor1 = Color.FromRgb(
                Lerp(startColor.R, endColor.R, 1.0 / 3.0),
                Lerp(startColor.G, endColor.G, 1.0 / 3.0),
                Lerp(startColor.B, endColor.B, 1.0 / 3.0));
            var midColor2 = Color.FromRgb(
                Lerp(startColor.R, endColor.R, 2.0 / 3.0),
                Lerp(startColor.G, endColor.G, 2.0 / 3.0),
                Lerp(startColor.B, endColor.B, 2.0 / 3.0));

            GradientBackground.Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(startColor, 0),
                    new GradientStop(midColor1, GradientStop1),
                    new GradientStop(midColor2, GradientStop2),
                    new GradientStop(endColor, 1),
                }
            };
        }
        catch (Exception ex)
        {
            Logger?.LogWarning(ex, "Gradient update failed");
        }
    }

    private void UpdateIcon()
    {
        if (DataContext is not OnboardingViewModel vm || vm.CurrentTip is null)
            return;

        try
        {
            var iconKey = vm.CurrentTip.IconKey;
            var geometry = this.TryFindResource(iconKey, out var resource)
                ? resource as Geometry
                : null;
            CategoryIcon.TrySetIconKey(iconKey, geometry);
        }
        catch (Exception ex)
        {
            Logger?.LogWarning(ex, "Icon update failed");
        }
    }

    private static byte Lerp(byte from, byte to, double t)
        => (byte)Math.Round(from + (to - from) * t);
}
