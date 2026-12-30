// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using System.Text;
using Innvt.Framework.Abstractions.Services;
using Innvt.Framework.Core.Services;
using Kanakkupilla.Application.Interfaces;

namespace Kanakkupilla.Infrastructure.Services.Sovereign;

/// <summary>
/// Evaluates Kanakkupilla's free open-source local-first baseline roster, sovereign mode transitions,
/// fresh-egress authority guards, 6-category privacy disclosures, portable data-exit plans, domain
/// interoperability matrix, and single-node self-host preflight using Framework's fail-closed evaluators (<c>G066</c>/<c>G066.01</c>).
/// </summary>
public sealed class KanakkupillaSovereignBaselineService : ISovereignBaselineService
{
    private static readonly DateTimeOffset DefaultDrDrillUtc = new(2026, 12, 22, 0, 0, 0, TimeSpan.Zero);

    private static readonly IReadOnlyList<SovereignBaselineComponentDescriptor> DefaultRoster =
    [
        new(
            ComponentId: "kanakkupilla-app",
            LicenseFamily: SovereignLicenseFamily.Mit,
            DependencyKind: SovereignServiceDependencyKind.CoreRequiredSelfHost,
            NoticeReference: "LICENSE; packaging/licenses/THIRD-PARTY-NOTICES.txt",
            SecurityMaintenanceOwner: "MAINTAINERS.md#@jirankurian",
            RequiresActivationServer: false,
            DisablesCoreBaselineWhenAbsent: false),
        new(
            ComponentId: "innvt-framework-core",
            LicenseFamily: SovereignLicenseFamily.Mit,
            DependencyKind: SovereignServiceDependencyKind.CoreRequiredSelfHost,
            NoticeReference: "packaging/licenses/shared-source-components.json",
            SecurityMaintenanceOwner: "MAINTAINERS.md#@jirankurian",
            RequiresActivationServer: false,
            DisablesCoreBaselineWhenAbsent: false),
        new(
            ComponentId: "kanakkupilla-sqlcipher",
            LicenseFamily: SovereignLicenseFamily.Bsd3Clause,
            DependencyKind: SovereignServiceDependencyKind.CoreRequiredSelfHost,
            NoticeReference: "packaging/licenses/THIRD-PARTY-NOTICES.txt",
            SecurityMaintenanceOwner: "MAINTAINERS.md#@jirankurian",
            RequiresActivationServer: false,
            DisablesCoreBaselineWhenAbsent: false),
        new(
            ComponentId: "kanakkupilla-ava-local-ffi",
            LicenseFamily: SovereignLicenseFamily.Apache2,
            DependencyKind: SovereignServiceDependencyKind.CoreRequiredSelfHost,
            NoticeReference: "packaging/licenses/shared-source-components.json",
            SecurityMaintenanceOwner: "MAINTAINERS.md#@jirankurian",
            RequiresActivationServer: false,
            DisablesCoreBaselineWhenAbsent: false),
        new(
            ComponentId: "kanakkupilla-optional-gateway",
            LicenseFamily: SovereignLicenseFamily.Mit,
            DependencyKind: SovereignServiceDependencyKind.OptionalEnhancement,
            NoticeReference: "PRIVACY.md; docs/architecture/decisions/0003-offline-product-boundary.md",
            SecurityMaintenanceOwner: "MAINTAINERS.md#@jirankurian",
            RequiresActivationServer: false,
            DisablesCoreBaselineWhenAbsent: false),
    ];

    public IReadOnlyList<SovereignBaselineComponentDescriptor> CreateBaselineRoster()
        => DefaultRoster;

    public SovereignBaselineEvaluationResult EvaluateCoreBaseline()
        => SovereignOpenSourceBaselineEvaluator.Evaluate(DefaultRoster);

    public SovereignModeTransitionResult TryTransitionHostingMode(SovereignModeTransitionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SovereignHostingModeCoordinator.TryTransition(request);
    }

    public SovereignTopologyProfile GetTopologyProfile(SovereignHostingMode mode)
        => SovereignHostingModeCoordinator.GetTopologyProfile(mode);

    public SovereignEgressAdmissionResult EvaluateFreshEgress(SovereignEgressAdmissionRequest request)
        => SovereignIdentityAuthorityEvaluator.EvaluateFreshEgress(request);

