// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Core.Lifecycle;
using Kanakkupilla.Application.Interfaces.Lifecycle;

namespace Kanakkupilla.Infrastructure.Services.Lifecycle;

/// <summary>
/// Production Infrastructure adapter composing Framework's pure offline update manifest evaluator,
/// pre-transition gate / rollback coordinator, and deterministic uninstall planner.
/// Performs zero network I/O and zero filesystem mutations.
/// </summary>
public sealed class KanakkupillaReleaseLifecycleService : IKanakkupillaReleaseLifecycleService
{
    private readonly IAppUpdateManifestEvaluator _updateEvaluator;
    private readonly IAppUninstallPlanner _uninstallPlanner;

    public KanakkupillaReleaseLifecycleService(
        IAppUpdateManifestEvaluator? updateEvaluator = null,
        IAppUninstallPlanner? uninstallPlanner = null)
    {
        _updateEvaluator = updateEvaluator ?? new AppUpdateManifestEvaluator();
        _uninstallPlanner = uninstallPlanner ?? new AppUninstallPlanner();
    }

    public AppUpdateChannelPolicy CreateDefaultUpdatePolicy(
        string targetRuntimeIdentifier,
        bool allowPreRelease = false,
        bool requireManifestSignature = true,
        bool requireArtifactDigestVerification = true,
        IReadOnlyList<string>? trustedKeyIds = null)
        => CreateDefaultUpdatePolicy(
            targetRuntimeIdentifier,
            allowBeta: allowPreRelease,
            allowInternal: false,
            allowPreRelease: allowPreRelease,
            requireManifestSignature: requireManifestSignature,
            requireArtifactDigestVerification: requireArtifactDigestVerification,
            trustedKeyIds: trustedKeyIds);

    public AppUpdateChannelPolicy CreateDefaultUpdatePolicy(
        string targetRuntimeIdentifier,
        bool allowBeta,
        bool allowInternal,
        bool allowPreRelease = false,
        bool requireManifestSignature = true,
        bool requireArtifactDigestVerification = true,
        IReadOnlyList<string>? trustedKeyIds = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetRuntimeIdentifier);

        var allowedChannels = new List<AppUpdateChannel>(3)
        {
            AppUpdateChannel.Stable,
        };

        if (allowBeta || allowPreRelease)
        {
            allowedChannels.Add(AppUpdateChannel.Beta);
        }

        if (allowInternal)
        {
            allowedChannels.Add(AppUpdateChannel.Internal);
        }

        return new AppUpdateChannelPolicy(
            ExpectedAppId: KanakkupillaReleaseIdentity.AppId,
            TargetRuntimeIdentifier: targetRuntimeIdentifier,
            AllowedChannels: allowedChannels,
            AllowPreRelease: allowPreRelease,
            RequireManifestSignature: requireManifestSignature,
            RequireArtifactSignature: false,
            RequireArtifactDigestVerification: requireArtifactDigestVerification,
            AllowDowngrade: false,
            TrustedKeyIds: trustedKeyIds);
    }

    public AppUpdateEvaluationResult EvaluateLocalUpdateManifest(
        AppSemanticVersion currentVersion,
        AppUpdateChannelPolicy policy,
        ReadOnlySpan<byte> manifestJsonUtf8,
        ReadOnlySpan<byte> localArtifactBytes = default,
        bool hasLocalArtifactBytes = false,
        AppSignatureVerificationCallback? manifestSignatureVerifier = null,
        AppSignatureVerificationCallback? artifactSignatureVerifier = null)
    {
        ArgumentNullException.ThrowIfNull(policy);
        return _updateEvaluator.Evaluate(
            currentVersion,
            policy,
            manifestJsonUtf8,
            localArtifactBytes,
            hasLocalArtifactBytes,
            manifestSignatureVerifier,
            artifactSignatureVerifier);
    }

    public AppPreTransitionGateVerdict EvaluatePreTransitionGate(AppPreTransitionGateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return AppLifecycleTransitionCoordinator.EvaluatePreTransitionGate(request);
    }

    public AppReleaseRollbackVerdict EvaluateRollback(AppReleaseRollbackRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return AppLifecycleTransitionCoordinator.EvaluateRollback(request);
    }

    public AppDataFootprintInventory CreateMacOsFootprintInventory(
        string appBundlePath,
        string dataDirectoryPath,
        string? cacheDirectoryPath = null,
        string? logDirectoryPath = null,
        string? keychainService = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appBundlePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectoryPath);

        var entries = new List<AppFootprintEntry>
        {
            new(AppFootprintEntryKind.AppBundle, appBundlePath, IsRequiredForCleanUninstall: true),
            new(AppFootprintEntryKind.ApplicationSupportData, dataDirectoryPath, IsRequiredForCleanUninstall: true, RequiresExplicitUserConfirmation: true),
        };

        if (!string.IsNullOrWhiteSpace(cacheDirectoryPath))
        {
            entries.Add(new AppFootprintEntry(AppFootprintEntryKind.CacheDirectory, cacheDirectoryPath));
        }

        if (!string.IsNullOrWhiteSpace(logDirectoryPath))
        {
            entries.Add(new AppFootprintEntry(AppFootprintEntryKind.LogsDirectory, logDirectoryPath));
        }

        var resolvedKeychain = string.IsNullOrWhiteSpace(keychainService)
            ? KanakkupillaReleaseIdentity.MacOsKeychainService
            : keychainService;

        entries.Add(new AppFootprintEntry(
            AppFootprintEntryKind.KeychainServiceIdentifier,
            resolvedKeychain,
            IsRequiredForCleanUninstall: true,
            RequiresExplicitUserConfirmation: true));
        entries.Add(new AppFootprintEntry(
            AppFootprintEntryKind.PreferencesDomain,
            KanakkupillaReleaseIdentity.AppleBundleIdentifier,
            IsRequiredForCleanUninstall: false));

        return new AppDataFootprintInventory(
            KanakkupillaReleaseIdentity.AppId,
            KanakkupillaReleaseIdentity.AppleBundleIdentifier,
            entries);
    }

    public AppUninstallPlan BuildUninstallPlan(AppUninstallRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _uninstallPlanner.BuildPlan(request);
    }
}
