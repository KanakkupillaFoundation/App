// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Abstractions.Services;
using Innvt.Framework.Core.Lifetime;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Infrastructure;
using Kanakkupilla.Infrastructure.Services.Sovereign;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class Wave32SovereignBaselineTests
{
    [Fact]
    public void ServiceProvider_ResolvesISovereignBaselineService_SameInstanceAsConcreteService()
    {
        using var provider = new ServiceCollection()
            .AddInfrastructure("unused-wave32-sovereign-di.db")
            .BuildServiceProvider();

        var interfaceInstance = provider.GetRequiredService<ISovereignBaselineService>();
        var concreteInstance = provider.GetRequiredService<KanakkupillaSovereignBaselineService>();

        Assert.Same(concreteInstance, interfaceInstance);
    }

    [Fact]
    public void SovereignBaseline_EvaluatesOssRoster_LocalTopology_AndFailClosedModeTransitions()
    {
        var service = new KanakkupillaSovereignBaselineService();

        var roster = service.CreateBaselineRoster();
        Assert.Equal(5, roster.Count);

        var baseline = service.EvaluateCoreBaseline();
        Assert.True(baseline.IsValid, baseline.RefusalReason);
        Assert.Equal(4, baseline.VerifiedCoreComponentIds.Count);
        Assert.Empty(baseline.OptionalCommercialComponentIds);

        var localTopology = service.GetTopologyProfile(SovereignHostingMode.LocalOnly);
        Assert.Equal(SovereignHostingMode.LocalOnly, localTopology.Mode);
        Assert.True(localTopology.PreservesLocalCoreDuringProviderOutage);
        Assert.False(localTopology.SupportsFederation);

        var unvalidatedRemote = service.TryTransitionHostingMode(new SovereignModeTransitionRequest(
            FromMode: SovereignHostingMode.LocalOnly,
            ToMode: SovereignHostingMode.PersonalServer,
            HasExplicitUserConfirmation: true,
            HasValidatedEndpointOrLocalReturn: false));
        Assert.False(unvalidatedRemote.IsAllowed);
        Assert.Equal(SovereignHostingMode.LocalOnly, unvalidatedRemote.ResultingMode);
        Assert.True(unvalidatedRemote.PreservesLocalCoreWorkflows);

        var returnLocal = service.TryTransitionHostingMode(new SovereignModeTransitionRequest(
            FromMode: SovereignHostingMode.PersonalServer,
            ToMode: SovereignHostingMode.LocalOnly,
            HasExplicitUserConfirmation: true,
            HasValidatedEndpointOrLocalReturn: true));
        Assert.True(returnLocal.IsAllowed, returnLocal.RefusalReason);
        Assert.Equal(SovereignHostingMode.LocalOnly, returnLocal.ResultingMode);
    }

    [Fact]
    public void PrivacyDisclosureMatrix_CoversAllSixCategories_AndBlocksUnconsentedRemoteEgress()
    {
        var service = new KanakkupillaSovereignBaselineService();

        var entries = service.BuildDisclosureEntries(contextRevision: 1);
        Assert.Equal(6, entries.Count);
        Assert.Equal(
            Enum.GetValues<PrivacyDependencyCategory>().OrderBy(value => value),
            entries.Select(entry => entry.Category).Distinct().OrderBy(value => value));

        var localMatrix = service.EvaluatePrivacyDisclosureMatrix(SovereignHostingMode.LocalOnly, contextRevision: 1);
        Assert.Equal(6, localMatrix.CoveredCategories.Count);
        Assert.Contains("kanakkupilla.ava-local", localMatrix.BlockedDependencyIds);
        Assert.Contains("kanakkupilla.gateway-capabilities", localMatrix.BlockedDependencyIds);
        Assert.Contains("kanakkupilla.fx-exchangerate-api", localMatrix.BlockedDependencyIds);
        Assert.False(localMatrix.HistoricalRecordsMutated);

        var localCapability = SovereignModePolicyEvaluator.EvaluateOperation(
            SovereignHostingMode.LocalOnly,
            OperationOnlineRequirement.LocalCapable,
            isServerReachable: false);
        Assert.True(localCapability.IsAllowed, localCapability.RefusalReason);

        Assert.Throws<ArgumentOutOfRangeException>(() => service.BuildDisclosureEntries(-1));
    }

    [Fact]
    public void DataExitPlans_And_DomainInteropMatrix_ValidatePortableFormatsWithoutServerLockIn()
    {
        var service = new KanakkupillaSovereignBaselineService();

        var exitPlans = service.BuildDefaultDataExitPlans();
        Assert.Equal(4, exitPlans.Count);
        Assert.All(exitPlans, plan => Assert.True(plan.Evaluation.IsAllowed, plan.Evaluation.RefusalReason));

        var backupPlan = Assert.Single(exitPlans, plan => plan.FormatId == "KNKPBAK1");
        Assert.Equal(PortableExitArtifactKind.WholeInstanceSnapshot, backupPlan.Kind);
        Assert.False(backupPlan.Evaluation.SupportsSeamlessMigration);
        Assert.Contains(
            backupPlan.Evaluation.RequiredDisclosures,
            disclosure => disclosure.Contains("PreUpgradeRollbackSnapshot=", StringComparison.Ordinal));
        Assert.Contains(
            backupPlan.Evaluation.RequiredDisclosures,
            disclosure => disclosure.Contains("Provider-bound", StringComparison.Ordinal));

        var interop = service.ValidateDomainInteropMatrix();
        Assert.True(interop.IsValid, interop.RefusalReason);
        Assert.Equal(4, interop.NormalizedSpecifications.Count);
        Assert.All(interop.NormalizedSpecifications, spec => Assert.False(spec.RequiresMatrixProtocol));
    }

    [Fact]
    public void FreshEgressAuthority_And_SingleNodePreflight_EnforceFailClosedSafety()
    {
        var service = new KanakkupillaSovereignBaselineService();
        var now = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        var originalAuthority = new SovereignOriginalStartAuthority(
            OriginAccountId: "acct-local-1",
            OriginProfileId: "profile-main",
            StartedAtUtc: now.AddMinutes(-5),
            ConsentRevision: 1);

        var validEgress = service.EvaluateFreshEgress(new SovereignEgressAdmissionRequest(
            OriginalAuthority: originalAuthority,
            CurrentAccountId: "acct-local-1",
            CurrentProfileId: "profile-main",
            SessionBoundary: new SovereignSessionBoundary(
                SovereignAuthorityDimension.AccountLogin,
                SovereignPermissionStatus.Granted,
                OriginalStartAuthorityEpoch: "epoch-1",
                CurrentEpoch: "epoch-1",
                IsRevoked: false),
            IsDeviceOnline: true,
            EvaluatedAtUtc: now,
            BoundaryExpiresAtUtc: now.AddMinutes(10)));
        Assert.True(validEgress.IsAllowed, validEgress.RefusalReason);
        Assert.Equal(originalAuthority, validEgress.PreservedOriginalAuthority);

        var revokedEgress = service.EvaluateFreshEgress(new SovereignEgressAdmissionRequest(
            OriginalAuthority: originalAuthority,
            CurrentAccountId: "acct-local-1",
            CurrentProfileId: "profile-main",
            SessionBoundary: new SovereignSessionBoundary(
                SovereignAuthorityDimension.AccountLogin,
                SovereignPermissionStatus.Revoked,
                OriginalStartAuthorityEpoch: "epoch-1",
                CurrentEpoch: "epoch-1",
                IsRevoked: true),
            IsDeviceOnline: true,
            EvaluatedAtUtc: now,
            BoundaryExpiresAtUtc: now.AddMinutes(10)));
        Assert.False(revokedEgress.IsAllowed);
        Assert.Equal(originalAuthority, revokedEgress.PreservedOriginalAuthority);

        var readyPreflight = service.EvaluateSelfHostPreflight();
        Assert.True(readyPreflight.IsReady, readyPreflight.RefusalReason);
        Assert.Equal(SelfHostDeploymentTier.PersonalSingleNode, readyPreflight.Tier);
        Assert.NotEmpty(readyPreflight.VerifiedServices);

        var inlineKeyRefused = service.EvaluateSelfHostPreflight(new SelfHostPreflightConfig(
            Tier: SelfHostDeploymentTier.PersonalSingleNode,
            CpuCores: 2,
            MemoryMiB: 2048,
            DiskFreeGiB: 20,
            TlsCertificateReference: "inline-unsafe",
            ContainsInlinePrivateKey: true,
            LogRedactionEnabled: true,
            HasPreUpgradeBackup: true,
            HasRollbackPlan: true,
            LastDisasterRecoveryDrillUtc: now,
            FreeOssServiceStack: ["kanakkupilla-app-mit"]));
        Assert.False(inlineKeyRefused.IsReady);

        var snapshot = service.BuildLocalReadinessSnapshot();
        Assert.True(snapshot.PersonalSingleNodePreflight.IsReady);

        var summary = service.BuildRedactedSummaryReport();
        Assert.Contains("LocalOnly", summary, StringComparison.Ordinal);
        Assert.Contains("6/6", summary, StringComparison.Ordinal);
        Assert.Contains("KNKPBAK1", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("Bearer", summary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("BEGIN PRIVATE KEY", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("/Users/", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void AndroidNotificationColdAdmissionSupplier_TracksKanakkupillaMobileTickets_WithoutTicketReuse()
    {
        var supplier = new DefaultAndroidNotificationColdAdmissionSupplier(maximumActiveTickets: 8);
        var mobileBinding = new CanonicalLocalInstanceRoleBinding(
            LocalInstanceRole.Installed,
            LocalInstanceHostKind.Mobile,
            "com.kanakkupilla.kanakkupilla",
            "/data/user/0/com.kanakkupilla.kanakkupilla/files/profile",
            ".profile.lock");

        var admitted = supplier.AdmitColdEntry(new AndroidNotificationColdAdmissionRequest(
            "kp-perm-1",
            mobileBinding,
            "com.kanakkupilla.kanakkupilla",
            RequiresPostNotificationsPermission: true));
        Assert.True(admitted.Succeeded);
        Assert.Equal(AndroidNotificationColdAdmissionStatus.AdmittedPendingLaunch, admitted.Status);

        var launched = supplier.RecordPermissionLaunchUnknown("kp-perm-1", "runtime dialog opened");
        Assert.True(launched.Succeeded);
        Assert.Equal(AndroidNotificationColdAdmissionStatus.LaunchedOutcomeUnknown, launched.Status);

        var resolved = supplier.ResolvePermissionOutcome("kp-perm-1", granted: true);
        Assert.True(resolved.Succeeded);
        Assert.Equal(AndroidNotificationColdAdmissionStatus.SettledGranted, resolved.Status);

        var retired = supplier.RetireTicket("kp-perm-1");
        Assert.True(retired.Succeeded);

        var recycled = supplier.AdmitColdEntry(new AndroidNotificationColdAdmissionRequest(
            "kp-perm-1",
            mobileBinding,
            "com.kanakkupilla.kanakkupilla"));
        Assert.False(recycled.Succeeded);
        Assert.Equal(AndroidNotificationColdAdmissionRefusalReason.DuplicateTicketId, recycled.RefusalReason);
    }
}
