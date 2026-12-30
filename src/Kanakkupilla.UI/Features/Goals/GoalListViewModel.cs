using Microsoft.Extensions.DependencyInjection;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>Lists non-archived goals with auditable progress and definition history.</summary>
public partial class GoalListViewModel : ViewModelBase
{
    private readonly INavigationService _navigationService;
    private readonly IGoalService _goalService;
    private readonly ILocalizationService? _localizationService;
    private readonly PresentationVisit _visit = new();
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private long _loadVersion;
    private long _textRevision;
    private bool _languageAttached;
    private readonly Dictionary<GoalCardViewModel, GoalProgressDto> _cardSources = new();
    private readonly Dictionary<GoalCardViewModel, IReadOnlyList<GoalRevisionDto>> _historySources = new();
    private (string Key, string Fallback, object?[] Values)? _actionText;
    private readonly Dictionary<GoalCardViewModel, IReadOnlyList<GoalContributionDto>> _contributionSources = new();

    public override string Title => Localize("Goal.Title", "Goals");

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isEmpty = true;

    [ObservableProperty]
    private string _goalActionStatus = string.Empty;

    public ObservableCollection<GoalCardViewModel> Goals { get; } = new();

    public GoalListViewModel(
        INavigationService navigationService,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IGoalService goalService,
        ILocalizationService? localizationService = null)
    {
        _navigationService = navigationService;
        _goalService = goalService;
        _localizationService = localizationService;
    }

    public override Task OnNavigatedToAsync()
    {
        _visit.Enter();
        AttachLanguage();
        return LoadGoalsAsync();
    }

