using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Core.Layout;
using Innvt.Framework.Design;
using Innvt.Framework.Modules.Calendar;
using Innvt.Framework.Modules.Chat;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Controls;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Views;
using AdaptiveLayoutPolicy = Kanakkupilla.UI.Services.AdaptiveLayoutPolicy;

namespace Kanakkupilla.UI.Tests;

public sealed class MultiDeviceContractClassificationTests
{
    public static IEnumerable<object[]> SixTargetFormFactorEnvelopes()
    {
        // Foldable Android (unfolded dual-pane with device-supplied hinge gap)
        yield return
        [
            "Foldable Android",
            new ViewportGeometry(880, 900, FontScale: 1.0, HingeGap: 24, IsFoldableSpanning: true, IsSpatial: false),
            DeviceFormFactorClass.FoldableDualPane,
            ShellDeviceProfile.Foldable,
            48d,
            24d,
            24d,
            18d,
            "foldable/android",
        ];

        // Foldable iOS (unfolded dual-pane relying on default hinge gap fallback when spanning)
        yield return
        [
            "Foldable iOS",
            new ViewportGeometry(844, 780, FontScale: 1.0, HingeGap: 20, IsFoldableSpanning: true, IsSpatial: false),
            DeviceFormFactorClass.FoldableDualPane,
            ShellDeviceProfile.Foldable,
            48d,
            24d,
            20d,
            18d,
            "foldable/ios",
        ];

        // watchOS (Apple Watch compact wrist envelope)
        yield return
        [
            "watchOS",
            new ViewportGeometry(198, 242, FontScale: 1.0),
            DeviceFormFactorClass.Watch,
            ShellDeviceProfile.Watch,
            40d,
            10d,
            0d,
            10d,
            "watch/watchos",
        ];

        // Wear OS (compact circular/square wrist envelope below 280 normalized width)
        yield return
        [
            "Wear OS",
            new ViewportGeometry(227, 227, FontScale: 1.0),
            DeviceFormFactorClass.Watch,
            ShellDeviceProfile.Watch,
            40d,
            10d,
            0d,
            10d,
            "watch/wearos",
        ];

        // visionOS (spatial volumetric window envelope)
        yield return
        [
            "visionOS",
            new ViewportGeometry(1280, 720, FontScale: 1.0, HingeGap: 0, IsFoldableSpanning: false, IsSpatial: true),
            DeviceFormFactorClass.SpatialWindow,
            ShellDeviceProfile.Spatial,
            48d,
            24d,
            0d,
            32d,
            "spatial/visionos",
        ];

        // Android XR (spatial panel / headset envelope)
        yield return
        [
            "Android XR",
            new ViewportGeometry(1180, 820, FontScale: 1.0, HingeGap: 16, IsFoldableSpanning: true, IsSpatial: true),
            DeviceFormFactorClass.SpatialWindow,
            ShellDeviceProfile.Spatial,
            48d,
            24d,
            16d,
            32d,
            "spatial/androidxr",
        ];
    }

    [Fact]
    public void KanakkupillaShellBreakpoints_AndDesignMetrics_RetainMultiDeviceConstants()
    {
        var bp = AdaptiveLayoutPolicy.KanakkupillaShellBreakpoints;
        Assert.Equal(840d, bp.NavigationRailMinimumWidth);
        Assert.Equal(600d, bp.MultiColumnContentMinimumWidth);
        Assert.Equal(720d, bp.MasterDetailMinimumWidth);
        Assert.Equal(840d, bp.ExpandedContentMinimumWidth);

        Assert.Equal(280d, MultiDeviceLayoutClassifier.WatchMaximumWidth);
        Assert.Equal(DesignMetrics.WatchMinTouchCompact, MultiDeviceLayoutClassifier.WatchMinTouchTarget);
        Assert.Equal(40d, DesignMetrics.WatchMinTouchCompact);
        Assert.Equal(DesignMetrics.WatchContentPadding, MultiDeviceLayoutClassifier.WatchContentPadding);
        Assert.Equal(10d, DesignMetrics.WatchContentPadding);
        Assert.Equal(DesignMetrics.FoldableHingeGap, MultiDeviceLayoutClassifier.DefaultFoldableHingeGap);
        Assert.Equal(24d, DesignMetrics.FoldableHingeGap);
        Assert.Equal(DesignMetrics.SpatialWindowRadius, MultiDeviceLayoutClassifier.SpatialWindowCornerRadius);
        Assert.Equal(32d, DesignMetrics.SpatialWindowRadius);
        Assert.Equal(DesignMetrics.SpatialOrnamentGap, MultiDeviceLayoutClassifier.SpatialOrnamentGap);
        Assert.Equal(16d, DesignMetrics.SpatialOrnamentGap);
        Assert.Equal(48d, DesignMetrics.MinTouchSize);
        Assert.Equal(24d, DesignMetrics.GlassBlurRadius);
    }

    [Theory]
    [MemberData(nameof(SixTargetFormFactorEnvelopes))]
    public void SixTargetFormFactors_ClassifyConsistentlyAcrossPolicyAndContinuityEnvelope(
        string targetName,
        ViewportGeometry viewport,
        DeviceFormFactorClass expectedFormFactor,
        ShellDeviceProfile expectedShellProfile,
        double expectedMinTouchTarget,
        double expectedContentPadding,
        double expectedHingeGap,
        double expectedCornerRadius,
        string routeKey)
    {
        var actualFormFactor = AdaptiveLayoutPolicy.ClassifyFormFactor(viewport);
        Assert.Equal(expectedFormFactor, actualFormFactor);
        Assert.Equal(expectedShellProfile, AdaptiveLayoutPolicy.ToShellDeviceProfile(actualFormFactor));
        Assert.Equal(expectedMinTouchTarget, AdaptiveLayoutPolicy.GetRecommendedMinTouchTarget(actualFormFactor));
        Assert.Equal(expectedContentPadding, AdaptiveLayoutPolicy.GetRecommendedContentPadding(actualFormFactor));
        Assert.Equal(expectedHingeGap, AdaptiveLayoutPolicy.GetRecommendedHingeGap(viewport));
        Assert.Equal(expectedCornerRadius, AdaptiveLayoutPolicy.GetRecommendedWindowCornerRadius(actualFormFactor));

        var envelope = AdaptiveLayoutPolicy.CreateContinuityEnvelope(
            routeKey: routeKey,
            formFactor: actualFormFactor,
            capturedAtUtc: new DateTimeOffset(2026, 12, 9, 10, 30, 0, TimeSpan.Zero),
            selectionId: $"sel-{targetName.Replace(' ', '-').ToLowerInvariant()}",
            cursorAnchor: "anchor-top");

        Assert.Equal(DeviceContinuityLimits.CurrentSchemaVersion, envelope.SchemaVersion);
        Assert.Equal("kanakkupilla", envelope.AppId);
        Assert.Equal(actualFormFactor, envelope.SourceFormFactor);
        Assert.Equal(DeviceContinuityValidationStatus.Valid, envelope.Validate());
    }

