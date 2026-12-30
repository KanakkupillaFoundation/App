using Avalonia.Controls;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Views;

public partial class PlanView : UserControl
{
    private PlanViewModel? _model;
    public PlanView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            var model = DataContext as PlanViewModel;
            if (ReferenceEquals(model, _model)) return;
            _model = model;
            AgendaTab.IsVisible = model?.Agenda is not null;
            PlanSections.SelectedItem = AgendaTab.IsVisible ? AgendaTab : PlanDetailsTab;
        };
    }
}
