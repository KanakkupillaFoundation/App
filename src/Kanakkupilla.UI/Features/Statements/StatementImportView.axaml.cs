using Avalonia;
using Avalonia.Controls;

namespace Kanakkupilla.UI.Views;

public partial class StatementImportView : UserControl
{
    private const double CompactWidth = 600;

    public StatementImportView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => ApplyLayout(Bounds.Width);
    }

    private void ApplyLayout(double width)
    {
        var compact = width < CompactWidth;
        ImportFormGrid.ColumnDefinitions = compact
            ? new ColumnDefinitions("*")
            : new ColumnDefinitions("*,*");
        ImportFormGrid.RowDefinitions = compact
            ? new RowDefinitions("Auto,Auto,Auto,Auto,Auto,Auto,Auto")
            : new RowDefinitions("Auto,Auto,Auto,Auto,Auto");

        Place(FormatPanel, 0, 0, compact ? 1 : 2);
        Place(AccountPanel, 1, 0, compact ? 1 : 2);
        Place(PeriodStartPanel, 2, 0);
        Place(PeriodEndPanel, compact ? 3 : 2, compact ? 0 : 1);
        Place(OpeningBalancePanel, compact ? 4 : 3, 0);
        Place(ClosingBalancePanel, compact ? 5 : 3, compact ? 0 : 1);
        Place(FilePickerPanel, compact ? 6 : 4, 0, compact ? 1 : 2);
    }

    private static void Place(Control control, int row, int column, int columnSpan = 1)
    {
        Grid.SetRow(control, row);
        Grid.SetColumn(control, column);
        Grid.SetColumnSpan(control, columnSpan);
    }
}
