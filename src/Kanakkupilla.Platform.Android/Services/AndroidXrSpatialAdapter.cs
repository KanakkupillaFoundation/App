using Android.Content;
using Kanakkupilla.Application.Interfaces;

namespace Kanakkupilla.Platform.Android.Services;

/// <summary>
/// Distinguishes Android XR spatial headsets/wired XR glasses (multi-panel spatial workspace)
/// from companion-projected lightweight eyewear using portable <see cref="ICompanionExperienceService"/> contracts.
/// </summary>
public static class AndroidXrSpatialAdapter
{
    public const string FeatureXrSpatialApi = "android.software.xr.api.spatial";
    public const string FeatureXrOpenXr = "android.software.xr.api.openxr";
    public const string FeatureXrHandTracking = "android.hardware.xr.input.hand_tracking";

    public static bool IsSpatialXrDevice(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var pm = context.PackageManager;
        if (pm is null)
            return false;

        return pm.HasSystemFeature(FeatureXrSpatialApi)
            || pm.HasSystemFeature(FeatureXrOpenXr)
            || pm.HasSystemFeature(FeatureXrHandTracking);
    }

    public static SpatialHostKind ResolveHostKind(Context context, bool isLightweightAudioDisplayEyewear = false)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (isLightweightAudioDisplayEyewear)
            return SpatialHostKind.LightweightEyewear;

        return IsSpatialXrDevice(context)
            ? SpatialHostKind.AndroidXrHeadset
            : SpatialHostKind.AndroidXrWiredGlasses;
    }

    public static Task<SpatialReportsWorkspaceDto> LoadReportsWorkspaceAsync(
        ICompanionExperienceService companionService,
        SpatialHostKind hostKind,
        CompanionConnectionState connectionState,
        bool isUnlocked,
        bool revealAmounts,
        int? year = null,
        int? month = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(companionService);
        return companionService.GetSpatialReportsWorkspaceAsync(
            hostKind,
            connectionState,
            isUnlocked,
            revealAmounts,
            year,
            month,
            ct);
    }
}
