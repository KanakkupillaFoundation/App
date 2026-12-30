using System.ComponentModel;
using Avalonia.Controls;
using Kanakkupilla.UI.Recovery;

namespace Kanakkupilla.UI.Controls;

public partial class FormRecoveryPanel : UserControl
{
    private INotifyPropertyChanged? _observed;

    public FormRecoveryPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Rebind();
        Loaded += (_, _) => Rebind();
        Unloaded += (_, _) => Detach();
    }

    private void Rebind()
    {
        Detach();
        if (DataContext is IFormRecoveryPresentation presentation)
        {
            if (presentation is INotifyPropertyChanged notifier)
            {
                _observed = notifier;
                notifier.PropertyChanged += OnPresentationPropertyChanged;
            }
            RecoveryStatusBanner.ApplyProjection(presentation.BannerProjection);
        }
    }

    private void Detach()
    {
        if (_observed is null) return;
        _observed.PropertyChanged -= OnPresentationPropertyChanged;
        _observed = null;
    }

    private void OnPresentationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (DataContext is IFormRecoveryPresentation presentation)
            RecoveryStatusBanner.ApplyProjection(presentation.BannerProjection);
    }
}