    [Theory]
    [InlineData(279.99, 1.0, DeviceFormFactorClass.Watch)]
    [InlineData(280.0, 1.0, DeviceFormFactorClass.PhoneCompact)]
    [InlineData(419.99, 1.5, DeviceFormFactorClass.Watch)] // 419.99 / 1.5 = 279.993 < 280
    [InlineData(420.0, 1.5, DeviceFormFactorClass.PhoneCompact)] // 420 / 1.5 = 280 -> PhoneCompact
    [InlineData(599.99, 1.0, DeviceFormFactorClass.PhoneCompact)]
    [InlineData(600.0, 1.0, DeviceFormFactorClass.TabletMedium)]
    [InlineData(839.99, 1.0, DeviceFormFactorClass.TabletMedium)]
    [InlineData(840.0, 1.0, DeviceFormFactorClass.DesktopExpanded)]
    public void WatchAndStandardThresholds_NormalizeAgainstFontScaleAndCoverFoldingPhone(
        double width,
        double fontScale,
        DeviceFormFactorClass expectedFormFactor)
    {
        var viewport = new ViewportGeometry(width, 600, FontScale: fontScale);
        Assert.Equal(expectedFormFactor, AdaptiveLayoutPolicy.ClassifyFormFactor(viewport));
    }

    [Fact]
    public void FoldableAndInvalidViewports_FollowConservativeHingeAndFallbackContracts()
    {
        // Spanning without explicit positive hinge gap falls back to DefaultFoldableHingeGap (24),
        // while classification requires explicit HingeGap > 0 on spanning layouts.
        var spanningNoGap = new ViewportGeometry(720, 800, HingeGap: 0, IsFoldableSpanning: true);
        Assert.Equal(DesignMetrics.FoldableHingeGap, AdaptiveLayoutPolicy.GetRecommendedHingeGap(spanningNoGap));
        Assert.Equal(DeviceFormFactorClass.TabletMedium, AdaptiveLayoutPolicy.ClassifyFormFactor(spanningNoGap));

        // Non-spanning phone/tablet cover display yields zero hinge gap.
        var foldedCover = new ViewportGeometry(390, 844, HingeGap: 0, IsFoldableSpanning: false);
        Assert.Equal(0d, AdaptiveLayoutPolicy.GetRecommendedHingeGap(foldedCover));
        Assert.Equal(DeviceFormFactorClass.PhoneCompact, AdaptiveLayoutPolicy.ClassifyFormFactor(foldedCover));
        Assert.Equal(10d, AdaptiveLayoutPolicy.GetRecommendedWindowCornerRadius(DeviceFormFactorClass.PhoneCompact));
        Assert.Equal(16d, AdaptiveLayoutPolicy.GetRecommendedContentPadding(DeviceFormFactorClass.PhoneCompact));
        Assert.Equal(16d, AdaptiveLayoutPolicy.GetRecommendedContentPadding(DeviceFormFactorClass.TabletMedium));
        Assert.Equal(18d, AdaptiveLayoutPolicy.GetRecommendedWindowCornerRadius(DeviceFormFactorClass.DesktopExpanded));

        // Invalid geometries fall back safely to PhoneCompact and 0 hinge gap.
        foreach (var invalid in new[]
        {
            new ViewportGeometry(0, 800),
            new ViewportGeometry(400, 0),
            new ViewportGeometry(-100, 800),
            new ViewportGeometry(double.NaN, 800),
            new ViewportGeometry(800, double.PositiveInfinity),
            new ViewportGeometry(800, 800, FontScale: 0),
            new ViewportGeometry(800, 800, HingeGap: -1, IsFoldableSpanning: true),
            new ViewportGeometry(double.MaxValue, 800, FontScale: double.Epsilon),
        })
        {
            Assert.Equal(DeviceFormFactorClass.PhoneCompact, AdaptiveLayoutPolicy.ClassifyFormFactor(invalid));
            Assert.Equal(0d, AdaptiveLayoutPolicy.GetRecommendedHingeGap(invalid));
        }

        // Spatial always takes precedence even if spanning+hinge flags are also present.
        var spatialPrecedence = new ViewportGeometry(200, 200, HingeGap: 24, IsFoldableSpanning: true, IsSpatial: true);
        Assert.Equal(DeviceFormFactorClass.SpatialWindow, AdaptiveLayoutPolicy.ClassifyFormFactor(spatialPrecedence));

        Assert.Equal(ShellDeviceProfile.Standard, AdaptiveLayoutPolicy.ToShellDeviceProfile((DeviceFormFactorClass)999));
    }

