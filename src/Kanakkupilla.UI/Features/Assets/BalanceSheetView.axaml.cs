using Avalonia;
using Avalonia.Controls;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.Views;

public partial class BalanceSheetView : UserControl
{
    public BalanceSheetView()
    {
        InitializeComponent();
        SizeChanged += OnSizeChanged;
    }

    private void OnSizeChanged(object? sender, SizeChangedEventArgs e)
        => ApplyLayout(AdaptiveLayoutPolicy.UseMasterDetail(e.NewSize.Width));

    private void ApplyLayout(bool useMasterDetail)
    {
        ApplyWorkspaceLayout(AssetWorkspaceGrid, AssetMasterPane, AssetDetailPane, useMasterDetail);
        ApplyWorkspaceLayout(LiabilityWorkspaceGrid, LiabilityMasterPane, LiabilityDetailPane, useMasterDetail);
    }

    private static void ApplyWorkspaceLayout(
        Grid workspace,
        Control masterPane,
        Control detailPane,
        bool useMasterDetail)
    {
        workspace.ColumnDefinitions = useMasterDetail
            ? new ColumnDefinitions("300,*")
            : new ColumnDefinitions("*");
        workspace.RowDefinitions = useMasterDetail
            ? new RowDefinitions("Auto")
            : new RowDefinitions("Auto,Auto");
        workspace.ColumnSpacing = useMasterDetail ? 12 : 0;
        workspace.RowSpacing = useMasterDetail ? 0 : 12;
        Grid.SetColumn(masterPane, 0);
        Grid.SetRow(masterPane, 0);
        Grid.SetColumn(detailPane, useMasterDetail ? 1 : 0);
        Grid.SetRow(detailPane, useMasterDetail ? 0 : 1);
    }
}
