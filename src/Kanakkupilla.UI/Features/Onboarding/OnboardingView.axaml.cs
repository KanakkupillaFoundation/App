using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Kanakkupilla.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kanakkupilla.UI.Views;

public partial class OnboardingView : UserControl
{
    /// <summary>
    /// Gradient stop offsets for 4-stop category gradients.
    /// Creates a smooth transition: Start → 1/3 blend → 2/3 blend → End.
    /// </summary>
    private const double GradientStop1 = 0.3;
    private const double GradientStop2 = 0.6;

    private const double CompactLayoutBreakpoint = 600;

    private static readonly Lazy<ILogger?> LazyLogger = new(
        () => App.Services?.GetService<ILogger<OnboardingView>>());
    private static ILogger? Logger => LazyLogger.Value;

    private OnboardingViewModel? _currentVm;
    private bool? _isCompactLayout;

    public OnboardingView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        SizeChanged += OnSizeChanged;
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);

        DataContextChanged -= OnDataContextChanged;
        SizeChanged -= OnSizeChanged;

        if (_currentVm is not null)
        {
            _currentVm.PropertyChanged -= OnViewModelPropertyChanged;
            _currentVm = null;
        }
    }

    private void OnSizeChanged(object? sender, SizeChangedEventArgs e)
        => ApplyResponsiveLayout(e.NewSize.Width);

    /// <summary>
    /// Reflows the 3 philosophy cards and tip currency badge into single-column
    /// stacked rows on compact phone widths so headings and labels never clip.
    /// </summary>
    internal void ApplyResponsiveLayout(double viewportWidth)
    {
        if (double.IsNaN(viewportWidth) || viewportWidth <= 0)
            return;

        var isCompact = viewportWidth < CompactLayoutBreakpoint;
        if (_isCompactLayout == isCompact)
            return;
        _isCompactLayout = isCompact;

        if (isCompact)
        {
            OnboardingOuterGrid.Margin = new Thickness(12, 20, 12, 24);
            WelcomeHeroCard.Padding = new Thickness(18);

            PhilosophyGrid.ColumnDefinitions = ColumnDefinitions.Parse("*");
            PhilosophyGrid.RowDefinitions = RowDefinitions.Parse("Auto,Auto,Auto");
            Grid.SetColumn(PhilosophyCard0, 0);
            Grid.SetRow(PhilosophyCard0, 0);
            Grid.SetColumn(PhilosophyCard1, 0);
            Grid.SetRow(PhilosophyCard1, 1);
            Grid.SetColumn(PhilosophyCard2, 0);
            Grid.SetRow(PhilosophyCard2, 2);

            FinancialTipGrid.ColumnDefinitions = ColumnDefinitions.Parse("Auto,*");
            FinancialTipGrid.RowDefinitions = RowDefinitions.Parse("Auto,Auto");
            Grid.SetColumn(CurrencyBadge, 1);
            Grid.SetRow(CurrencyBadge, 1);
            CurrencyBadge.HorizontalAlignment = HorizontalAlignment.Left;
            return;
        }

        OnboardingOuterGrid.Margin = new Thickness(24, 44, 24, 32);
        WelcomeHeroCard.Padding = new Thickness(32);

        PhilosophyGrid.ColumnDefinitions = ColumnDefinitions.Parse("*,*,*");
        PhilosophyGrid.RowDefinitions = RowDefinitions.Parse("Auto");
        Grid.SetColumn(PhilosophyCard0, 0);
        Grid.SetRow(PhilosophyCard0, 0);
        Grid.SetColumn(PhilosophyCard1, 1);
        Grid.SetRow(PhilosophyCard1, 0);
        Grid.SetColumn(PhilosophyCard2, 2);
        Grid.SetRow(PhilosophyCard2, 0);

        FinancialTipGrid.ColumnDefinitions = ColumnDefinitions.Parse("Auto,*,Auto");
        FinancialTipGrid.RowDefinitions = RowDefinitions.Parse("Auto");
        Grid.SetColumn(CurrencyBadge, 2);
        Grid.SetRow(CurrencyBadge, 0);
        CurrencyBadge.HorizontalAlignment = HorizontalAlignment.Right;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_currentVm is not null)
        {
            _currentVm.PropertyChanged -= OnViewModelPropertyChanged;
            _currentVm = null;
        }

        if (DataContext is OnboardingViewModel vm)
        {
            _currentVm = vm;
            vm.PropertyChanged += OnViewModelPropertyChanged;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OnboardingViewModel.CurrentTip))
        {
            UpdateGradient();
            UpdateIcon();
        }
    }

    private void UpdateGradient()
    {
        if (DataContext is not OnboardingViewModel vm || vm.CurrentTip is null)
            return;

        try
        {
            var startColor = Color.Parse(vm.CurrentTip.GradientStart);
            var endColor = Color.Parse(vm.CurrentTip.GradientEnd);

            var midColor1 = Color.FromRgb(
                Lerp(startColor.R, endColor.R, 1.0 / 3.0),
                Lerp(startColor.G, endColor.G, 1.0 / 3.0),
                Lerp(startColor.B, endColor.B, 1.0 / 3.0));
            var midColor2 = Color.FromRgb(
                Lerp(startColor.R, endColor.R, 2.0 / 3.0),
                Lerp(startColor.G, endColor.G, 2.0 / 3.0),
                Lerp(startColor.B, endColor.B, 2.0 / 3.0));

            var brush = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(startColor, 0),
                    new GradientStop(midColor1, GradientStop1),
                    new GradientStop(midColor2, GradientStop2),
                    new GradientStop(endColor, 1),
                }
            };

            GradientBackground.Background = brush;
        }
        catch (Exception ex)
        {
            Logger?.LogWarning(ex, "Gradient update failed");
        }
    }

    private void UpdateIcon()
    {
        if (DataContext is not OnboardingViewModel vm || vm.CurrentTip is null)
            return;

        try
        {
            var iconKey = vm.CurrentTip.IconKey;
            var geometry = this.TryFindResource(iconKey, out var resource)
                ? resource as Geometry
                : null;
            CategoryIcon.TrySetIconKey(iconKey, geometry);
        }
        catch (Exception ex)
        {
            Logger?.LogWarning(ex, "Icon update failed");
        }
    }

    /// <summary>
    /// Linearly interpolates between two color channel values with proper rounding.
    /// </summary>
    private static byte Lerp(byte from, byte to, double t)
        => (byte)Math.Round(from + (to - from) * t);
}
