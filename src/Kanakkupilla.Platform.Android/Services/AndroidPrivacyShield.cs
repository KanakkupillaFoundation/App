using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;

namespace Kanakkupilla.Platform.Android.Services;

/// <summary>
/// Covers the activity surface before Android exposes it outside the foreground task.
/// </summary>
internal sealed class AndroidPrivacyShield(MainActivity activity) : IDisposable
{
    private FrameLayout? _shield;

    public void Show()
    {
        if (activity.Window?.DecorView is not ViewGroup root)
            return;

        if (_shield is null)
        {
            var label = new TextView(activity)
            {
                Gravity = GravityFlags.Center,
                Text = "Kanakkupilla",
                TextSize = 24,
            };
            label.SetTextColor(Color.Rgb(30, 30, 28));
            label.SetTypeface(null, TypefaceStyle.Bold);

            _shield = new FrameLayout(activity)
            {
                Background = new ColorDrawable(Color.Rgb(250, 248, 240)),
                Clickable = true,
                Focusable = true,
            };
            _shield.AddView(
                label,
                new FrameLayout.LayoutParams(
                    ViewGroup.LayoutParams.MatchParent,
                    ViewGroup.LayoutParams.MatchParent));
            root.AddView(
                _shield,
                new ViewGroup.LayoutParams(
                    ViewGroup.LayoutParams.MatchParent,
                    ViewGroup.LayoutParams.MatchParent));
        }

        _shield.Visibility = ViewStates.Visible;
        _shield.BringToFront();
        _shield.RequestLayout();
        _shield.Invalidate();
    }

    public void Hide()
    {
        if (_shield is not null)
            _shield.Visibility = ViewStates.Gone;
    }

    public void Dispose()
    {
        if (_shield?.Parent is ViewGroup parent)
            parent.RemoveView(_shield);

        _shield?.Dispose();
        _shield = null;
    }
}
