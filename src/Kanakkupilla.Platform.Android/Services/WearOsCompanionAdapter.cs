using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Kanakkupilla.Application.Interfaces;

namespace Kanakkupilla.Platform.Android.Services;

/// <summary>
/// Thin Android Wear OS capability and wrist-layout projector backed by
/// <see cref="ICompanionExperienceService"/> with explicit non-standalone companion status.
/// </summary>
public static class WearOsCompanionAdapter
{
    public const double DefaultRoundInsetFactor = 0.1464d; // (sqrt(2) - 1) / (2 * sqrt(2)) square-in-circle inset.
    public const double RecommendedRotaryScrollStepDp = 44d;

    public static bool IsWatchDevice(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.PackageManager?.HasSystemFeature(PackageManager.FeatureWatch) == true;
    }

    public static bool IsRoundWatchScreen(Configuration? configuration)
    {
        if (configuration is null || !OperatingSystem.IsAndroidVersionAtLeast(23))
            return false;
        return configuration.IsScreenRound;
    }

    public static double ComputeRoundChinInsetDp(double diameterDp, bool isRoundScreen)
    {
        if (!isRoundScreen || !double.IsFinite(diameterDp) || diameterDp <= 0d)
            return 0d;
        return Math.Round(diameterDp * DefaultRoundInsetFactor, 1, MidpointRounding.AwayFromZero);
    }

    public static double NormalizeRotaryScrollDelta(float verticalScrollTicks, double appliedFontScale)
    {
        if (!float.IsFinite(verticalScrollTicks) || Math.Abs(verticalScrollTicks) < float.Epsilon)
            return 0d;
        var scale = double.IsFinite(appliedFontScale) && appliedFontScale > 0d
            ? Math.Clamp(appliedFontScale, 0.85d, 2.0d)
            : 1.0d;
        return verticalScrollTicks * RecommendedRotaryScrollStepDp * scale;
    }

    public static Task<WristGlanceSnapshotDto> LoadWristGlanceAsync(
        ICompanionExperienceService companionService,
        CompanionConnectionState connectionState,
        bool isUnlocked,
        bool revealAmounts,
        DateTimeOffset? lastSyncUtc = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(companionService);
        return companionService.GetWristGlanceAsync(
            CompanionDeviceKind.WearOs,
            connectionState,
            isUnlocked,
            revealAmounts,
            lastSyncUtc,
            ct);
    }
}
