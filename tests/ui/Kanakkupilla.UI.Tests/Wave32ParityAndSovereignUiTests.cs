// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using System.Collections.Immutable;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Innvt.Framework.AI.Abstractions;
using Innvt.Framework.Abstractions.Presentation;
using Innvt.Framework.Abstractions.Services;
using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Avalonia.Presentation;
using Innvt.Framework.Modules.Calendar;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Controls;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Views;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class Wave32ParityAndSovereignUiTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Fact]
    public async Task SovereignBaselineView_RendersWave21Controls_TogglesMatrices_AndEnforcesFailClosedDialog()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave32ParityAndSovereignUiTests));
        await session.Dispatch<bool>(async () =>
        {
            var service = new TestSovereignBaselineService();
            var unattachedVm = new SovereignBaselineViewModel(service);

            // Without an attached window/TopLevel, explicit copy refuses fail-closed as Unavailable.
            await unattachedVm.CopyPreflightSummaryCommand.ExecuteAsync(null);
            Assert.Equal(CopyActionState.Unavailable, unattachedVm.CopyState);
            Assert.Equal(6, unattachedVm.TableRows.Count);
            Assert.False(unattachedVm.ShowingDataExitMatrix);

            unattachedVm.ToggleMatrixViewCommand.Execute(null);
            Assert.True(unattachedVm.ShowingDataExitMatrix);
            Assert.Equal(4, unattachedVm.TableRows.Count);
            Assert.Contains(unattachedVm.TableRows, row => row.Id == "KNKPBAK1");
            Assert.Equal("Show privacy disclosures (6 categories)", unattachedVm.ToggleMatrixLabel);

            var topLevels = new HostTopLevelAccessor();
            var attachedVm = new SovereignBaselineViewModel(service, topLevels);
            var view = new SovereignBaselineView { DataContext = attachedVm };
            var window = new Window { Content = view, Width = 900, Height = 700 };
            try
            {
                window.Show();
                using var lease = topLevels.Attach(window);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                Assert.NotNull(view.FindControl<StatusTag>("SovereignStatusPill"));
                var codeText = Assert.IsType<TextBlock>(view.FindControl<TextBlock>("SovereignFormatsCodeText"));
                Assert.Contains("code", codeText.Classes);
                Assert.Contains("KNKPBAK1", codeText.Text);

                var table = Assert.IsType<ResponsiveTable>(view.FindControl<ResponsiveTable>("SovereignDisclosureTable"));
                Assert.Equal(ResponsiveTableState.Ready, table.State);

                var dialog = Assert.IsType<DialogSurface>(view.FindControl<DialogSurface>("SovereignModeDialogSurface"));
                Assert.False(dialog.IsVisible);

                attachedVm.OpenModeTransitionReviewCommand.Execute("personal");
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                Assert.True(attachedVm.IsModeDialogOpen);
                Assert.Equal(DialogTone.Destructive, attachedVm.ModeDialogTone);
                Assert.True(dialog.IsVisible);

                // PersonalServer without verified endpoint refuses fail-closed and preserves LocalOnly.
                attachedVm.ConfirmModeDialogCommand.Execute(null);
                Assert.False(attachedVm.ModeDialogConfirmed);
                Assert.Contains("LocalOnly", attachedVm.ModeDialogError, StringComparison.Ordinal);

                attachedVm.CancelModeDialogCommand.Execute(null);
                Assert.False(attachedVm.IsModeDialogOpen);
                Assert.Null(attachedVm.ModeDialogError);

                attachedVm.OpenModeTransitionReviewCommand.Execute("local");
                attachedVm.ConfirmModeDialogCommand.Execute(null);
                Assert.True(attachedVm.ModeDialogConfirmed);
                Assert.False(attachedVm.IsModeDialogOpen);

                await attachedVm.CopyPreflightSummaryCommand.ExecuteAsync(null);
                Assert.True(
                    attachedVm.CopyState is CopyActionState.Copied or CopyActionState.Unavailable,
                    $"Unexpected copy state: {attachedVm.CopyState}");

                window.Width = 360;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.True(attachedVm.ViewportWidth > 0);
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SettingsView_HostsSovereignBaselineOnlyWhenRegistered_WithoutBreakingLegacyNullConstruction()
    {
        var withoutBaseline = new SettingsViewModel(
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
            lockState: null!);
        Assert.False(withoutBaseline.HasSovereignBaseline);
        Assert.Null(withoutBaseline.SovereignBaseline);

        var withBaseline = new SettingsViewModel(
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
            sovereignBaseline: new TestSovereignBaselineService());
        Assert.True(withBaseline.HasSovereignBaseline);
        Assert.NotNull(withBaseline.SovereignBaseline);

        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave32ParityAndSovereignUiTests));
        await session.Dispatch(() =>
        {
            var settingsView = new SettingsView { DataContext = withBaseline };
            var window = new Window { Content = settingsView, Width = 800, Height = 900 };
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var embeddedBaseline = Assert.Single(settingsView.GetVisualDescendants().OfType<SovereignBaselineView>());
                Assert.True(embeddedBaseline.IsVisible);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ReportsView_IntegratesResponsiveTable_MenuContentSurface_CopyActionButton_AndPrivacyMasking()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave32ParityAndSovereignUiTests));
        await session.Dispatch<bool>(async () =>
        {
            var reportDto = new MonthlyReportDto(2026, 8, Currency.INR, 50_000m, 20_000m, 30_000m, 0.60d, [], 5);
            var dashboardDto = new DashboardSummaryDto(
                Currency.INR,
                100_000m,
                50_000m,
                20_000m,
                30_000m,
                80,
                1,
                0,
                0m,
                0,
                0m,
                [],
                new(true, true, 1, 1, 0, 0, 0, 0));

            var privacyState = new PrivacyPresentationState();
            var topLevels = new HostTopLevelAccessor();
            var reportsVm = new ReportsViewModel(
                RecordingServiceProxy.Create<IReportService>((method, _) =>
                    method.Name == nameof(IReportService.GetMonthlyReportAsync)
                        ? Task.FromResult(reportDto)
                        : throw new NotSupportedException(method.Name)),
                RecordingServiceProxy.Create<IPhaseOneDashboardService>((method, _) =>
                    method.Name == nameof(IPhaseOneDashboardService.GetSummaryAsync)
                        ? Task.FromResult(dashboardDto)
                        : throw new NotSupportedException(method.Name)),
                RecordingServiceProxy.Create<IPhaseOneReportExportService>((_, _) => Task.CompletedTask),
                RecordingServiceProxy.Create<IUserFileService>((_, _) => Task.FromResult<IUserFile?>(null)),
                TimeProvider.System,
                privacyPresentation: privacyState,
                hostTopLevels: topLevels);

            var reportsView = new ReportsView { DataContext = reportsVm };
            var window = new Window { Content = reportsView, Width = 920, Height = 820 };
            try
            {
                window.Show();
                using var lease = topLevels.Attach(window);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var table = Assert.IsType<ResponsiveTable>(reportsView.FindControl<ResponsiveTable>("ReportsSummaryResponsiveTable"));
                var menuSurface = Assert.IsType<MenuContentSurface>(reportsView.FindControl<MenuContentSurface>("ReportsExportMenuSurface"));
                var copyButton = Assert.IsType<CopyActionButton>(reportsView.FindControl<CopyActionButton>("CopyExportStatusButton"));
                Assert.NotNull(menuSurface.ContextMenu);
                Assert.Equal(4, menuSurface.ContextMenu!.Items.Count);
                Assert.NotNull(copyButton);

                await reportsVm.OnNavigatedToAsync();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                Assert.Equal(ResponsiveTableState.Ready, reportsVm.Parity.TableState);
                Assert.Equal(5, reportsVm.Parity.SummaryRows.Count);
                Assert.DoesNotContain(reportsVm.Parity.SummaryRows, row => row.Cells[2] == "Amount hidden");

                PrivacyPresentation.SetAreAmountsHidden(reportsView, true);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                Assert.All(reportsVm.Parity.SummaryRows, row => Assert.Equal("Amount hidden", row.Cells[2]));

                PrivacyPresentation.SetAreAmountsHidden(reportsView, false);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                Assert.DoesNotContain(reportsVm.Parity.SummaryRows, row => row.Cells[2] == "Amount hidden");

                await reportsVm.Parity.CopyExportStatusCommand.ExecuteAsync(null);
                Assert.True(
                    reportsVm.Parity.ExportCopyState is CopyActionState.Copied or CopyActionState.Unavailable,
                    $"Unexpected report export copy state: {reportsVm.Parity.ExportCopyState}");

                await reportsVm.OnNavigatedFromAsync();
                Assert.Equal(ResponsiveTableState.Empty, reportsVm.Parity.TableState);
                Assert.Empty(reportsVm.Parity.SummaryRows);
                Assert.Equal(CopyActionState.Idle, reportsVm.Parity.ExportCopyState);
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task GatewayStatementAndLocalAssistantViews_AdoptCodeClassAndCopyActionButton()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave32ParityAndSovereignUiTests));
        await session.Dispatch<bool>(async () =>
        {
            var gatewayView = new GatewayConnectionSettingsView();
            var importView = new StatementImportView();
            var utilityHost = new StackPanel
            {
                Children = { gatewayView, importView },
            };
            var utilityWindow = new Window { Content = utilityHost, Width = 800, Height = 900 };
            try
            {
                utilityWindow.Show();
                Dispatcher.UIThread.RunJobs();
                utilityWindow.UpdateLayout();

                var gatewayCode = Assert.IsType<TextBlock>(gatewayView.FindControl<TextBlock>("GatewayProtocolCodeText"));
                Assert.Contains("code", gatewayCode.Classes);
                Assert.Equal("GET /api/v1/capabilities", gatewayCode.Text);

                var statementCode = Assert.IsType<TextBlock>(importView.FindControl<TextBlock>("StatementSchemaCodeText"));
                Assert.Contains("code", statementCode.Classes);
                Assert.Contains("kanakkupilla-statement-csv-v1", statementCode.Text, StringComparison.Ordinal);
            }
            finally
            {
                utilityWindow.Close();
            }

            var stubAi = new StubLocalFinanceAiService();
            using var chatHost = new LocalAssistantChatTestHost((_, _, _) =>
                Task.FromResult(new LocalAssistantResultDto("Rule fallback", FeatureIds.More, false, false, false)));
            var actor = new LocalAssistantViewModel(
                RecordingServiceProxy.Create<ILocalAssistantService>((_, _) =>
                    Task.FromResult(new LocalAssistantResultDto("Rule fallback", FeatureIds.More, false, false, false))),
                _ => { },
                chatHost.Actor.Dashboard,
                chatHost.Actor.HostServices,
                stubAi);

            chatHost.Actor.Dashboard.SelectedFeatureId = FeatureIds.Assistant;
            chatHost.Actor.Dashboard.ActiveTab = actor;
            chatHost.View.DataContext = actor;
            chatHost.Show();
            await actor.OnNavigatedToAsync();

            actor.ToggleLocalAiOptInCommand.Execute(null);
            actor.InputText = "summarize monthly spending";
            await actor.SendCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            chatHost.Window.UpdateLayout();

            Assert.True(actor.HasAiProvenance);
            var copyButton = chatHost.View.GetVisualDescendants()
                .OfType<CopyActionButton>()
                .FirstOrDefault(control => control.Name == "CopyAiProvenanceButton");
            Assert.NotNull(copyButton);
            Assert.True(copyButton!.IsVisible);

            await actor.CopyProvenanceCommand.ExecuteAsync(null);
            Assert.True(
                actor.CopyProvenanceState is CopyActionState.Copied or CopyActionState.Unavailable,
                $"Unexpected assistant provenance copy state: {actor.CopyProvenanceState}");

            await actor.OnNavigatedFromAsync();
            Assert.False(actor.HasAiProvenance);
            Assert.Equal(CopyActionState.Idle, actor.CopyProvenanceState);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SharedAccessibilityVerifier_And_Wave22CalendarAndServiceChoice_MeetR545AndLoadingParity()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave32ParityAndSovereignUiTests));
        await session.Dispatch(() =>
        {
            var agendaView = new UnifiedAgendaView();
            var agendaCalendar = Assert.IsType<CalendarView>(agendaView.FindControl<CalendarView>("SharedAgenda"));
            Assert.Same(CalendarHostConfiguration.Default, agendaCalendar.HostConfiguration);

            var scope = new object();
            var cmd = new DelegateCommand(() => { });
            var navIntent = new CalendarNavigationIntent(scope, "agenda");
            var loadingSnapshot = new CalendarPresentationSnapshot(
                timeline: null,
                scope: scope,
                isScopeCurrent: candidate => ReferenceEquals(candidate, scope),
                state: CalendarPresentationState.Loading,
                mode: CalendarPresentationMode.Agenda,
                heading: "Agenda",
                rangeLabel: "December 2026",
                weekdayHeaders: Array.Empty<string>(),
                agendaEntries: Array.Empty<CalendarPresentationEntry>(),
                monthDays: Array.Empty<CalendarMonthDay>(),
                selectedEntryPayload: null,
                templates: new CalendarPresentationTemplates(
                    new FuncDataTemplate<object>((_, _) => new TextBlock { Text = "Agenda item" }),
                    new FuncDataTemplate<object>((_, _) => new TextBlock { Text = "Month item" }),
                    new FuncDataTemplate<object>((_, _) => new TextBlock { Text = "Loading local agenda…" }),
                    new FuncDataTemplate<object>((_, _) => new TextBlock { Text = "Timeline item" })),
                selectEntryCommand: null,
                openDayCommand: null,
                previous: new CalendarPresentationAction(cmd, navIntent, "Previous"),
                next: new CalendarPresentationAction(cmd, navIntent, "Next"),
                today: new CalendarPresentationAction(cmd, navIntent, "Today"),
                showAgenda: new CalendarPresentationAction(cmd, navIntent, "Agenda"),
                showMonth: new CalendarPresentationAction(cmd, navIntent, "Month"),
                showDay: new CalendarPresentationAction(cmd, navIntent, "Day"),
                showWeek: new CalendarPresentationAction(cmd, navIntent, "Week"));

            foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                var sovereignVm = new SovereignBaselineViewModel(new TestSovereignBaselineService());
                var sovereignView = new SovereignBaselineView { DataContext = sovereignVm };
                var liveStatus = new LiveTextBlock { Text = "Offline financial vault ready." };
                AutomationProperties.SetLiveSetting(liveStatus, AutomationLiveSetting.Polite);
                var calendar = new CalendarView
                {
                    HostConfiguration = CalendarHostConfiguration.Default,
                    Snapshot = loadingSnapshot,
                };
                var serviceChoice = new ServiceChoiceSurface
                {
                    Title = "Optional Self-Hosted Gateway",
                    State = ServiceChoiceState.LocalOnly,
                    PrimaryActionLabel = "Inspect baseline",
                    SecondaryActionLabel = "Stay offline",
                };
                var stack = new StackPanel
                {
                    Children = { liveStatus, sovereignView, calendar, serviceChoice },
                };
                var window = new Window
                {
                    RequestedThemeVariant = variant,
                    Width = 900,
                    Height = 960,
                    Content = stack,
                };
                try
                {
                    window.Show();
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();

                    var liveCheck = SharedAccessibilityVerifier.ValidateControl(
                        liveStatus,
                        SharedAccessibilityRole.LiveAnnouncement);
                    Assert.True(liveCheck.IsCompliant, string.Join("; ", liveCheck.Violations));

                    var serviceCheck = SharedAccessibilityVerifier.ValidateControl(
                        serviceChoice,
                        SharedAccessibilityRole.ServiceStatus);
                    Assert.True(serviceCheck.IsCompliant, string.Join("; ", serviceCheck.Violations));

                    var headerSurface = calendar.GetVisualDescendants().OfType<Border>()
                        .Single(border => border.Classes.Contains("innvt-calendar-header-surface"));
                    var stateSurface = calendar.GetVisualDescendants().OfType<Border>()
                        .Single(border => border.Classes.Contains(CalendarMaterialRoles.StateSurface));
                    Assert.True(headerSurface.IsVisible);
                    Assert.Contains("innvt-calendar-loading", headerSurface.Classes);
                    Assert.True(stateSurface.IsVisible);
                    Assert.Contains(CalendarMaterialRoles.ReadableContent, stateSurface.Classes);

                    var (evaluatedState, endpointOutcome) = ServiceChoiceSurface.EvaluateEndpoint(
                        new ServiceProviderEndpointDescriptor(
                            "kanakkupilla-selfhost",
                            ServiceProviderScopeKind.Workspace,
                            "home",
                            new Uri("https://selfhost.example/api/v1/capabilities"),
                            MinProtocolVersion: 1,
                            MaxProtocolVersion: 1));
                    Assert.True(endpointOutcome.IsAccepted);
                    Assert.Equal(ServiceChoiceState.ConfiguredReady, evaluatedState);

                    // R545 negative check: hidden control must suppress live-setting readiness.
                    liveStatus.IsVisible = false;
                    var hidden = SharedAccessibilityVerifier.CaptureSnapshot(
                        liveStatus,
                        SharedAccessibilityRole.LiveAnnouncement);
                    Assert.False(hidden.IsLiveSettingEnabled);
                    liveStatus.IsVisible = true;
                }
                finally
                {
                    window.Close();
                }
            }
        }, CancellationToken.None);
    }

    private sealed class DelegateCommand(Action execute) : System.Windows.Input.ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => execute();
    }

    private sealed class TestSovereignBaselineService : ISovereignBaselineService
    {
        private static readonly IReadOnlyList<SovereignBaselineComponentDescriptor> Roster =
        [
            new("kanakkupilla-app", SovereignLicenseFamily.Mit, SovereignServiceDependencyKind.CoreRequiredSelfHost, "LICENSE", "@jirankurian"),
            new("innvt-framework-core", SovereignLicenseFamily.Mit, SovereignServiceDependencyKind.CoreRequiredSelfHost, "NOTICE", "@jirankurian"),
            new("kanakkupilla-sqlcipher", SovereignLicenseFamily.Bsd3Clause, SovereignServiceDependencyKind.CoreRequiredSelfHost, "NOTICE", "@jirankurian"),
            new("kanakkupilla-ava-local-ffi", SovereignLicenseFamily.Apache2, SovereignServiceDependencyKind.CoreRequiredSelfHost, "NOTICE", "@jirankurian"),
            new("kanakkupilla-optional-gateway", SovereignLicenseFamily.Mit, SovereignServiceDependencyKind.OptionalEnhancement, "PRIVACY.md", "@jirankurian"),
        ];

        public IReadOnlyList<SovereignBaselineComponentDescriptor> CreateBaselineRoster() => Roster;

        public SovereignBaselineEvaluationResult EvaluateCoreBaseline()
            => new(true, null, ["kanakkupilla-app", "innvt-framework-core", "kanakkupilla-sqlcipher", "kanakkupilla-ava-local-ffi"], []);

        public SovereignModeTransitionResult TryTransitionHostingMode(SovereignModeTransitionRequest request)
        {
            if (request.ToMode == SovereignHostingMode.LocalOnly)
                return new(true, SovereignHostingMode.LocalOnly, true, null, GetTopologyProfile(SovereignHostingMode.LocalOnly));

            return request.HasValidatedEndpointOrLocalReturn
                ? new(true, request.ToMode, true, null, GetTopologyProfile(request.ToMode))
                : new(false, SovereignHostingMode.LocalOnly, true, "Missing HTTPS endpoint validation.", GetTopologyProfile(SovereignHostingMode.LocalOnly));
        }

        public SovereignTopologyProfile GetTopologyProfile(SovereignHostingMode mode)
            => new(mode, "Local keystore", "Local only", false, false, false, true);

        public SovereignEgressAdmissionResult EvaluateFreshEgress(SovereignEgressAdmissionRequest request)
            => new(false, "Offline UI test stub", request.OriginalAuthority, false);

        public IReadOnlyList<PrivacyDependencyDisclosureEntry> BuildDisclosureEntries(
            int contextRevision = 1,
            bool optionalFxConsented = false,
            bool optionalGatewayConsented = false,
            bool optionalLocalAiConsented = false)
            =>
            [
                new("kanakkupilla.ava-local", PrivacyDependencyCategory.OptionalModelOrTool, PrivacyExecutionLocation.LocalDevice, "Local user", "local-ffi", "None", "Ephemeral", contextRevision, optionalLocalAiConsented),
                new("kanakkupilla.telemetry-none", PrivacyDependencyCategory.TelemetryOrAnalytics, PrivacyExecutionLocation.LocalDevice, "Disabled", "disabled", "None", "None", contextRevision, true),
                new("kanakkupilla.notifications-local", PrivacyDependencyCategory.PushGateway, PrivacyExecutionLocation.LocalDevice, "Local scheduler", "os-scheduler", "OS permission", "Schedule only", contextRevision, true),
                new("kanakkupilla.updates-offline", PrivacyDependencyCategory.UpdateService, PrivacyExecutionLocation.LocalDevice, "Offline verifier", "local-verifier", "Public key", "Backup required", contextRevision, true),
                new("kanakkupilla.gateway-capabilities", PrivacyDependencyCategory.BridgeOrBot, PrivacyExecutionLocation.UserSelectedSelfHost, "Self-host HTTPS", "https://host/api/v1/capabilities", "Gateway access token", "Last check", contextRevision, optionalGatewayConsented),
                new("kanakkupilla.fx-exchangerate-api", PrivacyDependencyCategory.ExternalProvider, PrivacyExecutionLocation.RemoteThirdParty, "FX API", "https://api", "User API key", "FX cache", contextRevision, optionalFxConsented),
            ];

        public PrivacyMatrixEvaluationResult EvaluatePrivacyDisclosureMatrix(
            SovereignHostingMode mode = SovereignHostingMode.LocalOnly,
            int contextRevision = 1,
            bool optionalFxConsented = false,
            bool optionalGatewayConsented = false,
            bool optionalLocalAiConsented = false)
            => new(true, null, Enum.GetValues<PrivacyDependencyCategory>(), ["kanakkupilla.gateway-capabilities", "kanakkupilla.fx-exchangerate-api"], false);

        public IReadOnlyList<SovereignDataExitDescriptor> BuildDefaultDataExitPlans()
            =>
            [
                new("KNKPBAK1", PortableExitArtifactKind.WholeInstanceSnapshot, "Encrypted SQLCipher backup", new(true, PortableExitArtifactKind.WholeInstanceSnapshot, null, true, [])),
                new("personal-data-export-v1", PortableExitArtifactKind.PortableArchive, "Plaintext JSON export", new(true, PortableExitArtifactKind.PortableArchive, null, false, [])),
                new("kanakkupilla-statement-csv-v1", PortableExitArtifactKind.PortableArchive, "Statement CSV/OFX", new(true, PortableExitArtifactKind.PortableArchive, null, false, [])),
                new("kanakkupilla-report-export-v1", PortableExitArtifactKind.PortableArchive, "PDF/XLSX/CSV reports", new(true, PortableExitArtifactKind.PortableArchive, null, false, [])),
            ];

        public DomainInteropMatrixValidationResult ValidateDomainInteropMatrix()
            => new(true, null, []);

        public SelfHostPreflightResult EvaluateSelfHostPreflight(SelfHostPreflightConfig? config = null)
            => new(true, SelfHostDeploymentTier.PersonalSingleNode, null, ["kanakkupilla-app-mit"]);

        public SovereignReadinessSnapshot BuildLocalReadinessSnapshot(int contextRevision = 1)
            => new(
                SovereignHostingMode.LocalOnly,
                GetTopologyProfile(SovereignHostingMode.LocalOnly),
                EvaluateCoreBaseline(),
                EvaluatePrivacyDisclosureMatrix(contextRevision: contextRevision),
                BuildDisclosureEntries(contextRevision),
                BuildDefaultDataExitPlans(),
                ValidateDomainInteropMatrix(),
                EvaluateSelfHostPreflight());

        public string BuildRedactedSummaryReport(int contextRevision = 1)
            => "Kanakkupilla Open-Core Baseline Summary (Redacted): Mode=LocalOnly, Categories=6/6, Formats=KNKPBAK1, Preflight=Ready";
    }

    private sealed class StubLocalFinanceAiService : IFinanceAiIntelligenceService
    {
        public Task<AiRuntimeAvailabilitySnapshot> GetAvailabilityAsync(CancellationToken ct = default)
            => Task.FromResult(new AiRuntimeAvailabilitySnapshot(
                AiHardwareTier.DesktopUnifiedMemory,
                8192,
                IsLocalAvaCoreReady: true,
                IsCloudConfigured: false,
                LocalModels: ImmutableArray<AiLocalModelDescriptor>.Empty,
                ObservedAtUtc: DateTimeOffset.UtcNow));

        public Task<AiSafetyDecision> EvaluateSafetyAsync(
            string content,
            AiSafetyDirection direction,
            AiBackendKind targetBackend,
            bool allowRedaction = true,
            CancellationToken ct = default)
            => Task.FromResult(new AiSafetyDecision(AiSafetyAction.Allow, AiSafetyRiskCategory.None, AllowsCloudEgress: false));

        public Task<ReceiptCategorizationResultDto> CategorizeReceiptAsync(ReceiptCategorizationRequestDto request, CancellationToken ct = default)
            => Task.FromResult(new ReceiptCategorizationResultDto(false, string.Empty, string.Empty, AiBackendKind.Unknown));

        public Task<CashflowInsightResultDto> AnalyzeCashflowAnomaliesAsync(CashflowInsightRequestDto request, CancellationToken ct = default)
            => Task.FromResult(new CashflowInsightResultDto(false, string.Empty, AiBackendKind.Unknown));

        public Task<LedgerQueryResultDto> QueryLedgerAsync(LedgerQueryRequestDto request, CancellationToken ct = default)
            => Task.FromResult(new LedgerQueryResultDto(true, "Local advisory summary ready.", AiBackendKind.LocalAvaCore));

        public Task<LedgerSemanticEmbeddingResultDto> EmbedLedgerEntriesAsync(LedgerSemanticEmbeddingRequestDto request, CancellationToken ct = default)
            => Task.FromResult(new LedgerSemanticEmbeddingResultDto(false, [], 0, AiBackendKind.Unknown));

        public Task<bool> ConfigureLanguageTrackAsync(AiLanguageTrack languageTrack, FinanceAiExecutionOptions? options = null, CancellationToken ct = default)
            => Task.FromResult(true);

        public Task<bool> UnloadLocalBrainAsync(CancellationToken ct = default) => Task.FromResult(true);
    }
}
