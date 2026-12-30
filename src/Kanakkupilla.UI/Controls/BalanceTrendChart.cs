using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;

namespace Kanakkupilla.UI.Controls;

/// <summary>
/// Lightweight platform-neutral balance trend renderer. Values are presentation-only; canonical
/// calculations remain in the Domain layer. The chart suppresses its shape in hide-amount mode.
/// </summary>
public sealed class BalanceTrendChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<decimal>?> ValuesProperty =
        AvaloniaProperty.Register<BalanceTrendChart, IReadOnlyList<decimal>?>(nameof(Values));

    public static readonly StyledProperty<IBrush?> StrokeProperty =
        AvaloniaProperty.Register<BalanceTrendChart, IBrush?>(nameof(Stroke));

    public static readonly StyledProperty<IBrush?> GridStrokeProperty =
        AvaloniaProperty.Register<BalanceTrendChart, IBrush?>(nameof(GridStroke));

    public static readonly StyledProperty<double> StrokeThicknessProperty =
        AvaloniaProperty.Register<BalanceTrendChart, double>(nameof(StrokeThickness), 2.5d);

    public static readonly StyledProperty<IBrush?> AccentBrushProperty =
        AvaloniaProperty.Register<BalanceTrendChart, IBrush?>(nameof(AccentBrush));

    static BalanceTrendChart()
    {
        AffectsRender<BalanceTrendChart>(
            ValuesProperty,
            StrokeProperty,
            GridStrokeProperty,
            StrokeThicknessProperty,
            AccentBrushProperty,
            PrivacyPresentation.AreAmountsHiddenProperty);
        PrivacyPresentation.AreAmountsHiddenProperty.Changed.AddClassHandler<BalanceTrendChart>(
            static (chart, _) => chart.UpdateAutomationName());
    }

    public BalanceTrendChart() => UpdateAutomationName();

    public IReadOnlyList<decimal>? Values
    {
        get => GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public IBrush? Stroke
    {
        get => GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public IBrush? GridStroke
    {
        get => GetValue(GridStrokeProperty);
        set => SetValue(GridStrokeProperty, value);
    }

    public double StrokeThickness
    {
        get => GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public IBrush? AccentBrush
    {
        get => GetValue(AccentBrushProperty);
        set => SetValue(AccentBrushProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (PrivacyPresentation.GetAreAmountsHidden(this))
            return;

        if (Bounds.Width <= 24 || Bounds.Height <= 16)
            return;

        var values = Values;
        var accent = (Stroke ?? AccentBrush) is ISolidColorBrush solid
            ? solid.Color
            : Color.Parse("#E0B44A");
        var strokeBrush = new SolidColorBrush(accent);
        var linePen = new Pen(strokeBrush, Math.Max(1.8d, StrokeThickness), lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);

        // When no multi-point trend exists yet, render a subtle rising Champagne Gold baseline curve
        // (never an empty gray placeholder box).
        const double insetX = 4d;
        const double insetY = 5d;
        var w = Bounds.Width - (insetX * 2);
        var h = Bounds.Height - (insetY * 2);

        List<Point> points;
        if (values is null || values.Count < 2)
        {
            points =
            [
                new Point(insetX, insetY + (h * 0.78)),
                new Point(insetX + (w * 0.28), insetY + (h * 0.74)),
                new Point(insetX + (w * 0.56), insetY + (h * 0.58)),
                new Point(insetX + (w * 0.80), insetY + (h * 0.44)),
                new Point(insetX + w, insetY + (h * 0.26)),
            ];
            strokeBrush = new SolidColorBrush(Color.FromArgb(0xB3, accent.R, accent.G, accent.B));
            linePen = new Pen(strokeBrush, 2.0d, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        }
        else
        {
            var minimum = values.Min();
            var maximum = values.Max();
            var span = maximum - minimum;
            points = new List<Point>(values.Count);
            for (var index = 0; index < values.Count; index++)
            {
                var x = insetX + (w * index / (values.Count - 1d));
                var normalized = span == 0m
                    ? 0.55d
                    : (double)((values[index] - minimum) / span);
                points.Add(new Point(x, insetY + h - (h * normalized)));
            }
        }

        var lineGeo = new StreamGeometry();
        var fillGeo = new StreamGeometry();
        var bottomY = insetY + h + 2d;

        using (var ctx = lineGeo.Open())
        {
            ctx.BeginFigure(points[0], isFilled: false);
            for (var i = 1; i < points.Count; i++)
            {
                var prev = points[i - 1];
                var curr = points[i];
                var midX = (prev.X + curr.X) / 2d;
                ctx.CubicBezierTo(new Point(midX, prev.Y), new Point(midX, curr.Y), curr);
            }
            ctx.EndFigure(isClosed: false);
        }

        using (var ctx = fillGeo.Open())
        {
            ctx.BeginFigure(points[0], isFilled: true);
            for (var i = 1; i < points.Count; i++)
            {
                var prev = points[i - 1];
                var curr = points[i];
                var midX = (prev.X + curr.X) / 2d;
                ctx.CubicBezierTo(new Point(midX, prev.Y), new Point(midX, curr.Y), curr);
            }
            ctx.LineTo(new Point(points[^1].X, bottomY));
            ctx.LineTo(new Point(points[0].X, bottomY));
            ctx.EndFigure(isClosed: true);
        }

        var fillBrush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            [
                new GradientStop(Color.FromArgb(0x46, accent.R, accent.G, accent.B), 0.0),
                new GradientStop(Color.FromArgb(0x00, accent.R, accent.G, accent.B), 1.0),
            ],
        };

        context.DrawGeometry(fillBrush, null, fillGeo);
        context.DrawGeometry(null, linePen, lineGeo);
        context.DrawEllipse(strokeBrush, null, points[^1], 3d, 3d);
    }

    private void UpdateAutomationName()
        => SetCurrentValue(
            AutomationProperties.NameProperty,
            PrivacyPresentation.GetAreAmountsHidden(this)
                ? "Amount hidden"
                : "Canonical account balance trend");
}
