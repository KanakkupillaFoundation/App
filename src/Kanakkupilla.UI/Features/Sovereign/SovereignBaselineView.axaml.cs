// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Kanakkupilla contributors.

using Avalonia.Controls;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Views;

public partial class SovereignBaselineView : UserControl
{
    public SovereignBaselineView()
    {
        InitializeComponent();
        SizeChanged += (_, e) =>
        {
            if (DataContext is SovereignBaselineViewModel model && double.IsFinite(e.NewSize.Width) && e.NewSize.Width > 0)
                model.ViewportWidth = e.NewSize.Width;
        };
    }
}
