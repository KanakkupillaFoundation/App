using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Kanakkupilla.UI.Features.Onboarding;

internal static class OnboardingLogoHelper
{
    public static Control CreateLogoBadge(double size = 62)
    {
        var border = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(Math.Round(size * 0.29)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.Parse("#FAF4E4")),
            BorderBrush = new SolidColorBrush(Color.Parse("#40D4AF37")),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8),
        };

        try
        {
            var uri = new Uri("avares://Kanakkupilla.UI/Assets/logo.png");
            if (AssetLoader.Exists(uri))
            {
                using var stream = AssetLoader.Open(uri);
                border.Child = new Image
                {
                    Source = new Bitmap(stream),
                    Stretch = Stretch.Uniform,
                };
            }
        }
        catch
        {
            border.Child = new TextBlock
            {
                Text = "K",
                FontSize = Math.Round(size * 0.45),
                FontWeight = FontWeight.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(Color.Parse("#1C1915")),
            };
        }

        return border;
    }
}
