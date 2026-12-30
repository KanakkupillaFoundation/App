using UIKit;

namespace Kanakkupilla.Platform.iOS.Services;

/// <summary>
/// Covers app windows with non-sensitive native content before iOS captures an app-switcher image.
/// </summary>
internal sealed class IosPrivacyShield
{
    private static readonly nint ShieldTag = 0x4B5053;

    public void Show()
    {
        foreach (var window in GetVisibleApplicationWindows())
        {
            if (window.ViewWithTag(ShieldTag) is not null)
                continue;

            var shield = new UIView(window.Bounds)
            {
                AutoresizingMask = UIViewAutoresizing.FlexibleWidth | UIViewAutoresizing.FlexibleHeight,
                BackgroundColor = UIColor.FromRGB(250, 248, 240),
                Tag = ShieldTag,
            };
            var brand = new UILabel
            {
                Font = UIFont.SystemFontOfSize(24, UIFontWeight.Semibold)
                    ?? throw new InvalidOperationException("The system privacy-shield font is unavailable."),
                Text = "Kanakkupilla",
                TextAlignment = UITextAlignment.Center,
                TextColor = UIColor.FromRGB(30, 30, 28),
                TranslatesAutoresizingMaskIntoConstraints = false,
            };

            shield.AddSubview(brand);
            NSLayoutConstraint.ActivateConstraints(
            [
                brand.CenterXAnchor.ConstraintEqualTo(shield.CenterXAnchor),
                brand.CenterYAnchor.ConstraintEqualTo(shield.CenterYAnchor),
                brand.LeadingAnchor.ConstraintGreaterThanOrEqualTo(shield.LeadingAnchor, 24),
                brand.TrailingAnchor.ConstraintLessThanOrEqualTo(shield.TrailingAnchor, -24),
            ]);

            window.AddSubview(shield);
            window.BringSubviewToFront(shield);
            window.LayoutIfNeeded();
        }
    }

    public void Hide()
    {
        foreach (var window in GetVisibleApplicationWindows())
        {
            var shield = window.ViewWithTag(ShieldTag);
            shield?.RemoveFromSuperview();
            shield?.Dispose();
        }
    }

    private static IEnumerable<UIWindow> GetVisibleApplicationWindows()
        => UIApplication.SharedApplication.ConnectedScenes
            .OfType<UIWindowScene>()
            .SelectMany(scene => scene.Windows)
            .Where(window => !window.Hidden && window.WindowLevel == UIWindowLevel.Normal);
}
