using Microsoft.Extensions.DependencyInjection;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.UI.ViewModels;

public sealed partial class CashFlowAutomationViewModel : ViewModelBase
{
    private readonly ICashFlowAutomationService _automation;
    private readonly IAccountService _accounts;
    private readonly TimeProvider _timeProvider;
    private readonly ICategoryPresentationService? _categoryPresentation;
    private long _categoryRequestVersion;
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private CancellationTokenSource _visitCancellation = new();
    private long _navigationVersion;
    private long _loadVersion;
    private bool _isActive = true;

    public override string Title => "Cash Flow Automation";

    public IReadOnlyList<SelectionChoice<TransactionType>> TransactionTypeChoices { get; } =
    [
        new(TransactionType.Expense, "Expense"),
        new(TransactionType.Income, "Income"),
    ];

    public IReadOnlyList<SelectionChoice<Frequency>> FrequencyChoices { get; } =
    [
        new(Frequency.Weekly, "Weekly"),
        new(Frequency.Monthly, "Monthly"),
        new(Frequency.Quarterly, "Quarterly"),
        new(Frequency.HalfYearly, "Half-yearly"),
        new(Frequency.Yearly, "Yearly"),
    ];

    public ObservableCollection<CashFlowAccountChoice> AccountChoices { get; } = new();
    public ObservableCollection<CashFlowRuleItemViewModel> Rules { get; } = new();
    public ObservableCollection<CashFlowSuggestionItemViewModel> Suggestions { get; } = new();
    public ObservableCollection<CashFlowAuditItemViewModel> AuditHistory { get; } = new();
    public ObservableCollection<TransactionCategoryChoice> CategoryChoices { get; } = new();

    [ObservableProperty] private CashFlowAccountChoice? _selectedAccount;
    [ObservableProperty] private string _amountText = "0";
    [ObservableProperty] private TransactionCategoryChoice? _selectedCategory;
    [ObservableProperty] private string _noteText = string.Empty;
    [ObservableProperty] private SelectionChoice<TransactionType>? _selectedTransactionType;
    [ObservableProperty] private SelectionChoice<Frequency>? _selectedFrequency;
    [ObservableProperty] private DateTimeOffset _startDate;
    [ObservableProperty] private string _dayOfMonthText = "1";
    [ObservableProperty] private bool _hasEndDate;
    [ObservableProperty] private DateTimeOffset _endDate;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _statusText = "Ready.";
    [ObservableProperty] private string _timeReclaimedText = "0 min";
    [ObservableProperty] private string _timeFormulaText = "0 handled event(s) x 8 estimated minutes";
    [ObservableProperty]
    private string _timeChangeText =
        "Confirming a due suggestion adds one handled event; undoing it removes that event.";
    [ObservableProperty] private bool _hasRules;
    [ObservableProperty] private bool _hasSuggestions;
    [ObservableProperty] private bool _hasAuditHistory;

    public bool IsDayOfMonthVisible => SelectedFrequency?.Value is not Frequency.Weekly;

