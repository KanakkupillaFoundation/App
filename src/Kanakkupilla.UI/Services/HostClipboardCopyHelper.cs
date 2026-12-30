// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using Avalonia.Input.Platform;
using Avalonia.Threading;
using Innvt.Framework.Avalonia.Controls;

namespace Kanakkupilla.UI.Services;

/// <summary>
/// Delegates explicit non-secret copy requests to the host window's clipboard without
/// bypassing UI-thread affinity, starting background timers, or copying secret material.
/// </summary>
internal static class HostClipboardCopyHelper
{
    public static async Task<CopyActionState> TryCopyNonSecretTextAsync(
        IHostTopLevelAccessor? hostTopLevels,
        string? text)
    {
        if (hostTopLevels is null || string.IsNullOrWhiteSpace(text))
            return CopyActionState.Unavailable;

        if (!Dispatcher.UIThread.CheckAccess())
            return CopyActionState.Unavailable;

        var clipboard = hostTopLevels.Current?.Clipboard;
        if (clipboard is null)
            return CopyActionState.Unavailable;

        try
        {
            await clipboard.SetTextAsync(text);
            return CopyActionState.Copied;
        }
        catch (Exception)
        {
            return CopyActionState.Failed;
        }
    }
}
