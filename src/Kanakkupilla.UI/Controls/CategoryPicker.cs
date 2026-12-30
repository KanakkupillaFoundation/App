using System.Collections;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Controls;

public sealed class CategoryPicker : AutoCompleteBox
{
    protected override Type StyleKeyOverride => typeof(AutoCompleteBox);

    public static readonly StyledProperty<string?> SelectedCanonicalKeyProperty =
        AvaloniaProperty.Register<CategoryPicker, string?>(
            nameof(SelectedCanonicalKey),
            defaultBindingMode: BindingMode.TwoWay);

    private bool _isSynchronizingSelection;

    public string? SelectedCanonicalKey
    {
        get => GetValue(SelectedCanonicalKeyProperty);
        set => SetValue(SelectedCanonicalKeyProperty, value);
    }

    public CategoryPicker()
    {
        MinimumPrefixLength = 0;
        MinimumPopulateDelay = TimeSpan.Zero;
        MaxDropDownHeight = 360;
        ClearSelectionOnLostFocus = false;
        ValueMemberBinding = new Binding(nameof(TransactionCategoryChoice.Label));
        ItemFilter = MatchesItem;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (_isSynchronizingSelection)
            return;

        if (change.Property == SelectedItemProperty)
        {
            SynchronizeCanonicalKey();
        }
        else if (change.Property == SelectedCanonicalKeyProperty ||
                 change.Property == ItemsSourceProperty)
        {
            SynchronizeSelectedItem();
        }
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        IsDropDownOpen = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        IsDropDownOpen = true;
    }

    private bool MatchesItem(string? searchText, object? item)
    {
        if (item is not TransactionCategoryChoice choice)
            return false;

        if (SelectedItem is TransactionCategoryChoice selected &&
            string.Equals(searchText, selected.Label, StringComparison.Ordinal))
        {
            return true;
        }

        return choice.MatchesSearch(searchText);
    }

    private void SynchronizeCanonicalKey()
    {
        var key = (SelectedItem as TransactionCategoryChoice)?.Key;
        if (string.Equals(SelectedCanonicalKey, key, StringComparison.Ordinal))
            return;

        _isSynchronizingSelection = true;
        try
        {
            SetCurrentValue(SelectedCanonicalKeyProperty, key);
        }
        finally
        {
            _isSynchronizingSelection = false;
        }
    }

    private void SynchronizeSelectedItem()
    {
        if (ItemsSource is null)
            return;

        var selected = (ItemsSource as IEnumerable)?
            .OfType<TransactionCategoryChoice>()
            .FirstOrDefault(choice => string.Equals(
                choice.Key,
                SelectedCanonicalKey,
                StringComparison.Ordinal));
        if (ReferenceEquals(SelectedItem, selected))
            return;

        _isSynchronizingSelection = true;
        try
        {
            SetCurrentValue(SelectedItemProperty, selected);
        }
        finally
        {
            _isSynchronizingSelection = false;
        }
    }
}