    public CashFlowAutomationViewModel(
        [FromKeyedServices(LocalDataServiceKeys.Ui)] ICashFlowAutomationService automation,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IAccountService accounts,
        TimeProvider timeProvider,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] ICategoryPresentationService? categoryPresentation = null)
    {
        _automation = automation;
        _accounts = accounts;
        _timeProvider = timeProvider;
        _categoryPresentation = categoryPresentation;
        var today = _timeProvider.GetLocalNow().Date;
        StartDate = new DateTimeOffset(today, _timeProvider.GetLocalNow().Offset);
        EndDate = StartDate.AddYears(1);
        SelectedTransactionType = TransactionTypeChoices[0];
        SelectedFrequency = FrequencyChoices[1];
        ReplaceCategoryChoices(TransactionCategoryChoiceLoader.CreateDefaults(TransactionType.Expense));
        SelectedCategory = CategoryChoices.FirstOrDefault(choice => choice.Key == "utilities")
            ?? CategoryChoices.FirstOrDefault();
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
        _categoryRequestVersion++;
        _visitCancellation.Cancel();
        AccountChoices.Clear();
        SelectedAccount = null;
        Rules.Clear();
        Suggestions.Clear();
        AuditHistory.Clear();
        HasRules = HasSuggestions = HasAuditHistory = false;
        AmountText = "0";
        NoteText = StatusText = string.Empty;
        ReplaceCategoryChoices(TransactionCategoryChoiceLoader.CreateDefaults(
            SelectedTransactionType?.Value ?? TransactionType.Expense));
        SelectedCategory = CategoryChoices.FirstOrDefault();
        TimeReclaimedText = "0 min";
        TimeFormulaText = "0 handled event(s) x 8 estimated minutes";
        TimeChangeText = "Confirming a due suggestion adds one handled event; undoing it removes that event.";
        IsLoading = false;
        return Task.CompletedTask;
    }

    private bool IsCurrentVisit(long visit) => _isActive && visit == _navigationVersion;
    private bool IsCurrentLoad(long visit, long request)
        => IsCurrentVisit(visit) && request == _loadVersion;

    partial void OnSelectedFrequencyChanged(SelectionChoice<Frequency>? value)
        => OnPropertyChanged(nameof(IsDayOfMonthVisible));

    partial void OnSelectedTransactionTypeChanged(SelectionChoice<TransactionType>? value)
    {
        var type = value?.Value ?? TransactionType.Expense;
        ReplaceCategoryChoices(TransactionCategoryChoiceLoader.CreateDefaults(type));
        SelectedCategory = CategoryChoices.FirstOrDefault();
        _ = RefreshCategoryChoicesAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    [RelayCommand]
    private async Task AddRuleAsync()
    {
        if (!_isActive || IsLoading) return;
        if (SelectedAccount is null)
        {
            StatusText = "Choose an active account.";
            return;
        }
        if (!TryParsePositiveAmount(AmountText, out var amount))
        {
            StatusText = "Enter an amount greater than zero.";
            return;
        }
        if (SelectedTransactionType is null || SelectedFrequency is null)
        {
            StatusText = "Choose an action and recurrence.";
            return;
        }
        if (SelectedCategory is null)
        {
            StatusText = "Choose a category.";
            return;
        }

        int? dayOfMonth = null;
        if (SelectedFrequency.Value is not Frequency.Weekly)
        {
            if (!int.TryParse(
                    DayOfMonthText,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var parsedDay)
                || parsedDay is < 1 or > 28)
            {
                StatusText = "Enter a day from 1 to 28.";
                return;
            }
            dayOfMonth = parsedDay;
        }

        var startDate = DateOnly.FromDateTime(StartDate.DateTime);
        DateOnly? endDate = HasEndDate ? DateOnly.FromDateTime(EndDate.DateTime) : null;
        if (endDate.HasValue && endDate.Value < startDate)
        {
            StatusText = "End date cannot be before start date.";
            return;
        }

        await RunActionAsync(async visit =>
        {
            await _automation.CreateRuleAsync(new CashFlowRuleSetupDto(
                SelectedAccount.Id,
                amount,
                SelectedTransactionType.Value,
                SelectedCategory.Key,
                SelectedFrequency.Value,
                startDate,
                string.IsNullOrWhiteSpace(NoteText) ? null : NoteText.Trim(),
                dayOfMonth,
                endDate));
            if (IsCurrentVisit(visit))
            {
                AmountText = "0";
                NoteText = string.Empty;
            }
            return "Confirmation-only cash-flow rule saved locally.";
        });
    }

    private async Task LoadAccountsAsync(long visit, long request, CancellationToken ct)
    {
        var selectedId = SelectedAccount?.Id;
        var accounts = await _accounts.GetAllAsync(ct);
        ct.ThrowIfCancellationRequested();
        if (!IsCurrentLoad(visit, request)) return;
        AccountChoices.Clear();
        foreach (var account in accounts.Where(account => !account.IsArchived))
            AccountChoices.Add(new CashFlowAccountChoice(account.Id, account.Name, account.Currency));
        SelectedAccount = AccountChoices.FirstOrDefault(account => account.Id == selectedId)
            ?? AccountChoices.FirstOrDefault();
    }

    private async Task LoadAsync()
    {
        if (!_isActive) return;
        var visit = _navigationVersion;
        var request = ++_loadVersion;
        var ct = _visitCancellation.Token;
        IsLoading = true;
        var entered = false;
        try
        {
            await _operationGate.WaitAsync(ct);
            entered = true;
            if (!IsCurrentLoad(visit, request)) return;
            IsLoading = true;
            await LoadAccountsAsync(visit, request, ct);
            if (!IsCurrentLoad(visit, request)) return;
            await RefreshCategoryChoicesAsync(visit, request, ct);
            if (!IsCurrentLoad(visit, request)) return;
            var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
            var summary = await _automation.GetSummaryAsync(today, ct);
            ct.ThrowIfCancellationRequested();
            if (!IsCurrentLoad(visit, request)) return;
            var categories = await CategoryPresentationSnapshot.LoadAsync(
                _categoryPresentation,
                summary.Rules.Select(rule => rule.TransactionType)
                    .Concat(summary.Suggestions.Select(suggestion => suggestion.TransactionType)),
                ct);
            ct.ThrowIfCancellationRequested();
            if (!IsCurrentLoad(visit, request)) return;

            Rules.Clear();
            foreach (var rule in summary.Rules)
            {
                Rules.Add(new CashFlowRuleItemViewModel(
                    rule,
                    categories.Resolve(rule.TransactionType, rule.Category).DisplayName,
                    ToggleRuleAsync));
            }

            Suggestions.Clear();
            foreach (var suggestion in summary.Suggestions)
            {
                Suggestions.Add(new CashFlowSuggestionItemViewModel(
                    suggestion,
                    categories.Resolve(suggestion.TransactionType, suggestion.Category).DisplayName,
                    ConfirmSuggestionAsync));
            }

            AuditHistory.Clear();
            foreach (var audit in summary.AuditHistory)
                AuditHistory.Add(new CashFlowAuditItemViewModel(audit, UndoAsync));

            HasRules = Rules.Count > 0;
            HasSuggestions = Suggestions.Count > 0;
            HasAuditHistory = AuditHistory.Count > 0;
            TimeReclaimedText = summary.TimeReclaimed.EstimatedMinutes < 60
                ? $"{summary.TimeReclaimed.EstimatedMinutes} min"
                : $"{summary.TimeReclaimed.EstimatedHours:0.0} hr";
            TimeFormulaText = summary.TimeReclaimed.Formula;
            TimeChangeText = summary.TimeReclaimed.ChangeExplanation;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception exception)
        {
            if (IsCurrentLoad(visit, request)) StatusText = exception.Message;
        }
        finally
        {
            if (entered) _operationGate.Release();
            if (IsCurrentLoad(visit, request)) IsLoading = false;
        }
    }

    private Task ToggleRuleAsync(CashFlowRuleDto rule)
        => RunActionAsync(async _ =>
        {
            await _automation.SetRuleEnabledAsync(rule.Id, !rule.IsEnabled);
            return rule.IsEnabled ? "Cash-flow rule paused." : "Cash-flow rule enabled.";
        });

    private Task ConfirmSuggestionAsync(CashFlowSuggestionDto suggestion)
        => RunActionAsync(async _ =>
        {
            await _automation.ConfirmSuggestionAsync(suggestion.RuleId, suggestion.OccurrenceDate);
            return "Suggestion confirmed and recorded locally. No money was moved.";
        });

    private Task UndoAsync(CashFlowAuditDto audit)
        => audit.TransactionId is not Guid transactionId
            ? Task.CompletedTask
            : RunActionAsync(async _ =>
            {
                await _automation.UndoConfirmedOccurrenceAsync(transactionId);
                return "Latest confirmed occurrence undone.";
            });

    private async Task RunActionAsync(Func<long, Task<string>> action)
    {
        if (!_isActive || IsLoading || !_operationGate.Wait(0)) return;
        var visit = _navigationVersion;
        string? success = null;
        try
        {
            IsLoading = true;
            if (!IsCurrentVisit(visit)) return;
            success = await action(visit);
        }
        catch (Exception exception)
        {
            if (IsCurrentVisit(visit)) StatusText = exception.Message;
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

    private static bool TryParsePositiveAmount(string text, out decimal amount)
        => decimal.TryParse(
            text.Replace(",", string.Empty, StringComparison.Ordinal),
            NumberStyles.Number,
            CultureInfo.InvariantCulture,
            out amount)
            && amount > 0m;

    private async Task RefreshCategoryChoicesAsync(
        long? visit = null, long? request = null, CancellationToken ct = default)
    {
        var owner = visit ?? _navigationVersion;
        if (ct == default) ct = _visitCancellation.Token;
        var version = ++_categoryRequestVersion;
        var transactionType = SelectedTransactionType?.Value ?? TransactionType.Expense;
        var preservedKey = SelectedCategory?.Key;
        try
        {
            var choices = await TransactionCategoryChoiceLoader.LoadAsync(
                _categoryPresentation,
                transactionType,
                preservedKey is null ? [] : [preservedKey], ct: ct);
            ct.ThrowIfCancellationRequested();
            if (!IsCurrentVisit(owner) || (request.HasValue && request.Value != _loadVersion) || version != _categoryRequestVersion ||
                transactionType != (SelectedTransactionType?.Value ?? TransactionType.Expense))
                return;
            ReplaceCategoryChoices(choices);
            SelectedCategory = CategoryChoices.FirstOrDefault(choice => choice.Key == preservedKey)
                ?? CategoryChoices.FirstOrDefault();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception exception)
        {
            if (IsCurrentVisit(owner) && version == _categoryRequestVersion)
                StatusText = $"Category choices could not be loaded: {exception.Message}";
        }
    }

    private void ReplaceCategoryChoices(IEnumerable<TransactionCategoryChoice> choices)
    {
        CategoryChoices.Clear();
        foreach (var choice in choices)
            CategoryChoices.Add(choice);
    }
}

public sealed record CashFlowAccountChoice(Guid Id, string Name, Currency Currency)
{
    public string Label => $"{Name} ({Currency})";
    public override string ToString() => Label;
}

public sealed partial class CashFlowRuleItemViewModel : ObservableObject
{
    private readonly Func<CashFlowRuleDto, Task> _toggle;

    public CashFlowRuleDto Rule { get; }
    public string Title { get; }
    public string Amount => CurrencyFormatter.Format(Rule.Amount, Rule.Currency);
    public string State => Rule.IsEnabled ? "Enabled" : "Paused";
    public string ToggleLabel => Rule.IsEnabled ? "Pause" : "Enable";
    public string NextDate => Rule.NextOccurrenceDate?.ToString("yyyy-MM-dd") ?? "No remaining occurrence";
    public string NextDateLabel => $"Next: {NextDate}";

    public CashFlowRuleItemViewModel(
        CashFlowRuleDto rule,
        string categoryDisplayName,
        Func<CashFlowRuleDto, Task> toggle)
    {
        Rule = rule;
        Title = $"{Rule.TransactionType}: {categoryDisplayName}";
        _toggle = toggle;
    }

    [RelayCommand]
    private Task ToggleAsync() => _toggle(Rule);
}

public sealed partial class CashFlowSuggestionItemViewModel : ObservableObject
{
    private readonly Func<CashFlowSuggestionDto, Task> _confirm;

    public CashFlowSuggestionDto Suggestion { get; }
    public string Title { get; }
    public string Amount => CurrencyFormatter.Format(Suggestion.Amount, Suggestion.Currency);
    public string Date => Suggestion.OccurrenceDate.ToString("yyyy-MM-dd");

    public CashFlowSuggestionItemViewModel(
        CashFlowSuggestionDto suggestion,
        string categoryDisplayName,
        Func<CashFlowSuggestionDto, Task> confirm)
    {
        Suggestion = suggestion;
        Title = $"{Suggestion.TransactionType}: {categoryDisplayName}";
        _confirm = confirm;
    }

    [RelayCommand]
    private Task ConfirmAsync() => _confirm(Suggestion);
}

public sealed partial class CashFlowAuditItemViewModel : ObservableObject
{
    private readonly Func<CashFlowAuditDto, Task> _undo;

    public CashFlowAuditDto Audit { get; }
    public string Timestamp => Audit.CreatedAtUtc.ToString("yyyy-MM-dd HH:mm 'UTC'");

    public CashFlowAuditItemViewModel(
        CashFlowAuditDto audit,
        Func<CashFlowAuditDto, Task> undo)
    {
        Audit = audit;
        _undo = undo;
    }

    [RelayCommand]
    private Task UndoAsync() => _undo(Audit);
}