    [Fact]
    public void DeviceContinuityEnvelope_EnforcesSchemaBoundsUtcAndControlCharacterRejections()
    {
        var utcNow = new DateTimeOffset(2026, 12, 9, 10, 30, 0, TimeSpan.Zero);

        // Optional SelectionId / CursorAnchor null is explicitly admitted.
        var minimal = AdaptiveLayoutPolicy.CreateContinuityEnvelope("home", DeviceFormFactorClass.Watch, utcNow);
        Assert.Equal(DeviceContinuityValidationStatus.Valid, minimal.Validate());

        // Exact max-length ASCII boundaries pass.
        var maxBoundaries = new DeviceContinuityEnvelope(
            DeviceContinuityLimits.CurrentSchemaVersion,
            new string('a', DeviceContinuityLimits.MaxAppIdLength),
            new string('r', DeviceContinuityLimits.MaxRouteKeyLength),
            new string('s', DeviceContinuityLimits.MaxSelectionIdLength),
            new string('c', DeviceContinuityLimits.MaxCursorAnchorLength),
            DeviceFormFactorClass.DesktopExpanded,
            utcNow);
        Assert.Equal(DeviceContinuityValidationStatus.Valid, maxBoundaries.Validate());

        Assert.Equal(DeviceContinuityValidationStatus.UnsupportedSchema,
            (minimal with { SchemaVersion = "2" }).Validate());
        Assert.Equal(DeviceContinuityValidationStatus.InvalidAppId,
            (minimal with { AppId = "" }).Validate());
        Assert.Equal(DeviceContinuityValidationStatus.InvalidAppId,
            (minimal with { AppId = new string('a', DeviceContinuityLimits.MaxAppIdLength + 1) }).Validate());
        Assert.Equal(DeviceContinuityValidationStatus.InvalidAppId,
            (minimal with { AppId = "kanakkupilla\u00e9" }).Validate());
        Assert.Equal(DeviceContinuityValidationStatus.InvalidRouteKey,
            (minimal with { RouteKey = "  " }).Validate());
        Assert.Equal(DeviceContinuityValidationStatus.InvalidRouteKey,
            (minimal with { RouteKey = "route\nkey" }).Validate());
        Assert.Equal(DeviceContinuityValidationStatus.InvalidRouteKey,
            (minimal with { RouteKey = new string('r', DeviceContinuityLimits.MaxRouteKeyLength + 1) }).Validate());
        Assert.Equal(DeviceContinuityValidationStatus.InvalidSelectionId,
            (minimal with { SelectionId = "" }).Validate());
        Assert.Equal(DeviceContinuityValidationStatus.InvalidSelectionId,
            (minimal with { SelectionId = "   " }).Validate());
        Assert.Equal(DeviceContinuityValidationStatus.InvalidSelectionId,
            (minimal with { SelectionId = "sel\0id" }).Validate());
        Assert.Equal(DeviceContinuityValidationStatus.InvalidSelectionId,
            (minimal with { SelectionId = new string('s', DeviceContinuityLimits.MaxSelectionIdLength + 1) }).Validate());
        Assert.Equal(DeviceContinuityValidationStatus.InvalidCursorAnchor,
            (minimal with { CursorAnchor = "" }).Validate());
        Assert.Equal(DeviceContinuityValidationStatus.InvalidCursorAnchor,
            (minimal with { CursorAnchor = "anc\rhor" }).Validate());
        Assert.Equal(DeviceContinuityValidationStatus.InvalidCursorAnchor,
            (minimal with { CursorAnchor = new string('c', DeviceContinuityLimits.MaxCursorAnchorLength + 1) }).Validate());
        Assert.Equal(DeviceContinuityValidationStatus.InvalidFormFactor,
            (minimal with { SourceFormFactor = (DeviceFormFactorClass)42 }).Validate());
        Assert.Equal(DeviceContinuityValidationStatus.NonUtcTimestamp,
            (minimal with { CapturedAtUtc = new DateTimeOffset(2026, 12, 9, 16, 0, 0, TimeSpan.FromHours(5.5)) }).Validate());
    }

    [Fact]
    public void GetFoldablePaneWidths_AdaptsCompactFoldableWideDesktopAndInvalidViewports()
    {
        var compactPhone = new ViewportGeometry(390, 844);
        var compactWidths = AdaptiveLayoutPolicy.GetFoldablePaneWidths(compactPhone);
        Assert.Equal(0d, compactWidths.HingeGap);
        Assert.Equal(0d, compactWidths.SecondaryWidth);
        Assert.True(compactWidths.PrimaryWidth > 0d && compactWidths.PrimaryWidth <= compactPhone.Width);

        var foldableExplicit = new ViewportGeometry(880, 900, FontScale: 1.0, HingeGap: 24, IsFoldableSpanning: true);
        var foldableWidths = AdaptiveLayoutPolicy.GetFoldablePaneWidths(foldableExplicit);
        Assert.Equal(24d, foldableWidths.HingeGap);
        Assert.True(foldableWidths.PrimaryWidth > 0d);
        Assert.True(foldableWidths.SecondaryWidth > 0d);
        Assert.True(foldableWidths.PrimaryWidth + foldableWidths.HingeGap + foldableWidths.SecondaryWidth <= foldableExplicit.Width + 1e-6);

        var foldableFallback = new ViewportGeometry(844, 780, FontScale: 1.0, HingeGap: 0, IsFoldableSpanning: true);
        var fallbackWidths = AdaptiveLayoutPolicy.GetFoldablePaneWidths(foldableFallback);
        Assert.Equal(DesignMetrics.FoldableHingeGap, fallbackWidths.HingeGap);
        Assert.True(fallbackWidths.PrimaryWidth > 0d);
        Assert.True(fallbackWidths.SecondaryWidth > 0d);
        Assert.True(fallbackWidths.PrimaryWidth + fallbackWidths.HingeGap + fallbackWidths.SecondaryWidth <= foldableFallback.Width + 1e-6);

        var wideDesktop = new ViewportGeometry(1280, 800, FontScale: 1.0);
        var desktopWidths = AdaptiveLayoutPolicy.GetFoldablePaneWidths(wideDesktop);
        Assert.Equal(0d, desktopWidths.HingeGap);
        Assert.True(double.IsFinite(desktopWidths.PrimaryWidth) && desktopWidths.PrimaryWidth > 0d);
        Assert.True(double.IsFinite(desktopWidths.SecondaryWidth) && desktopWidths.SecondaryWidth >= 0d);
        Assert.True(desktopWidths.PrimaryWidth + desktopWidths.HingeGap + desktopWidths.SecondaryWidth <= wideDesktop.Width + 1e-6);

        foreach (var invalid in new[]
        {
            new ViewportGeometry(0, 800),
            new ViewportGeometry(400, 0),
            new ViewportGeometry(-100, 800),
            new ViewportGeometry(double.NaN, 800),
            new ViewportGeometry(800, double.PositiveInfinity),
            new ViewportGeometry(800, 800, FontScale: 0),
            new ViewportGeometry(800, 800, HingeGap: -1, IsFoldableSpanning: true),
        })
        {
            var invalidWidths = AdaptiveLayoutPolicy.GetFoldablePaneWidths(invalid);
            var expectedPrimary = double.IsFinite(invalid.Width) && invalid.Width > 0 ? invalid.Width : 0d;
            Assert.Equal(expectedPrimary, invalidWidths.PrimaryWidth);
            Assert.Equal(0d, invalidWidths.HingeGap);
            Assert.Equal(0d, invalidWidths.SecondaryWidth);
        }
    }
}

