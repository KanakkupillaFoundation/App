using Microsoft.Extensions.DependencyInjection;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>
/// Shows canonical category budgets with literal current-period pacing and prior-period evidence.
/// </summary>
public partial class BudgetListViewModel : ViewModelBase
{
    private readonly INavigationService _navigationService;
    private readonly IBudgetService _budgetService;
    private readonly ILocalizationService? _localizationService;
    private readonly LiveExchangeRateVisitBinding _rateVisit;
    private readonly PresentationVisit _visit = new();
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private long _loadVersion;
    private long _textRevision;
    private bool _languageAttached;
    private readonly Dictionary<BudgetCardViewModel, BudgetStatusDto> _cardSources = new();
    private readonly Dictionary<BudgetCardViewModel, IReadOnlyList<BudgetRevisionDto>> _historySources = new();
    private (string Key, string Fallback, object?[] Values)? _actionText;

    public override string Title => Localize("Budget.Title", "Budgets");

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isEmpty = true;

    [ObservableProperty]
    private string _budgetActionStatus = string.Empty;

    [ObservableProperty]
    private string _exchangeRateProvenanceText = string.Empty;

    public ObservableCollection<BudgetCardViewModel> Budgets { get; } = new();

    public BudgetListViewModel(
        INavigationService navigationService,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IBudgetService budgetService,
        ILocalizationService? localizationService = null,
        ILiveExchangeRateSession? liveRates = null)
    {
        _navigationService = navigationService;
        _budgetService = budgetService;
        _localizationService = localizationService;
        _rateVisit = new LiveExchangeRateVisitBinding(liveRates, LoadBudgetsAsync);
    }

    public override Task OnNavigatedToAsync()
    {
        _visit.Enter();
        AttachLanguage();
        _rateVisit.Attach();
        return LoadBudgetsAsync();
    }

