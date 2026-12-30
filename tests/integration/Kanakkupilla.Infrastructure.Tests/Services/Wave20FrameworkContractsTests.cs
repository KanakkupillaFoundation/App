// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Abstractions.Media;
using Innvt.Framework.Abstractions.Services;
using Innvt.Framework.Core.Lifecycle;
using Kanakkupilla.Application.Interfaces.Lifecycle;
using Kanakkupilla.Infrastructure;
using Kanakkupilla.Infrastructure.Services.Lifecycle;
using Kanakkupilla.Infrastructure.Services.Media;
using Kanakkupilla.Infrastructure.Services.Sovereign;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class Wave20FrameworkContractsTests
{
    private static byte[] BuildUpdateManifestJson(
        string appId,
        string version,
        string channel,
        string rid,
        long sizeBytes,
        string sha256Hex,
        string? signatureBase64 = "dGVzdC1zaWc=",
        string? sourceFeedLabel = null,
        string signingKeyId = "kanakkupilla-test-key")
    {
        var sigField = signatureBase64 is null
            ? string.Empty
            : $$"""
                ,"manifestSignatureBase64":"{{signatureBase64}}","signingKeyId":"{{signingKeyId}}"
                """;
        var sourceFeedField = sourceFeedLabel is null
            ? string.Empty
            : $$"""
                ,"sourceFeedLabel":"{{sourceFeedLabel}}"
                """;
        var json = $$"""
            {"schemaVersion":1,"appId":"{{appId}}","version":"{{version}}","channel":"{{channel}}","publishedAtUtc":"2026-12-18T00:00:00Z"{{sourceFeedField}}{{sigField}},"artifacts":[{"runtimeIdentifier":"{{rid}}","fileName":"Kanakkupilla-{{version}}-{{rid}}.dmg","sizeBytes":{{sizeBytes}},"sha256":"{{sha256Hex}}"}]}
            """;
        return Encoding.UTF8.GetBytes(json);
    }

    private static byte[] BuildMinimalPngHeader(uint width, uint height)
    {
        var bytes = new byte[29];
        ReadOnlySpan<byte> signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        signature.CopyTo(bytes);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(8, 4), 13);
        bytes[12] = (byte)'I';
        bytes[13] = (byte)'H';
        bytes[14] = (byte)'D';
        bytes[15] = (byte)'R';
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(16, 4), width);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(20, 4), height);
        return bytes;
    }

    [Fact]
    public void ReleaseLifecycleService_EvaluatesUpgradeDowngradeTamperAndAppId()
    {
        var service = new KanakkupillaReleaseLifecycleService();
        var policy = service.CreateDefaultUpdatePolicy("osx-arm64", trustedKeyIds: ["kanakkupilla-test-key"]);

        var payload = "kanakkupilla-macos-release-payload"u8.ToArray();
        var payloadSha = Convert.ToHexStringLower(SHA256.HashData(payload));

        static bool VerifySig(ReadOnlySpan<byte> _, string sigBase64, string? keyId)
            => sigBase64 == "dGVzdC1zaWc=" && keyId == "kanakkupilla-test-key";

        var manifest021 = BuildUpdateManifestJson(
            KanakkupillaReleaseIdentity.AppId, "0.2.1", "stable", "osx-arm64", payload.Length, payloadSha);
        var upgrade = service.EvaluateLocalUpdateManifest(
            new AppSemanticVersion(0, 2, 0),
            policy,
            manifest021,
            payload,
            hasLocalArtifactBytes: true,
            manifestSignatureVerifier: VerifySig);

        Assert.Equal(AppUpdateEvaluationDisposition.UpdateAvailable, upgrade.Disposition);
        Assert.True(upgrade.IsApprovedForStaging);
        Assert.NotNull(upgrade.StagedPlan);
        Assert.True(upgrade.StagedPlan!.VerifiedSha256);
        Assert.True(upgrade.StagedPlan.VerifiedSignature);

        var manifest011 = BuildUpdateManifestJson(
            KanakkupillaReleaseIdentity.AppId, "0.1.1", "stable", "osx-arm64", payload.Length, payloadSha);
        var upgrade010 = service.EvaluateLocalUpdateManifest(
            new AppSemanticVersion(0, 1, 0),
            policy,
            manifest011,
            payload,
            hasLocalArtifactBytes: true,
            manifestSignatureVerifier: VerifySig);
        Assert.Equal(AppUpdateEvaluationDisposition.UpdateAvailable, upgrade010.Disposition);

        var downgradeManifest = BuildUpdateManifestJson(
            KanakkupillaReleaseIdentity.AppId, "0.1.9", "stable", "osx-arm64", payload.Length, payloadSha);
        var downgrade = service.EvaluateLocalUpdateManifest(
            new AppSemanticVersion(0, 2, 0),
            policy,
            downgradeManifest,
            payload,
            hasLocalArtifactBytes: true,
            manifestSignatureVerifier: VerifySig);
        Assert.Equal(AppUpdateEvaluationDisposition.DowngradeBlocked, downgrade.Disposition);
        Assert.False(downgrade.IsApprovedForStaging);

        var tamperedPayload = "tampered-bytes-different-length-and-hash"u8.ToArray();
        var digestMismatch = service.EvaluateLocalUpdateManifest(
            new AppSemanticVersion(0, 2, 0),
            policy,
            manifest021,
            tamperedPayload,
            hasLocalArtifactBytes: true,
            manifestSignatureVerifier: VerifySig);
        Assert.Equal(AppUpdateEvaluationDisposition.DigestMismatch, digestMismatch.Disposition);

        var wrongAppManifest = BuildUpdateManifestJson(
            "other-app", "0.2.1", "stable", "osx-arm64", payload.Length, payloadSha);
        var appIdMismatch = service.EvaluateLocalUpdateManifest(
            new AppSemanticVersion(0, 2, 0),
            policy,
            wrongAppManifest,
            payload,
            hasLocalArtifactBytes: true,
            manifestSignatureVerifier: VerifySig);
        Assert.Equal(AppUpdateEvaluationDisposition.AppIdMismatch, appIdMismatch.Disposition);
    }

    [Fact]
    public void ReleaseLifecycleService_AdmitsInternalAlphaManifestWhenExplicitlyEnabledAndVerifiesEcdsaSignature()
    {
        var service = new KanakkupillaReleaseLifecycleService();
        var stableOnlyPolicy = service.CreateDefaultUpdatePolicy(
            "osx-arm64",
            trustedKeyIds: ["kanakkupilla-phase9-key"]);
        var internalAlphaPolicy = service.CreateDefaultUpdatePolicy(
            "osx-arm64",
            allowBeta: false,
            allowInternal: true,
            trustedKeyIds: ["kanakkupilla-phase9-key"]);

        var payload = "kanakkupilla-0.2.1-osx-arm64-release-zip"u8.ToArray();
        var payloadSha = Convert.ToHexStringLower(SHA256.HashData(payload));

        var evaluator = new AppUpdateManifestEvaluator();
        var unsignedManifest = BuildUpdateManifestJson(
            KanakkupillaReleaseIdentity.AppId,
            "0.2.1",
            "internal",
            "osx-arm64",
            payload.Length,
            payloadSha,
            signatureBase64: "placeholder",
            sourceFeedLabel: "alpha",
            signingKeyId: "kanakkupilla-phase9-key");

        Assert.True(evaluator.TryParseManifest(unsignedManifest, out var parsedManifest, out var parseError), parseError);
        var canonicalPayload = AppUpdateManifestEvaluator.BuildCanonicalSigningPayload(parsedManifest!);

        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signatureBase64 = Convert.ToBase64String(ecdsa.SignData(canonicalPayload, HashAlgorithmName.SHA256));
        var signedManifest = BuildUpdateManifestJson(
            KanakkupillaReleaseIdentity.AppId,
            "0.2.1",
            "internal",
            "osx-arm64",
            payload.Length,
            payloadSha,
            signatureBase64: signatureBase64,
            sourceFeedLabel: "alpha",
            signingKeyId: "kanakkupilla-phase9-key");

        bool VerifyEcdsa(ReadOnlySpan<byte> canonicalBytes, string sigB64, string? keyId)
        {
            if (keyId != "kanakkupilla-phase9-key")
            {
                return false;
            }

            var sigBytes = Convert.FromBase64String(sigB64);
            return ecdsa.VerifyData(canonicalBytes, sigBytes, HashAlgorithmName.SHA256);
        }

        var rejectedByDefault = service.EvaluateLocalUpdateManifest(
            new AppSemanticVersion(0, 2, 0),
            stableOnlyPolicy,
            signedManifest,
            payload,
            hasLocalArtifactBytes: true,
            manifestSignatureVerifier: VerifyEcdsa);
        Assert.Equal(AppUpdateEvaluationDisposition.ChannelDisallowed, rejectedByDefault.Disposition);
        Assert.False(rejectedByDefault.IsApprovedForStaging);

        var admittedInternal = service.EvaluateLocalUpdateManifest(
            new AppSemanticVersion(0, 2, 0),
            internalAlphaPolicy,
            signedManifest,
            payload,
            hasLocalArtifactBytes: true,
            manifestSignatureVerifier: VerifyEcdsa);
        Assert.Equal(AppUpdateEvaluationDisposition.UpdateAvailable, admittedInternal.Disposition);
        Assert.True(admittedInternal.IsApprovedForStaging, admittedInternal.Detail);
        Assert.NotNull(admittedInternal.Manifest);
        Assert.Equal(AppUpdateChannel.Internal, admittedInternal.Manifest!.Channel);
        Assert.Equal("alpha", admittedInternal.Manifest.SourceFeedLabel);
        Assert.NotNull(admittedInternal.StagedPlan);
        Assert.True(admittedInternal.StagedPlan!.VerifiedSha256);
        Assert.True(admittedInternal.StagedPlan.VerifiedSignature);

        var tamperedPayload = (byte[])payload.Clone();
        tamperedPayload[0] ^= 0xFF;
        var tamperedVerdict = service.EvaluateLocalUpdateManifest(
            new AppSemanticVersion(0, 2, 0),
            internalAlphaPolicy,
            signedManifest,
            tamperedPayload,
            hasLocalArtifactBytes: true,
            manifestSignatureVerifier: VerifyEcdsa);
        Assert.Equal(AppUpdateEvaluationDisposition.DigestMismatch, tamperedVerdict.Disposition);
        Assert.False(tamperedVerdict.IsApprovedForStaging);
    }

    [Fact]
    public void ReleaseLifecycleService_EnforcesTransitionGateAndRollbackInvariants()
    {
        var service = new KanakkupillaReleaseLifecycleService();
        var validDigest = new string('a', 64);
        var proof = new AppPreTransitionSnapshotProof(
            SnapshotRelativeLabel: "backups/pre-update-0.2.1.kpbackup",
            IsEncrypted: true,
            IsWholeInstanceSnapshot: true,
            CoversDatabase: true,
            CoversKeyReferences: true,
            CapturedBeforeMutation: true,
            Sha256Hex: validDigest);

        var undrained = service.EvaluatePreTransitionGate(new AppPreTransitionGateRequest(
            KanakkupillaReleaseIdentity.AppId,
            AppLifecycleTransitionKind.InPlaceUpdate,
            new AppSemanticVersion(0, 2, 0),
            new AppSemanticVersion(0, 2, 1),
            AppWorkDrainStatus.ActiveWorkHeld,
            UnresolvedFormRecoveryCount: 0,
            HasUnknownHeldOutcomes: false,
            SnapshotProof: proof));
        Assert.False(undrained.IsApproved);
        Assert.Equal("work_drain_incomplete", undrained.RefusalReason);

        var missingProof = service.EvaluatePreTransitionGate(new AppPreTransitionGateRequest(
            KanakkupillaReleaseIdentity.AppId,
            AppLifecycleTransitionKind.InPlaceUpdate,
            new AppSemanticVersion(0, 2, 0),
            new AppSemanticVersion(0, 2, 1),
            AppWorkDrainStatus.Drained,
            UnresolvedFormRecoveryCount: 0,
            HasUnknownHeldOutcomes: false,
            SnapshotProof: null));
        Assert.False(missingProof.IsApproved);
        Assert.Equal("pre_transition_snapshot_required", missingProof.RefusalReason);

        var approvedUpdate = service.EvaluatePreTransitionGate(new AppPreTransitionGateRequest(
            KanakkupillaReleaseIdentity.AppId,
            AppLifecycleTransitionKind.InPlaceUpdate,
            new AppSemanticVersion(0, 2, 0),
            new AppSemanticVersion(0, 2, 1),
            AppWorkDrainStatus.Drained,
            UnresolvedFormRecoveryCount: 0,
            HasUnknownHeldOutcomes: false,
            SnapshotProof: proof));
        Assert.True(approvedUpdate.IsApproved, approvedUpdate.RefusalReason);
        Assert.True(approvedUpdate.MustPreserveCurrentCredentials);

        var approvedRollback = service.EvaluateRollback(new AppReleaseRollbackRequest(
            KanakkupillaReleaseIdentity.AppId,
            new AppSemanticVersion(0, 2, 1),
            new AppSemanticVersion(0, 2, 0),
            validDigest,
            validDigest,
            ExplicitOperatorRollbackToken: "operator-confirmed-rollback",
            SafetySnapshotProof: proof));
        Assert.True(approvedRollback.IsApproved, approvedRollback.RefusalReason);
        Assert.True(approvedRollback.MustPreserveLaterCredentialRotations);
    }

    [Fact]
    public void ReleaseLifecycleService_PlansSafeUninstallAndRejectsUnsafePathsOrMissingToken()
    {
        var service = new KanakkupillaReleaseLifecycleService();
        var inventory = service.CreateMacOsFootprintInventory(
            appBundlePath: "/opt/kanakkupilla/Kanakkupilla.app",
            dataDirectoryPath: "/opt/kanakkupilla/ApplicationSupport/Kanakkupilla",
            cacheDirectoryPath: "/opt/kanakkupilla/Caches/Kanakkupilla",
            logDirectoryPath: "/opt/kanakkupilla/Logs/Kanakkupilla");

        var retainPlan = service.BuildUninstallPlan(new AppUninstallRequest(
            inventory,
            AppUninstallRetentionMode.KeepUserDataAndCredentials));
        Assert.True(retainPlan.IsExecutable, retainPlan.DiagnosticCode);
        Assert.Contains(
            retainPlan.PreservedEntries,
            e => e.Kind == AppFootprintEntryKind.ApplicationSupportData);
        Assert.Contains(
            retainPlan.PreservedEntries,
            e => e.Kind == AppFootprintEntryKind.KeychainServiceIdentifier
                && e.Target == KanakkupillaReleaseIdentity.MacOsKeychainService);

        var missingTokenPlan = service.BuildUninstallPlan(new AppUninstallRequest(
            inventory,
            AppUninstallRetentionMode.FullCleanResetConfirmedWithoutBackup,
            ExplicitDestructiveConfirmationToken: "wrong-token"));
        Assert.Equal(AppUninstallPlanStatus.MissingDestructiveConfirmation, missingTokenPlan.Status);
        Assert.False(missingTokenPlan.IsExecutable);

        var confirmedResetPlan = service.BuildUninstallPlan(new AppUninstallRequest(
            inventory,
            AppUninstallRetentionMode.FullCleanResetConfirmedWithoutBackup,
            ExplicitDestructiveConfirmationToken:
                AppUninstallPlanner.CreateDestructiveConfirmationToken(KanakkupillaReleaseIdentity.AppId)));
        Assert.True(confirmedResetPlan.IsExecutable, confirmedResetPlan.DiagnosticCode);
        Assert.Empty(confirmedResetPlan.PreservedEntries);

        var unsafeInventory = service.CreateMacOsFootprintInventory(
            appBundlePath: "/Applications",
            dataDirectoryPath: "/opt/kanakkupilla/ApplicationSupport/Kanakkupilla");
        var unsafePlan = service.BuildUninstallPlan(new AppUninstallRequest(
            unsafeInventory,
            AppUninstallRetentionMode.KeepUserDataAndCredentials));
        Assert.Equal(AppUninstallPlanStatus.UnsafePathRefused, unsafePlan.Status);
    }

    [Fact]
    public void RasterAdmissionPolicy_AdmitsValidPngAndRefusesBudgetOrHeaderViolations()
    {
        var policy = new KanakkupillaRasterAdmissionPolicy();
        var validPng = BuildMinimalPngHeader(800, 600);

        var admitted = policy.EvaluateReceiptHeader(validPng, totalEncodedBytes: 4096);
        Assert.True(admitted.CanDecode, admitted.DiagnosticCode);
        Assert.Equal(RasterImageFormat.Png, admitted.Header!.Format);
        Assert.Equal(800, admitted.Header.Width);
        Assert.Equal(600, admitted.Header.Height);

        var bytesExceeded = policy.EvaluateReceiptHeader(
            validPng,
            totalEncodedBytes: KanakkupillaRasterAdmissionPolicy.ReceiptAttachmentPreviewDefault.MaxEncodedBytes + 1);
        Assert.Equal(RasterDecodePlanStatus.EncodedBytesExceeded, bytesExceeded.Status);
        Assert.False(bytesExceeded.CanDecode);

        var hugePng = BuildMinimalPngHeader(5000, 5000);
        var dimensionsExceeded = policy.EvaluateReceiptHeader(hugePng, totalEncodedBytes: 4096);
        Assert.Equal(RasterDecodePlanStatus.DimensionsExceeded, dimensionsExceeded.Status);

        var corruptHeader = "not-an-image-header-bytes"u8.ToArray();
        var corrupt = policy.EvaluateReceiptHeader(corruptHeader, totalEncodedBytes: corruptHeader.Length);
        Assert.Equal(RasterDecodePlanStatus.InvalidOrUnsupportedHeader, corrupt.Status);
    }

    [Fact]
    public void SovereignBaselineService_VerifiesOssRosterAndTransitionGuards()
    {
        var service = new KanakkupillaSovereignBaselineService();

        var baseline = service.EvaluateCoreBaseline();
        Assert.True(baseline.IsValid, baseline.RefusalReason);
        Assert.Contains("kanakkupilla-app", baseline.VerifiedCoreComponentIds);
        Assert.Contains("innvt-framework-core", baseline.VerifiedCoreComponentIds);

        var unconfirmed = service.TryTransitionHostingMode(new SovereignModeTransitionRequest(
            FromMode: SovereignHostingMode.LocalOnly,
            ToMode: SovereignHostingMode.PersonalServer,
            HasExplicitUserConfirmation: false,
            HasValidatedEndpointOrLocalReturn: true));
        Assert.False(unconfirmed.IsAllowed);
        Assert.True(unconfirmed.PreservesLocalCoreWorkflows);

        var outageBlocked = service.TryTransitionHostingMode(new SovereignModeTransitionRequest(
            FromMode: SovereignHostingMode.LocalOnly,
            ToMode: SovereignHostingMode.PersonalServer,
            HasExplicitUserConfirmation: true,
            HasValidatedEndpointOrLocalReturn: true,
            IsProviderOutageActive: true));
        Assert.False(outageBlocked.IsAllowed);
        Assert.True(outageBlocked.PreservesLocalCoreWorkflows);

        var confirmed = service.TryTransitionHostingMode(new SovereignModeTransitionRequest(
            FromMode: SovereignHostingMode.LocalOnly,
            ToMode: SovereignHostingMode.PersonalServer,
            HasExplicitUserConfirmation: true,
            HasValidatedEndpointOrLocalReturn: true));
        Assert.True(confirmed.IsAllowed, confirmed.RefusalReason);
        Assert.Equal(SovereignHostingMode.PersonalServer, confirmed.ResultingMode);
    }

    [Fact]
    public void AddInfrastructure_RegistersWave20LifecycleMediaAndSovereignServices()
    {
        using var provider = new ServiceCollection()
            .AddInfrastructure("unused-wave20-di-composition.db")
            .BuildServiceProvider();

        Assert.NotNull(provider.GetRequiredService<IAppUpdateManifestEvaluator>());
        Assert.NotNull(provider.GetRequiredService<IAppUninstallPlanner>());
        Assert.NotNull(provider.GetRequiredService<IKanakkupillaReleaseLifecycleService>());
        Assert.NotNull(provider.GetRequiredService<IBoundedRasterHeaderInspector>());
        Assert.NotNull(provider.GetRequiredService<KanakkupillaRasterAdmissionPolicy>());
        Assert.NotNull(provider.GetRequiredService<KanakkupillaSovereignBaselineService>());
    }
}
