// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using System.Security.Cryptography;
using System.Text;
using Innvt.Framework.Abstractions.Presentation;
using Innvt.Framework.Core.Presentation;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.Tokens;

namespace Kanakkupilla.UI.Tests.Tokens;

public sealed class Wave20DesignTokenBridgeTests
{
    private static string FindAppRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Kanakkupilla.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate Kanakkupilla.slnx.");
    }

    private static string? TryResolveFrameworkTokensJsonPath()
    {
        var envRoot = Environment.GetEnvironmentVariable("InnvtFrameworkRoot");
        if (!string.IsNullOrWhiteSpace(envRoot))
        {
            var envTokens = Path.Combine(envRoot, "design", "tokens.json");
            if (File.Exists(envTokens))
            {
                return envTokens;
            }
        }

        var appRoot = FindAppRoot();
        var siblingTokens = Path.GetFullPath(
            Path.Combine(appRoot, "..", "..", "..", "Framework", "design", "tokens.json"));
        return File.Exists(siblingTokens) ? siblingTokens : null;
    }

    [Fact]
    public void EvaluateBrandOverlay_PassesWcagContrastInBothLightAndDarkModes()
    {
        var result = KanakkupillaDesignTokenBridge.EvaluateBrandOverlay();

        Assert.True(result.IsValid, result.RefusalReason);
        Assert.Null(result.RefusalReason);
        Assert.True(result.LightContrastRatio >= DesignTokenBrandOverlayEvaluator.MinimumWcagContrastRatio);
        Assert.True(result.DarkContrastRatio >= DesignTokenBrandOverlayEvaluator.MinimumWcagContrastRatio);
    }

    [Fact]
    public void ValidateFigmaBridge_PassesAgainstCanonicalFrameworkTokensJson_AndRejectsUnknownRole()
    {
        var tokensPath = TryResolveFrameworkTokensJsonPath();
        if (tokensPath is null)
        {
            return;
        }

        var tokensBytes = File.ReadAllBytes(tokensPath);
        var actualSha256 = Convert.ToHexStringLower(SHA256.HashData(tokensBytes));
        Assert.Equal(KanakkupillaDesignTokenBridge.DefaultTokenSourceSha256Hex, actualSha256);

        var canonicalRoles = DesignTokenBrandOverlayEvaluator.ParseCanonicalColorRolesJson(tokensBytes);
        Assert.Equal(21, canonicalRoles.Count);

        var result = KanakkupillaDesignTokenBridge.ValidateFigmaBridge(canonicalRoles);
        Assert.True(result.IsValid, result.RefusalReason);
        Assert.Equal(canonicalRoles.Count * 2, result.ValidatedEntryCount);

        var invalidEntries = new List<DesignFigmaVariableBridgeEntry>(
            KanakkupillaDesignTokenBridge.CreateDefaultFigmaBridgeEntries())
        {
            new(
                TokenRole: "NonExistentTokenRole",
                FigmaCollectionId: KanakkupillaDesignTokenBridge.FigmaCollectionId,
                FigmaVariableId: "MQZMwj40dCqJ507jWyczeQ:color/invalid:light",
                ModeName: "light",
                TokenSourceSha256Hex: actualSha256,
                FeatureTag: DesignFeatureReviewTag.Pending),
        };

        var invalidResult = KanakkupillaDesignTokenBridge.ValidateFigmaBridge(canonicalRoles, invalidEntries);
        Assert.False(invalidResult.IsValid);
        Assert.StartsWith("unknown_canonical_token_role:", invalidResult.RefusalReason, StringComparison.Ordinal);
    }

    [Fact]
    public void HighContrastPresentationPolicyAdapter_PreservesPolarityAndEnforcesSolidSurfaceGeometry()
    {
        var darkHighContrast = HighContrastPresentationPolicyAdapter.Resolve(
            activeTheme: AppTheme.Dark,
            highContrastEnabled: true,
            systemReducedTransparency: false,
            systemReducedMotion: true,
            requestSolidSurface: false,
            requestReducedMotion: false,
            isWindowActive: true,
            isLoading: false);

        Assert.Equal(HighContrastBasePolarity.Dark, darkHighContrast.PreservedPolarity);
        Assert.True(darkHighContrast.UseHighContrastClass);
        Assert.True(darkHighContrast.UseSolidSurface);
        Assert.True(darkHighContrast.UseReduceMotion);
        Assert.Equal(HighContrastGeometryRule.SolidSurfaceAlpha, darkHighContrast.RequiredSurfaceAlpha);
        Assert.Equal(HighContrastGeometryRule.StandardBorderThickness, darkHighContrast.StandardBorderThickness);
        Assert.Equal(HighContrastGeometryRule.SelectedLeftBorderThickness, darkHighContrast.SelectedLeftBorderThickness);
        Assert.True(darkHighContrast.UsesSharedThemeWithoutMasterFork);

        var systemLightStandard = HighContrastPresentationPolicyAdapter.Resolve(
            activeTheme: AppTheme.System,
            highContrastEnabled: false,
            systemReducedTransparency: false,
            systemReducedMotion: false,
            requestSolidSurface: false,
            requestReducedMotion: false,
            isWindowActive: true,
            isLoading: false,
            systemIsDark: false);

        Assert.Equal(HighContrastBasePolarity.Light, systemLightStandard.PreservedPolarity);
        Assert.False(systemLightStandard.UseHighContrastClass);
    }

#if DEBUG
    [Fact]
    public void TokenSyncValidator_Validate_SucceedsSafelyWhenHeadlessAppNotInitialized()
    {
        var ex = Record.Exception(TokenSyncValidator.Validate);
        Assert.Null(ex);
    }
#endif
}
