// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using Innvt.Framework.Abstractions.Lifecycle;

namespace Kanakkupilla.Application.Interfaces.Lifecycle;

/// <summary>
/// Canonical installer and release identity constants shared across desktop packaging and update evaluation.
/// </summary>
public static class KanakkupillaReleaseIdentity
{
    public const string AppId = "kanakkupilla";
    public const string AppleBundleIdentifier = "com.kanakkupilla.kanakkupilla";
    public const string WindowsIdentity = "Kanakkupilla.Kanakkupilla";
    public const string MacOsKeychainService = "com.kanakkupilla.desktop";
}

/// <summary>
/// Coordinates offline update manifest evaluation, pre-transition work-drain/snapshot gates,
/// predecessor rollback checks, and fail-closed uninstall planning over shared Framework contracts.
/// </summary>
public interface IKanakkupillaReleaseLifecycleService
{
    AppUpdateChannelPolicy CreateDefaultUpdatePolicy(
        string targetRuntimeIdentifier,
        bool allowPreRelease = false,
        bool requireManifestSignature = true,
        bool requireArtifactDigestVerification = true,
        IReadOnlyList<string>? trustedKeyIds = null);

    AppUpdateChannelPolicy CreateDefaultUpdatePolicy(
        string targetRuntimeIdentifier,
        bool allowBeta,
        bool allowInternal,
        bool allowPreRelease = false,
        bool requireManifestSignature = true,
        bool requireArtifactDigestVerification = true,
        IReadOnlyList<string>? trustedKeyIds = null);

    AppUpdateEvaluationResult EvaluateLocalUpdateManifest(
        AppSemanticVersion currentVersion,
        AppUpdateChannelPolicy policy,
        ReadOnlySpan<byte> manifestJsonUtf8,
        ReadOnlySpan<byte> localArtifactBytes = default,
        bool hasLocalArtifactBytes = false,
        AppSignatureVerificationCallback? manifestSignatureVerifier = null,
        AppSignatureVerificationCallback? artifactSignatureVerifier = null);

    AppPreTransitionGateVerdict EvaluatePreTransitionGate(AppPreTransitionGateRequest request);

    AppReleaseRollbackVerdict EvaluateRollback(AppReleaseRollbackRequest request);

    AppDataFootprintInventory CreateMacOsFootprintInventory(
        string appBundlePath,
        string dataDirectoryPath,
        string? cacheDirectoryPath = null,
        string? logDirectoryPath = null,
        string? keychainService = null);

    AppUninstallPlan BuildUninstallPlan(AppUninstallRequest request);
}
