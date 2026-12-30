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
using Innvt.Framework.Avalonia.Presentation;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>
/// Transaction list tab — shows recent transactions grouped by date.
/// Supports date range filtering and account selection.
/// </summary>
public partial class TransactionListViewModel : ViewModelBase
{
    private const int DefaultPeriodDays = 30;

    private readonly INavigationService _navigationService;
    private readonly ITransactionService _transactionService;
    private readonly ILocalizationService _localizationService;
    private readonly TimeProvider _timeProvider;
    private TransactionEvidenceFilterPreset? _pendingEvidencePreset;
    private TransactionEvidenceFilterPreset? _activeEvidencePreset;
    private TransactionEvidenceFilterPreset? _publishedBudgetEvidence;
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private CancellationTokenSource _visitCancellation = new();
    private long _navigationVersion;
    private long _loadVersion;
    private long _mutationVersion;
    private bool _isActive = true;

    // Presentation of one actual current query, independent of financial IsLoading.
    private enum QueryPresentation { NotLoaded, Loading, Content, EmptyPeriod, NoMatches, Failed }
    private QueryPresentation _queryPresentation;
    private Exception? _queryFailure;

    public bool IsQueryLoading => _isActive && _queryPresentation == QueryPresentation.Loading;
    public bool HasCurrentQueryResults => _isActive && _queryPresentation == QueryPresentation.Content;
    public bool IsQueryEmpty => _isActive && _queryPresentation == QueryPresentation.EmptyPeriod;
    public bool IsQueryNoMatches => _isActive && _queryPresentation == QueryPresentation.NoMatches;
    public bool HasQueryLoadError => _isActive && _queryPresentation == QueryPresentation.Failed
        && _queryFailure is not null;
    public bool IsBudgetSpendingEvidenceActive => _isActive && _publishedBudgetEvidence is not null;
    public string BudgetEvidenceDisclosureText => IsBudgetSpendingEvidenceActive
        ? _localizationService.GetString(
            "Transaction.BudgetEvidence.Disclosure",
            "Showing counted budget expenses (split allocations shown at category share; reversals, opening balances, corrected, and voided entries excluded).")
        : string.Empty;

    public override string Title => "Transactions";

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isEmpty = true;

    [ObservableProperty]
    private DateOnly _fromDate;

    [ObservableProperty]
    private DateOnly _toDate;

    [ObservableProperty]
    private string _periodLabel = string.Empty;

    [ObservableProperty]
    private string _transactionActionStatus = "";

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private TransactionAccountFilterOption? _selectedAccountFilter;

    [ObservableProperty]
    private TransactionTypeFilterOption? _selectedTypeFilter;

    [ObservableProperty]
    private TransactionCategoryFilterOption? _selectedCategoryFilter;

    [ObservableProperty]
    private string _filterResultLabel = string.Empty;

    [ObservableProperty]
    private bool _hasActiveFilters;

    public ObservableCollection<TransactionGroupViewModel> TransactionGroups { get; } = new();
    public ObservableCollection<TransactionAccountFilterOption> AccountFilters { get; } = new();
    public ObservableCollection<TransactionTypeFilterOption> TypeFilters { get; } = new();
    public ObservableCollection<TransactionCategoryFilterOption> CategoryFilters { get; } = new();