    public IReadOnlyList<PrivacyDependencyDisclosureEntry> BuildDisclosureEntries(
        int contextRevision = 1,
        bool optionalFxConsented = false,
        bool optionalGatewayConsented = false,
        bool optionalLocalAiConsented = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(contextRevision);
        return
        [
            new(
                DependencyId: "kanakkupilla.ava-local",
                Category: PrivacyDependencyCategory.OptionalModelOrTool,
                Location: PrivacyExecutionLocation.LocalDevice,
                AudienceDescription: "Local user only (in-process ABI 1 inference)",
                EndpointOrScope: "local-ffi://libava_mobile_ffi",
                CredentialScopeDescription: "No external credential; zero financial writes",
                CacheRetentionDescription: "Ephemeral session memory cleared on lock/departure",
                GrantedContextRevision: contextRevision,
                ConsentGranted: optionalLocalAiConsented),
            new(
                DependencyId: "kanakkupilla.telemetry-none",
                Category: PrivacyDependencyCategory.TelemetryOrAnalytics,
                Location: PrivacyExecutionLocation.LocalDevice,
                AudienceDescription: "Disabled permanently (no telemetry/analytics SDK)",
                EndpointOrScope: "disabled://none",
                CredentialScopeDescription: "No telemetry credential",
                CacheRetentionDescription: "Zero telemetry collection or buffering",
                GrantedContextRevision: contextRevision,
                ConsentGranted: true),
            new(
                DependencyId: "kanakkupilla.notifications-local",
                Category: PrivacyDependencyCategory.PushGateway,
                Location: PrivacyExecutionLocation.LocalDevice,
                AudienceDescription: "On-device OS scheduler only (no push relay)",
                EndpointOrScope: "os-scheduler://local-notifications",
                CredentialScopeDescription: "OS permission grant only",
                CacheRetentionDescription: "Non-sensitive reminder schedule metadata only",
                GrantedContextRevision: contextRevision,
                ConsentGranted: true),
            new(
                DependencyId: "kanakkupilla.updates-offline",
                Category: PrivacyDependencyCategory.UpdateService,
                Location: PrivacyExecutionLocation.LocalDevice,
                AudienceDescription: "Signed manifest evaluator (manual artifact check)",
                EndpointOrScope: "local-verifier://app-update-manifest-v1",
                CredentialScopeDescription: "Pinned public signing key identifier only",
                CacheRetentionDescription: "Requires pre-update .kpbackup safety snapshot",
                GrantedContextRevision: contextRevision,
                ConsentGranted: true),
            new(
                DependencyId: "kanakkupilla.gateway-capabilities",
                Category: PrivacyDependencyCategory.BridgeOrBot,
                Location: PrivacyExecutionLocation.UserSelectedSelfHost,
                AudienceDescription: "User-selected HTTPS self-host or private gateway",
                EndpointOrScope: "https://<user-selected-host>/api/v1/capabilities",
                CredentialScopeDescription: "User-supplied gateway access token isolated outside .kpbackup",
                CacheRetentionDescription: "Last capability check timestamp & status only",
                GrantedContextRevision: contextRevision,
                ConsentGranted: optionalGatewayConsented),
            new(
                DependencyId: "kanakkupilla.fx-exchangerate-api",
                Category: PrivacyDependencyCategory.ExternalProvider,
                Location: PrivacyExecutionLocation.RemoteThirdParty,
                AudienceDescription: "ExchangeRate-API v6 INR quote lookup (disabled by default)",
                EndpointOrScope: "https://v6.exchangerate-api.com/v6/<key>/latest/INR",
                CredentialScopeDescription: "User-owned key stored in platform secure storage",
                CacheRetentionDescription: "Dated public FX quotes only; manual fallback offline",
                GrantedContextRevision: contextRevision,
                ConsentGranted: optionalFxConsented),
        ];
    }

    public PrivacyMatrixEvaluationResult EvaluatePrivacyDisclosureMatrix(
        SovereignHostingMode mode = SovereignHostingMode.LocalOnly,
        int contextRevision = 1,
        bool optionalFxConsented = false,
        bool optionalGatewayConsented = false,
        bool optionalLocalAiConsented = false)
    {
        var entries = BuildDisclosureEntries(
            contextRevision,
            optionalFxConsented,
            optionalGatewayConsented,
            optionalLocalAiConsented);
        return PrivacyDisclosureMatrixValidator.Evaluate(mode, contextRevision, entries);
    }

