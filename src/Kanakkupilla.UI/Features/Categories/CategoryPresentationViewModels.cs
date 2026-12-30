using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.UI.ViewModels;

public partial class CategoryPresentationViewModel : ViewModelBase
{
    private readonly ICategoryPresentationService _categories;
    private readonly INavigationService _navigation;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILocalizationService _localization;
    private CancellationTokenSource? _loadCancellation;
    private int _loadVersion;
    private readonly PresentationVisit _visit = new();

    public override string Title => _localization.GetString("Category.Title", "Categories");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private int _visibleCount;

    [ObservableProperty]
    private int _hiddenCount;

    [ObservableProperty]
    private string _summaryText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private bool _showHidden;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExpenseSelected))]
    [NotifyPropertyChangedFor(nameof(IsIncomeSelected))]
    [NotifyPropertyChangedFor(nameof(IsTransferSelected))]
    private TransactionType _selectedTransactionType = TransactionType.Expense;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedCategory))]
    private CategoryPresentationEditorViewModel? _selectedCategory;

    [ObservableProperty]
    private bool _isExpandedWorkspace;

    public ObservableCollection<CategoryPresentationGroupViewModel> Groups { get; } = new();

    public bool IsEmpty => !IsLoading && Groups.SelectMany(group => group.Categories).Count() == 0;
    public bool HasStatusMessage => StatusMessage.Length > 0;
    public bool HasSelectedCategory => SelectedCategory is not null;
    public bool IsExpenseSelected => SelectedTransactionType == TransactionType.Expense;
    public bool IsIncomeSelected => SelectedTransactionType == TransactionType.Income;
    public bool IsTransferSelected => SelectedTransactionType == TransactionType.Transfer;

    public CategoryPresentationViewModel(
        [FromKeyedServices(LocalDataServiceKeys.Ui)] ICategoryPresentationService categories,
        INavigationService navigation,
        IServiceProvider serviceProvider,
        ILocalizationService localization)
    {
        _categories = categories;
        _navigation = navigation;
        _serviceProvider = serviceProvider;
        _localization = localization;
    }

    public override Task OnNavigatedToAsync()
    {
        _visit.Enter();
        return LoadAsync(SelectedCategory?.CanonicalKey);
    }

    public override Task OnNavigatedFromAsync()
    {
        _visit.Leave();
        _loadVersion++;
        _loadCancellation?.Cancel();
        DepartSelectedEditor();
        Groups.Clear();
        SearchText = string.Empty;
        SummaryText = string.Empty;
        StatusMessage = string.Empty;
        VisibleCount = 0;
        HiddenCount = 0;
        IsLoading = false;
        return Task.CompletedTask;
    }

    private void DepartSelectedEditor()
    {
        if (SelectedCategory is not null)
            _ = SelectedCategory.OnNavigatedFromAsync();
        SelectedCategory = null;
    }

    public async Task SetExpandedWorkspaceAsync(bool expanded)
    {
        if (!_visit.IsCurrent(_visit.Capture())) return;
        if (IsExpandedWorkspace == expanded)
            return;

        IsExpandedWorkspace = expanded;
        if (expanded)
        {
            var first = Groups.SelectMany(group => group.Categories).FirstOrDefault();
            if (SelectedCategory is null && first is not null)
                await OpenCategoryAsync(first);
        }
        else
        {
            DepartSelectedEditor();
            foreach (var item in Groups.SelectMany(group => group.Categories))
                item.IsSelected = false;
        }
    }

    [RelayCommand]
    private Task SelectExpenseAsync() => SelectTypeAsync(TransactionType.Expense);

    [RelayCommand]
    private Task SelectIncomeAsync() => SelectTypeAsync(TransactionType.Income);

    [RelayCommand]
    private Task SelectTransferAsync() => SelectTypeAsync(TransactionType.Transfer);

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync(SelectedCategory?.CanonicalKey);

    [RelayCommand]
    private async Task OpenCategoryAsync(CategoryPresentationListItemViewModel item)
    {
        var owner = _visit.Capture();
        if (!_visit.IsCurrent(owner) || item.TransactionType != SelectedTransactionType) return;
        if (!IsExpandedWorkspace)
        {
            _navigation.NavigateTo<CategoryPresentationEditorViewModel>(editor =>
                editor.Configure(item.TransactionType, item.CanonicalKey, embedded: false));
            return;
        }

        foreach (var candidate in Groups.SelectMany(group => group.Categories))
            candidate.IsSelected = candidate.CanonicalKey == item.CanonicalKey;

        var selectedKey = item.CanonicalKey;
        DepartSelectedEditor();
        var editor = _serviceProvider.GetRequiredService<CategoryPresentationEditorViewModel>();
        editor.Configure(
            item.TransactionType,
            item.CanonicalKey,
            embedded: true,
            onChanged: () => _visit.IsCurrent(owner) && ReferenceEquals(SelectedCategory, editor)
                ? LoadAsync(selectedKey)
                : Task.CompletedTask);
        SelectedCategory = editor;
        await editor.OnNavigatedToAsync();
    }

    partial void OnSearchTextChanged(string value) => _ = LoadAsync(SelectedCategory?.CanonicalKey);

    partial void OnShowHiddenChanged(bool value) => _ = LoadAsync(SelectedCategory?.CanonicalKey);

    private async Task SelectTypeAsync(TransactionType transactionType)
    {
        if (!_visit.IsCurrent(_visit.Capture())) return;
        if (SelectedTransactionType == transactionType)
            return;

        SelectedTransactionType = transactionType;
        DepartSelectedEditor();
        await LoadAsync();
    }

    private async Task LoadAsync(string? preserveCanonicalKey = null)
    {
        var owner = _visit.Capture();
        if (!_visit.IsCurrent(owner)) return;
        var version = ++_loadVersion;
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _loadCancellation = CancellationTokenSource.CreateLinkedTokenSource(owner.Token);
        var ct = _loadCancellation.Token;
        IsLoading = true;
        try
        {
            var catalog = await _categories.GetCatalogAsync(
                SelectedTransactionType,
                SearchText,
                ShowHidden,
                preserveCanonicalKey,
                ct);
            if (!_visit.IsCurrent(owner) || version != _loadVersion)
                return;

            Groups.Clear();
            foreach (var group in catalog.Groups)
            {
                var groupName = _localization.GetString(group.LocalizationKey, group.DisplayName);
                Groups.Add(new CategoryPresentationGroupViewModel(
                    group.Key,
                    groupName,
                    group.Categories.Select(item => new CategoryPresentationListItemViewModel(
                        item,
                        item.DisplayName.Equals(item.CanonicalDisplayName, StringComparison.Ordinal)
                            ? LocalizeCategoryName(item.CanonicalKey, item.CanonicalDisplayName)
                            : item.DisplayName,
                        LocalizeNature(item.Nature),
                        _localization.GetString("Category.Hidden", "Hidden"),
                        OpenCategoryCommand,
                        item.CanonicalKey == preserveCanonicalKey)).ToList()));
            }

            VisibleCount = catalog.VisibleCount;
            HiddenCount = catalog.HiddenCount;
            SummaryText = string.Format(
                CultureInfo.CurrentCulture,
                _localization.GetString(
                    "Category.Summary",
                    "{0} visible · {1} hidden"),
                VisibleCount,
                HiddenCount);
            StatusMessage = string.Empty;

            if (IsExpandedWorkspace)
            {
                var selected = Groups.SelectMany(group => group.Categories)
                    .FirstOrDefault(item => item.CanonicalKey == preserveCanonicalKey) ??
                    Groups.SelectMany(group => group.Categories).FirstOrDefault();
                if (selected is not null)
                    await OpenCategoryAsync(selected);
                else
                    DepartSelectedEditor();
            }

            if (!_visit.IsCurrent(owner) || version != _loadVersion) return;

            OnPropertyChanged(nameof(IsEmpty));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (_visit.IsCurrent(owner) && version == _loadVersion)
            {
                Groups.Clear();
                DepartSelectedEditor();
                StatusMessage = ex.Message;
                OnPropertyChanged(nameof(IsEmpty));
            }
        }
        finally
        {
            if (_visit.IsCurrent(owner) && version == _loadVersion)
                IsLoading = false;
        }
    }

    private string LocalizeCategoryName(string canonicalKey, string fallback)
        => _localization.GetString($"Category.Name.{canonicalKey}", fallback);

    private string LocalizeNature(SpendingNature nature) => nature switch
    {
        SpendingNature.Must => _localization.GetString("Category.Nature.Must", "Must"),
        SpendingNature.Need => _localization.GetString("Category.Nature.Need", "Need"),
        SpendingNature.Want => _localization.GetString("Category.Nature.Want", "Want"),
        _ => string.Empty,
    };
}

