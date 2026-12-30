using Avalonia.Controls;

namespace Kanakkupilla.UI.Views;

public partial class StatementReviewItemView : UserControl
{
    private const double CompactWidth = 560;

    public StatementReviewItemView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => ApplyLayout(Bounds.Width);
    }

    private void ApplyLayout(double width)
    {
        var compact = width < CompactWidth;
        EditorGrid.ColumnDefinitions = compact
            ? new ColumnDefinitions("*")
            : new ColumnDefinitions("*,*");
        EditorGrid.RowDefinitions = compact
            ? new RowDefinitions("Auto,Auto,Auto,Auto")
            : new RowDefinitions("Auto,Auto");

        Place(CategoryPanel, 0, 0);
        Place(LabelsPanel, compact ? 1 : 0, compact ? 0 : 1);
        Place(SaveAliasPanel, compact ? 2 : 1, 0);
        Place(AliasPanel, compact ? 3 : 1, compact ? 0 : 1);
    }

    private static void Place(Control control, int row, int column)
    {
        Grid.SetRow(control, row);
        Grid.SetColumn(control, column);
    }
}
