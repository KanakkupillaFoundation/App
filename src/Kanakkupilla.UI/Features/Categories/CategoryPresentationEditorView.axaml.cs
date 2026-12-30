using Avalonia.Controls;
using Avalonia.Threading;

namespace Kanakkupilla.UI.Views;

public partial class CategoryPresentationEditorView : UserControl
{
    private const double TwoColumnWidth = 680d;

    public CategoryPresentationEditorView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => ApplyLayout();
        DataContextChanged += (_, _) => ResetScrollPosition();
        AttachedToVisualTree += (_, _) => ResetScrollPosition();
    }

    private void ResetScrollPosition()
    {
        Dispatcher.UIThread.Post(
            EditorScrollViewer.ScrollToHome,
            DispatcherPriority.Background);
    }

    private void ApplyLayout()
    {
        var twoColumns = Bounds.Width >= TwoColumnWidth;
        FormGrid.ColumnDefinitions = twoColumns
            ? new ColumnDefinitions("*,*")
            : new ColumnDefinitions("*");

        Place(DisplayNameField, 0, 0);
        Place(GroupField, twoColumns ? 0 : 1, twoColumns ? 1 : 0);
        Place(IconField, twoColumns ? 1 : 2, 0);
        Place(VisibilityField, twoColumns ? 1 : 3, twoColumns ? 1 : 0);
        Place(ColorField, twoColumns ? 2 : 4, 0, twoColumns ? 2 : 1);
        Place(NatureField, twoColumns ? 3 : 5, 0);
        Place(SortField, twoColumns ? 3 : 6, twoColumns ? 1 : 0);
        Place(AliasesField, twoColumns ? 4 : 7, 0, twoColumns ? 2 : 1);
        FormGrid.RowDefinitions = twoColumns
            ? new RowDefinitions("Auto,Auto,Auto,Auto,Auto")
            : new RowDefinitions("Auto,Auto,Auto,Auto,Auto,Auto,Auto,Auto");
    }

    private static void Place(Control control, int row, int column, int columnSpan = 1)
    {
        Grid.SetRow(control, row);
        Grid.SetColumn(control, column);
        Grid.SetColumnSpan(control, columnSpan);
    }
}
