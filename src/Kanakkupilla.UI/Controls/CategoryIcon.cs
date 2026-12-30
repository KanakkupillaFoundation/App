using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.VisualTree;
using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Design;
using ProductPath = Avalonia.Controls.Shapes.Path;

namespace Kanakkupilla.UI.Controls;

/// <summary>
/// Resolves persisted category keys through the generated host map and shared renderer.
/// Independently supplied custom Geometry resources retain the app fallback behavior.
/// </summary>
public sealed class CategoryIcon : Decorator
{
    public static readonly StyledProperty<string?> IconKeyProperty =
        AvaloniaProperty.Register<CategoryIcon, string?>(nameof(IconKey));

    // Keep existing category/goal XAML bindings while accepting inherited foreground.
    public static readonly StyledProperty<IBrush?> FillProperty =
        Avalonia.Controls.Shapes.Shape.FillProperty.AddOwner<CategoryIcon>();

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<CategoryIcon>();

    private readonly ProductPath _productIcon = new() { Stretch = Stretch.Uniform };
    private readonly IconView _canonicalIcon = new();
    private object? _presentation;
    private string? _customIconKey;
    private Geometry? _customGeometry;

    public string? IconKey
    {
        get => GetValue(IconKeyProperty);
        set => SetValue(IconKeyProperty, value);
    }

    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public CategoryIcon()
    {
        IsHitTestVisible = false;
        Focusable = false;
        Child = _productIcon;
        AttachedToVisualTree += OnAttachedToVisualTree;
        UpdateBrush();
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        => ResolveIcon();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IconKeyProperty)
        {
            if (!StringComparer.Ordinal.Equals(IconKey, _customIconKey))
            {
                _customIconKey = null;
                _customGeometry = null;
            }
            ResolveIcon();
        }
        else if (change.Property == FillProperty || change.Property == ForegroundProperty)
            UpdateBrush();
    }

    // Onboarding preserves its initial/prior successful icon on an unresolved tip.
    // The caller can pass its own successful, view-scoped Geometry lookup unchanged.
    internal bool TrySetIconKey(string? iconKey, Geometry? customGeometry)
    {
        if (!TryResolveCanonical(iconKey, out _) && customGeometry is null)
            return false;

        _customIconKey = customGeometry is null ? null : iconKey;
        _customGeometry = customGeometry;
        IconKey = iconKey;
        if (!StringComparer.Ordinal.Equals(IconKey, iconKey))
            return false;
        ResolveIcon();
        return StringComparer.Ordinal.Equals(IconKey, iconKey);
    }

    private static bool TryResolveCanonical(string? iconKey, out string? canonicalId)
    {
        canonicalId = CategoryIconMap.TryGet(iconKey, out var mapped) ? mapped : iconKey;
        return IconGeometry.TryGetDefinition(canonicalId, out _);
    }

    private void ResolveIcon()
    {
        var presentation = _presentation = new object();
        // The Design catalog alone owns canonical IDs and generic aliases.
        if (TryResolveCanonical(IconKey, out var canonicalId))
        {
            _productIcon.Data = null;
            if (!ReferenceEquals(_presentation, presentation))
                return;
            _canonicalIcon.IconId = canonicalId;
            if (!ReferenceEquals(_presentation, presentation))
                return;
            Child = _canonicalIcon;
            return;
        }

        _canonicalIcon.IconId = null;
        if (!ReferenceEquals(_presentation, presentation))
            return;
        _productIcon.Data = StringComparer.Ordinal.Equals(IconKey, _customIconKey) &&
            _customGeometry is not null
                ? _customGeometry
                : !string.IsNullOrWhiteSpace(IconKey) &&
                  Avalonia.Application.Current?.TryFindResource(IconKey, out var resource) == true &&
                  resource is Geometry geometry
                    ? geometry
                    : null;
        if (!ReferenceEquals(_presentation, presentation))
            return;
        Child = _productIcon;
    }

    private void UpdateBrush()
    {
        _productIcon.Fill = Fill ?? Foreground;
        _canonicalIcon.Foreground = Fill ?? Foreground;
    }
}