[Collection("Live region visual tree")]
public sealed class MultiDeviceContinuityStateContractTests
{
    [Fact]
    public void TryUpdateViewport_AcceptsValidBoundsAndPreservesPriorViewportOnInvalidInput()
    {
        var state = MultiDeviceContinuityState.Shared;
        state.Clear();
        try
        {
            Assert.Null(state.CurrentViewport);
            Assert.Null(state.CurrentEnvelope);

            var compact = new ViewportGeometry(390, 844, FontScale: 1.0);
            Assert.True(state.TryUpdateViewport(compact));
            Assert.Equal(compact, state.CurrentViewport);

            var foldable = new ViewportGeometry(880, 900, FontScale: 1.12, HingeGap: 24, IsFoldableSpanning: true);
            Assert.True(state.TryUpdateViewport(foldable));
            Assert.Equal(foldable, state.CurrentViewport);

            foreach (var invalid in new[]
            {
                new ViewportGeometry(0, 800),
                new ViewportGeometry(400, -5),
                new ViewportGeometry(double.NaN, 800),
                new ViewportGeometry(800, double.PositiveInfinity),
                new ViewportGeometry(800, 800, FontScale: 0),
                new ViewportGeometry(800, 800, HingeGap: -2, IsFoldableSpanning: true),
            })
            {
                Assert.False(state.TryUpdateViewport(invalid));
                Assert.Equal(foldable, state.CurrentViewport);
            }
        }
        finally
        {
            state.Clear();
        }
    }

    [Fact]
    public void TryCaptureEnvelope_ValidatesRouteSelectionCursorAndUtcAndPreservesPriorEnvelope()
    {
        var state = MultiDeviceContinuityState.Shared;
        state.Clear();
        try
        {
            var capturedAtUtc = new DateTimeOffset(2026, 12, 14, 10, 30, 0, TimeSpan.Zero);
            Assert.False(state.TryCaptureEnvelope("transactions", capturedAtUtc, out var withoutViewport));
            Assert.Null(withoutViewport);

            var foldable = new ViewportGeometry(880, 900, FontScale: 1.0, HingeGap: 24, IsFoldableSpanning: true);
            Assert.True(state.TryUpdateViewport(foldable));

            Assert.True(state.TryCaptureEnvelope(
                "transactions",
                capturedAtUtc,
                out var validEnvelope,
                selectionId: "tx-100",
                cursorAnchor: "row-4"));
            Assert.NotNull(validEnvelope);
            Assert.Equal(validEnvelope, state.CurrentEnvelope);
            Assert.Equal("kanakkupilla", validEnvelope!.AppId);
            Assert.Equal("transactions", validEnvelope.RouteKey);
            Assert.Equal("tx-100", validEnvelope.SelectionId);
            Assert.Equal("row-4", validEnvelope.CursorAnchor);
            Assert.Equal(DeviceFormFactorClass.FoldableDualPane, validEnvelope.SourceFormFactor);
            Assert.Equal(DeviceContinuityValidationStatus.Valid, validEnvelope.Validate());

            var invalidCases = new (string Route, DateTimeOffset Timestamp, string? Selection, string? Cursor)[]
            {
                ("", capturedAtUtc, null, null),
                ("  ", capturedAtUtc, null, null),
                ("route\nline", capturedAtUtc, null, null),
                (new string('r', DeviceContinuityLimits.MaxRouteKeyLength + 1), capturedAtUtc, null, null),
                ("transactions", capturedAtUtc, "", null),
                ("transactions", capturedAtUtc, "   ", null),
                ("transactions", capturedAtUtc, "sel\0control", null),
                ("transactions", capturedAtUtc, new string('s', DeviceContinuityLimits.MaxSelectionIdLength + 1), null),
                ("transactions", capturedAtUtc, null, ""),
                ("transactions", capturedAtUtc, null, "cur\rcontrol"),
                ("transactions", capturedAtUtc, null, new string('c', DeviceContinuityLimits.MaxCursorAnchorLength + 1)),
                ("transactions", new DateTimeOffset(2026, 12, 14, 16, 0, 0, TimeSpan.FromHours(5.5)), null, null),
            };

            foreach (var (route, timestamp, selection, cursor) in invalidCases)
            {
                Assert.False(state.TryCaptureEnvelope(route, timestamp, out var rejected, selection, cursor));
                Assert.Null(rejected);
                Assert.Equal(validEnvelope, state.CurrentEnvelope);
            }
        }
        finally
        {
            state.Clear();
        }
    }

