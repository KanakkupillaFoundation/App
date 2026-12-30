using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.Views;

public partial class HomeView : UserControl
{
    public HomeView()
    {
        InitializeComponent();
        SizeChanged += OnSizeChanged;
    }

    private void OnSizeChanged(object? sender, SizeChangedEventArgs e)
        => ApplyLayout(e.NewSize.Width);

    private void ApplyLayout(double availableWidth)
    {
        var layout = AdaptiveLayoutPolicy.GetContentLayout(availableWidth);
        var isCompact = layout == AppContentLayout.Compact;

        HomePageContent.Margin = isCompact
            ? new Thickness(8, 4, 8, 12)
            : new Thickness(12, 8, 12, 16);

        HeaderPeriodText.IsVisible = !isCompact;

        if (isCompact)
        {
            HeroPrimaryGrid.ColumnDefinitions = new ColumnDefinitions("*,Auto");
            HeroPrimaryGrid.RowDefinitions = new RowDefinitions("Auto,Auto,Auto");
            HeroPrimaryGrid.ColumnSpacing = 10;
            HeroPrimaryGrid.RowSpacing = 10;
            Position(HeroNetWorthLabel, 0, 0);
            HeroNetWorthLabel.VerticalAlignment = VerticalAlignment.Center;
            Position(SavingsRateChip, 1, 0);
            SavingsRateChip.HorizontalAlignment = HorizontalAlignment.Right;
            SavingsRateChip.VerticalAlignment = VerticalAlignment.Center;
            Position(HeroNetWorthStack, 0, 1);
            Grid.SetColumnSpan(HeroNetWorthStack, 2);
            Grid.SetRowSpan(HeroNetWorthStack, 1);
            HeroNetWorthStack.VerticalAlignment = VerticalAlignment.Top;
            var measuredStackWidth = HeroNetWorthStack.Bounds.Width;
            var fallbackWidth = double.IsFinite(availableWidth) && availableWidth > 0
                ? availableWidth - 96d
                : double.PositiveInfinity;
            var maxBadgeWidth = double.IsFinite(measuredStackWidth) && measuredStackWidth > 0 && measuredStackWidth <= availableWidth - 32d
                ? Math.Max(140d, measuredStackWidth - 2d)
                : double.IsFinite(fallbackWidth)
                    ? Math.Max(140d, fallbackWidth)
                    : double.PositiveInfinity;
            NetWorthPositiveBadge.MaxWidth = maxBadgeWidth;
            NetWorthNegativeBadge.MaxWidth = maxBadgeWidth;
            Position(HeroSparklineStack, 0, 2);
            Grid.SetColumnSpan(HeroSparklineStack, 2);
            HeroSparklineStack.HorizontalAlignment = HorizontalAlignment.Stretch;
            HeroBalanceTrendChart.Width = double.NaN;
            HeroBalanceTrendChart.HorizontalAlignment = HorizontalAlignment.Stretch;

            BentoGrid.ColumnDefinitions = new ColumnDefinitions("*");
            BentoGrid.ColumnSpacing = 0;
            Position(CashflowBentoCard, 0, 0);
            Position(BillsBentoCard, 0, 1);
            Position(GoalBentoCard, 0, 2);
            HomeAgendaSection.IsVisible = false;
        }
        else
        {
            HeroPrimaryGrid.ColumnDefinitions = new ColumnDefinitions("*,Auto");
            HeroPrimaryGrid.RowDefinitions = new RowDefinitions("Auto,Auto");
            HeroPrimaryGrid.ColumnSpacing = 18;
            HeroPrimaryGrid.RowSpacing = 6;
            Position(HeroNetWorthLabel, 0, 0);
            HeroNetWorthLabel.VerticalAlignment = VerticalAlignment.Bottom;
            Position(SavingsRateChip, 1, 0);
            SavingsRateChip.HorizontalAlignment = HorizontalAlignment.Right;
            SavingsRateChip.VerticalAlignment = VerticalAlignment.Bottom;
            Position(HeroNetWorthStack, 0, 1);
            Grid.SetColumnSpan(HeroNetWorthStack, 1);
            Grid.SetRowSpan(HeroNetWorthStack, 1);
            HeroNetWorthStack.VerticalAlignment = VerticalAlignment.Top;
            NetWorthPositiveBadge.MaxWidth = double.PositiveInfinity;
            NetWorthNegativeBadge.MaxWidth = double.PositiveInfinity;
            Position(HeroSparklineStack, 1, 1);
            Grid.SetColumnSpan(HeroSparklineStack, 1);
            HeroSparklineStack.HorizontalAlignment = HorizontalAlignment.Right;
            HeroBalanceTrendChart.Width = 160d;
            HeroBalanceTrendChart.HorizontalAlignment = HorizontalAlignment.Right;

            BentoGrid.ColumnDefinitions = new ColumnDefinitions("*,*,*");
            BentoGrid.ColumnSpacing = 12;
            Position(CashflowBentoCard, 0, 0);
            Position(BillsBentoCard, 1, 0);
            Position(GoalBentoCard, 2, 0);
            HomeAgendaSection.IsVisible = true;
        }
    }

    private static void Position(Control control, int column, int row)
    {
        Grid.SetColumn(control, column);
        Grid.SetRow(control, row);
    }
}