    public override Task OnNavigatedFromAsync()
    {
        _visit.Leave();
        _textRevision++;
        DetachLanguage();
        _cardSources.Clear();
        _historySources.Clear();
        _actionText = null;
        _rateVisit.Dispose();
        _loadVersion++;
        foreach (var budget in Budgets)
        {
            budget.IsArchivePending = budget.IsHistoryVisible = budget.IsHistoryLoading = false;
            budget.HistoryItems.Clear();
        }
        Budgets.Clear();
        BudgetActionStatus = string.Empty;
        ExchangeRateProvenanceText = string.Empty;
        IsEmpty = true;
        IsLoading = false;
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadBudgetsAsync();

    private async Task LoadBudgetsAsync()
    {
        var visit = _visit.Capture();
        if (!_visit.IsCurrent(visit)) return;
        var request = ++_loadVersion;
        IsLoading = true;
        var entered = false;
        try
        {
            await _loadGate.WaitAsync(visit.Token);
            entered = true;
            if (!_visit.IsCurrent(visit) || request != _loadVersion) return;
            var budgets = await _budgetService.GetAllStatusAsync(visit.Token);
            if (!_visit.IsCurrent(visit) || request != _loadVersion) return;

            bool IsCurrent() => _visit.IsCurrent(visit) && request == _loadVersion;
            var existingCards = Budgets.ToDictionary(card => card.Id);
            var existingHistory = new Dictionary<BudgetCardViewModel, IReadOnlyList<BudgetRevisionDto>>(_historySources);
            Budgets.Clear();
            if (!IsCurrent()) return;
            _cardSources.Clear();
            _historySources.Clear();
            ExchangeRateProvenanceText = ExchangeRatePresentation.Describe(budgets.FirstOrDefault()?.ExchangeRateProvenance);
            if (!IsCurrent()) return;
            foreach (var budget in budgets)
            {
                // Formatting observes the current admitted language at actual load completion.
                var source = CopySource(budget);
                var card = CreateCard(source);
                if (!IsCurrent()) return;
                if (existingCards.TryGetValue(card.Id, out var existing))
                {
                    card.IsHistoryVisible = existing.IsHistoryVisible;
                    card.IsArchivePending = existing.IsArchivePending;
                    if (existingHistory.TryGetValue(existing, out var history))
                    {
                        _historySources[card] = history;
                        foreach (var item in history.OrderByDescending(item => item.Sequence))
                            card.HistoryItems.Add(FormatHistoryEntry(item));
                    }
                    else foreach (var item in existing.HistoryItems) card.HistoryItems.Add(item);
                }
                _cardSources[card] = source;
                Budgets.Add(card);
                if (!IsCurrent()) return;
            }

            IsEmpty = Budgets.Count == 0;
        }
        catch (OperationCanceledException) when (visit.Token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (_visit.IsCurrent(visit) && request == _loadVersion) { _actionText = null; BudgetActionStatus = ex.Message; }
        }
        finally
        {
            if (entered) _loadGate.Release();
            if (_visit.IsCurrent(visit) && request == _loadVersion) IsLoading = false;
        }
    }

    private BudgetCardViewModel CreateCard(BudgetStatusDto budget)
    {
        var pacing = budget.Pacing;
        var previous = pacing?.PreviousPeriod;
        var missingRates = (budget.MissingExchangeRates ?? [])
            .Concat(previous?.MissingExchangeRates ?? [])
            .Distinct()
            .OrderBy(currency => currency)
            .ToList();

        return new BudgetCardViewModel
        {
            Id = budget.Id,
            Category = budget.Category,
            CategoryDisplayName = budget.CategoryDisplayName,
            LimitAmount = budget.LimitAmount,
            FormattedLimit = CurrencyFormatter.Format(budget.LimitAmount, budget.Currency),
            FormattedSpent = FormatAmountOrMissingRate(
                budget.SpentAmount,
                budget.Currency,
                budget.IsCurrencyComplete),
            FormattedRemaining = FormatAmountOrMissingRate(
                budget.RemainingAmount,
                budget.Currency,
                budget.IsCurrencyComplete),
            UsagePercentage = budget.UsagePercentage,
            UsageLabel = budget.IsCurrencyComplete
                ? Format("Budget.Usage", "{0:P0} of limit used", budget.UsagePercentage)
                : FormatMissingRates(budget.MissingExchangeRates ?? []),
            IsCurrencyComplete = budget.IsCurrencyComplete,
            MissingExchangeRates = missingRates,
            LifecycleState = budget.LifecycleState,
            AlertState = budget.AlertState,
            StateLabel = GetStateLabel(budget),
            ThresholdExplanation = GetThresholdExplanation(budget),
            Frequency = budget.Frequency,
            FrequencyLabel = GetFrequencyLabel(budget.Frequency),
            Currency = budget.Currency,
            ConfiguredStartDate = budget.ConfiguredStartDate ?? budget.PeriodStart,
            ConfiguredEndDate = budget.ConfiguredEndDate,
            CurrentPeriodStart = budget.PeriodStart,
            CurrentPeriodEnd = budget.PeriodEnd,
            PeriodLabel = FormatDateRange(budget.PeriodStart, budget.PeriodEnd),
            ElapsedPercentage = pacing?.ElapsedPercentage ?? 0d,
            PeriodProgressLabel = pacing is null
                ? string.Empty
                : Format(
                    "Budget.Pacing.Elapsed",
                    "{0} of {1} days elapsed ({2:P0})",
                    pacing.ElapsedDays,
                    pacing.TotalDays,
                    pacing.ElapsedPercentage),
            CalculationMethodVersion = budget.CalculationMethodVersion,
            PacingMethodVersion = pacing?.CalculationMethodVersion ?? string.Empty,
            MethodLabel = Format(
                "Budget.Method",
                "Methods: {0} and {1}. No rollover.",
                budget.CalculationMethodVersion,
                pacing?.CalculationMethodVersion ?? BudgetCalculationService.PacingMethodVersion),
            RevisionCount = budget.RevisionCount,
            HasPreviousPeriod = previous is not null,
            PreviousPeriodStart = previous?.PeriodStart,
            PreviousPeriodEnd = previous?.PeriodEnd,
            PreviousPeriodLabel = previous is null
                ? string.Empty
                : FormatDateRange(previous.PeriodStart, previous.PeriodEnd),
            FormattedPreviousSpent = previous is null
                ? string.Empty
                : FormatAmountOrMissingRate(
                    previous.SpentAmount,
                    budget.Currency,
                    previous.IsCurrencyComplete),
            PreviousComparisonLabel = GetComparisonLabel(budget, previous),
            HistoryLoadingLabel = Localize("Budget.History.Loading", "Loading"),
            HistoryShowLabel = Localize("Budget.History.Show", "History ({0})"),
            HistoryHideLabel = Localize("Budget.History.Hide", "Hide history"),
            ArchiveActionLabel = Localize("Action.Archive", "Archive"),
            ArchiveConfirmLabel = Localize("Budget.Archive.Confirm", "Confirm archive"),
            EditCommand = EditBudgetCommand,
            ArchiveCommand = ArchiveBudgetCommand,
            HistoryCommand = ShowHistoryCommand,
            RateCommand = OpenManualRatesCommand,
            CurrentEvidenceCommand = OpenCurrentEvidenceCommand,
            PreviousEvidenceCommand = OpenPreviousEvidenceCommand,
        };
    }

    [RelayCommand]
    private void AddBudget() => _navigationService.NavigateTo<AddEditBudgetViewModel>();

    [RelayCommand]
    private void EditBudget(BudgetCardViewModel budget)
    {
        _navigationService.NavigateTo<AddEditBudgetViewModel>(viewModel =>
            viewModel.ConfigureForEdit(
                budget.Id,
                budget.Category,
                budget.LimitAmount,
                budget.Currency,
                budget.Frequency,
                budget.ConfiguredStartDate,
                budget.ConfiguredEndDate));
    }

    [RelayCommand]
    private async Task ArchiveBudgetAsync(BudgetCardViewModel budget)
    {
        var visit = _visit.Capture();
        if (!_visit.IsCurrent(visit) || !Budgets.Contains(budget)) return;
        if (!budget.IsArchivePending)
        {
            foreach (var item in Budgets)
                item.IsArchivePending = false;

            budget.IsArchivePending = true;
            SetActionStatus(
                "Budget.Archive.ConfirmStatus",
                "Confirm archiving the {0} budget.",
                budget.CategoryDisplayName);
            return;
        }

        if (!_loadGate.Wait(0)) return;
        try { await _budgetService.ArchiveAsync(budget.Id); }
        catch (Exception ex)
        {
            if (_visit.IsCurrent(visit)) { _actionText = null; BudgetActionStatus = ex.Message; }
            return;
        }
        finally { _loadGate.Release(); }
        if (!_visit.IsCurrent(visit) || !Budgets.Contains(budget)) return;
        SetActionStatus(
            "Budget.Archive.CompleteStatus",
            "{0} budget archived. Its history is preserved.",
            budget.CategoryDisplayName);
        await LoadBudgetsAsync();
    }

    [RelayCommand]
    private async Task ShowHistoryAsync(BudgetCardViewModel budget)
    {
        var visit = _visit.Capture();
        var request = _loadVersion;
        if (!_visit.IsCurrent(visit) || !Budgets.Contains(budget) || budget.IsHistoryLoading) return;
        if (budget.IsHistoryVisible)
        {
            budget.IsHistoryVisible = false;
            return;
        }

        budget.IsHistoryLoading = true;
        try
        {
            var revisions = await _budgetService.GetHistoryAsync(budget.Id, visit.Token);
            if (!_visit.IsCurrent(visit) || request != _loadVersion || !Budgets.Contains(budget)) return;
            _historySources[budget] = revisions.ToArray();
            RefreshHistory(budget, () => _visit.IsCurrent(visit) && request == _loadVersion
                && Budgets.Contains(budget), _textRevision);
            if (!_visit.IsCurrent(visit) || request != _loadVersion || !Budgets.Contains(budget)) return;

            budget.IsHistoryVisible = true;
        }
        catch (OperationCanceledException) when (visit.Token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (_visit.IsCurrent(visit) && request == _loadVersion && Budgets.Contains(budget))
            { _actionText = null; BudgetActionStatus = ex.Message; }
        }
        finally
        {
            if (_visit.IsCurrent(visit) && Budgets.Contains(budget))
                budget.IsHistoryLoading = false;
        }
    }

    [RelayCommand]
    private void OpenManualRates(BudgetCardViewModel budget)
    {
        if (budget.MissingExchangeRates.Count == 0)
            return;

        _navigationService.NavigateTo<BalanceSheetViewModel>(viewModel =>
            viewModel.ExchangeRateEditor.SelectFirstMissing(budget.MissingExchangeRates));
    }

    [RelayCommand]
    private void OpenCurrentEvidence(BudgetCardViewModel budget)
        => OpenEvidence(budget, budget.CurrentPeriodStart, budget.CurrentPeriodEnd);

    [RelayCommand]
    private void OpenPreviousEvidence(BudgetCardViewModel budget)
    {
        if (budget.PreviousPeriodStart is { } start && budget.PreviousPeriodEnd is { } end)
            OpenEvidence(budget, start, end);
    }

    private void OpenEvidence(BudgetCardViewModel budget, DateOnly start, DateOnly end)
    {
        _navigationService.NavigateTo<TransactionListViewModel>(viewModel =>
            viewModel.ConfigureForCategoryEvidence(
                TransactionType.Expense,
                budget.Category,
                budget.CategoryDisplayName,
                start,
                end));
    }

    private string FormatAmountOrMissingRate(decimal amount, Currency currency, bool isComplete)
        => isComplete
            ? CurrencyFormatter.Format(amount, currency)
            : Localize("Budget.ManualRateNeeded", "Manual rate needed");

    private string FormatMissingRates(IReadOnlyList<Currency> missingRates)
        => Format(
            "Budget.ManualRate.Add",
            "Add manual rate: {0}",
            string.Join(", ", missingRates));

    private static BudgetStatusDto CopySource(BudgetStatusDto budget)
        => budget with
        {
            MissingExchangeRates = budget.MissingExchangeRates?.ToArray(),
            Pacing = budget.Pacing is { } pacing ? pacing with
            {
                PreviousPeriod = pacing.PreviousPeriod is { } previous ? previous with
                { MissingExchangeRates = previous.MissingExchangeRates.ToArray() } : null,
            } : null,
        };

    private string FormatHistoryEntry(BudgetRevisionDto revision)
    {
        var end = revision.EndDate.HasValue
            ? Format("Budget.History.EndDate", " to {0}", FormatDate(revision.EndDate.Value)) : string.Empty;
        return Format("Budget.History.Entry", "#{0} {1}: {2} {3}, from {4}{5}", revision.Sequence,
            GetRevisionKindLabel(revision.RevisionKind), CurrencyFormatter.Format(revision.LimitAmount, revision.Currency),
            GetFrequencyLabel(revision.Frequency), FormatDate(revision.StartDate), end);
    }

    private void RefreshHistory(BudgetCardViewModel card, Func<bool> ownsVisit, long revision)
    {
        bool IsCurrent() => ownsVisit() && revision == _textRevision;
        if (!_historySources.TryGetValue(card, out var source) || !IsCurrent()) return;
        var text = source.OrderByDescending(item => item.Sequence).Select(FormatHistoryEntry).ToArray();
        if (!IsCurrent()) return;
        card.HistoryItems.Clear();
        foreach (var item in text)
        {
            if (!IsCurrent()) return;
            card.HistoryItems.Add(item);
        }
    }

    private void AttachLanguage()
    {
        if (_languageAttached || _localizationService is null) return;
        _localizationService.LanguageChanged += OnLanguageChanged;
        _languageAttached = true;
    }

    private void DetachLanguage()
    {
        if (!_languageAttached || _localizationService is null) return;
        _languageAttached = false;
        _localizationService.LanguageChanged -= OnLanguageChanged;
    }

    private void OnLanguageChanged(AppLanguage _)
    {
        var visit = _visit.Capture();
        var revision = ++_textRevision;
        var load = _loadVersion;
        bool IsCurrent() => _visit.IsCurrent(visit) && revision == _textRevision && load == _loadVersion;
        if (!IsCurrent()) return;
        OnPropertyChanged(nameof(Title));
        if (!IsCurrent()) return;
        foreach (var card in Budgets.ToArray())
        {
            if (!IsCurrent() || !Budgets.Contains(card)) return;
            if (!_cardSources.TryGetValue(card, out var source)) continue;
            var projected = CreateCard(source);
            if (!IsCurrent()) return;
            card.ApplyLocalizedText(projected, () => IsCurrent() && Budgets.Contains(card));
            if (!IsCurrent()) return;
            RefreshHistory(card, () => IsCurrent() && Budgets.Contains(card), revision);
        }
        if (IsCurrent() && _actionText is { } action)
            BudgetActionStatus = Format(action.Key, action.Fallback, action.Values);
    }

    private void SetActionStatus(string key, string fallback, params object?[] values)
    {
        _actionText = (key, fallback, values);
        BudgetActionStatus = Format(key, fallback, values);
    }

    private string GetStateLabel(BudgetStatusDto budget)
        => budget.AlertState switch
        {
            BudgetAlertState.CurrencyIncomplete => Localize(
                "Budget.State.CurrencyIncomplete",
                "Manual exchange rate needed"),
            BudgetAlertState.OverBudget => Localize("Budget.State.Over", "Over budget"),
            BudgetAlertState.NearLimit => Localize("Budget.State.Near", "Near limit"),
            _ when budget.LifecycleState == BudgetLifecycleState.Upcoming =>
                Localize("Budget.State.Upcoming", "Upcoming"),
            _ when budget.LifecycleState == BudgetLifecycleState.Ended =>
                Localize("Budget.State.Ended", "Ended"),
            _ => Localize("Budget.State.OnTrack", "Within threshold"),
        };

    private string GetThresholdExplanation(BudgetStatusDto budget)
        => budget.AlertState switch
        {
            BudgetAlertState.CurrencyIncomplete => Localize(
                "Budget.Threshold.CurrencyIncomplete",
                "Thresholds are unavailable until every required manual rate is added."),
            _ when budget.LifecycleState == BudgetLifecycleState.Upcoming => Localize(
                "Budget.Threshold.Upcoming",
                "Threshold alerts begin when this budget period starts."),
            _ when budget.LifecycleState == BudgetLifecycleState.Ended => Localize(
                "Budget.Threshold.Ended",
                "Threshold alerts apply only while a budget period is current."),
            BudgetAlertState.OverBudget => Localize(
                "Budget.Threshold.Over",
                "Over budget means spending is above 100% of the limit."),
            BudgetAlertState.NearLimit => Localize(
                "Budget.Threshold.Near",
                "Near limit means spending is from 80% through 100% of the limit."),
            _ => Localize(
                "Budget.Threshold.Normal",
                "Near limit begins at 80%; over budget begins above 100%."),
        };

    private string GetComparisonLabel(
        BudgetStatusDto budget,
        BudgetPeriodComparisonDto? comparison)
    {
        if (comparison is null)
            return string.Empty;
        if (comparison.DifferenceFromCurrentAmount is not { } difference)
        {
            return Localize(
                "Budget.Comparison.Incomplete",
                "Add the missing manual rates to compare periods.");
        }

        if (difference == 0m)
            return Localize("Budget.Comparison.Same", "Same spending as the previous period");

        var formatted = CurrencyFormatter.Format(decimal.Abs(difference), budget.Currency);
        return difference > 0m
            ? Format("Budget.Comparison.More", "{0} more than the previous period", formatted)
            : Format("Budget.Comparison.Less", "{0} less than the previous period", formatted);
    }

    private string GetFrequencyLabel(Frequency frequency)
        => Localize($"Budget.Frequency.{frequency}", frequency.ToString());

    private string GetRevisionKindLabel(BudgetRevisionKind revisionKind)
        => Localize($"Budget.History.Kind.{revisionKind}", revisionKind.ToString());

    private string FormatDateRange(DateOnly start, DateOnly end)
        => Format(
            "Budget.Period.Range",
            "{0} - {1}",
            start.ToString("dd MMM", CultureInfo.CurrentCulture),
            FormatDate(end));

    private static string FormatDate(DateOnly date)
        => date.ToString("dd MMM yyyy", CultureInfo.CurrentCulture);

    private string Format(string key, string englishFallback, params object?[] values)
        => string.Format(CultureInfo.CurrentCulture, Localize(key, englishFallback), values);

    private string Localize(string key, string englishFallback)
        => _localizationService?.GetString(key, englishFallback) ?? englishFallback;
}

public sealed partial class BudgetCardViewModel : ObservableObject
{
    public Guid Id { get; init; }
    public string Category { get; init; } = string.Empty;
    public string CategoryDisplayName { get; init; } = string.Empty;
    public decimal LimitAmount { get; init; }
    public string FormattedLimit { get; init; } = string.Empty;
    [ObservableProperty]
    private string _formattedSpent = string.Empty;
    [ObservableProperty]
    private string _formattedRemaining = string.Empty;
    public double UsagePercentage { get; init; }
    public double ProgressValue => Math.Clamp(UsagePercentage, 0d, 1d);
    [ObservableProperty]
    private string _usageLabel = string.Empty;
    public bool IsCurrencyComplete { get; init; }
    public IReadOnlyList<Currency> MissingExchangeRates { get; init; } = [];
    public bool IsRateActionVisible => MissingExchangeRates.Count > 0;
    public BudgetLifecycleState LifecycleState { get; init; }
    public BudgetAlertState AlertState { get; init; }
    [ObservableProperty]
    private string _stateLabel = string.Empty;
    [ObservableProperty]
    private string _thresholdExplanation = string.Empty;
    public Frequency Frequency { get; init; }
    [ObservableProperty]
    private string _frequencyLabel = string.Empty;
    public Currency Currency { get; init; }
    public DateOnly ConfiguredStartDate { get; init; }
    public DateOnly? ConfiguredEndDate { get; init; }
    public DateOnly CurrentPeriodStart { get; init; }
    public DateOnly CurrentPeriodEnd { get; init; }
    [ObservableProperty]
    private string _periodLabel = string.Empty;
    public double ElapsedPercentage { get; init; }
    public double ElapsedProgressValue => Math.Clamp(ElapsedPercentage, 0d, 1d);
    [ObservableProperty]
    private string _periodProgressLabel = string.Empty;
    public string CalculationMethodVersion { get; init; } = string.Empty;
    public string PacingMethodVersion { get; init; } = string.Empty;
    [ObservableProperty]
    private string _methodLabel = string.Empty;
    public int RevisionCount { get; init; }
    public bool HasPreviousPeriod { get; init; }
    public DateOnly? PreviousPeriodStart { get; init; }
    public DateOnly? PreviousPeriodEnd { get; init; }
    [ObservableProperty]
    private string _previousPeriodLabel = string.Empty;
    [ObservableProperty]
    private string _formattedPreviousSpent = string.Empty;
    [ObservableProperty]
    private string _previousComparisonLabel = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HistoryLabel))]
    private string _historyLoadingLabel = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HistoryLabel))]
    private string _historyShowLabel = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HistoryLabel))]
    private string _historyHideLabel = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ArchiveLabel))]
    private string _archiveActionLabel = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ArchiveLabel))]
    private string _archiveConfirmLabel = string.Empty;
    public string HistoryLabel => IsHistoryLoading
        ? HistoryLoadingLabel
        : IsHistoryVisible
            ? HistoryHideLabel
            : string.Format(CultureInfo.CurrentCulture, HistoryShowLabel, RevisionCount);
    public ObservableCollection<string> HistoryItems { get; } = new();
    public IRelayCommand<BudgetCardViewModel> EditCommand { get; init; } = null!;
    public IAsyncRelayCommand<BudgetCardViewModel> ArchiveCommand { get; init; } = null!;
    public IAsyncRelayCommand<BudgetCardViewModel> HistoryCommand { get; init; } = null!;
    public IRelayCommand<BudgetCardViewModel> RateCommand { get; init; } = null!;
    public IRelayCommand<BudgetCardViewModel> CurrentEvidenceCommand { get; init; } = null!;
    public IRelayCommand<BudgetCardViewModel> PreviousEvidenceCommand { get; init; } = null!;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ArchiveLabel))]
    private bool _isArchivePending;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HistoryLabel))]
    private bool _isHistoryVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HistoryLabel))]
    private bool _isHistoryLoading;

    // Display-only reprojection; numeric evidence, identity, commands and visibility are untouched.
    internal void ApplyLocalizedText(BudgetCardViewModel source, Func<bool> isCurrent)
    {
        if (!isCurrent()) return;
        FormattedSpent = source.FormattedSpent;
        if (!isCurrent()) return;
        FormattedRemaining = source.FormattedRemaining;
        if (!isCurrent()) return;
        UsageLabel = source.UsageLabel;
        if (!isCurrent()) return;
        StateLabel = source.StateLabel;
        if (!isCurrent()) return;
        ThresholdExplanation = source.ThresholdExplanation;
        if (!isCurrent()) return;
        FrequencyLabel = source.FrequencyLabel;
        if (!isCurrent()) return;
        PeriodLabel = source.PeriodLabel;
        if (!isCurrent()) return;
        PeriodProgressLabel = source.PeriodProgressLabel;
        if (!isCurrent()) return;
        MethodLabel = source.MethodLabel;
        if (!isCurrent()) return;
        PreviousPeriodLabel = source.PreviousPeriodLabel;
        if (!isCurrent()) return;
        FormattedPreviousSpent = source.FormattedPreviousSpent;
        if (!isCurrent()) return;
        PreviousComparisonLabel = source.PreviousComparisonLabel;
        if (!isCurrent()) return;
        HistoryLoadingLabel = source.HistoryLoadingLabel;
        if (!isCurrent()) return;
        HistoryShowLabel = source.HistoryShowLabel;
        if (!isCurrent()) return;
        HistoryHideLabel = source.HistoryHideLabel;
        if (!isCurrent()) return;
        ArchiveActionLabel = source.ArchiveActionLabel;
        if (!isCurrent()) return;
        ArchiveConfirmLabel = source.ArchiveConfirmLabel;
    }

    public string ArchiveLabel => IsArchivePending ? ArchiveConfirmLabel : ArchiveActionLabel;
}