    public IReadOnlyList<SovereignDataExitDescriptor> BuildDefaultDataExitPlans()
    {
        var plans = new (PortableExitArtifactKind Kind, string FormatId, int Version, string ScopeSummary, bool SupportsRollback, string? RollbackRef, PortableExitPlanRequest Request)[]
        {
            (
                PortableExitArtifactKind.WholeInstanceSnapshot,
                "KNKPBAK1",
                1,
                "Authenticated AES-GCM encrypted SQLCipher archive (excludes device keys & external credentials)",
                true,
                "SafetyBackups/pre-restore-safety.kpbackup",
                new PortableExitPlanRequest(
                    PortableExitArtifactKind.WholeInstanceSnapshot,
                    FormatId: "KNKPBAK1",
                    FormatVersion: 1,
                    IsReadOnlySourcePath: true,
                    HasVerifiedPreview: true,
                    UnavailableEncryptedHistoryCount: 0,
                    ProviderIdentityChangesOnExit: true,
                    SupportsRollbackSnapshot: true,
                    RollbackSnapshotReference: "SafetyBackups/pre-restore-safety.kpbackup")),
            (
                PortableExitArtifactKind.PortableArchive,
                "personal-data-export-v1",
                1,
                "One-way plaintext JSON data-access archive (41 collections, secrets excluded)",
                false,
                null,
                new PortableExitPlanRequest(
                    PortableExitArtifactKind.PortableArchive,
                    FormatId: "personal-data-export-v1",
                    FormatVersion: 1,
                    IsReadOnlySourcePath: true,
                    HasVerifiedPreview: true,
                    UnavailableEncryptedHistoryCount: 0,
                    ProviderIdentityChangesOnExit: true,
                    SupportsRollbackSnapshot: false)),
            (
                PortableExitArtifactKind.PortableArchive,
                "kanakkupilla-statement-csv-v1",
                1,
                "Preview-first reconciliation for CSV & OFX 1.x/2.x statements",
                false,
                null,
                new PortableExitPlanRequest(
                    PortableExitArtifactKind.PortableArchive,
                    FormatId: "kanakkupilla-statement-csv-v1",
                    FormatVersion: 1,
                    IsReadOnlySourcePath: true,
                    HasVerifiedPreview: true,
                    UnavailableEncryptedHistoryCount: 0,
                    ProviderIdentityChangesOnExit: false,
                    SupportsRollbackSnapshot: false)),
            (
                PortableExitArtifactKind.PortableArchive,
                "kanakkupilla-report-export-v1",
                1,
                "Non-importable PDF, XLSX & quote-safe CSV monthly snapshots",
                false,
                null,
                new PortableExitPlanRequest(
                    PortableExitArtifactKind.PortableArchive,
                    FormatId: "kanakkupilla-report-export-v1",
                    FormatVersion: 1,
                    IsReadOnlySourcePath: true,
                    HasVerifiedPreview: true,
                    UnavailableEncryptedHistoryCount: 0,
                    ProviderIdentityChangesOnExit: false,
                    SupportsRollbackSnapshot: false)),
        };

        return plans
            .Select(entry => new SovereignDataExitDescriptor(
                entry.FormatId,
                entry.Kind,
                entry.ScopeSummary,
                PortableExitPlanEvaluator.Evaluate(entry.Request)))
            .ToArray();
    }

    public DomainInteropMatrixValidationResult ValidateDomainInteropMatrix()
    {
        IReadOnlyList<DomainInteropSpecification> specs =
        [
            new(
                "accounting.ledger",
                MajorVersion: 1,
                MinorVersion: 0,
                CanonicalFormatId: "kanakkupilla-double-entry-v1",
                RequiresMatrixProtocol: false,
                SupportLevel: InteropSupportLevel.Supported,
                MigrationNotes: "Fail-closed against CRDT/LWW balance merges and Chat-to-posting authority."),
            new(
                "archive.backup",
                MajorVersion: 1,
                MinorVersion: 0,
                CanonicalFormatId: "knkpbak1-v1",
                RequiresMatrixProtocol: false,
                SupportLevel: InteropSupportLevel.Supported,
                MigrationNotes: "Argon2id + AES-256-GCM chunked SQLCipher envelope; device keys never exported."),
            new(
                "archive.personal-data",
                MajorVersion: 1,
                MinorVersion: 0,
                CanonicalFormatId: "personal-data-export-v1",
                RequiresMatrixProtocol: false,
                SupportLevel: InteropSupportLevel.Supported,
                MigrationNotes: "One-way plaintext GDPR-style JSON snapshot excluding secrets and PIN hashes."),
            new(
                "statement.reconciliation",
                MajorVersion: 1,
                MinorVersion: 0,
                CanonicalFormatId: "kanakkupilla-statement-csv-v1",
                RequiresMatrixProtocol: false,
                SupportLevel: InteropSupportLevel.Supported,
                MigrationNotes: "Preview-first CSV and OFX SGML/XML reconciliation requiring exact balance equality."),
        ];

        return DomainInteropConformanceRegistry.ValidateMatrix(specs);
    }

