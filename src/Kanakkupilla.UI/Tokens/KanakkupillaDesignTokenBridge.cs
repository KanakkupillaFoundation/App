// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using Innvt.Framework.Abstractions.Presentation;
using Innvt.Framework.Core.Presentation;

namespace Kanakkupilla.UI.Tokens;

/// <summary>
/// Validates Kanakkupilla's Brushed Champagne Gold brand overlay colors and Figma variable bridge
/// mappings (file MQZMwj40dCqJ507jWyczeQ) against Framework's canonical design token schema.
/// </summary>
public static class KanakkupillaDesignTokenBridge
{
    public const string FigmaFileKey = "MQZMwj40dCqJ507jWyczeQ";
    public const string ProductName = "Kanakkupilla";
    public const string FigmaCollectionId = "kanakkupilla-semantic-tokens";
    public const string DefaultTokenSourceSha256Hex =
        "75f6e6a4ae973c4622d500d299fe78c7809448becfc717072b198aa8029176dd";

    private static readonly string[] CanonicalRoles =
    [
        "Background",
        "Surface",
        "RaisedSurface",
        "Glass",
        "SolidGlass",
        "Border",
        "FieldBorder",
        "Text",
        "SecondaryText",
        "MutedText",
        "Accent",
        "OnAccent",
        "Success",
        "Warning",
        "Error",
        "Focus",
        "Disabled",
        "Overlay",
        "Field",
        "Hover",
        "Shadow",
    ];

    public static DesignBrandOverlayProfile CreateBrandOverlayProfile() => new(
        SchemaVersion: 1,
        PaletteMode: DesignTokenBrandOverlayEvaluator.BrandOverlayModeV1,
        Accent: new DesignBrandColorPair("#996E0F", "#E0B44A"),
        OnAccent: new DesignBrandColorPair("#FFFFFF", "#14120A"),
        Name: ProductName,
        Description: "Kanakkupilla Brushed Champagne Gold (#E0B44A/#996E0F WCAG AA) & Obsidian/White ink tokens.");

    public static DesignBrandOverlayEvaluationResult EvaluateBrandOverlay()
        => DesignTokenBrandOverlayEvaluator.EvaluateBrandOverlay(CreateBrandOverlayProfile());

    public static IReadOnlyList<DesignFigmaVariableBridgeEntry> CreateDefaultFigmaBridgeEntries(
        string tokenSourceSha256Hex = DefaultTokenSourceSha256Hex,
        DesignFeatureReviewTag featureTag = DesignFeatureReviewTag.Approved)
    {
        var entries = new List<DesignFigmaVariableBridgeEntry>(CanonicalRoles.Length * 2);
        foreach (var role in CanonicalRoles)
        {
            entries.Add(new DesignFigmaVariableBridgeEntry(
                TokenRole: role,
                FigmaCollectionId: FigmaCollectionId,
                FigmaVariableId: $"{FigmaFileKey}:color/{role}:light",
                ModeName: "light",
                TokenSourceSha256Hex: tokenSourceSha256Hex,
                FeatureTag: featureTag));
            entries.Add(new DesignFigmaVariableBridgeEntry(
                TokenRole: role,
                FigmaCollectionId: FigmaCollectionId,
                FigmaVariableId: $"{FigmaFileKey}:color/{role}:dark",
                ModeName: "dark",
                TokenSourceSha256Hex: tokenSourceSha256Hex,
                FeatureTag: featureTag));
        }

        return entries;
    }

    public static DesignFigmaBridgeValidationResult ValidateFigmaBridge(
        IReadOnlySet<string> canonicalColorRoles,
        IReadOnlyList<DesignFigmaVariableBridgeEntry>? entries = null,
        string expectedTokenSourceSha256 = DefaultTokenSourceSha256Hex)
        => DesignTokenBrandOverlayEvaluator.ValidateFigmaVariableBridge(
            entries ?? CreateDefaultFigmaBridgeEntries(expectedTokenSourceSha256),
            canonicalColorRoles,
            expectedTokenSourceSha256);
}
