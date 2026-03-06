using Avalonia.Controls;
using Avalonia.Interactivity;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.Views;

public partial class MainView : UserControl
{
    public MainView()
    {
        InitializeComponent();
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        ThemeService.ConfigureEdgeToEdge(topLevel);
    }
}