    public SelfHostPreflightResult EvaluateSelfHostPreflight(SelfHostPreflightConfig? config = null)
    {
        var effective = config ?? new SelfHostPreflightConfig(
            Tier: SelfHostDeploymentTier.PersonalSingleNode,
            CpuCores: 2,
            MemoryMiB: 2048,
            DiskFreeGiB: 20,
            TlsCertificateReference: "caddy-managed-or-operator-tls-cert-store",
            ContainsInlinePrivateKey: false,
            LogRedactionEnabled: true,
            HasPreUpgradeBackup: true,
            HasRollbackPlan: true,
            LastDisasterRecoveryDrillUtc: DefaultDrDrillUtc,
            FreeOssServiceStack:
            [
                "kanakkupilla-app-mit",
                "innvt-framework-mit-apache2-mpl2",
                "sqlcipher-bsd3",
                "reverse-proxy-tls-static-capabilities",
            ]);

        return SelfHostDeploymentPreflightEvaluator.Evaluate(effective);
    }

    public SovereignReadinessSnapshot BuildLocalReadinessSnapshot(int contextRevision = 1)
    {
        var mode = SovereignHostingMode.LocalOnly;
        var topology = GetTopologyProfile(mode);
        var baseline = EvaluateCoreBaseline();
        var disclosureEntries = BuildDisclosureEntries(contextRevision);
        var matrix = PrivacyDisclosureMatrixValidator.Evaluate(mode, contextRevision, disclosureEntries);
        var exits = BuildDefaultDataExitPlans();
        var interop = ValidateDomainInteropMatrix();
        var preflight = EvaluateSelfHostPreflight();

        return new SovereignReadinessSnapshot(
            ActiveMode: mode,
            Topology: topology,
            BaselineEvaluation: baseline,
            LocalOnlyPrivacyMatrix: matrix,
            DisclosureEntries: disclosureEntries,
            DataExitPlans: exits,
            InteropMatrix: interop,
            PersonalSingleNodePreflight: preflight);
    }

    public string BuildRedactedSummaryReport(int contextRevision = 1)
    {
        var snapshot = BuildLocalReadinessSnapshot(contextRevision);
        var builder = new StringBuilder();
        builder.AppendLine("Kanakkupilla Open-Core & Self-Hosting Baseline Summary (Redacted)");
        builder.AppendLine($"Mode: {snapshot.ActiveMode} | Mandatory Server: None | Core Preserved Offline: {snapshot.Topology.PreservesLocalCoreDuringProviderOutage}");
        builder.AppendLine($"OSS Roster Valid: {snapshot.BaselineEvaluation.IsValid} ({snapshot.BaselineEvaluation.VerifiedCoreComponentIds.Count} core components)");
        builder.AppendLine($"Privacy Matrix Categories: {snapshot.LocalOnlyPrivacyMatrix.CoveredCategories.Count}/6 covered (Blocked in LocalOnly: {snapshot.LocalOnlyPrivacyMatrix.BlockedDependencyIds.Count})");
        builder.AppendLine($"Data-Exit Formats ({snapshot.DataExitPlans.Count}): {string.Join(", ", snapshot.DataExitPlans.Select(p => p.FormatId))}");
        builder.AppendLine($"Domain Interop Specs: {snapshot.InteropMatrix.NormalizedSpecifications.Count} validated");
        builder.Append($"Self-Host Single-Node Preflight: {(snapshot.PersonalSingleNodePreflight.IsReady ? "Ready" : snapshot.PersonalSingleNodePreflight.RefusalReason)}");
        return builder.ToString();
    }
}
