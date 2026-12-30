// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Innvt.Framework.Abstractions.Services;
using Innvt.Framework.Avalonia.Controls;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>
/// Presents Kanakkupilla's local-first Open-Core &amp; Self-Hosting Baseline (<c>G066</c>/<c>G066.01</c>)
/// inside Settings using shared Wave 21 controls without requiring or contacting any private Server.
/// </summary>
public sealed partial class SovereignBaselineViewModel : ObservableObject
{
    private readonly ISovereignBaselineService _baseline;
    private readonly IHostTopLevelAccessor? _hostTopLevels;

    public SovereignBaselineViewModel(
        ISovereignBaselineService baseline,
        IHostTopLevelAccessor? hostTopLevels = null)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        _baseline = baseline;
        _hostTopLevels = hostTopLevels;
        RefreshMatrices();
    }

    public string HeadlineCode => "KNKPBAK1 · personal-data-export-v1 · kanakkupilla-double-entry-v1";

    [ObservableProperty]
    private string _statusBadgeText = "Local-Only Core Active · Zero Mandatory Server";

    [ObservableProperty]
    private StatusTagTone _statusBadgeTone = StatusTagTone.Success;

    [ObservableProperty]
    private string _baselineSummary = string.Empty;

    [ObservableProperty]
    private string _preflightSummary = string.Empty;

    [ObservableProperty]
    private bool _showingDataExitMatrix;

    [ObservableProperty]
    private ResponsiveTableState _tableState = ResponsiveTableState.Ready;

    [ObservableProperty]
    private IReadOnlyList<ResponsiveTableColumn> _tableColumns = [];

    [ObservableProperty]
    private IReadOnlyList<ResponsiveTableRow> _tableRows = [];

    [ObservableProperty]
    private double _viewportWidth = double.NaN;

    [ObservableProperty]
    private CopyActionState _copyState = CopyActionState.Idle;

    [ObservableProperty]
    private bool _isModeDialogOpen;

    [ObservableProperty]
    private DialogTone _modeDialogTone = DialogTone.Standard;

    [ObservableProperty]
    private string _modeDialogTitle = "Review sovereign hosting mode";

    [ObservableProperty]
    private string _modeDialogBody = string.Empty;

    [ObservableProperty]
    private string _modeDialogPrimaryLabel = "Confirm LocalOnly check";

    [ObservableProperty]
    private string? _modeDialogError;

    [ObservableProperty]
    private bool _modeDialogConfirmed;

    private SovereignHostingMode _candidateTargetMode = SovereignHostingMode.PersonalServer;

    public string ToggleMatrixLabel => ShowingDataExitMatrix
        ? "Show privacy disclosures (6 categories)"
        : "Show portable data-exit & interop (4 formats)";

    public void RefreshMatrices()
    {
        var snapshot = _baseline.BuildLocalReadinessSnapshot();
        StatusBadgeText = snapshot.BaselineEvaluation.IsValid
            ? $"Local-Only Core Valid ({snapshot.BaselineEvaluation.VerifiedCoreComponentIds.Count} OSS components)"
            : "Baseline verification incomplete";
        StatusBadgeTone = snapshot.BaselineEvaluation.IsValid
            ? StatusTagTone.Success
            : StatusTagTone.Warning;

        BaselineSummary = $"Mode: {snapshot.ActiveMode}. {snapshot.Topology.TrustAnchorDescription}. "
            + $"Offline core preserved during outages: {snapshot.Topology.PreservesLocalCoreDuringProviderOutage}.";

        PreflightSummary = snapshot.PersonalSingleNodePreflight.IsReady
            ? $"Single-node preflight ready: 2+ CPU / 2048+ MiB RAM / 20+ GiB disk · "
                + $"{snapshot.InteropMatrix.NormalizedSpecifications.Count} domain interop contracts validated · zero private Server dependency."
            : $"Preflight review needed: {snapshot.PersonalSingleNodePreflight.RefusalReason}";

        ApplyTableProjection(snapshot);
    }

    private void ApplyTableProjection(SovereignReadinessSnapshot snapshot)
    {
        if (ShowingDataExitMatrix)
        {
            TableColumns =
            [
                new("format", "Format / Contract"),
                new("kind", "Class"),
                new("scope", "Guarantees & Limits"),
            ];
            TableRows = snapshot.DataExitPlans
                .Select(plan => new ResponsiveTableRow(
                    plan.FormatId,
                    [
                        plan.FormatId,
                        plan.Kind.ToString(),
                        plan.Evaluation.IsAllowed
                            ? $"{plan.ScopeSummary} (Manual migration: seamless={plan.Evaluation.SupportsSeamlessMigration})"
                            : plan.Evaluation.RefusalReason ?? "Disallowed",
                    ],
                    AccessibleSummary: $"{plan.FormatId}: {plan.ScopeSummary}"))
                .ToArray();
        }
        else
        {
            TableColumns =
            [
                new("category", "Privacy Category"),
                new("location", "Execution"),
                new("policy", "Default LocalOnly Policy"),
            ];
            TableRows = snapshot.DisclosureEntries
                .Select(entry => new ResponsiveTableRow(
                    entry.DependencyId,
                    [
                        entry.Category.ToString(),
                        entry.Location.ToString(),
                        entry.ConsentGranted ? "Enabled (user consent)" : "Disabled / Local-first",
                    ],
                    AccessibleSummary: $"{entry.Category}: {entry.Location}, {entry.AudienceDescription}"))
                .ToArray();
        }

        TableState = TableRows.Count == 0 ? ResponsiveTableState.Empty : ResponsiveTableState.Ready;
        OnPropertyChanged(nameof(ToggleMatrixLabel));
    }

    [RelayCommand]
    private void ToggleMatrixView()
    {
        ShowingDataExitMatrix = !ShowingDataExitMatrix;
        RefreshMatrices();
    }

    [RelayCommand]
    private void OpenModeTransitionReview(string? modeKey)
    {
        _candidateTargetMode = string.Equals(modeKey, "local", StringComparison.OrdinalIgnoreCase)
            ? SovereignHostingMode.LocalOnly
            : SovereignHostingMode.PersonalServer;

        ModeDialogError = null;
        ModeDialogConfirmed = false;

        if (_candidateTargetMode == SovereignHostingMode.LocalOnly)
        {
            ModeDialogTone = DialogTone.Standard;
            ModeDialogTitle = "Verify return to LocalOnly baseline";
            ModeDialogBody = "All household finance ledgers, encrypted storage, and .kpbackup recovery remain active offline with zero network calls.";
            ModeDialogPrimaryLabel = "Verify LocalOnly";
        }
        else
        {
            ModeDialogTone = DialogTone.Destructive;
            ModeDialogTitle = "Review optional PersonalServer boundary";
            ModeDialogBody = "Optional self-hosted connections require an explicit HTTPS endpoint and Bearer token. Without a verified endpoint, Kanakkupilla refuses remote egress fail-closed and preserves local data.";
            ModeDialogPrimaryLabel = "Test fail-closed guard";
        }

        IsModeDialogOpen = true;
    }

    [RelayCommand]
    private void ConfirmModeDialog()
    {
        var request = new SovereignModeTransitionRequest(
            FromMode: SovereignHostingMode.LocalOnly,
            ToMode: _candidateTargetMode,
            HasExplicitUserConfirmation: true,
            HasValidatedEndpointOrLocalReturn: _candidateTargetMode == SovereignHostingMode.LocalOnly);

        var verdict = _baseline.TryTransitionHostingMode(request);
        if (!verdict.IsAllowed)
        {
            ModeDialogConfirmed = false;
            ModeDialogError = $"Fail-closed guard preserved {verdict.ResultingMode}: {verdict.RefusalReason}. Configure HTTPS discovery in Optional Gateway settings before connecting.";
            return;
        }

        ModeDialogConfirmed = true;
        ModeDialogError = null;
        IsModeDialogOpen = false;
        RefreshMatrices();
    }

    [RelayCommand]
    private void CancelModeDialog()
    {
        ModeDialogError = null;
        IsModeDialogOpen = false;
    }

    [RelayCommand]
    private async Task CopyPreflightSummaryAsync()
    {
        CopyState = CopyActionState.Copying;
        var summary = _baseline.BuildRedactedSummaryReport();
        CopyState = await HostClipboardCopyHelper.TryCopyNonSecretTextAsync(_hostTopLevels, summary);
    }
}