public sealed record CategoryPresentationGroupViewModel(
    string Key,
    string DisplayName,
    IReadOnlyList<CategoryPresentationListItemViewModel> Categories);

public partial class CategoryPresentationListItemViewModel : ObservableObject
{
    public TransactionType TransactionType { get; }
    public string CanonicalKey { get; }
    public string DisplayName { get; }
    public string CanonicalName { get; }
    public string IconKey { get; }
    public IBrush ColorBrush { get; }
    public bool IsVisible { get; }
    public string NatureLabel { get; }
    public bool HasNature => NatureLabel.Length > 0;
    public bool IsCustomized { get; }
    public string VisibilityLabel { get; }
    public bool IsHidden => !IsVisible;
    public IAsyncRelayCommand<CategoryPresentationListItemViewModel> OpenCommand { get; }

    [ObservableProperty]
    private bool _isSelected;

    public CategoryPresentationListItemViewModel(
        CategoryPresentationItemDto item,
        string localizedDisplayName,
        string natureLabel,
        string hiddenLabel,
        IAsyncRelayCommand<CategoryPresentationListItemViewModel> openCommand,
        bool isSelected)
    {
        TransactionType = item.TransactionType;
        CanonicalKey = item.CanonicalKey;
        DisplayName = localizedDisplayName;
        CanonicalName = item.CanonicalDisplayName;
        IconKey = item.IconKey;
        ColorBrush = new SolidColorBrush(Color.Parse(item.ColorHex));
        IsVisible = item.IsVisible;
        NatureLabel = natureLabel;
        VisibilityLabel = IsVisible ? string.Empty : hiddenLabel;
        IsCustomized = item.IsCustomized;
        OpenCommand = openCommand;
        IsSelected = isSelected;
    }
}

