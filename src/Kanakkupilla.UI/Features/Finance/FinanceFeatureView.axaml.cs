using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.Views;

public partial class FinanceFeatureView : UserControl
{
    private bool? _useMultipleColumns;

    public FinanceFeatureView()
    {
        InitializeComponent();
        HeaderGrid.SizeChanged += OnHeaderSizeChanged;
        HeaderTitle.PropertyChanged += OnHeaderFontSizeChanged;
        ApplyLayout(HeaderGrid.Bounds.Width);
    }

    private void OnHeaderSizeChanged(object? sender, SizeChangedEventArgs e)
        => ApplyLayout(e.NewSize.Width);

    private void OnHeaderFontSizeChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TextBlock.FontSizeProperty)
            ApplyLayout(HeaderGrid.Bounds.Width);
    }

    private void ApplyLayout(double availableWidth)
    {
        var fontScale = HeaderTitle.FontSize / FontScaleService.BaseSizes["Type.HeadlineMedium"];
        var useMultipleColumns = AdaptiveLayoutPolicy.UseMultiColumnContent(availableWidth, fontScale);
        if (_useMultipleColumns == useMultipleColumns)
            return;

        _useMultipleColumns = useMultipleColumns;
        HeaderGrid.ColumnDefinitions[1].Width = useMultipleColumns ? GridLength.Auto : new GridLength(0);
        Grid.SetColumn(RefreshButton, useMultipleColumns ? 1 : 0);
        Grid.SetRow(RefreshButton, useMultipleColumns ? 0 : 1);
        RefreshButton.HorizontalAlignment = useMultipleColumns ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        HeaderGrid.RowSpacing = useMultipleColumns ? 0 : 8;
    }
}
