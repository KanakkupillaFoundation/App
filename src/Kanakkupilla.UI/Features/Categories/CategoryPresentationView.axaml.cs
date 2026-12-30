using Avalonia.Controls;
using Avalonia.Layout;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Views;

public partial class CategoryPresentationView : UserControl
{
    private const double ExpandedWorkspaceWidth = 900d;
    private const double CompactFilterWidth = 560d;
    private const double CompactHeaderWidth = 400d;

    public CategoryPresentationView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => ApplyLayout();
        DataContextChanged += (_, _) => ApplyLayout();
    }

    private void ApplyLayout()
    {
        var width = Bounds.Width;
        var expanded = width >= ExpandedWorkspaceWidth;
        WorkspaceGrid.ColumnDefinitions = expanded
            ? new ColumnDefinitions("420,*")
            : new ColumnDefinitions("*");
        Grid.SetColumn(MasterPane, 0);
        Grid.SetColumn(DetailPane, expanded ? 1 : 0);
        DetailPane.IsVisible = expanded;

        var compactFilters = width < CompactFilterWidth;
        FilterBar.ColumnDefinitions = compactFilters
            ? new ColumnDefinitions("*")
            : new ColumnDefinitions("*,Auto");
        FilterBar.RowDefinitions = compactFilters
            ? new RowDefinitions("Auto,Auto")
            : new RowDefinitions("Auto");
        Grid.SetRow(SearchBox, 0);
        Grid.SetColumn(SearchBox, 0);
        Grid.SetRow(HiddenToggle, compactFilters ? 1 : 0);
        Grid.SetColumn(HiddenToggle, compactFilters ? 0 : 1);

        var compactHeader = width < CompactHeaderWidth;
        HeaderGrid.ColumnDefinitions = compactHeader
            ? new ColumnDefinitions("*")
            : new ColumnDefinitions("*,Auto");
        HeaderGrid.RowDefinitions = compactHeader
            ? new RowDefinitions("Auto,Auto")
            : new RowDefinitions("Auto");
        Grid.SetRow(RefreshButton, compactHeader ? 1 : 0);
        Grid.SetColumn(RefreshButton, compactHeader ? 0 : 1);
        RefreshButton.HorizontalAlignment = compactHeader
            ? HorizontalAlignment.Left
            : HorizontalAlignment.Right;

        if (DataContext is CategoryPresentationViewModel viewModel)
            _ = viewModel.SetExpandedWorkspaceAsync(expanded);
    }
}