    public override Task OnNavigatedFromAsync()
    {
        _visit.Leave();
        _textRevision++;
        DetachLanguage();
        _cardSources.Clear();
        _historySources.Clear();
        _actionText = null;
        _contributionSources.Clear();
        _loadVersion++;
        foreach (var goal in Goals)
        {
            goal.IsArchivePending = goal.AreDetailsVisible = goal.AreDetailsLoading = false;
            goal.HistoryItems.Clear();
            goal.ContributionItems.Clear();
        }
        Goals.Clear();
        GoalActionStatus = string.Empty;
        IsEmpty = true;
        IsLoading = false;
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadGoalsAsync();

    private async Task LoadGoalsAsync()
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
            var goals = await _goalService.GetAllProgressAsync(visit.Token);
            if (!_visit.IsCurrent(visit) || request != _loadVersion) return;
            bool IsCurrent() => _visit.IsCurrent(visit) && request == _loadVersion;
            Goals.Clear();
            if (!IsCurrent()) return;
            _cardSources.Clear();
            _historySources.Clear();
            _contributionSources.Clear();
            foreach (var goal in goals)
            {
                var card = CreateCard(goal); // Current admitted language, not the language at request start.
                if (!IsCurrent()) return;
                _cardSources[card] = goal;
                Goals.Add(card);
                if (!IsCurrent()) return;
            }

            IsEmpty = Goals.Count == 0;
        }
        catch (OperationCanceledException) when (visit.Token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (_visit.IsCurrent(visit) && request == _loadVersion) { _actionText = null; GoalActionStatus = ex.Message; }
        }
        finally
        {
            if (entered) _loadGate.Release();
            if (_visit.IsCurrent(visit) && request == _loadVersion) IsLoading = false;
        }
    }

    private GoalCardViewModel CreateCard(GoalProgressDto goal)
        => new()
        {
            Id = goal.Id,
            Name = goal.Name,
            TargetAmount = goal.TargetAmount,
            ManualSavedAmount = goal.ManualSavedAmount,
            Currency = goal.Currency,
            FormattedTarget = CurrencyFormatter.Format(goal.TargetAmount, goal.Currency),
            FormattedSaved = CurrencyFormatter.Format(goal.SavedAmount, goal.Currency),
            FormattedManual = CurrencyFormatter.Format(goal.ManualSavedAmount, goal.Currency),
            FormattedRecorded = CurrencyFormatter.Format(
                goal.RecordedContributionAmount,
                goal.Currency),
            FormattedRemaining = CurrencyFormatter.Format(goal.RemainingAmount, goal.Currency),
            CompletionPercentage = goal.CompletionPercentage,
            ProgressLabel = Format(
                "Goal.Progress.Format",
                "{0:P0} complete",
                goal.CompletionPercentage),
            StartDate = goal.StartDate,
            TargetDate = goal.TargetDate,
            TargetDateLabel = goal.TargetDate.HasValue
                ? FormatDate(goal.TargetDate.Value)
                : Localize("Goal.Date.NoTarget", "No target date"),
            LifecycleState = goal.LifecycleState,
            AlertState = goal.AlertState,
            StateLabel = GetStateLabel(goal),
            RequiredDailyLabel = BuildRequiredDailyLabel(
                goal.RequiredDailySavings,
                goal.Currency,
                goal.LifecycleState),
            RequiredMonthlyLabel = BuildRequiredMonthlyLabel(
                goal.RequiredMonthlySavings,
                goal.Currency,
                goal.LifecycleState),
            SourceIncludedLabel = Localize(
                "Goal.Sources.Included",
                "Included: manual opening progress and confirmed linked saving or investment contributions."),
            SourceExcludedLabel = Localize(
                "Goal.Sources.Excluded",
                "Excluded: account balances, asset values, unconfirmed plans, and estimated returns."),
            MethodLabel = Format(
                "Goal.Pace.Method",
                "Method: {0}. Linear calendar pace, not a forecast or recommendation.",
                goal.CalculationMethodVersion),
            ContributionCount = goal.ContributionCount,
            RevisionCount = goal.RevisionCount,
            CalculationMethodVersion = goal.CalculationMethodVersion,
            IconKey = goal.IconKey,
            IconAutomationLabel = Format(
                "Goal.Icon.Automation",
                "{0} goal",
                goal.Name),
            DetailsLoadingLabel = Localize("Goal.Details.Loading", "Loading"),
            DetailsShowLabel = Localize(
                "Goal.Details.Show",
                "Details ({0} changes, {1} contributions)"),
            DetailsHideLabel = Localize("Goal.Details.Hide", "Hide details"),
            ArchiveActionLabel = Localize("Action.Archive", "Archive"),
            ArchiveConfirmLabel = Localize("Goal.Archive.Confirm", "Confirm archive"),
            EditCommand = EditGoalCommand,
            ArchiveCommand = ArchiveGoalCommand,
            DetailsCommand = ShowDetailsCommand,
        };

    [RelayCommand]
    private void AddGoal()
        => _navigationService.NavigateTo<AddEditGoalViewModel>();

    [RelayCommand]
    private void EditGoal(GoalCardViewModel goal)
        => _navigationService.NavigateTo<AddEditGoalViewModel>(viewModel =>
            viewModel.ConfigureForEdit(
                goal.Id,
                goal.Name,
                goal.TargetAmount,
                goal.ManualSavedAmount,
                goal.Currency,
                goal.StartDate,
                goal.TargetDate,
                goal.IconKey));

    [RelayCommand]
    private async Task ArchiveGoalAsync(GoalCardViewModel goal)
    {
        var visit = _visit.Capture();
        if (!_visit.IsCurrent(visit) || !Goals.Contains(goal)) return;
        if (!goal.IsArchivePending)
        {
            foreach (var item in Goals)
                item.IsArchivePending = false;

            goal.IsArchivePending = true;
            SetActionStatus(
                "Goal.Archive.ConfirmStatus",
                "Confirm archiving {0}.",
                goal.Name);
            return;
        }

        if (!_loadGate.Wait(0)) return;
        try { await _goalService.ArchiveAsync(goal.Id); }
        catch (Exception ex)
        {
            if (_visit.IsCurrent(visit)) { _actionText = null; GoalActionStatus = ex.Message; }
            return;
        }
        finally { _loadGate.Release(); }
        if (!_visit.IsCurrent(visit) || !Goals.Contains(goal)) return;
        SetActionStatus(
            "Goal.Archive.CompleteStatus",
            "{0} archived. Its definition and contribution history are preserved.",
            goal.Name);
        await LoadGoalsAsync();
    }

    [RelayCommand]
    private async Task ShowDetailsAsync(GoalCardViewModel goal)
    {
        var visit = _visit.Capture();
        var request = _loadVersion;
        if (!_visit.IsCurrent(visit) || !Goals.Contains(goal) || goal.AreDetailsLoading) return;
        if (goal.AreDetailsVisible)
        {
            goal.AreDetailsVisible = false;
            return;
        }

        goal.AreDetailsLoading = true;
        try
        {
            var revisions = await _goalService.GetHistoryAsync(goal.Id, visit.Token);
            if (!_visit.IsCurrent(visit) || request != _loadVersion || !Goals.Contains(goal)) return;
            var contributions = await _goalService.GetContributionHistoryAsync(goal.Id, visit.Token);
            if (!_visit.IsCurrent(visit) || request != _loadVersion || !Goals.Contains(goal)) return;
            _historySources[goal] = revisions.ToArray();
            _contributionSources[goal] = contributions.ToArray();
            RefreshDetails(goal, () => _visit.IsCurrent(visit) && request == _loadVersion
                && Goals.Contains(goal), _textRevision);
            if (!_visit.IsCurrent(visit) || request != _loadVersion || !Goals.Contains(goal)) return;

            goal.AreDetailsVisible = true;
        }
        catch (OperationCanceledException) when (visit.Token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (_visit.IsCurrent(visit) && request == _loadVersion && Goals.Contains(goal))
            { _actionText = null; GoalActionStatus = ex.Message; }
        }
        finally
        {
            if (_visit.IsCurrent(visit) && Goals.Contains(goal))
                goal.AreDetailsLoading = false;
        }
    }

    private string FormatHistoryEntry(GoalRevisionDto revision)
    {
        var targetDate = revision.TargetDate.HasValue
            ? Format("Goal.History.TargetDate", ", target {0}", FormatDate(revision.TargetDate.Value))
            : Localize("Goal.History.NoTargetDate", ", no target date");
        return Format("Goal.History.Entry", "#{0} {1}: {2} target, {3} manual{4}", revision.Sequence,
            GetRevisionKindLabel(revision.RevisionKind), CurrencyFormatter.Format(revision.TargetAmount, revision.Currency),
            CurrencyFormatter.Format(revision.ManualSavedAmount, revision.Currency), targetDate);
    }

    private string FormatContributionEntry(GoalContributionDto contribution)
    {
        var conversion = contribution.SourceCurrency == contribution.GoalCurrency ? string.Empty
            : Format("Goal.Contribution.From", " from {0}",
                CurrencyFormatter.Format(contribution.SourceAmount, contribution.SourceCurrency));
        return Format("Goal.Contribution.Entry", "{0}: {1} {2}{3}", FormatDate(contribution.OccurrenceDate),
            CurrencyFormatter.Format(contribution.GoalAmount, contribution.GoalCurrency),
            GetScheduleKindLabel(contribution.ScheduleKind), conversion);
    }

    private void RefreshDetails(GoalCardViewModel card, Func<bool> ownsVisit, long revision)
    {
        bool IsCurrent() => ownsVisit() && revision == _textRevision;
        if (!IsCurrent()) return;
        if (_historySources.TryGetValue(card, out var history))
        {
            var text = history.OrderByDescending(item => item.Sequence).Select(FormatHistoryEntry).ToArray();
            if (!IsCurrent()) return;
            card.HistoryItems.Clear();
            foreach (var item in text)
            {
                if (!IsCurrent()) return;
                card.HistoryItems.Add(item);
            }
        }
        if (_contributionSources.TryGetValue(card, out var contributions))
        {
            var text = contributions.Select(FormatContributionEntry).ToArray();
            if (!IsCurrent()) return;
            card.ContributionItems.Clear();
            foreach (var item in text)
            {
                if (!IsCurrent()) return;
                card.ContributionItems.Add(item);
            }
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
        foreach (var card in Goals.ToArray())
        {
            if (!IsCurrent() || !Goals.Contains(card)) return;
            if (!_cardSources.TryGetValue(card, out var source)) continue;
            var projected = CreateCard(source);
            if (!IsCurrent()) return;
            card.ApplyLocalizedText(projected, () => IsCurrent() && Goals.Contains(card));
            if (!IsCurrent()) return;
            RefreshDetails(card, () => IsCurrent() && Goals.Contains(card), revision);
        }
        if (IsCurrent() && _actionText is { } action)
            GoalActionStatus = Format(action.Key, action.Fallback, action.Values);
    }

    private void SetActionStatus(string key, string fallback, params object?[] values)
    {
        _actionText = (key, fallback, values);
        GoalActionStatus = Format(key, fallback, values);
    }

    private string GetStateLabel(GoalProgressDto goal)
        => goal.AlertState switch
        {
            GoalAlertState.Overdue => Localize("Goal.State.Overdue", "Overdue"),
            GoalAlertState.DueToday => Localize("Goal.State.DueToday", "Due today"),
            GoalAlertState.BehindSchedule => Localize("Goal.State.Behind", "Behind pace"),
            _ when goal.LifecycleState == GoalLifecycleState.Completed =>
                Localize("Goal.State.Completed", "Completed"),
            _ when goal.LifecycleState == GoalLifecycleState.NoDeadline =>
                Localize("Goal.State.NoDeadline", "No deadline"),
            _ => Localize("Goal.State.OnTrack", "On track"),
        };

    private string BuildRequiredDailyLabel(
        decimal? requiredDaily,
        Currency currency,
        GoalLifecycleState lifecycle)
        => lifecycle switch
        {
            GoalLifecycleState.Completed => Localize("Goal.Pace.Completed", "Target reached"),
            GoalLifecycleState.Overdue => Localize(
                "Goal.Pace.Overdue",
                "No future pace: target date passed"),
            GoalLifecycleState.DueToday when requiredDaily.HasValue => Format(
                "Goal.Pace.DueToday",
                "{0} needed today",
                CurrencyFormatter.Format(requiredDaily.Value, currency)),
            _ when requiredDaily.HasValue => Format(
                "Goal.Pace.Daily",
                "Required daily pace: {0}",
                CurrencyFormatter.Format(requiredDaily.Value, currency)),
            _ => Localize("Goal.Pace.None", "No deadline pace"),
        };

    private string BuildRequiredMonthlyLabel(
        decimal? requiredMonthly,
        Currency currency,
        GoalLifecycleState lifecycle)
        => lifecycle switch
        {
            GoalLifecycleState.Completed => string.Empty,
            GoalLifecycleState.Overdue => string.Empty,
            GoalLifecycleState.DueToday => string.Empty,
            _ when requiredMonthly.HasValue => Format(
                "Goal.Pace.Monthly",
                "Required monthly pace: {0} (30.44-day month)",
                CurrencyFormatter.Format(requiredMonthly.Value, currency)),
            _ => string.Empty,
        };

    private string GetRevisionKindLabel(GoalRevisionKind kind)
        => Localize($"Goal.History.Kind.{kind}", kind.ToString());

    private string GetScheduleKindLabel(string scheduleKind)
        => Localize($"Goal.Schedule.{scheduleKind}", scheduleKind.ToLowerInvariant());

    private static string FormatDate(DateOnly date)
        => date.ToString("dd MMM yyyy", CultureInfo.CurrentCulture);

    private string Format(string key, string englishFallback, params object?[] values)
        => string.Format(CultureInfo.CurrentCulture, Localize(key, englishFallback), values);

    private string Localize(string key, string englishFallback)
        => _localizationService?.GetString(key, englishFallback) ?? englishFallback;
}

