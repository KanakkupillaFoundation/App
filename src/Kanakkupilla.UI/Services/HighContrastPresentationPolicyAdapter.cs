// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using Innvt.Framework.Abstractions.Presentation;
using Innvt.Framework.Core.Presentation;

namespace Kanakkupilla.UI.Services;

/// <summary>
/// Maps Kanakkupilla's theme polarity and accessibility state to Framework's
/// shared <see cref="HighContrastPolicyEvaluator"/> without forking Light/Dark palette masters.
/// </summary>
public static class HighContrastPresentationPolicyAdapter
{
    public static HighContrastResolvedPolicy Resolve(
        AppTheme activeTheme,
        bool highContrastEnabled,
        bool systemReducedTransparency,
        bool systemReducedMotion,
        bool requestSolidSurface,
        bool requestReducedMotion,
        bool isWindowActive,
        bool isLoading,
        bool systemIsDark = false)
    {
        var basePolarity = activeTheme switch
        {
            AppTheme.Dark => HighContrastBasePolarity.Dark,
            AppTheme.Light => HighContrastBasePolarity.Light,
            AppTheme.System => systemIsDark ? HighContrastBasePolarity.Dark : HighContrastBasePolarity.Light,
            _ => HighContrastBasePolarity.Light,
        };

        return HighContrastPolicyEvaluator.Resolve(new HighContrastModeContract(
            BasePolarity: basePolarity,
            HighContrastEnabled: highContrastEnabled,
            SystemReducedTransparency: systemReducedTransparency,
            SystemReducedMotion: systemReducedMotion,
            RequestSolidSurface: requestSolidSurface,
            RequestReducedMotion: requestReducedMotion,
            IsWindowActive: isWindowActive,
            IsLoading: isLoading));
    }
}
