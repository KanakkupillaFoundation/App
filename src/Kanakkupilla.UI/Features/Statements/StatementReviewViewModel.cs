using Microsoft.Extensions.DependencyInjection;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

public sealed partial class StatementReviewViewModel : ViewModelBase
{
    private readonly INavigationService _navigation;
    private readonly IStatementReviewService _reviewService;
    private readonly ICategoryPresentationService? _categoryPresentation;
    private readonly IFinanceAiIntelligenceService? _financeAi;
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private CancellationTokenSource _visitCancellation = new();
    private long _navigationVersion;
    private long _loadVersion;
    private bool _isActive = true;

    public override string Title => "Statement review";

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isEmpty = true;
    [ObservableProperty] private bool _hasHistory;
    [ObservableProperty] private bool _hasAliases;
    [ObservableProperty] private bool _canApplyBulk;
    [ObservableProperty] private bool _isBulkConfirmationPending;
    [ObservableProperty] private bool _canUndoLatest;
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private string _queueSummary = "No imported statement rows need review.";
    [ObservableProperty] private string _statusText = string.Empty;

    public ObservableCollection<StatementReviewItemViewModel> Items { get; } = new();
    public ObservableCollection<StatementReviewDecisionItemViewModel> RecentDecisions { get; } = new();
    public ObservableCollection<MerchantAliasItemViewModel> Aliases { get; } = new();

    public string BulkActionLabel => IsBulkConfirmationPending
        ? "Confirm selected suggestions"
        : "Apply selected suggestions";

    public bool CanSuggestWithAi => _financeAi is not null;