public sealed partial class GoalCardViewModel : ObservableObject
{
    public Guid Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public decimal TargetAmount { get; init; }
    public decimal ManualSavedAmount { get; init; }
    public Currency Currency { get; init; }
    public string FormattedTarget { get; init; } = string.Empty;
    public string FormattedSaved { get; init; } = string.Empty;
    public string FormattedManual { get; init; } = string.Empty;
    public string FormattedRecorded { get; init; } = string.Empty;
    public string FormattedRemaining { get; init; } = string.Empty;
    public double CompletionPercentage { get; init; }
    public double ProgressValue => Math.Clamp(CompletionPercentage, 0d, 1d);
    [ObservableProperty]
    private string _progressLabel = string.Empty;
    public DateOnly StartDate { get; init; }
    public DateOnly? TargetDate { get; init; }
    [ObservableProperty]
    private string _targetDateLabel = string.Empty;
    public GoalLifecycleState LifecycleState { get; init; }
    public GoalAlertState AlertState { get; init; }
    [ObservableProperty]
    private string _stateLabel = string.Empty;
    [ObservableProperty]
    private string _requiredDailyLabel = string.Empty;
    [ObservableProperty]
    private string _requiredMonthlyLabel = string.Empty;
    [ObservableProperty]
    private string _sourceIncludedLabel = string.Empty;
    [ObservableProperty]
    private string _sourceExcludedLabel = string.Empty;
    [ObservableProperty]
    private string _methodLabel = string.Empty;
    public int ContributionCount { get; init; }
    public bool HasNoContributions => ContributionCount == 0;
    public int RevisionCount { get; init; }
    public string CalculationMethodVersion { get; init; } = string.Empty;
    public string? IconKey { get; init; }
    public string DisplayIconKey => IconKey ?? "IconSaving";
    [ObservableProperty]
    private string _iconAutomationLabel = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailsLabel))]
    private string _detailsLoadingLabel = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailsLabel))]
    private string _detailsShowLabel = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailsLabel))]
    private string _detailsHideLabel = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ArchiveLabel))]
    private string _archiveActionLabel = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ArchiveLabel))]
    private string _archiveConfirmLabel = string.Empty;
    public ObservableCollection<string> HistoryItems { get; } = new();
    public ObservableCollection<string> ContributionItems { get; } = new();
    public IRelayCommand<GoalCardViewModel> EditCommand { get; init; } = null!;
    public IAsyncRelayCommand<GoalCardViewModel> ArchiveCommand { get; init; } = null!;
    public IAsyncRelayCommand<GoalCardViewModel> DetailsCommand { get; init; } = null!;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ArchiveLabel))]
    private bool _isArchivePending;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailsLabel))]
    private bool _areDetailsVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailsLabel))]
    private bool _areDetailsLoading;

    // Display-only reprojection; numeric evidence, identity, commands and visibility are untouched.
    internal void ApplyLocalizedText(GoalCardViewModel source, Func<bool> isCurrent)
    {
        if (!isCurrent()) return;
        ProgressLabel = source.ProgressLabel;
        if (!isCurrent()) return;
        TargetDateLabel = source.TargetDateLabel;
        if (!isCurrent()) return;
        StateLabel = source.StateLabel;
        if (!isCurrent()) return;
        RequiredDailyLabel = source.RequiredDailyLabel;
        if (!isCurrent()) return;
        RequiredMonthlyLabel = source.RequiredMonthlyLabel;
        if (!isCurrent()) return;
        SourceIncludedLabel = source.SourceIncludedLabel;
        if (!isCurrent()) return;
        SourceExcludedLabel = source.SourceExcludedLabel;
        if (!isCurrent()) return;
        MethodLabel = source.MethodLabel;
        if (!isCurrent()) return;
        IconAutomationLabel = source.IconAutomationLabel;
        if (!isCurrent()) return;
        DetailsLoadingLabel = source.DetailsLoadingLabel;
        if (!isCurrent()) return;
        DetailsShowLabel = source.DetailsShowLabel;
        if (!isCurrent()) return;
        DetailsHideLabel = source.DetailsHideLabel;
        if (!isCurrent()) return;
        ArchiveActionLabel = source.ArchiveActionLabel;
        if (!isCurrent()) return;
        ArchiveConfirmLabel = source.ArchiveConfirmLabel;
    }

    public string ArchiveLabel => IsArchivePending ? ArchiveConfirmLabel : ArchiveActionLabel;
    public string DetailsLabel => AreDetailsLoading
        ? DetailsLoadingLabel
        : AreDetailsVisible
            ? DetailsHideLabel
            : string.Format(
                CultureInfo.CurrentCulture,
                DetailsShowLabel,
                RevisionCount,
                ContributionCount);
}
