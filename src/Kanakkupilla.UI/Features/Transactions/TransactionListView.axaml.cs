using Avalonia;
using Avalonia.Controls;
using Innvt.Framework.Core.Layout;
using Kanakkupilla.UI.Services;
using AdaptiveLayoutPolicy = Kanakkupilla.UI.Services.AdaptiveLayoutPolicy;

namespace Kanakkupilla.UI.Views;

public partial class TransactionListView : UserControl
{
    private bool? _useMultipleColumns;
    private double _hingeGap;

    public TransactionListView()
    {
        InitializeComponent();
        if (HeaderGrid is not null)
        {
            HeaderGrid.SizeChanged += OnHeaderSizeChanged;
            ApplyLayout(HeaderGrid.Bounds.Width);
        }
        if (TransactionWorkspace is not null)
        {
            TransactionWorkspace.SizeChanged += OnWorkspaceSizeChanged;
            ApplyViewportLayout(TransactionWorkspace.Bounds.Height);
        }
        if (HeaderTitle is not null)
            HeaderTitle.PropertyChanged += OnHeaderFontSizeChanged;
    }

    public void ApplyViewportProfile(ViewportGeometry viewport)
    {
        var paneWidths = AdaptiveLayoutPolicy.GetFoldablePaneWidths(viewport);
        var hingeGap = paneWidths.HingeGap > 0
            ? paneWidths.HingeGap
            : AdaptiveLayoutPolicy.GetRecommendedHingeGap(viewport);
        _hingeGap = double.IsFinite(hingeGap) && hingeGap > 0 ? hingeGap : 0;

        if (!viewport.IsValid)
        {
            ApplyLayout(HeaderGrid?.Bounds.Width ?? 0);
            ApplyViewportLayout(TransactionWorkspace?.Bounds.Height ?? 0);
            return;
        }

        ApplyLayout(viewport.Width, viewport.FontScale);
        ApplyViewportLayout(viewport.Height, viewport.FontScale);
    }

    private void OnHeaderSizeChanged(object? sender, SizeChangedEventArgs e)
        => ApplyLayout(e.NewSize.Width);

    private void OnWorkspaceSizeChanged(object? sender, SizeChangedEventArgs e)
        => ApplyViewportLayout(e.NewSize.Height);

    private void ApplyViewportLayout(double availableHeight, double? explicitFontScale = null)
    {
        // The workspace excludes the pinned status row, including its page margins.
        if (TopControlsScrollViewer is null)
            return;

        var fontScale = ResolveFontScale(explicitFontScale);
        var maximumHeight = AdaptiveLayoutPolicy.GetMaximumControlsHeight(availableHeight, fontScale);
        if (TopControlsScrollViewer.MaxHeight != maximumHeight)
            TopControlsScrollViewer.MaxHeight = maximumHeight;
    }

    private void OnHeaderFontSizeChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TextBlock.FontSizeProperty)
        {
            ApplyLayout(HeaderGrid?.Bounds.Width ?? 0);
            ApplyViewportLayout(TransactionWorkspace?.Bounds.Height ?? 0);
        }
    }

    private void ApplyLayout(double availableWidth, double? explicitFontScale = null)
    {
        var fontScale = ResolveFontScale(explicitFontScale);
        var useMultipleColumns = AdaptiveLayoutPolicy.UseMultiColumnContent(availableWidth, fontScale);
        var columnSpacing = useMultipleColumns ? _hingeGap : 0d;

        if (HeaderGrid is not null)
            HeaderGrid.ColumnSpacing = columnSpacing;
        if (PeriodGrid is not null)
            PeriodGrid.ColumnSpacing = columnSpacing;

        if (_useMultipleColumns == useMultipleColumns)
            return;

        _useMultipleColumns = useMultipleColumns;
        Place(HeaderTitle, useMultipleColumns ? 1 : 0, 0, useMultipleColumns ? 1 : 3);
        Place(HeaderBackButton, 0, useMultipleColumns ? 0 : 1);
        Place(HeaderAddButton, 2, useMultipleColumns ? 0 : 1);
        if (HeaderGrid is not null)
            HeaderGrid.RowSpacing = useMultipleColumns ? 0 : 8;

        Place(PeriodLabel, useMultipleColumns ? 1 : 0, 0, useMultipleColumns ? 1 : 3);
        Place(PreviousPeriodButton, 0, useMultipleColumns ? 0 : 1);
        Place(NextPeriodButton, 2, useMultipleColumns ? 0 : 1);
        if (PeriodGrid is not null)
            PeriodGrid.RowSpacing = useMultipleColumns ? 0 : 8;
    }

    private double ResolveFontScale(double? explicitFontScale = null)
    {
        if (explicitFontScale is { } scale && double.IsFinite(scale) && scale > 0)
            return scale;

        if (HeaderTitle is not null
            && FontScaleService.BaseSizes.TryGetValue("Type.HeadlineMedium", out var baseSize)
            && baseSize > 0)
        {
            var resolved = HeaderTitle.FontSize / baseSize;
            if (double.IsFinite(resolved) && resolved > 0)
                return resolved;
        }

        return 1.0;
    }

    private static void Place(Control? control, int column, int row, int columnSpan = 1)
    {
        if (control is null)
            return;

        Grid.SetColumn(control, column);
        Grid.SetRow(control, row);
        Grid.SetColumnSpan(control, columnSpan);
    }
}