public partial class CategoryPresentationEditorViewModel : ViewModelBase
{
    private readonly ICategoryPresentationService _categories;
    private readonly INavigationService _navigation;
    private readonly ILocalizationService _localization;
    private Func<Task>? _onChanged;
    private bool _embedded;
    private readonly PresentationVisit _visit = new();
    private readonly SemaphoreSlim _mutationGate = new(1, 1);
    private long _loadVersion;

    public override string Title => _localization.GetString(
        "Category.Editor.Title",
        "Category");
    public TransactionType TransactionType { get; private set; }
    public string CanonicalKey { get; private set; } = string.Empty;

    [ObservableProperty]
    private string _canonicalDisplayName = string.Empty;

    [ObservableProperty]
    private string _displayNameOverride = string.Empty;

    [ObservableProperty]
    private CategoryOptionViewModel? _selectedGroup;

    [ObservableProperty]
    private CategoryOptionViewModel? _selectedIcon;

    [ObservableProperty]
    private CategoryColorOptionViewModel? _selectedColor;

    [ObservableProperty]
    private CategoryNatureOptionViewModel? _selectedNature;

    [ObservableProperty]
    private bool _isVisible = true;

    [ObservableProperty]
    private string _aliasesText = string.Empty;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isSaving;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResetButtonText))]
    private bool _isResetPending;

    [ObservableProperty]
    private bool _isCustomized;

    [ObservableProperty]
    private int _sortOrder;

    public ObservableCollection<CategoryOptionViewModel> GroupChoices { get; } = new();
    public ObservableCollection<CategoryOptionViewModel> IconChoices { get; } = new();
    public ObservableCollection<CategoryColorOptionViewModel> ColorChoices { get; } = new();
    public ObservableCollection<CategoryNatureOptionViewModel> NatureChoices { get; } = new();

    public bool HasStatusMessage => StatusMessage.Length > 0;
    public bool ShowNature => TransactionType == Kanakkupilla.Domain.Enums.TransactionType.Expense;
    public string ResetButtonText => IsResetPending
        ? _localization.GetString("Category.Editor.ResetConfirmButton", "Confirm reset")
        : _localization.GetString("Category.Editor.Reset", "Reset");

    public CategoryPresentationEditorViewModel(
        [FromKeyedServices(LocalDataServiceKeys.Ui)] ICategoryPresentationService categories,
        INavigationService navigation,
        ILocalizationService localization)
    {
        _categories = categories;
        _navigation = navigation;
        _localization = localization;
    }

    public void Configure(
        TransactionType transactionType,
        string canonicalKey,
        bool embedded,
        Func<Task>? onChanged = null)
    {
        CategoryPresentationPolicy.EnsureSupportedTransactionType(transactionType);
        _ = OnNavigatedFromAsync();
        _visit.Enter();
        _loadVersion++;
        TransactionType = transactionType;
        CanonicalKey = canonicalKey;
        _embedded = embedded;
        _onChanged = onChanged;
        OnPropertyChanged(nameof(ShowNature));
    }

    public override Task OnNavigatedToAsync()
    {
        _visit.Enter();
        return LoadAsync();
    }

    public override Task OnNavigatedFromAsync()
    {
        _visit.Leave();
        _loadVersion++;
        _onChanged = null;
        CanonicalDisplayName = string.Empty;
        DisplayNameOverride = string.Empty;
        AliasesText = string.Empty;
        GroupChoices.Clear();
        IconChoices.Clear();
        ColorChoices.Clear();
        NatureChoices.Clear();
        SelectedGroup = null;
        SelectedIcon = null;
        SelectedColor = null;
        SelectedNature = null;
        StatusMessage = string.Empty;
        IsResetPending = false;
        IsSaving = false;
        IsLoading = false;
        return Task.CompletedTask;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        var owner = _visit.Capture();
        if (!_visit.IsCurrent(owner) || IsSaving || IsLoading || SelectedGroup is null || SelectedIcon is null ||
            SelectedColor is null || SelectedNature is null)
        {
            return;
        }

        if (!_mutationGate.Wait(0)) return;
        try
        {
            var onChanged = _onChanged;
            var embedded = _embedded;
            var aliases = AliasesText
                .Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .ToArray();
            var update = new CategoryPresentationUpdateDto(
                TransactionType,
                CanonicalKey,
                DisplayNameOverride,
                SelectedGroup.Key,
                SelectedIcon.Key,
                SelectedColor.Hex,
                IsVisible,
                SelectedNature.Value,
                aliases,
                SortOrder);
            IsSaving = true;
            if (!_visit.IsCurrent(owner)) return;
            IsResetPending = false;
            if (!_visit.IsCurrent(owner)) return;
            await _categories.SaveAsync(update);
            if (!_visit.IsCurrent(owner)) return;
            StatusMessage = _localization.GetString(
                "Category.Editor.Saved",
                "Category presentation saved locally.");
            IsCustomized = true;
            if (onChanged is not null)
                await onChanged();
            if (_visit.IsCurrent(owner) && !embedded)
                _navigation.TryGoBack();
        }
        catch (Exception ex)
        {
            if (_visit.IsCurrent(owner)) StatusMessage = ex.Message;
        }
        finally
        {
            _mutationGate.Release();
            if (_visit.IsCurrent(owner)) IsSaving = false;
        }
    }

    [RelayCommand]
    private async Task ResetAsync()
    {
        var owner = _visit.Capture();
        if (!_visit.IsCurrent(owner) || IsSaving || IsLoading) return;
        if (!IsResetPending)
        {
            IsResetPending = true;
            StatusMessage = _localization.GetString(
                "Category.Editor.ResetConfirm",
                "Select Confirm reset to restore this category's defaults.");
            return;
        }

        if (!_mutationGate.Wait(0)) return;
        try
        {
            var transactionType = TransactionType;
            var canonicalKey = CanonicalKey;
            var onChanged = _onChanged;
            IsSaving = true;
            if (!_visit.IsCurrent(owner)) return;
            await _categories.ResetAsync(transactionType, canonicalKey);
            if (!_visit.IsCurrent(owner)) return;
            IsResetPending = false;
            await LoadAsync();
            if (!_visit.IsCurrent(owner)) return;
            StatusMessage = _localization.GetString(
                "Category.Editor.ResetComplete",
                "Category defaults restored.");
            if (onChanged is not null)
                await onChanged();
        }
        catch (Exception ex)
        {
            if (_visit.IsCurrent(owner)) StatusMessage = ex.Message;
        }
        finally
        {
            _mutationGate.Release();
            if (_visit.IsCurrent(owner)) IsSaving = false;
        }
    }

    private async Task LoadAsync()
    {
        var owner = _visit.Capture();
        var version = ++_loadVersion;
        var transactionType = TransactionType;
        var canonicalKey = CanonicalKey;
        if (!_visit.IsCurrent(owner) || canonicalKey.Length == 0)
            return;

        IsLoading = true;
        try
        {
            var catalog = await _categories.GetCatalogAsync(
                transactionType,
                includeHidden: true,
                preserveCanonicalKey: canonicalKey,
                ct: owner.Token);
            if (!_visit.IsCurrent(owner) || version != _loadVersion) return;
            var item = catalog.Groups
                .SelectMany(group => group.Categories)
                .Single(category => category.CanonicalKey == canonicalKey);

            GroupChoices.Clear();
            foreach (var group in CategoryPresentationPolicy.GetGroups(TransactionType))
            {
                GroupChoices.Add(new CategoryOptionViewModel(
                    group.Key,
                    _localization.GetString(group.LocalizationKey, group.DisplayName)));
            }

            IconChoices.Clear();
            foreach (var iconKey in CategoryPresentationPolicy.GetIconChoices(TransactionType))
            {
                var matchingTheme = CategoryThemeConfig.GetTransactionCategoryKeys(TransactionType)
                    .Select(CategoryThemeConfig.GetTheme)
                    .FirstOrDefault(theme => theme.IconKey == iconKey);
                IconChoices.Add(new CategoryOptionViewModel(
                    iconKey,
                    matchingTheme?.DisplayName ?? "General"));
            }

            ColorChoices.Clear();
            foreach (var colorHex in CategoryPresentationPolicy.ColorChoices)
                ColorChoices.Add(new CategoryColorOptionViewModel(colorHex));

            NatureChoices.Clear();
            NatureChoices.Add(new CategoryNatureOptionViewModel(
                SpendingNature.Unspecified,
                _localization.GetString("Category.Nature.Unspecified", "Not classified")));
            if (ShowNature)
            {
                NatureChoices.Add(new CategoryNatureOptionViewModel(
                    SpendingNature.Must,
                    _localization.GetString("Category.Nature.Must", "Must")));
                NatureChoices.Add(new CategoryNatureOptionViewModel(
                    SpendingNature.Need,
                    _localization.GetString("Category.Nature.Need", "Need")));
                NatureChoices.Add(new CategoryNatureOptionViewModel(
                    SpendingNature.Want,
                    _localization.GetString("Category.Nature.Want", "Want")));
            }

            CanonicalDisplayName = _localization.GetString(
                $"Category.Name.{item.CanonicalKey}",
                item.CanonicalDisplayName);
            DisplayNameOverride = item.DisplayName.Equals(
                item.CanonicalDisplayName,
                StringComparison.Ordinal)
                    ? string.Empty
                    : item.DisplayName;
            SelectedGroup = GroupChoices.Single(choice => choice.Key == item.GroupKey);
            SelectedIcon = IconChoices.Single(choice => choice.Key == item.IconKey);
            SelectedColor = ColorChoices.Single(choice =>
                choice.Hex.Equals(item.ColorHex, StringComparison.OrdinalIgnoreCase));
            SelectedNature = NatureChoices.Single(choice => choice.Value == item.Nature);
            IsVisible = item.IsVisible;
            AliasesText = string.Join(Environment.NewLine, item.SearchAliases);
            SortOrder = item.SortOrder;
            IsCustomized = item.IsCustomized;
            IsResetPending = false;
            StatusMessage = string.Empty;
        }
        catch (OperationCanceledException) when (owner.Token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (_visit.IsCurrent(owner) && version == _loadVersion) StatusMessage = ex.Message;
        }
        finally
        {
            if (_visit.IsCurrent(owner) && version == _loadVersion) IsLoading = false;
        }
    }
}

public sealed record CategoryOptionViewModel(string Key, string DisplayName)
{
    public override string ToString() => DisplayName;
}

public sealed record CategoryNatureOptionViewModel(SpendingNature Value, string DisplayName)
{
    public override string ToString() => DisplayName;
}

public sealed class CategoryColorOptionViewModel
{
    public override string ToString() => Hex;

    public string Hex { get; }
    public IBrush Brush { get; }

    public CategoryColorOptionViewModel(string hex)
    {
        Hex = hex;
        Brush = new SolidColorBrush(Color.Parse(hex));
    }
}
