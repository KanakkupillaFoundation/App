using Avalonia;
using Avalonia.Controls;
using Innvt.Framework.Core.Layout;
using Kanakkupilla.UI.Controls;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using AdaptiveLayoutPolicy = Kanakkupilla.UI.Services.AdaptiveLayoutPolicy;

namespace Kanakkupilla.UI.Views;

public partial class ReportsView : UserControl
{
    private const double DefaultHeaderColumnSpacing = 12;
    private const double DefaultRecordedColumnSpacing = 8;
    private const double DefaultPlannedColumnSpacing = 12;

    private bool? _useMultipleColumns;
    private double _hingeGap;

    static ReportsView()
    {
        PrivacyPresentation.AreAmountsHiddenProperty.Changed.AddClassHandler<ReportsView>(
            static (view, _) => view.SyncPrivacyPresentation());
    }

    public ReportsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => SyncPrivacyPresentation();
        if (HeaderGrid is not null)
        {
            HeaderGrid.SizeChanged += OnHeaderSizeChanged;
            ApplyLayout(HeaderGrid.Bounds.Width);
        }
        if (HeaderTitle is not null)
            HeaderTitle.PropertyChanged += OnHeaderFontSizeChanged;
    }

    public void ApplyViewportProfile(ViewportGeometry viewport)
    {
        var hingeGap = AdaptiveLayoutPolicy.GetRecommendedHingeGap(viewport);
        _hingeGap = double.IsFinite(hingeGap) && hingeGap > 0 ? hingeGap : 0;

        if (!viewport.IsValid)
        {
            ApplyLayout(HeaderGrid?.Bounds.Width ?? 0);
            return;
        }

        ApplyLayout(viewport.Width, viewport.FontScale);
    }

    private void OnHeaderSizeChanged(object? sender, SizeChangedEventArgs e)
        => ApplyLayout(e.NewSize.Width);

    private void OnHeaderFontSizeChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TextBlock.FontSizeProperty)
            ApplyLayout(HeaderGrid?.Bounds.Width ?? 0);
    }

    private void SyncPrivacyPresentation()
    {
        if (DataContext is ReportsViewModel model)
            model.Parity.SetAmountsHidden(PrivacyPresentation.GetAreAmountsHidden(this));
    }

    private void ApplyLayout(double availableWidth, double? explicitFontScale = null)
    {
        if (DataContext is ReportsViewModel model && double.IsFinite(availableWidth) && availableWidth > 0)
            model.Parity.ViewportWidth = availableWidth;
        var fontScale = ResolveFontScale(explicitFontScale);
        var useMultipleColumns = AdaptiveLayoutPolicy.UseMultiColumnContent(availableWidth, fontScale);
        var useFoldableSpacing = useMultipleColumns && _hingeGap > 0;

        if (HeaderGrid is not null)
        {
            HeaderGrid.ColumnSpacing = useFoldableSpacing
                ? Math.Max(DefaultHeaderColumnSpacing, _hingeGap)
                : DefaultHeaderColumnSpacing;
        }
        if (RecordedMetricsGrid is not null)
        {
            RecordedMetricsGrid.ColumnSpacing = useFoldableSpacing
                ? Math.Max(DefaultRecordedColumnSpacing, _hingeGap)
                : DefaultRecordedColumnSpacing;
        }
        if (PlannedMetricsGrid is not null)
        {
            PlannedMetricsGrid.ColumnSpacing = useFoldableSpacing
                ? Math.Max(DefaultPlannedColumnSpacing, _hingeGap)
                : DefaultPlannedColumnSpacing;
        }

        if (_useMultipleColumns == useMultipleColumns)
            return;

        _useMultipleColumns = useMultipleColumns;
        if (HeaderGrid is not null)
        {
            if (HeaderGrid.ColumnDefinitions.Count > 1)
                HeaderGrid.ColumnDefinitions[1].Width = useMultipleColumns ? GridLength.Auto : new GridLength(0);
            Place(PeriodLabel, useMultipleColumns ? 1 : 0, useMultipleColumns ? 0 : 1);
            HeaderGrid.RowSpacing = useMultipleColumns ? 0 : 8;
        }

        if (RecordedMetricsGrid is not null)
        {
            if (RecordedMetricsGrid.ColumnDefinitions.Count > 1)
                RecordedMetricsGrid.ColumnDefinitions[1].Width = useMultipleColumns ? GridLength.Star : new GridLength(0);
            Place(ExpenseCard, useMultipleColumns ? 1 : 0, useMultipleColumns ? 0 : 1);
            RecordedMetricsGrid.RowSpacing = useMultipleColumns ? 0 : 8;
        }

        if (PlannedMetricsGrid is not null)
        {
            if (PlannedMetricsGrid.ColumnDefinitions.Count > 1)
                PlannedMetricsGrid.ColumnDefinitions[1].Width = useMultipleColumns ? GridLength.Star : new GridLength(0);
            Place(CommittedExpenseMetric, useMultipleColumns ? 1 : 0, useMultipleColumns ? 0 : 1);
            PlannedMetricsGrid.RowSpacing = useMultipleColumns ? 0 : 12;
        }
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

    private static void Place(Control? control, int column, int row)
    {
        if (control is null)
            return;

        Grid.SetColumn(control, column);
        Grid.SetRow(control, row);
    }
}