    [Fact]
    public void SerializeTryDeserializeAndTryRestoreEnvelopeJson_RejectMalformedPayloadsAndPreservePriorState()
    {
        var state = MultiDeviceContinuityState.Shared;
        state.Clear();
        try
        {
            var initialViewport = new ViewportGeometry(880, 900, FontScale: 1.0, HingeGap: 24, IsFoldableSpanning: true);
            Assert.True(state.TryUpdateViewport(initialViewport));

            var capturedAtUtc = new DateTimeOffset(2026, 12, 14, 11, 0, 0, TimeSpan.Zero);
            Assert.True(state.TryCaptureEnvelope(
                "reports/monthly",
                capturedAtUtc,
                out var firstEnvelope,
                selectionId: "rep-2026-12",
                cursorAnchor: "category-breakdown"));
            Assert.NotNull(firstEnvelope);

            var validJson = MultiDeviceContinuityState.Serialize(firstEnvelope!);
            Assert.False(string.IsNullOrWhiteSpace(validJson));
            Assert.True(MultiDeviceContinuityState.TryDeserialize(validJson, out var roundTripped));
            Assert.Equal(firstEnvelope, roundTripped);

            var invalidPayloads = new List<string?>
            {
                null,
                "",
                "   ",
                "{not-valid-json",
                "null",
                "[]",
                MutateJsonProperty(validJson, "SchemaVersion", JsonValue.Create("2")),
                MutateJsonProperty(validJson, "CapturedAtUtc", JsonValue.Create("2026-12-14T16:30:00+05:30")),
                MutateJsonProperty(validJson, "AppId", JsonValue.Create(new string('a', DeviceContinuityLimits.MaxAppIdLength + 1))),
                MutateJsonProperty(validJson, "RouteKey", JsonValue.Create(new string('r', DeviceContinuityLimits.MaxRouteKeyLength + 1))),
                MutateJsonProperty(validJson, "SelectionId", JsonValue.Create(new string('s', DeviceContinuityLimits.MaxSelectionIdLength + 1))),
                MutateJsonProperty(validJson, "SelectionId", JsonValue.Create("bad\0id")),
                MutateJsonProperty(validJson, "CursorAnchor", JsonValue.Create(new string('c', DeviceContinuityLimits.MaxCursorAnchorLength + 1))),
                MutateJsonProperty(validJson, "SourceFormFactor", JsonValue.Create(999)),
                MutateJsonProperty(validJson, "SourceFormFactor", JsonValue.Create("UnknownFactor")),
            };

            foreach (var badJson in invalidPayloads)
            {
                Assert.False(MultiDeviceContinuityState.TryDeserialize(badJson, out var parsedBad));
                Assert.Null(parsedBad);

                Assert.False(state.TryRestoreEnvelopeJson(badJson, out var restoredBad));
                Assert.Null(restoredBad);
                Assert.Equal(firstEnvelope, state.CurrentEnvelope);
            }

            var secondEnvelope = AdaptiveLayoutPolicy.CreateContinuityEnvelope(
                "transactions",
                DeviceFormFactorClass.PhoneCompact,
                capturedAtUtc.AddMinutes(5),
                selectionId: "tx-77",
                cursorAnchor: "top");
            var secondJson = MultiDeviceContinuityState.Serialize(secondEnvelope);

            state.Clear();
            Assert.Null(state.CurrentEnvelope);

            Assert.True(state.TryRestoreEnvelopeJson(secondJson, out var restoredSecond));
            Assert.Equal(secondEnvelope, restoredSecond);
            Assert.Equal(secondEnvelope, state.CurrentEnvelope);

            Assert.False(state.TryRestoreEnvelopeJson("{corrupt-after-restore", out var ignored));
            Assert.Null(ignored);
            Assert.Equal(secondEnvelope, state.CurrentEnvelope);
        }
        finally
        {
            state.Clear();
        }
    }

    private static string MutateJsonProperty(string json, string propertyName, JsonNode? replacement)
    {
        var obj = JsonNode.Parse(json)!.AsObject();
        var actualKey = obj
            .Select(kvp => kvp.Key)
            .First(key => string.Equals(key, propertyName, StringComparison.OrdinalIgnoreCase));
        obj[actualKey] = replacement;
        return obj.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
    }
}