    public TransactionListViewModel(
        INavigationService navigationService,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] ITransactionService transactionService,
        ILocalizationService localizationService,
        TimeProvider timeProvider)
    {
        _navigationService = navigationService;
        _transactionService = transactionService;
        _localizationService = localizationService;
        _timeProvider = timeProvider;

        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        _toDate = today;
        _fromDate = today.AddDays(-DefaultPeriodDays);
        UpdatePeriodLabel();
        InitializeTypeFilters();
        ResetFilterChoices();
    }

    public override async Task OnNavigatedToAsync()
    {
        _isActive = true;
        _navigationVersion++;
        _visitCancellation.Cancel();
        _visitCancellation.Dispose();
        _visitCancellation = new CancellationTokenSource();
        UpdatePeriodLabel();
        await LoadTransactionsAsync(refreshAvailableFilters: true);
    }

    public override Task OnNavigatedFromAsync()
    {
        _isActive = false;
        _queryPresentation = QueryPresentation.NotLoaded;
        _queryFailure = null;
        _pendingEvidencePreset = null;
        _activeEvidencePreset = null;
        _publishedBudgetEvidence = null;
        _navigationVersion++;
        _loadVersion++;
        _mutationVersion++;
        var departingVisit = _navigationVersion;
        var departingRequest = _loadVersion;
        _visitCancellation.Cancel();
        TransactionGroups.Clear();
        AccountFilters.Clear();
        CategoryFilters.Clear();
        SearchText = string.Empty;
        ResetFilterChoices();
        HasActiveFilters = false;
        TransactionActionStatus = string.Empty;
        FilterResultLabel = string.Empty;
        IsEmpty = true;
        IsLoading = false;
        NotifyQueryPresentationChanged(departingVisit, departingRequest);
        return Task.CompletedTask;
    }

    private bool IsCurrentLoad(long visit, long request)
        => _isActive && visit == _navigationVersion && request == _loadVersion;

    private bool IsCurrentMutation(long visit, long request)
        => _isActive && visit == _navigationVersion && request == _mutationVersion;

    public void ConfigureForCategoryEvidence(
        TransactionType transactionType,
        string canonicalCategory,
        string categoryDisplayName,
        DateOnly fromDate,
        DateOnly toDate,
        bool reconcileBudgetSpendingPolicy = true)
    {
        if (!Enum.IsDefined(transactionType))
            throw new ArgumentOutOfRangeException(nameof(transactionType));
        ArgumentException.ThrowIfNullOrWhiteSpace(canonicalCategory);
        ArgumentException.ThrowIfNullOrWhiteSpace(categoryDisplayName);
        if (toDate < fromDate)
            throw new ArgumentException("Evidence end date cannot precede its start date.", nameof(toDate));

        FromDate = fromDate;
        ToDate = toDate;
        SearchText = string.Empty;
        _activeEvidencePreset = null;
        _publishedBudgetEvidence = null;
        _pendingEvidencePreset = new TransactionEvidenceFilterPreset(
            transactionType,
            canonicalCategory.Trim(),
            categoryDisplayName.Trim(),
            reconcileBudgetSpendingPolicy && transactionType == TransactionType.Expense);
        UpdatePeriodLabel();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await LoadTransactionsAsync();
    }

    [RelayCommand]
    private async Task ApplyFiltersAsync()
    {
        if (_activeEvidencePreset is { } preset &&
            (SelectedTypeFilter?.TransactionType != preset.TransactionType ||
             !string.Equals(SelectedCategoryFilter?.Category, preset.CanonicalCategory, StringComparison.OrdinalIgnoreCase)))
        {
            _activeEvidencePreset = null;
        }
        UpdateActiveFilterState();
        await LoadTransactionsAsync();
    }

    [RelayCommand]
    private async Task ClearFiltersAsync()
    {
        SearchText = string.Empty;
        _pendingEvidencePreset = null;
        _activeEvidencePreset = null;
        ResetFilterChoices();
        UpdateActiveFilterState();
        await LoadTransactionsAsync();
    }

    private async Task LoadTransactionsAsync(bool refreshAvailableFilters = false)
    {
        if (!_isActive) return;
        var visit = _navigationVersion;
        var request = ++_loadVersion;
        var ct = _visitCancellation.Token;
        var from = FromDate;
        var to = ToDate;
        var accountId = SelectedAccountFilter?.AccountId;
        var type = SelectedTypeFilter?.TransactionType;
        var category = SelectedCategoryFilter?.Category;
        var search = SearchText;
        var entered = false;
        var outcome = QueryPresentation.NotLoaded;
        var queryHasFilters = HasQueryFilters(accountId, type, category, search);
        var evidencePreset = refreshAvailableFilters ? null : _activeEvidencePreset;
        _queryPresentation = QueryPresentation.Loading;
        _queryFailure = null;
        _publishedBudgetEvidence = null;
        try
        {
            IsLoading = true;
            if (!IsCurrentLoad(visit, request)) return;
            NotifyQueryPresentationChanged(visit, request);
            if (!IsCurrentLoad(visit, request)) return;
            await _loadGate.WaitAsync(ct);
            entered = true;
            if (!IsCurrentLoad(visit, request)) return;
            IsLoading = true;
            if (!IsCurrentLoad(visit, request)) return;
            IReadOnlyList<TransactionDto> transactions;
            if (refreshAvailableFilters)
            {
                var unfiltered = await _transactionService.GetByDateRangeAsync(from, to, ct: ct);
                ct.ThrowIfCancellationRequested();
                if (!IsCurrentLoad(visit, request)) return;
                if (!RefreshAvailableFilters(unfiltered, visit, request)) return;
                if (!ApplyPendingEvidencePreset(visit, request)) return;
                UpdateActiveFilterState();
                if (!IsCurrentLoad(visit, request)) return;
                if (HasActiveFilters)
                {
                    // These are the arguments of the real final read, not later editable drafts.
                    accountId = SelectedAccountFilter?.AccountId;
                    type = SelectedTypeFilter?.TransactionType;
                    category = SelectedCategoryFilter?.Category;
                    search = SearchText;
                    queryHasFilters = HasQueryFilters(accountId, type, category, search);
                    evidencePreset = _activeEvidencePreset;
                    transactions = await _transactionService.GetByDateRangeAsync(
                        from, to, accountId, type, category, search, ct);
                }
                else
                {
                    queryHasFilters = false;
                    transactions = unfiltered;
                }
            }
            else
            {
                transactions = await _transactionService.GetByDateRangeAsync(
                    from, to, accountId, type, category, search, ct);
            }
            ct.ThrowIfCancellationRequested();
            if (!IsCurrentLoad(visit, request)) return;
            var displayRows = ReconcileDisplayTransactions(transactions, evidencePreset);
            var resultCount = displayRows.Count;
            TransactionGroups.Clear();
            if (!IsCurrentLoad(visit, request)) return;

            var grouped = displayRows
                .OrderByDescending(entry => entry.Transaction.TransactionDate)
                .GroupBy(entry => entry.Transaction.TransactionDate);

            var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
            foreach (var group in grouped)
            {
                var groupVm = new TransactionGroupViewModel(group.Key, today);
                foreach (var entry in group)
                {
                    var tx = entry.Transaction;
                    groupVm.Transactions.Add(new TransactionItemViewModel
                    {
                        Id = tx.Id,
                        Category = tx.Category,
                        CategoryDisplayName = tx.CategoryDisplayName,
                        AccountName = tx.AccountName,
                        TransferToAccountName = tx.TransferToAccountName,
                        Note = tx.Note,
                        SplitSummary = FormatSplitSummary(tx),
                        StatementSource = tx.IsStatementImported
                            ? $"Statement reference {tx.StatementReference}"
                            : string.Empty,
                        FormattedAmount = CurrencyFormatter.Format(entry.DisplayAmount, tx.Currency),
                        TransactionType = tx.TransactionType,
                        IsOpeningBalance = tx.IsOpeningBalance,
                        IsContribution = tx.IsContribution,
                        IsSubscriptionRenewal = tx.IsSubscriptionRenewal,
                        IsLoanPayment = tx.IsLoanPayment,
                        IsReversal = tx.IsReversal,
                        IsReplacement = tx.IsReplacement,
                        IsCorrected = tx.IsCorrected,
                        IsVoided = tx.IsVoided,
                        CorrectionReason = tx.CorrectionReason,
                        CorrectionStatusText = GetCorrectionStatusText(tx),
                        Tags = tx.Tags,
                        EditCommand = EditTransactionCommand,
                        VoidCommand = VoidTransactionCommand,
                        VoidActionLabel = _localizationService.GetString("Action.Void", "Void"),
                        ConfirmVoidActionLabel = _localizationService.GetString(
                            "Action.ConfirmVoid",
                            "Confirm void"),
                    });
                    if (!IsCurrentLoad(visit, request)) return;
                }
                TransactionGroups.Add(groupVm);
                if (!IsCurrentLoad(visit, request)) return;
            }

            IsEmpty = resultCount == 0;
            if (!IsCurrentLoad(visit, request)) return;
            FilterResultLabel = resultCount == 1
                ? _localizationService.GetString("Transaction.Filter.OneResult", "1 transaction")
                : string.Format(
                    System.Globalization.CultureInfo.CurrentCulture,
                    _localizationService.GetString(
                        "Transaction.Filter.ManyResults",
                        "{0} transactions"),
                    resultCount);
            if (!IsCurrentLoad(visit, request)) return;
            outcome = resultCount == 0
                ? (queryHasFilters ? QueryPresentation.NoMatches : QueryPresentation.EmptyPeriod)
                : QueryPresentation.Content;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception failure)
        {
            if (IsCurrentLoad(visit, request))
            {
                _queryFailure = failure; // One current raw failure; never copy it to user-visible text.
                outcome = QueryPresentation.Failed;
            }
        }
        finally
        {
            if (entered) _loadGate.Release();
            if (IsCurrentLoad(visit, request))
            {
                try
                {
                    if (IsLoading)
                    {
                        OnPropertyChanging(nameof(IsLoading));
                        if (IsCurrentLoad(visit, request) && IsLoading)
                        {
#pragma warning disable MVVMTK0034 // Clear only this still-current query's busy value after callbacks.
                            _isLoading = false;
#pragma warning restore MVVMTK0034
                            OnPropertyChanged(nameof(IsLoading));
                        }
                    }
                    if (IsCurrentLoad(visit, request))
                    {
                        _queryPresentation = outcome;
                        _publishedBudgetEvidence = outcome is QueryPresentation.Content or QueryPresentation.NoMatches
                            ? evidencePreset
                            : null;
                        NotifyQueryPresentationChanged(visit, request);
                    }
                }
                catch (Exception notificationFailure)
                {
                    if (IsCurrentLoad(visit, request))
                    {
                        var wasFailed = _queryPresentation == QueryPresentation.Failed;
                        _queryFailure ??= notificationFailure;
                        _queryPresentation = QueryPresentation.Failed;
                        _publishedBudgetEvidence = null;
                        if (!wasFailed)
                        {
                            // One explicit failure transition, not a read retry or repeated effect.
                            var notifications = new PresentationCleanup(notificationFailure);
                            notifications.Attempt(() => NotifyQueryPresentationChanged(visit, request));
                            notifications.ThrowIfFailed();
                        }
                    }
                    throw;
                }
            }
        }
    }

    private static bool HasQueryFilters(Guid? accountId, TransactionType? type, string? category, string? search)
        => accountId.HasValue || type.HasValue || !string.IsNullOrWhiteSpace(category)
            || !string.IsNullOrWhiteSpace(search);

    private void NotifyQueryPresentationChanged(long visit, long request)
    {
        var notifications = new PresentationCleanup();
        foreach (var name in new[] { nameof(IsQueryLoading), nameof(HasCurrentQueryResults),
                     nameof(IsQueryEmpty), nameof(IsQueryNoMatches), nameof(HasQueryLoadError),
                     nameof(IsBudgetSpendingEvidenceActive), nameof(BudgetEvidenceDisclosureText) })
        {
            // Also supports a just-departed visit; a reentrant newer visit/request stops old notifications.
            if (visit != _navigationVersion || request != _loadVersion) break;
            notifications.Attempt(() => OnPropertyChanged(name));
        }
        notifications.ThrowIfFailed();
    }

    [RelayCommand]
    private void AddTransaction()
    {
        _navigationService.NavigateTo<AddEditTransactionViewModel>();
    }

    [RelayCommand]
    private void ImportStatement()
    {
        _navigationService.NavigateTo<StatementImportViewModel>();
    }

    [RelayCommand]
    private void ReviewStatements()
    {
        _navigationService.NavigateTo<StatementReviewViewModel>();
    }

    [RelayCommand]
    private void EditTransaction(TransactionItemViewModel item)
    {
        _navigationService.NavigateTo<AddEditTransactionViewModel>(viewModel =>
        {
            viewModel.EditingId = item.Id;
        });
    }

    [RelayCommand]
    private void BackToDashboard()
        => _navigationService.GoBackOrNavigateAndClear<DashboardViewModel>();

    [RelayCommand]
    private async Task VoidTransactionAsync(TransactionItemViewModel item)
    {
        if (!_isActive || IsLoading) return;
        if (!item.IsVoidPending)
        {
            foreach (var transaction in TransactionGroups.SelectMany(group => group.Transactions))
                transaction.IsVoidPending = false;

            item.IsVoidPending = true;
            TransactionActionStatus =
                $"Enter a reason, then confirm. {item.CategoryDisplayName} will remain in history with an exact reversal.";
            return;
        }

        if (string.IsNullOrWhiteSpace(item.VoidReason))
        {
            TransactionActionStatus = "Enter a reason before voiding this transaction.";
            return;
        }

        if (!_loadGate.Wait(0)) return;
        var visit = _navigationVersion;
        var request = ++_mutationVersion;
        var loadVersion = _loadVersion;
        var reason = item.VoidReason;
        var committed = false;
        try
        {
            IsLoading = true;
            if (!IsCurrentMutation(visit, request)) return;
            await _transactionService.VoidAsync(item.Id, reason);
            committed = true;
            if (IsCurrentMutation(visit, request))
                TransactionActionStatus = $"{item.CategoryDisplayName} voided with immutable reversal evidence.";
        }
        catch (Exception exception)
        {
            if (IsCurrentMutation(visit, request))
            {
                item.IsVoidPending = false;
                TransactionActionStatus = exception.Message;
            }
        }
        finally
        {
            _loadGate.Release();
            if (IsCurrentMutation(visit, request) && loadVersion == _loadVersion && IsLoading)
            {
                OnPropertyChanging(nameof(IsLoading));
                if (IsCurrentMutation(visit, request) && loadVersion == _loadVersion && IsLoading)
                {
#pragma warning disable MVVMTK0034 // Clear only this still-owned mutation's busy value after callbacks.
                    _isLoading = false;
#pragma warning restore MVVMTK0034
                    OnPropertyChanged(nameof(IsLoading));
                }
            }
        }
        if (committed && IsCurrentMutation(visit, request) && loadVersion == _loadVersion)
            await LoadTransactionsAsync();
    }

    [RelayCommand]
    private async Task PreviousPeriodAsync()
    {
        FromDate = FromDate.AddDays(-DefaultPeriodDays);
        ToDate = ToDate.AddDays(-DefaultPeriodDays);
        UpdatePeriodLabel();
        ResetFiltersForPeriodChange();
        await LoadTransactionsAsync(refreshAvailableFilters: true);
    }

    [RelayCommand]
    private async Task NextPeriodAsync()
    {
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        var newTo = ToDate.AddDays(DefaultPeriodDays);
        if (newTo > today) newTo = today;
        ToDate = newTo;
        FromDate = ToDate.AddDays(-DefaultPeriodDays);
        UpdatePeriodLabel();
        ResetFiltersForPeriodChange();
        await LoadTransactionsAsync(refreshAvailableFilters: true);
    }

    private void UpdatePeriodLabel()
    {
        PeriodLabel = $"{FromDate:dd MMM} — {ToDate:dd MMM yyyy}";
    }

    private void InitializeTypeFilters()
    {
        TypeFilters.Clear();
        TypeFilters.Add(new(
            null,
            _localizationService.GetString("Transaction.Filter.AllTypes", "All types")));
        foreach (var type in Enum.GetValues<TransactionType>())
            TypeFilters.Add(new(type, type.ToString()));
        SelectedTypeFilter = TypeFilters[0];
    }

    private bool RefreshAvailableFilters(IReadOnlyList<TransactionDto> transactions, long visit, long request)
    {
        AccountFilters.Clear();
        if (!IsCurrentLoad(visit, request)) return false;
        AccountFilters.Add(new(
            null,
            _localizationService.GetString("Transaction.Filter.AllAccounts", "All accounts")));
        if (!IsCurrentLoad(visit, request)) return false;
        foreach (var account in transactions
                     .SelectMany(transaction => new[]
                     {
                         new TransactionAccountFilterOption(transaction.AccountId, transaction.AccountName),
                         transaction.TransferToAccountId.HasValue
                             ? new TransactionAccountFilterOption(
                                 transaction.TransferToAccountId,
                                 transaction.TransferToAccountName ?? transaction.TransferToAccountId.Value.ToString())
                             : null,
                     })
                     .Where(option => option is not null)
                     .Cast<TransactionAccountFilterOption>()
                     .GroupBy(option => option.AccountId)
                     .Select(group => group.First())
                     .OrderBy(option => option.Label, StringComparer.CurrentCultureIgnoreCase))
        {
            AccountFilters.Add(account);
            if (!IsCurrentLoad(visit, request)) return false;
        }

        CategoryFilters.Clear();
        if (!IsCurrentLoad(visit, request)) return false;
        CategoryFilters.Add(new(
            null,
            _localizationService.GetString("Transaction.Filter.AllCategories", "All categories")));
        if (!IsCurrentLoad(visit, request)) return false;
        foreach (var category in transactions
                     .SelectMany(transaction => transaction.IsSplit
                         ? transaction.Splits.Select(split => new TransactionCategoryFilterOption(
                             split.Category,
                             split.CategoryDisplayName))
                         :
                         [
                             new TransactionCategoryFilterOption(
                                 transaction.Category,
                                 transaction.CategoryDisplayName),
                         ])
                     .GroupBy(option => option.Category, StringComparer.OrdinalIgnoreCase)
                     .Select(group => group.First())
                     .OrderBy(option => option.Label, StringComparer.CurrentCultureIgnoreCase))
        {
            CategoryFilters.Add(category);
            if (!IsCurrentLoad(visit, request)) return false;
        }

        SelectedAccountFilter = AccountFilters[0];
        if (!IsCurrentLoad(visit, request)) return false;
        SelectedCategoryFilter = CategoryFilters[0];
        return IsCurrentLoad(visit, request);
    }

    private bool ApplyPendingEvidencePreset(long visit, long request)
    {
        if (_pendingEvidencePreset is not { } preset)
            return IsCurrentLoad(visit, request);

        SelectedAccountFilter = AccountFilters[0];
        if (!IsCurrentLoad(visit, request)) return false;
        SelectedTypeFilter = TypeFilters.Single(option => option.TransactionType == preset.TransactionType);
        if (!IsCurrentLoad(visit, request)) return false;
        var category = CategoryFilters.FirstOrDefault(option =>
            string.Equals(option.Category, preset.CanonicalCategory, StringComparison.OrdinalIgnoreCase));
        if (category is null)
        {
            category = new TransactionCategoryFilterOption(
                preset.CanonicalCategory,
                preset.CategoryDisplayName);
            CategoryFilters.Add(category);
            if (!IsCurrentLoad(visit, request)) return false;
        }

        SelectedCategoryFilter = category;
        if (!IsCurrentLoad(visit, request) || !ReferenceEquals(_pendingEvidencePreset, preset)) return false;
        _pendingEvidencePreset = null;
        _activeEvidencePreset = preset.ReconcileBudgetSpendingPolicy ? preset : null;
        return true;
    }

    private void ResetFilterChoices()
    {
        if (AccountFilters.Count == 0)
        {
            AccountFilters.Add(new(
                null,
                _localizationService.GetString("Transaction.Filter.AllAccounts", "All accounts")));
        }

        if (CategoryFilters.Count == 0)
        {
            CategoryFilters.Add(new(
                null,
                _localizationService.GetString("Transaction.Filter.AllCategories", "All categories")));
        }

        SelectedAccountFilter = AccountFilters[0];
        SelectedTypeFilter = TypeFilters[0];
        SelectedCategoryFilter = CategoryFilters[0];
    }

    private void ResetFiltersForPeriodChange()
    {
        SearchText = string.Empty;
        _pendingEvidencePreset = null;
        _activeEvidencePreset = null;
        ResetFilterChoices();
        HasActiveFilters = false;
    }

    private void UpdateActiveFilterState()
    {
        HasActiveFilters = !string.IsNullOrWhiteSpace(SearchText) ||
            SelectedAccountFilter?.AccountId.HasValue == true ||
            SelectedTypeFilter?.TransactionType.HasValue == true ||
            !string.IsNullOrWhiteSpace(SelectedCategoryFilter?.Category);
    }

    private static string FormatSplitSummary(TransactionDto transaction)
        => string.Join(
            " | ",
            transaction.Splits.Select(split =>
                $"{split.CategoryDisplayName}: {CurrencyFormatter.Format(split.Amount, transaction.Currency)}"));

    private string GetCorrectionStatusText(TransactionDto transaction)
    {
        if (transaction.IsReversal)
            return _localizationService.GetString(
                "Transaction.Correction.Reversal",
                "Reversal evidence");
        if (transaction.IsCorrected)
            return _localizationService.GetString(
                "Transaction.Correction.Corrected",
                "Corrected original");
        if (transaction.IsVoided)
            return _localizationService.GetString(
                "Transaction.Correction.Voided",
                "Voided original");
        if (transaction.IsReplacement)
            return _localizationService.GetString(
                "Transaction.Correction.Replacement",
                "Current correction");
        return string.Empty;
    }

    private static IReadOnlyList<(TransactionDto Transaction, decimal DisplayAmount)> ReconcileDisplayTransactions(
        IReadOnlyList<TransactionDto> transactions,
        TransactionEvidenceFilterPreset? evidencePreset)
    {
        if (evidencePreset is not { ReconcileBudgetSpendingPolicy: true })
            return transactions.Select(tx => (tx, tx.SignedAmount)).ToList();

        var reconciled = new List<(TransactionDto Transaction, decimal DisplayAmount)>();
        foreach (var tx in transactions)
        {
            if (tx.IsOpeningBalance || !tx.IsActiveRecord || tx.TransactionType != TransactionType.Expense)
                continue;

            var categoryAmount = CalculateBudgetCategoryAmount(tx, evidencePreset.CanonicalCategory);
            if (categoryAmount == 0m)
                continue;

            reconciled.Add((tx, categoryAmount));
        }

        return reconciled;
    }

    private static decimal CalculateBudgetCategoryAmount(TransactionDto transaction, string canonicalCategory)
    {
        if (!transaction.IsSplit)
        {
            return string.Equals(transaction.Category, canonicalCategory, StringComparison.OrdinalIgnoreCase)
                ? transaction.Amount
                : 0m;
        }

        return transaction.Splits
            .Where(split => string.Equals(split.Category, canonicalCategory, StringComparison.OrdinalIgnoreCase))
            .Sum(split => split.Amount);
    }

    private sealed record TransactionEvidenceFilterPreset(
        TransactionType TransactionType,
        string CanonicalCategory,
        string CategoryDisplayName,
        bool ReconcileBudgetSpendingPolicy);
}

public sealed record TransactionAccountFilterOption(Guid? AccountId, string Label) : LabeledChoice(Label);

public sealed record TransactionTypeFilterOption(TransactionType? TransactionType, string Label) : LabeledChoice(Label);

public sealed record TransactionCategoryFilterOption(string? Category, string Label) : LabeledChoice(Label);
