using Avalonia.Controls;

namespace Kanakkupilla.UI.Views;

public partial class StatementReviewView : UserControl
{
    private const double CompactWidth = 600;

    public StatementReviewView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => ApplyLayout(Bounds.Width);
    }

    private void ApplyLayout(double width)
    {
        var compact = width < CompactWidth;
        SearchGrid.ColumnDefinitions = compact
            ? new ColumnDefinitions("*,*")
            : new ColumnDefinitions("*,Auto,Auto");
        SearchGrid.RowDefinitions = compact
            ? new RowDefinitions("Auto,Auto")
            : new RowDefinitions("Auto");
        Place(SearchInput, 0, 0, compact ? 2 : 1);
        Place(SearchButton, compact ? 1 : 0, compact ? 0 : 1);
        Place(ClearSearchButton, compact ? 1 : 0, compact ? 1 : 2);

        QueueActionGrid.ColumnDefinitions = compact
            ? new ColumnDefinitions("*")
            : new ColumnDefinitions("*,Auto");
        QueueActionGrid.RowDefinitions = compact
            ? new RowDefinitions("Auto,Auto")
            : new RowDefinitions("Auto");
        Place(QueueSummaryText, 0, 0);
        Place(BulkApplyButton, compact ? 1 : 0, compact ? 0 : 1);
        BulkApplyButton.HorizontalAlignment = compact
            ? Avalonia.Layout.HorizontalAlignment.Stretch
            : Avalonia.Layout.HorizontalAlignment.Right;
    }

    private static void Place(Control control, int row, int column, int columnSpan = 1)
    {
        Grid.SetRow(control, row);
        Grid.SetColumn(control, column);
        Grid.SetColumnSpan(control, columnSpan);
    }
}