[Collection("Live region visual tree")]
public sealed class MultiDeviceShellAndSolidAdaptationTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Fact]
    public async Task DashboardViewAndAdaptiveShell_ApplyWatchFoldableAndSpatialProfiles()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(MultiDeviceShellAndSolidAdaptationTests));
        await session.Dispatch(() =>
        {
            var dashboard = new DashboardView();
            var spatialShell = Assert.IsType<InnvtSpatialShell>(dashboard.FindControl<InnvtSpatialShell>("SpatialShell"));
            var shell = new AdaptiveShell();
            var window = new Window { Width = 1200, Height = 800, Content = new StackPanel { Children = { dashboard, shell } } };

            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                void ApplyToAdaptive(ViewportGeometry vp)
                {
                    var ff = AdaptiveLayoutPolicy.ClassifyFormFactor(vp);
                    shell.DeviceProfile = AdaptiveLayoutPolicy.ToShellDeviceProfile(ff);
                    shell.FoldableHingeGap = AdaptiveLayoutPolicy.GetRecommendedHingeGap(vp);
                    dashboard.ApplyViewportProfile(vp);
                }

                // Foldable Android & Foldable iOS set Foldable profile and exact HingeGap (or default 24 when omitted).
                ApplyToAdaptive(new ViewportGeometry(880, 900, HingeGap: 24, IsFoldableSpanning: true));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal(ShellDeviceProfile.Foldable, shell.DeviceProfile);
                Assert.Equal(24d, shell.FoldableHingeGap);
                Assert.Equal(24d, shell.EffectiveHingeGap);

                ApplyToAdaptive(new ViewportGeometry(844, 780, HingeGap: 20, IsFoldableSpanning: true));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal(ShellDeviceProfile.Foldable, shell.DeviceProfile);
                Assert.Equal(20d, shell.FoldableHingeGap);
                Assert.Equal(20d, shell.EffectiveHingeGap);

                // watchOS & Wear OS activate Watch profile and compact 40px access targets in AdaptiveShell.axaml.
                ApplyToAdaptive(new ViewportGeometry(198, 242));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal(ShellDeviceProfile.Watch, shell.DeviceProfile);
                Assert.Equal(0d, shell.EffectiveHingeGap);

                ApplyToAdaptive(new ViewportGeometry(227, 227));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal(ShellDeviceProfile.Watch, shell.DeviceProfile);

                // visionOS & Android XR activate Spatial profile with zero hinge gap.
                ApplyToAdaptive(new ViewportGeometry(1280, 720, IsSpatial: true));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal(ShellDeviceProfile.Spatial, shell.DeviceProfile);
                Assert.Equal(0d, shell.EffectiveHingeGap);

                ApplyToAdaptive(new ViewportGeometry(1180, 820, HingeGap: 16, IsFoldableSpanning: true, IsSpatial: true));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal(ShellDeviceProfile.Spatial, shell.DeviceProfile);
                Assert.Equal(16d, shell.EffectiveHingeGap);

                ApplyToAdaptive(new ViewportGeometry(390, 844));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal(ShellDeviceProfile.Standard, shell.DeviceProfile);
                Assert.Equal(0d, shell.FoldableHingeGap);
                Assert.Equal(0d, shell.EffectiveHingeGap);
                Assert.False(spatialShell.IsSolid);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task TransactionListView_ApplyViewportProfile_TransitionsCompactAndFoldableWhilePreservingScaledBudget()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(MultiDeviceShellAndSolidAdaptationTests));
        await session.Dispatch(async () =>
        {
            var app = Assert.IsType<DatePickerAccessibilityTests.DatePickerTestApplication>(Avalonia.Application.Current);
            var savedResources = FontScaleService.BaseSizes.Keys.Append("App.AppliedFontScale").Select(key =>
            {
                var present = app.Resources.TryGetValue(key, out var value);
                return (Key: key, Present: present, Value: value);
            }).ToArray();

            var model = new TransactionListViewModel(
                null!,
                new StubViewportTransactionService(),
                app.Localization,
                TimeProvider.System);
            var view = new TransactionListView { DataContext = model };
            var window = new Window { Width = 390, Height = 844, Content = view };
            FontScaleService? fonts = new FontScaleService(new FixedTestAccessibility(1.0));

            try
            {
                fonts.Initialize();
                window.Show();
                await model.OnNavigatedToAsync();
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Send);
                window.UpdateLayout();

                var workspace = Assert.IsType<Grid>(view.FindControl<Grid>("TransactionWorkspace"));
                var controls = Assert.IsType<ScrollViewer>(view.FindControl<ScrollViewer>("TopControlsScrollViewer"));
                var headerGrid = Assert.IsType<Grid>(view.FindControl<Grid>("HeaderGrid"));
                var headerTitle = Assert.IsType<TextBlock>(view.FindControl<TextBlock>("HeaderTitle"));
                var headerBack = Assert.IsType<Button>(view.FindControl<Button>("HeaderBackButton"));
                var headerAdd = Assert.IsType<Button>(view.FindControl<Button>("HeaderAddButton"));
                var periodGrid = Assert.IsType<Grid>(view.FindControl<Grid>("PeriodGrid"));

                view.ApplyViewportProfile(new ViewportGeometry(390, 844, FontScale: 1.0));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal(1, Grid.GetRow(headerBack));
                Assert.Equal(3, Grid.GetColumnSpan(headerTitle));
                Assert.Equal(8d, headerGrid.RowSpacing);
                Assert.Equal(8d, periodGrid.RowSpacing);
                Assert.Equal(0d, headerGrid.ColumnSpacing);
                Assert.Equal(0d, periodGrid.ColumnSpacing);

                window.Width = 880;
                window.Height = 900;
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Send);
                window.UpdateLayout();
                view.ApplyViewportProfile(new ViewportGeometry(880, 900, FontScale: 1.0, HingeGap: 24, IsFoldableSpanning: true));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal(0, Grid.GetRow(headerBack));
                Assert.Equal(0, Grid.GetRow(headerAdd));
                Assert.Equal(1, Grid.GetColumnSpan(headerTitle));
                Assert.Equal(0d, headerGrid.RowSpacing);
                Assert.Equal(0d, periodGrid.RowSpacing);
                Assert.Equal(24d, headerGrid.ColumnSpacing);
                Assert.Equal(24d, periodGrid.ColumnSpacing);
                Assert.True(double.IsFinite(controls.MaxHeight) && controls.MaxHeight > 0d);

                fonts.Dispose();
                fonts = new FontScaleService(new FixedTestAccessibility(2.0));
                fonts.Initialize();
                window.Width = 880;
                window.Height = 760;
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Send);
                window.UpdateLayout();

                view.ApplyViewportProfile(new ViewportGeometry(880, workspace.Bounds.Height, FontScale: 2.0, HingeGap: 24, IsFoldableSpanning: true));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var appliedScale = headerTitle.FontSize / FontScaleService.BaseSizes["Type.HeadlineMedium"];
                Assert.Equal(2.0d, appliedScale, 6);
                Assert.Equal(1, Grid.GetRow(headerBack));
                Assert.Equal(8d, headerGrid.RowSpacing);
                Assert.Equal(0d, headerGrid.ColumnSpacing);
                Assert.Equal(0d, periodGrid.ColumnSpacing);
                var expectedScaledBudget = AdaptiveLayoutPolicy.GetMaximumControlsHeight(workspace.Bounds.Height, appliedScale);
                var unscaledBudget = AdaptiveLayoutPolicy.GetMaximumControlsHeight(workspace.Bounds.Height, 1.0);
                Assert.True(double.IsFinite(controls.MaxHeight) && controls.MaxHeight > 0d);
                Assert.Equal(expectedScaledBudget, controls.MaxHeight, 3);
                Assert.True(controls.MaxHeight < unscaledBudget);
            }
            finally
            {
                await model.OnNavigatedFromAsync();
                fonts.Dispose();
                using (var resetFonts = new FontScaleService(new FixedTestAccessibility(1.0)))
                    resetFonts.Initialize();
                foreach (var saved in savedResources)
                {
                    if (saved.Present) app.Resources[saved.Key] = saved.Value;
                    else app.Resources.Remove(saved.Key);
                }
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ReportsView_ApplyViewportProfile_TransitionsCompactSinglePaneAndFoldableDualPane()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(MultiDeviceShellAndSolidAdaptationTests));
        await session.Dispatch(async () =>
        {
            var app = Assert.IsType<DatePickerAccessibilityTests.DatePickerTestApplication>(Avalonia.Application.Current);
            var savedResources = FontScaleService.BaseSizes.Keys.Append("App.AppliedFontScale").Select(key =>
            {
                var present = app.Resources.TryGetValue(key, out var value);
                return (Key: key, Present: present, Value: value);
            }).ToArray();

            var model = new ReportsViewModel(
                new StubViewportReportService(),
                new StubViewportDashboardService(),
                null!,
                null!,
                TimeProvider.System);
            var view = new ReportsView { DataContext = model };
            var window = new Window { Width = 390, Height = 844, Content = view };
            using var fonts = new FontScaleService(new FixedTestAccessibility(1.0));

            try
            {
                fonts.Initialize();
                window.Show();
                await model.OnNavigatedToAsync();
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Send);
                window.UpdateLayout();

                var headerGrid = Assert.IsType<Grid>(view.FindControl<Grid>("HeaderGrid"));
                var recordedMetrics = Assert.IsType<Grid>(view.FindControl<Grid>("RecordedMetricsGrid"));
                var plannedMetrics = Assert.IsType<Grid>(view.FindControl<Grid>("PlannedMetricsGrid"));
                var expenseCard = Assert.IsType<Border>(view.FindControl<Border>("ExpenseCard"));

                view.ApplyViewportProfile(new ViewportGeometry(390, 844, FontScale: 1.0));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal(new GridLength(0), recordedMetrics.ColumnDefinitions[1].Width);
                Assert.Equal(0, Grid.GetColumn(expenseCard));
                Assert.Equal(1, Grid.GetRow(expenseCard));
                Assert.Equal(8d, recordedMetrics.RowSpacing);
                Assert.Equal(12d, headerGrid.ColumnSpacing);
                Assert.Equal(8d, recordedMetrics.ColumnSpacing);
                Assert.Equal(12d, plannedMetrics.ColumnSpacing);

                window.Width = 880;
                window.Height = 900;
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Send);
                window.UpdateLayout();
                view.ApplyViewportProfile(new ViewportGeometry(880, 900, FontScale: 1.0, HingeGap: 24, IsFoldableSpanning: true));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal(GridLength.Star, recordedMetrics.ColumnDefinitions[1].Width);
                Assert.Equal(1, Grid.GetColumn(expenseCard));
                Assert.Equal(0, Grid.GetRow(expenseCard));
                Assert.Equal(0d, recordedMetrics.RowSpacing);
                Assert.Equal(24d, headerGrid.ColumnSpacing);
                Assert.Equal(24d, recordedMetrics.ColumnSpacing);
                Assert.Equal(24d, plannedMetrics.ColumnSpacing);

                window.Width = 390;
                window.Height = 844;
                Dispatcher.UIThread.RunJobs(DispatcherPriority.Send);
                window.UpdateLayout();
                view.ApplyViewportProfile(new ViewportGeometry(390, 844, FontScale: 1.0));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal(new GridLength(0), recordedMetrics.ColumnDefinitions[1].Width);
                Assert.Equal(0, Grid.GetColumn(expenseCard));
                Assert.Equal(1, Grid.GetRow(expenseCard));
                Assert.Equal(8d, recordedMetrics.RowSpacing);
                Assert.Equal(12d, headerGrid.ColumnSpacing);
                Assert.Equal(8d, recordedMetrics.ColumnSpacing);
                Assert.Equal(12d, plannedMetrics.ColumnSpacing);
            }
            finally
            {
                await model.OnNavigatedFromAsync();
                foreach (var saved in savedResources)
                {
                    if (saved.Present) app.Resources[saved.Key] = saved.Value;
                    else app.Resources.Remove(saved.Key);
                }
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task AdaptiveShell_AppliesFoldableDefaultHingeGap_SpatialOverlayRadius_AndWatchCompactAccessTargets()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(MultiDeviceShellAndSolidAdaptationTests));
        await session.Dispatch(() =>
        {
            var noop = new RelayCommand(() => { });
            var shell = new AdaptiveShell
            {
                PrimaryContent = new TextBlock { Text = "Primary" },
                DetailsContent = new TextBlock { Text = "Details" },
                DetailsIsOpen = true,
                DetailsAccessLabel = "Details",
                OpenDetailsCommand = noop,
                AssistantContent = new TextBlock { Text = "Assistant" },
                AssistantIsOpen = false,
                EnableAssistantOverlay = true,
                IsAssistantOverlayOpen = true,
                AssistantAccessLabel = "Assistant",
                OpenAssistantCommand = noop,
                AssistantOverlayCloseLabel = "Close",
                CloseAssistantOverlayCommand = noop,
                DetailsWidth = 240,
                MinimumPrimaryWidth = 200,
                NavigationRailWidth = 192,
            };

            var window = new Window { Width = 1280, Height = 800, Content = shell };
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                // Foldable with zero explicit HingeGap resolves EffectiveHingeGap = 24.
                shell.DeviceProfile = ShellDeviceProfile.Foldable;
                shell.FoldableHingeGap = 0;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal(DesignMetrics.FoldableHingeGap, shell.EffectiveHingeGap);
                var frameGrid = Assert.Single(shell.GetVisualDescendants().OfType<Grid>(),
                    g => g.Classes.Contains("foldable"));
                Assert.DoesNotContain("watch", frameGrid.Classes);
                Assert.DoesNotContain("spatial", frameGrid.Classes);
                Assert.Equal(ShellPanePresentation.Docked, shell.DetailsPresentation);

                // Spatial profile sets overlay CornerRadius == SpatialWindowRadius (32) and exposes .spatial class.
                // Overlay requires AssistantIsOpen == true and width below docking threshold (960).
                shell.DeviceProfile = ShellDeviceProfile.Spatial;
                shell.AssistantIsOpen = true;
                window.Width = 800;
                window.Height = 600;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Contains("spatial", frameGrid.Classes);
                Assert.DoesNotContain("foldable", frameGrid.Classes);
                Assert.True(shell.IsAssistantOverlayVisible);
                Assert.Equal(ShellPanePresentation.Overlay, shell.AssistantPresentation);
                var overlayChrome = Assert.Single(shell.GetVisualDescendants().OfType<Border>(),
                    b => b.Classes.Contains("innvt-shell-overlay-chrome"));
                Assert.Equal(new CornerRadius(DesignMetrics.SpatialWindowRadius), overlayChrome.CornerRadius);

                // Watch profile compacts window width so details collapse and watch access buttons shrink to 40x40.
                shell.DeviceProfile = ShellDeviceProfile.Watch;
                shell.AssistantIsOpen = false;
                shell.IsAssistantOverlayOpen = false;
                window.Width = 220;
                window.Height = 260;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Contains("watch", frameGrid.Classes);
                Assert.DoesNotContain("spatial", frameGrid.Classes);
                // Leaving Spatial clears the local SpatialWindowRadius (32) override so Border.glass restores InnvtCardCorner (14).
                Assert.NotEqual(new CornerRadius(DesignMetrics.SpatialWindowRadius), overlayChrome.CornerRadius);
                Assert.Equal(new CornerRadius(14), overlayChrome.CornerRadius);
                var accessButtons = shell.GetVisualDescendants()
                    .OfType<Button>()
                    .Where(b => b.Classes.Contains("innvt-shell-access") && b.IsVisible)
                    .ToList();
                Assert.NotEmpty(accessButtons);
                foreach (var btn in accessButtons)
                {
                    Assert.Equal(DesignMetrics.WatchMinTouchCompact, btn.MinWidth);
                    Assert.Equal(DesignMetrics.WatchMinTouchCompact, btn.MinHeight);
                }
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SolidSurfaceAdaptation_PropagatesAttachedAndThemeClassesAcrossAllSharedControlsInLightAndDark()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(MultiDeviceShellAndSolidAdaptationTests));
        await session.Dispatch(() =>
        {
            var glass = new GlassSurface { Child = new TextBlock { Text = "Content" } };
            var shell = new AdaptiveShell { PrimaryContent = new TextBlock { Text = "Shell" } };
            var banner = new FormRecoveryBanner { Title = "Recovery" };
            var calendar = new CalendarView();
            var chat = new ChatView();

            var stack = new StackPanel();
            stack.Children.Add(glass);
            stack.Children.Add(shell);
            stack.Children.Add(banner);
            stack.Children.Add(calendar);
            stack.Children.Add(chat);

            var window = new Window
            {
                Width = 800,
                Height = 600,
                RequestedThemeVariant = ThemeVariant.Light,
                Content = stack,
            };

            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                Assert.False(SolidSurfaceAdaptation.GetIsSolidEffective(window));
                Assert.False(glass.IsSolid);
                Assert.False(shell.IsSolid);
                Assert.False(banner.IsSolid);
                Assert.False(calendar.IsSolid);
                Assert.False(chat.IsSolid);

                foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
                {
                    window.RequestedThemeVariant = theme;
                    window.Classes.Add("solid-surface");
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();

                    Assert.True(SolidSurfaceAdaptation.GetIsSolidEffective(window));
                    Assert.True(glass.IsSolid);
                    Assert.True(shell.IsSolid);
                    Assert.True(banner.IsSolid);
                    Assert.True(calendar.IsSolid);
                    Assert.True(chat.IsSolid);

                    window.Classes.Remove("solid-surface");
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    Assert.False(SolidSurfaceAdaptation.GetIsSolidEffective(window));
                    Assert.False(glass.IsSolid);

                    window.Classes.Add("high-contrast");
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    Assert.True(SolidSurfaceAdaptation.GetIsSolidEffective(window));
                    Assert.True(glass.IsSolid);
                    Assert.True(shell.IsSolid);
                    Assert.True(banner.IsSolid);
                    Assert.True(calendar.IsSolid);
                    Assert.True(chat.IsSolid);

                    window.Classes.Remove("high-contrast");
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    Assert.False(glass.IsSolid);
                }
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    private sealed class FixedTestAccessibility(double scale) : IAccessibilityService
    {
        public double FontScale => scale;
        public event Action<double>? FontScaleChanged { add { } remove { } }
    }

    private sealed class StubViewportTransactionService : ITransactionService
    {
        public Task<IReadOnlyList<TransactionDto>> GetByDateRangeAsync(
            DateOnly from,
            DateOnly to,
            Guid? accountId = null,
            TransactionType? type = null,
            string? category = null,
            string? searchText = null,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<TransactionDto>>([]);

        public Task<TransactionDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult<TransactionDto?>(null);

        public Task<Guid> AddAsync(
            Guid accountId,
            decimal amount,
            TransactionType type,
            string category,
            DateOnly date,
            string? note = null,
            Guid? transferToAccountId = null,
            IEnumerable<string>? tagNames = null,
            IReadOnlyList<TransactionSplitInput>? splits = null,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task CorrectAsync(
            Guid id,
            Guid accountId,
            decimal amount,
            TransactionType type,
            string category,
            DateOnly date,
            string correctionReason,
            string? note = null,
            Guid? transferToAccountId = null,
            IEnumerable<string>? tagNames = null,
            IReadOnlyList<TransactionSplitInput>? splits = null,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task VoidAsync(Guid id, string reason, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<CategorySummaryDto>> GetSpendingBreakdownAsync(
            DateOnly from,
            DateOnly to,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<CategorySummaryDto>>([]);
    }

    private sealed class StubViewportReportService : IReportService
    {
        private static readonly MonthlyReportDto EmptyReport = new(2026, 12, Currency.INR, 0m, 0m, 0m, null, [], 0);

        public Task<MonthlyReportDto> GetMonthlyReportAsync(int year, int month, CancellationToken ct = default)
            => Task.FromResult(EmptyReport);

        public Task<IReadOnlyList<MonthlyReportDto>> GetMonthlyTrendAsync(
            int fromYear,
            int fromMonth,
            int toYear,
            int toMonth,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<MonthlyReportDto>>([EmptyReport]);
    }

    private sealed class StubViewportDashboardService : IPhaseOneDashboardService
    {
        public Task<DashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default)
            => Task.FromResult(new DashboardSummaryDto(
                Currency.INR,
                0m,
                0m,
                0m,
                0m,
                0,
                0,
                0,
                0m,
                0,
                0m,
                [],
                new PhaseOneSetupStatusDto(false, true, 0, 0, 0, 0, 0, 0, SetupState.Completed)));
    }
}