    public StatementReviewViewModel(
        INavigationService navigation,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IStatementReviewService reviewService,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] ICategoryPresentationService? categoryPresentation = null,
        IFinanceAiIntelligenceService? financeAi = null)
    {
        _navigation = navigation;
        _reviewService = reviewService;
        _categoryPresentation = categoryPresentation;
        _financeAi = financeAi;
    }

    public override Task OnNavigatedToAsync()
    {
        _isActive = true;
        _navigationVersion++;
        _visitCancellation.Cancel();
        _visitCancellation.Dispose();
        _visitCancellation = new CancellationTokenSource();
        return LoadAsync();
    }

    public override Task OnNavigatedFromAsync()
    {
        _isActive = false;
        _navigationVersion++;
        _loadVersion++;
        _visitCancellation.Cancel();
        Items.Clear();
        RecentDecisions.Clear();
        Aliases.Clear();
        CanApplyBulk = CanUndoLatest = HasHistory = HasAliases = false;
        IsBulkConfirmationPending = false;
        IsEmpty = true;
        IsLoading = false;
        SearchText = string.Empty;
        StatusText = string.Empty;
        QueueSummary = "No imported statement rows need review.";
        return Task.CompletedTask;
    }

    private bool IsCurrentVisit(long visit) => _isActive && visit == _navigationVersion;
    private bool IsCurrentLoad(long visit, long request)
        => IsCurrentVisit(visit) && request == _loadVersion;

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    [RelayCommand]
    private Task SearchAsync() => LoadAsync();

    [RelayCommand]
    private async Task ClearSearchAsync()
    {
        SearchText = string.Empty;
        await LoadAsync();
    }

    [RelayCommand]
    private Task SuggestSelectedCategoryWithAiAsync()
        => SuggestCategoryWithAiAsync(Items.FirstOrDefault(item => item.IsSelected) ?? Items.FirstOrDefault());

    [RelayCommand]
    private async Task SuggestCategoryWithAiAsync(StatementReviewItemViewModel? item)
    {
        if (!_isActive || item is null)
            return;

        if (_financeAi is null)
        {
            StatusText = "Local Ava categorization is unavailable in this session.";
            return;
        }

        var visit = _navigationVersion;
        var ct = _visitCancellation.Token;
        var candidates = item.CategoryChoices.Select(choice => choice.Key).ToArray();
        var request = new ReceiptCategorizationRequestDto(
            item.SourceText,
            CandidateCategories: candidates,
            Options: new FinanceAiExecutionOptions(
                PrivacyMode: FinanceAiPrivacyMode.OfflineOnly,
                ExplicitCloudOptIn: false,
                AutoDetectIndicLanguageTrack: true));

        ReceiptCategorizationResultDto result;
        try
        {
            result = await _financeAi.CategorizeReceiptAsync(request, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            if (IsCurrentVisit(visit))
                StatusText = $"Advisory Ava categorization unavailable: {ex.Message}";
            return;
        }

        if (!IsCurrentVisit(visit))
            return;

        StatusText = result.Succeeded && !string.IsNullOrWhiteSpace(result.SuggestedCategory)
            ? $"Advisory Ava category hint (review before applying): {result.SuggestedCategory} — {result.SummaryText}"
            : $"Advisory Ava categorization unavailable ({result.ExecutedBackend}): {result.ErrorMessage ?? result.ErrorCode ?? "offline runtime unavailable"}";
    }

    [RelayCommand]
    private void Back() => _navigation.GoBackOrNavigateAndClear<TransactionListViewModel>();

    [RelayCommand]
    private async Task ApplyItemAsync(StatementReviewItemViewModel? item)
    {
        if (item is null || IsLoading || !item.CanApply)
            return;
        if (!item.IsApplyConfirmationPending)
        {
            ResetConfirmations(item);
            item.IsApplyConfirmationPending = true;
            StatusText = "Review the category, labels and alias choice, then confirm apply.";
            return;
        }

        await RunMutationAsync(async () =>
        {
            await _reviewService.ApplyAsync(new StatementReviewApplyRequest(
                item.StatementImportRowId,
                item.SelectedCategory?.Key ?? string.Empty,
                ParseLabels(item.LabelsText),
                item.SaveAlias,
                item.AliasText));
            return "Review applied as an append-only local transaction correction.";
        });
    }

    [RelayCommand]
    private async Task DismissItemAsync(StatementReviewItemViewModel? item)
    {
        if (item is null || IsLoading || !item.CanDismiss)
            return;
        if (!item.IsDismissConfirmationPending)
        {
            ResetConfirmations(item);
            item.IsDismissConfirmationPending = true;
            StatusText = "Confirm dismiss to remove this row from the queue without changing its transaction.";
            return;
        }

        await RunMutationAsync(async () =>
        {
            await _reviewService.DismissAsync(item.StatementImportRowId);
            return "Review dismissed. The transaction was not changed, and the decision can be undone.";
        });
    }

    [RelayCommand]
    private async Task ApplyBulkAsync()
    {
        if (IsLoading || !CanApplyBulk)
            return;
        if (!IsBulkConfirmationPending)
        {
            ResetConfirmations();
            IsBulkConfirmationPending = true;
            var count = Items.Count(item => item.IsSelected && item.HasSuggestion);
            StatusText = $"Review {count} deterministic local suggestions, then confirm the bulk apply.";
            return;
        }

        var rowIds = Items
            .Where(item => item.IsSelected && item.HasSuggestion)
            .Select(item => item.StatementImportRowId)
            .ToList();
        await RunMutationAsync(async () =>
        {
            await _reviewService.ApplySuggestedBulkAsync(rowIds);
            return $"Applied {rowIds.Count} reviewed suggestions in one local transaction.";
        });
    }

    [RelayCommand]
    private async Task UndoLatestAsync()
    {
        if (IsLoading || !CanUndoLatest)
            return;
        await RunMutationAsync(async () =>
        {
            await _reviewService.UndoLatestAsync();
            return "The latest review decision was undone with correction evidence.";
        });
    }

    [RelayCommand]
    private async Task ToggleAliasAsync(MerchantAliasItemViewModel? item)
    {
        if (item is null || IsLoading)
            return;
        await RunMutationAsync(async () =>
        {
            await _reviewService.SetAliasActiveAsync(item.Id, !item.IsActive);
            return item.IsActive
                ? $"Local alias '{item.AliasText}' disabled. Existing transactions were not changed."
                : $"Local alias '{item.AliasText}' enabled for future statement reviews.";
        });
    }

    partial void OnIsBulkConfirmationPendingChanged(bool value)
        => OnPropertyChanged(nameof(BulkActionLabel));

    private async Task LoadAsync()
    {
        if (!_isActive) return;
        var visit = _navigationVersion;
        var request = ++_loadVersion;
        var search = SearchText;
        var ct = _visitCancellation.Token;
        IsLoading = true;
        var entered = false;
        try
        {
            await _operationGate.WaitAsync(ct);
            entered = true;
            if (!IsCurrentLoad(visit, request)) return;
            IsLoading = true;
            var queue = await _reviewService.GetQueueAsync(search, ct: ct);
            ct.ThrowIfCancellationRequested();
            if (!IsCurrentLoad(visit, request)) return;
            var choicesByType = new Dictionary<TransactionType, IReadOnlyList<TransactionCategoryChoice>>();
            foreach (var type in queue.Items.Select(item => item.TransactionType)
                         .Concat(queue.Aliases.Select(alias => alias.TransactionType))
                         .Concat(queue.RecentDecisions.Select(decision => decision.TransactionType))
                         .Distinct())
            {
                var preservedKeys = queue.Items
                    .Where(item => item.TransactionType == type)
                    .SelectMany(item => new[] { item.CurrentCategory, item.SuggestedCategory })
                    .Where(key => !string.IsNullOrWhiteSpace(key))
                    .Cast<string>()
                    .Concat(queue.Aliases
                        .Where(alias => alias.TransactionType == type)
                        .Select(alias => alias.Category))
                    .Concat(queue.RecentDecisions
                        .Where(decision => decision.TransactionType == type)
                        .SelectMany(decision => new[]
                        {
                            decision.PreviousCategory,
                            decision.SelectedCategory,
                        }));
                choicesByType[type] = await TransactionCategoryChoiceLoader.LoadAsync(
                    _categoryPresentation,
                    type,
                    preservedKeys,
                    ct: ct);
                ct.ThrowIfCancellationRequested();
                if (!IsCurrentLoad(visit, request)) return;
            }
            Items.Clear();
            foreach (var item in queue.Items)
            {
                Items.Add(new StatementReviewItemViewModel(
                    item,
                    choicesByType[item.TransactionType],
                    ApplyItemCommand,
                    DismissItemCommand,
                    UpdateBulkState));
            }

            RecentDecisions.Clear();
            foreach (var decision in queue.RecentDecisions)
            {
                RecentDecisions.Add(new StatementReviewDecisionItemViewModel(
                    decision,
                    choicesByType[decision.TransactionType]));
            }

            Aliases.Clear();
            foreach (var alias in queue.Aliases)
            {
                var categoryDisplayName = choicesByType[alias.TransactionType]
                    .First(choice => choice.Key.Equals(alias.Category, StringComparison.OrdinalIgnoreCase))
                    .Label;
                Aliases.Add(new MerchantAliasItemViewModel(
                    alias,
                    ToggleAliasCommand,
                    categoryDisplayName));
            }

            IsEmpty = Items.Count == 0;
            HasHistory = RecentDecisions.Count > 0;
            HasAliases = Aliases.Count > 0;
            CanUndoLatest = RecentDecisions.Any(item => item.CanUndo);
            QueueSummary = queue.PendingCount switch
            {
                0 => "No imported statement rows need review.",
                1 => "1 imported statement row needs review.",
                _ => $"{queue.PendingCount} imported statement rows need review.",
            };
            ResetConfirmations();
            UpdateBulkState();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (IsCurrentLoad(visit, request)) StatusText = ex.Message;
        }
        finally
        {
            if (entered) _operationGate.Release();
            if (IsCurrentLoad(visit, request)) IsLoading = false;
        }
    }

    private async Task RunMutationAsync(Func<Task<string>> mutation)
    {
        if (!_isActive || IsLoading || !_operationGate.Wait(0)) return;
        var visit = _navigationVersion;
        string? success = null;
        try
        {
            IsLoading = true;
            if (!IsCurrentVisit(visit)) return;
            success = await mutation();
        }
        catch (Exception ex)
        {
            if (IsCurrentVisit(visit))
            {
                StatusText = ex.Message;
                ResetConfirmations();
            }
        }
        finally
        {
            _operationGate.Release();
            if (IsCurrentVisit(visit)) IsLoading = false;
        }
        if (success is not null && IsCurrentVisit(visit))
        {
            await LoadAsync();
            if (IsCurrentVisit(visit)) StatusText = success;
        }
    }

    private void ResetConfirmations(StatementReviewItemViewModel? except = null)
    {
        IsBulkConfirmationPending = false;
        foreach (var item in Items)
        {
            if (!ReferenceEquals(item, except))
            {
                item.IsApplyConfirmationPending = false;
                item.IsDismissConfirmationPending = false;
            }
        }
    }

    private void UpdateBulkState()
    {
        IsBulkConfirmationPending = false;
        CanApplyBulk = Items.Any(item => item.IsSelected && item.HasSuggestion);
    }

    private static IReadOnlyList<string> ParseLabels(string? value)
        => string.IsNullOrWhiteSpace(value)
            ? []
            : value.Split([',', '|'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
}

public sealed partial class StatementReviewItemViewModel : ObservableObject
{
    private readonly Action _selectionChanged;
    private readonly string _currentCategory;
    private readonly IReadOnlyList<string> _currentLabels;

    public Guid StatementImportRowId { get; }
    public string SourceReference { get; }
    public string SourceText { get; }
    public string AccountAndDate { get; }
    public string AmountText { get; }
    public string CurrentChoiceText { get; }
    public string SuggestionText { get; }
    public string MatchReason { get; }
    public bool HasSuggestion { get; }
    public bool IsReviewEligible { get; }
    public bool CanDismiss => IsReviewEligible;
    public string UnavailableReason { get; }
    public bool IsAmbiguous { get; }
    public IReadOnlyList<TransactionCategoryChoice> CategoryChoices { get; }
    public IAsyncRelayCommand<StatementReviewItemViewModel?> ApplyCommand { get; }
    public IAsyncRelayCommand<StatementReviewItemViewModel?> DismissCommand { get; }

    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private TransactionCategoryChoice? _selectedCategory;
    [ObservableProperty] private string _labelsText;
    [ObservableProperty] private bool _saveAlias;
    [ObservableProperty] private string _aliasText;
    [ObservableProperty] private bool _isApplyConfirmationPending;
    [ObservableProperty] private bool _isDismissConfirmationPending;

    public string ApplyActionLabel => IsApplyConfirmationPending ? "Confirm apply" : "Apply review";
    public string DismissActionLabel => IsDismissConfirmationPending ? "Confirm dismiss" : "Dismiss";
    public bool CanApply => IsReviewEligible && SelectedCategory is not null &&
        (!_currentCategory.Equals(SelectedCategory.Key, StringComparison.OrdinalIgnoreCase) ||
         !_currentLabels.SequenceEqual(ParseLabels(LabelsText), StringComparer.OrdinalIgnoreCase));

    public StatementReviewItemViewModel(
        StatementReviewItemDto item,
        IReadOnlyList<TransactionCategoryChoice> categoryChoices,
        IAsyncRelayCommand<StatementReviewItemViewModel?> applyCommand,
        IAsyncRelayCommand<StatementReviewItemViewModel?> dismissCommand,
        Action selectionChanged)
    {
        _selectionChanged = selectionChanged;
        IsReviewEligible = item.IsReviewEligible;
        UnavailableReason = item.IsReviewEligible
            ? string.Empty
            : "Imported evidence is read-only. " + (item.UnavailableReason ?? "The current transaction no longer matches this imported source.");
        StatementImportRowId = item.StatementImportRowId;
        SourceReference = item.SourceReference;
        SourceText = string.IsNullOrWhiteSpace(item.SourceText)
            ? "No statement description"
            : item.SourceText;
        AccountAndDate = (item.IsReviewEligible ? string.Empty : "Imported source: ") +
            $"{item.AccountName} | {item.TransactionDate:dd MMM yyyy} | {item.TransactionType}";
        AmountText = CurrencyFormatter.Format(item.Amount, item.Currency);
        CategoryChoices = categoryChoices;
        var currentCategoryDisplayName = CategoryChoices
            .First(choice => choice.Key.Equals(item.CurrentCategory, StringComparison.OrdinalIgnoreCase))
            .Label;
        var suggestedCategoryDisplayName = item.SuggestedCategory is null
            ? null
            : CategoryChoices.First(choice => choice.Key.Equals(
                item.SuggestedCategory,
                StringComparison.OrdinalIgnoreCase)).Label;
        CurrentChoiceText = item.CurrentLabels.Count == 0
            ? $"Current: {currentCategoryDisplayName}; no labels"
            : $"Current: {currentCategoryDisplayName}; {string.Join(", ", item.CurrentLabels)}";
        SuggestionText = item.HasSuggestion
            ? $"Suggested: {suggestedCategoryDisplayName}; " +
              (item.SuggestedLabels.Count == 0 ? "no labels" : string.Join(", ", item.SuggestedLabels))
            : "No category or label suggestion";
        MatchReason = item.MatchReason;
        HasSuggestion = item.HasSuggestion;
        IsAmbiguous = item.IsAmbiguous;
        _currentCategory = item.CurrentCategory;
        _currentLabels = item.CurrentLabels;
        _selectedCategory = CategoryChoices.First(choice => choice.Key.Equals(
            item.SuggestedCategory ?? item.CurrentCategory,
            StringComparison.OrdinalIgnoreCase));
        _labelsText = string.Join(", ", item.HasSuggestion ? item.SuggestedLabels : item.CurrentLabels);
        _aliasText = item.SuggestedAliasText ?? (item.SourceText?.Length > 120
            ? item.SourceText[..120]
            : item.SourceText ?? string.Empty);
        ApplyCommand = applyCommand;
        DismissCommand = dismissCommand;
    }

    partial void OnIsSelectedChanged(bool value) => _selectionChanged();
    partial void OnIsApplyConfirmationPendingChanged(bool value)
        => OnPropertyChanged(nameof(ApplyActionLabel));
    partial void OnIsDismissConfirmationPendingChanged(bool value)
        => OnPropertyChanged(nameof(DismissActionLabel));
    partial void OnSelectedCategoryChanged(TransactionCategoryChoice? value)
        => OnPropertyChanged(nameof(CanApply));
    partial void OnLabelsTextChanged(string value)
        => OnPropertyChanged(nameof(CanApply));

    private static IReadOnlyList<string> ParseLabels(string? value)
        => string.IsNullOrWhiteSpace(value)
            ? []
            : value.Split([',', '|'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();
}

public sealed class StatementReviewDecisionItemViewModel
{
    public string Title { get; }
    public string Detail { get; }
    public string MatchReason { get; }
    public bool CanUndo { get; }

    public StatementReviewDecisionItemViewModel(
        StatementReviewDecisionDto decision,
        IReadOnlyList<TransactionCategoryChoice>? categoryChoices = null)
    {
        var previousDisplayName = categoryChoices?
            .FirstOrDefault(choice => choice.Key.Equals(
                decision.PreviousCategory,
                StringComparison.OrdinalIgnoreCase))?.Label ??
            CategoryThemeConfig.GetTheme(decision.PreviousCategory).DisplayName;
        var selectedDisplayName = categoryChoices?
            .FirstOrDefault(choice => choice.Key.Equals(
                decision.SelectedCategory,
                StringComparison.OrdinalIgnoreCase))?.Label ??
            CategoryThemeConfig.GetTheme(decision.SelectedCategory).DisplayName;
        Title = $"{decision.Action}: {decision.SourceReference}";
        Detail = decision.Action switch
        {
            StatementReviewAction.Applied =>
                $"{previousDisplayName} to {selectedDisplayName}",
            StatementReviewAction.Undone =>
                $"Restored {selectedDisplayName}",
            _ => "No transaction change",
        };
        MatchReason = decision.MatchReason;
        CanUndo = decision.CanUndo;
    }
}

public sealed class MerchantAliasItemViewModel
{
    public Guid Id { get; }
    public string AliasText { get; }
    public string MappingText { get; }
    public bool IsActive { get; }
    public string ActionLabel => IsActive ? "Disable" : "Enable";
    public IAsyncRelayCommand<MerchantAliasItemViewModel?> ToggleCommand { get; }

    public MerchantAliasItemViewModel(
        MerchantAliasDto alias,
        IAsyncRelayCommand<MerchantAliasItemViewModel?> toggleCommand,
        string? categoryDisplayName = null)
    {
        Id = alias.Id;
        AliasText = alias.AliasText;
        MappingText = $"{alias.TransactionType} | {categoryDisplayName ?? alias.CategoryDisplayName} | " +
                      (alias.Labels.Count == 0 ? "no labels" : string.Join(", ", alias.Labels));
        IsActive = alias.IsActive;
        ToggleCommand = toggleCommand;
    }
}
