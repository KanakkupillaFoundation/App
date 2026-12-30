// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using Innvt.Framework.Abstractions.Services;

namespace Kanakkupilla.Application.Interfaces;

/// <summary>
/// Portable row describing one data-exit path and recovery contract for Kanakkupilla (<c>G066.01</c>).
/// </summary>
public sealed record SovereignDataExitDescriptor(
    string FormatId,
    PortableExitArtifactKind Kind,
    string ScopeSummary,
    PortableExitPlanResult Evaluation);

/// <summary>
/// Evaluated snapshot of Kanakkupilla's open-source local-first baseline, privacy disclosure matrix,
/// portable data-exit formats, domain interoperability conformance, and single-node preflight status (<c>G066</c>/<c>G066.01</c>).
/// </summary>
public sealed record SovereignReadinessSnapshot(
    SovereignHostingMode ActiveMode,
    SovereignTopologyProfile Topology,
    SovereignBaselineEvaluationResult BaselineEvaluation,
    PrivacyMatrixEvaluationResult LocalOnlyPrivacyMatrix,
    IReadOnlyList<PrivacyDependencyDisclosureEntry> DisclosureEntries,
    IReadOnlyList<SovereignDataExitDescriptor> DataExitPlans,
    DomainInteropMatrixValidationResult InteropMatrix,
    SelfHostPreflightResult PersonalSingleNodePreflight);

/// <summary>
/// Application contract exposing Framework's fail-closed sovereign evaluators for Kanakkupilla
/// without linking private Server code or requiring any remote endpoint (<c>G066</c>/<c>G066.01</c>).
/// </summary>
public interface ISovereignBaselineService
{
    IReadOnlyList<SovereignBaselineComponentDescriptor> CreateBaselineRoster();

    SovereignBaselineEvaluationResult EvaluateCoreBaseline();

    SovereignModeTransitionResult TryTransitionHostingMode(SovereignModeTransitionRequest request);

    SovereignTopologyProfile GetTopologyProfile(SovereignHostingMode mode);

    SovereignEgressAdmissionResult EvaluateFreshEgress(SovereignEgressAdmissionRequest request);

    IReadOnlyList<PrivacyDependencyDisclosureEntry> BuildDisclosureEntries(
        int contextRevision = 1,
        bool optionalFxConsented = false,
        bool optionalGatewayConsented = false,
        bool optionalLocalAiConsented = false);

    PrivacyMatrixEvaluationResult EvaluatePrivacyDisclosureMatrix(
        SovereignHostingMode mode = SovereignHostingMode.LocalOnly,
        int contextRevision = 1,
        bool optionalFxConsented = false,
        bool optionalGatewayConsented = false,
        bool optionalLocalAiConsented = false);

    IReadOnlyList<SovereignDataExitDescriptor> BuildDefaultDataExitPlans();

    DomainInteropMatrixValidationResult ValidateDomainInteropMatrix();

    SelfHostPreflightResult EvaluateSelfHostPreflight(SelfHostPreflightConfig? config = null);

    SovereignReadinessSnapshot BuildLocalReadinessSnapshot(int contextRevision = 1);

    string BuildRedactedSummaryReport(int contextRevision = 1);
}
