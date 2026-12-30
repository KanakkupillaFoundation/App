using System.Globalization;
using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Innvt.Framework.Abstractions.Presentation;
using Innvt.Framework.Abstractions.Recovery;
using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Core.Layout;
using Innvt.Framework.Design;
using Innvt.Framework.Modules.Calendar;
using Innvt.Framework.Modules.Chat;
using Kanakkupilla.UI.Controls;
using Kanakkupilla.UI.Recovery;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.Views;
using AdaptiveLayoutPolicy = Kanakkupilla.UI.Services.AdaptiveLayoutPolicy;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class Phase2Wave2FrameworkAdoptionTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Fact]
    public async Task FrostedGlassBridgeAndControls_DefaultToFrostedInLightAndDark_AndFlipSolidOnReducedTransparencyOrHighContrast()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Phase2Wave2FrameworkAdoptionTests));
        await session.Dispatch(() =>
        {
            var app = Avalonia.Application.Current!;
            foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                Assert.True(app.Resources.TryGetResource("InnvtGlassBrush", variant, out var glassRes));
                Assert.True(app.Resources.TryGetResource("InnvtSolidGlassBrush", variant, out var solidRes));
                var glassBrush = Assert.IsAssignableFrom<ISolidColorBrush>(glassRes);
                var solidBrush = Assert.IsAssignableFrom<ISolidColorBrush>(solidRes);
                Assert.True(glassBrush.Color.A < 255, $"Expected translucent frosted glass alpha in {variant}.");
                Assert.Equal(255, solidBrush.Color.A);
            }

            var childLabel = new TextBlock { Text = "Crisp frosted label" };
            var surface = new GlassSurface { Child = childLabel };
            var shell = new AdaptiveShell { PrimaryContent = new TextBlock { Text = "Primary" } };
            var banner = new FormRecoveryBanner { Title = "Draft" };
            var calendar = new CalendarView();
            var chat = new ChatView();

            var root = new StackPanel();
            root.Children.Add(surface);
            root.Children.Add(shell);
            root.Children.Add(banner);
            root.Children.Add(calendar);
            root.Children.Add(chat);

            var window = new Window
            {
                RequestedThemeVariant = ThemeVariant.Light,
                Width = 600,
                Height = 500,
                Content = root,
            };

            var source = new FakePreferencesSource(new(ReducedMotion: false, ReducedTransparency: false, HighContrast: false));
            var accessor = new HostTopLevelAccessor();
            using var presenter = new PresentationPreferencesPresenter(source);
            using var lease = new PresentationClassLease(accessor, presenter);

            try
            {
                window.Show();
                using var rootLease = accessor.Attach(root);
                lease.SetActive(true);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                Assert.DoesNotContain("solid-surface", window.Classes);
                Assert.False(surface.IsSolid);
                Assert.False(shell.IsSolid);
                Assert.False(banner.IsSolid);
                Assert.False(calendar.IsSolid);
                Assert.False(chat.IsSolid);
                Assert.Equal(GlassMaterialMode.FrostedDefault, surface.EffectiveMaterialMode);
                Assert.Equal(DesignMetrics.GlassBlurRadius, surface.EffectiveBlurRadius);
                Assert.Null(childLabel.Effect);

                window.RequestedThemeVariant = ThemeVariant.Dark;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal(GlassMaterialMode.FrostedDefault, surface.EffectiveMaterialMode);

                source.Set(new(ReducedMotion: false, ReducedTransparency: true, HighContrast: false));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                Assert.Contains("solid-surface", window.Classes);
                Assert.True(surface.IsSolid);
                Assert.True(shell.IsSolid);
                Assert.True(banner.IsSolid);
                Assert.True(calendar.IsSolid);
                Assert.True(chat.IsSolid);
                Assert.Equal(GlassMaterialMode.SolidReducedTransparency, surface.EffectiveMaterialMode);
                Assert.Equal(0d, surface.EffectiveBlurRadius);
                Assert.Equal(default, surface.BoxShadow);

                source.Set(new(ReducedMotion: false, ReducedTransparency: false, HighContrast: true));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                Assert.Contains("solid-surface", window.Classes);
                Assert.Contains("high-contrast", window.Classes);
                Assert.True(surface.IsSolid);
                Assert.True(shell.IsSolid);
                Assert.True(banner.IsSolid);
                Assert.True(calendar.IsSolid);
                Assert.True(chat.IsSolid);

                source.Set(new(ReducedMotion: false, ReducedTransparency: false, HighContrast: false));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                Assert.DoesNotContain("solid-surface", window.Classes);
                Assert.False(surface.IsSolid);
                Assert.False(shell.IsSolid);
                Assert.False(banner.IsSolid);
                Assert.False(calendar.IsSolid);
                Assert.False(chat.IsSolid);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task MultiDeviceLayoutPolicyAndDashboardView_HonorMetrics34AndContinuityEnvelope()
    {
        Assert.Equal(DeviceFormFactorClass.Watch, AdaptiveLayoutPolicy.ClassifyFormFactor(new ViewportGeometry(220, 260)));
        Assert.Equal(DeviceFormFactorClass.PhoneCompact, AdaptiveLayoutPolicy.ClassifyFormFactor(new ViewportGeometry(390, 844)));
        Assert.Equal(DeviceFormFactorClass.TabletMedium, AdaptiveLayoutPolicy.ClassifyFormFactor(new ViewportGeometry(720, 1024)));
        Assert.Equal(DeviceFormFactorClass.DesktopExpanded, AdaptiveLayoutPolicy.ClassifyFormFactor(new ViewportGeometry(1200, 800)));
        Assert.Equal(DeviceFormFactorClass.FoldableDualPane,
            AdaptiveLayoutPolicy.ClassifyFormFactor(new ViewportGeometry(880, 900, HingeGap: 24, IsFoldableSpanning: true)));
        Assert.Equal(DeviceFormFactorClass.SpatialWindow,
            AdaptiveLayoutPolicy.ClassifyFormFactor(new ViewportGeometry(1280, 800, IsSpatial: true)));

        Assert.Equal(40d, AdaptiveLayoutPolicy.GetRecommendedMinTouchTarget(DeviceFormFactorClass.Watch));
        Assert.Equal(10d, AdaptiveLayoutPolicy.GetRecommendedContentPadding(DeviceFormFactorClass.Watch));
        Assert.Equal(48d, AdaptiveLayoutPolicy.GetRecommendedMinTouchTarget(DeviceFormFactorClass.PhoneCompact));
        Assert.Equal(24d, AdaptiveLayoutPolicy.GetRecommendedHingeGap(new ViewportGeometry(880, 900, IsFoldableSpanning: true)));
        Assert.Equal(32d, AdaptiveLayoutPolicy.GetRecommendedWindowCornerRadius(DeviceFormFactorClass.SpatialWindow));

        var envelope = AdaptiveLayoutPolicy.CreateContinuityEnvelope(
            routeKey: "accounts/detail",
            formFactor: DeviceFormFactorClass.FoldableDualPane,
            capturedAtUtc: new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero),
            selectionId: "acc-1");
        Assert.Equal("kanakkupilla", envelope.AppId);
        Assert.Equal(DeviceContinuityValidationStatus.Valid, envelope.Validate());

        await using var session = HeadlessUnitTestSession.StartNew(typeof(Phase2Wave2FrameworkAdoptionTests));
        await session.Dispatch(() =>
        {
            var dashboard = new DashboardView();
            var spatialShell = Assert.IsType<InnvtSpatialShell>(dashboard.FindControl<InnvtSpatialShell>("SpatialShell"));
            var adaptiveShell = new AdaptiveShell { Breakpoints = AdaptiveLayoutPolicy.KanakkupillaShellBreakpoints };
            var root = new StackPanel { Children = { dashboard, adaptiveShell } };
            var window = new Window { Width = 1200, Height = 800, Content = root };
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                Assert.False(spatialShell.IsSolid);
                Assert.False(adaptiveShell.IsSolid);
                adaptiveShell.DeviceProfile = AdaptiveLayoutPolicy.ToShellDeviceProfile(AdaptiveLayoutPolicy.ClassifyFormFactor(new ViewportGeometry(880, 900, HingeGap: 24, IsFoldableSpanning: true)));
                adaptiveShell.FoldableHingeGap = AdaptiveLayoutPolicy.GetRecommendedHingeGap(new ViewportGeometry(880, 900, HingeGap: 24, IsFoldableSpanning: true));
                Assert.Equal(ShellDeviceProfile.Foldable, adaptiveShell.DeviceProfile);
                Assert.Equal(24d, adaptiveShell.EffectiveHingeGap);

                adaptiveShell.DeviceProfile = AdaptiveLayoutPolicy.ToShellDeviceProfile(AdaptiveLayoutPolicy.ClassifyFormFactor(new ViewportGeometry(220, 260)));
                Assert.Equal(ShellDeviceProfile.Watch, adaptiveShell.DeviceProfile);

                adaptiveShell.DeviceProfile = AdaptiveLayoutPolicy.ToShellDeviceProfile(AdaptiveLayoutPolicy.ClassifyFormFactor(new ViewportGeometry(390, 844)));
                adaptiveShell.FoldableHingeGap = 0d;
                Assert.Equal(ShellDeviceProfile.Standard, adaptiveShell.DeviceProfile);
                Assert.Equal(0d, adaptiveShell.EffectiveHingeGap);

                window.Classes.Add("solid-surface");
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.True(spatialShell.IsSolid);
                Assert.True(adaptiveShell.IsSolid);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task FormRecoveryPanel_UsesGlassSurfaceAndProjectsSixStateFormRecoveryBanner()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Phase2Wave2FrameworkAdoptionTests));
        await session.Dispatch(() =>
        {
            var presentation = new StubFormRecoveryPresentation();
            var panel = new FormRecoveryPanel { DataContext = presentation };
            var window = new Window { Width = 520, Height = 360, Content = panel };
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var surface = Assert.IsType<GlassSurface>(panel.FindControl<GlassSurface>("RecoverySurface"));
                var banner = Assert.IsType<FormRecoveryBanner>(panel.FindControl<FormRecoveryBanner>("RecoveryStatusBanner"));
                Assert.False(surface.IsSolid);
                Assert.False(banner.IsSolid);
                Assert.Equal(FormRecoveryRecordKind.NeverSaved, banner.RecordKind);
                Assert.Equal(FormRecoveryOutcomeKind.DiscardConfirm, banner.OutcomeKind);

                presentation.Update(FormRecoveryPresentationMapper.Project(
                    hasSavedBaseline: true,
                    completion: FormRecoveryCompletion.CurrentObservation,
                    hasUnresolvedUnknown: false,
                    isWorking: false,
                    keepEditingSelected: true));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal(FormRecoveryRecordKind.SavedBaseline, banner.RecordKind);
                Assert.Equal(FormRecoveryOutcomeKind.KeepEditing, banner.OutcomeKind);

                presentation.Update(FormRecoveryPresentationMapper.Project(
                    hasSavedBaseline: true,
                    completion: FormRecoveryCompletion.HeldUnknown,
                    hasUnresolvedUnknown: true,
                    isWorking: true));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal(FormRecoveryOutcomeKind.UnknownRetained, banner.OutcomeKind);
                Assert.True(banner.IsWorking);

                window.Classes.Add("solid-surface");
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.True(surface.IsSolid);
                Assert.True(banner.IsSolid);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task DateTimeFieldAndConverter_AdoptSharedFieldAcrossAssetBudgetAndGoalEditors()
    {
        var converter = new DateTimeOffsetToDateTimeConverter();
        var dto = new DateTimeOffset(2026, 12, 8, 9, 30, 0, TimeSpan.FromHours(5.5));
        var converted = Assert.IsType<DateTime>(converter.Convert(dto, typeof(DateTime?), null, CultureInfo.InvariantCulture));
        Assert.Equal(new DateTime(2026, 12, 8), converted);

        var convertedBack = Assert.IsType<DateTimeOffset>(
            converter.ConvertBack(new DateTime(2026, 12, 8), typeof(DateTimeOffset), null, CultureInfo.InvariantCulture));
        Assert.Equal(new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero), convertedBack);
        Assert.Equal(BindingOperations.DoNothing, converter.ConvertBack(null, typeof(DateTimeOffset), null, CultureInfo.InvariantCulture));
        Assert.Null(converter.ConvertBack(null, typeof(DateTimeOffset?), null, CultureInfo.InvariantCulture));

        await using var session = HeadlessUnitTestSession.StartNew(typeof(Phase2Wave2FrameworkAdoptionTests));
        await session.Dispatch(() =>
        {
            VerifyFields(new AssetEditorView(), ["ValuationDateField"]);
            VerifyFields(new AddEditBudgetView(), ["BudgetStartDateField", "BudgetEndDateField"]);
            VerifyFields(new AddEditGoalView(), ["GoalStartDateField", "GoalTargetDateField"]);
        }, CancellationToken.None);

        static void VerifyFields(UserControl view, string[] expectedNames)
        {
            var window = new Window { Width = 600, Height = 800, Content = view };
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                foreach (var name in expectedNames)
                {
                    var field = Assert.IsType<DateTimeField>(view.FindControl<DateTimeField>(name));
                    var datePicker = Assert.IsType<CalendarDatePicker>(field.DateInput);
                    Assert.True(datePicker.MinHeight >= DesignMetrics.MinTouchSize);
                    Assert.True(datePicker.MinWidth >= DesignMetrics.SidebarWidth);
                    Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(datePicker)));
                }
            }
            finally
            {
                window.Close();
            }
        }
    }

    [Fact]
    public async Task MainViewHomeViewAndUnifiedAgendaView_UseGlassSurfaceChrome()
    {
        var mainView = new MainView();
        var rationaleSurface = Assert.IsType<GlassSurface>(mainView.FindControl<GlassSurface>("NativeAccessRationaleSurface"));
        Assert.False(rationaleSurface.IsSolid);

        await using var session = HeadlessUnitTestSession.StartNew(typeof(Phase2Wave2FrameworkAdoptionTests));
        await session.Dispatch(() =>
        {
            var homeView = new HomeView();
            var agendaView = new UnifiedAgendaView();
            var host = new StackPanel();
            host.Children.Add(homeView);
            host.Children.Add(agendaView);

            var window = new Window { Width = 800, Height = 900, Content = host };
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var homeAgendaSurface = Assert.IsType<GlassSurface>(homeView.FindControl<GlassSurface>("HomeAgendaSection"));
                var unifiedAgendaSurface = Assert.Single(agendaView.GetVisualDescendants().OfType<GlassSurface>());
                Assert.Contains("AgendaSurface", unifiedAgendaSurface.Classes);

                Assert.False(homeAgendaSurface.IsSolid);
                Assert.False(unifiedAgendaSurface.IsSolid);

                window.Classes.Add("solid-surface");
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                Assert.True(homeAgendaSurface.IsSolid);
                Assert.True(unifiedAgendaSurface.IsSolid);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    private sealed class FakePreferencesSource(SystemPresentationPreferencesSnapshot initial)
        : ISystemPresentationPreferencesSource
    {
        private SystemPresentationPreferencesSnapshot _snapshot = initial;
        public SystemPresentationPreferencesSnapshot Snapshot => _snapshot;
        public event EventHandler? Changed;
        public void Refresh() { }
        public void Set(SystemPresentationPreferencesSnapshot next)
        {
            _snapshot = next;
            Changed?.Invoke(this, EventArgs.Empty);
        }
        public void Dispose() { }
    }

    private sealed class StubFormRecoveryPresentation : ObservableObject, IFormRecoveryPresentation
    {
        private FormRecoveryBannerProjection _projection = new(
            FormRecoveryRecordKind.NeverSaved,
            FormRecoveryOutcomeKind.DiscardConfirm,
            IsWorking: false);

        public IAsyncRelayCommand ReadCommand { get; } = new AsyncRelayCommand(() => Task.CompletedTask);
        public IAsyncRelayCommand KeepCommand { get; } = new AsyncRelayCommand(() => Task.CompletedTask);
        public IAsyncRelayCommand DiscardCommand { get; } = new AsyncRelayCommand(() => Task.CompletedTask);
        public IRelayCommand ResumeCommand { get; } = new RelayCommand(() => { });
        public bool IsBusy => _projection.IsWorking;
        public bool CanResume => _projection.OutcomeKind == FormRecoveryOutcomeKind.KeepEditing;
        public string Status => "Recovery status";
        public FormRecoveryBannerProjection BannerProjection => _projection;

        public void Update(FormRecoveryBannerProjection next)
        {
            _projection = next;
            OnPropertyChanged(string.Empty);
        }
    }
}
