using Microsoft.Extensions.DependencyInjection;
using System.Collections.ObjectModel;
using System.Runtime.ExceptionServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.UI.Services;
#if INNVT_FRAMEWORK_LOCALSOURCE
using Innvt.Framework.Calendar.Core;
#endif
using Innvt.Framework.Avalonia.Presentation;

namespace Kanakkupilla.UI.ViewModels;

public sealed partial class UnifiedAgendaViewModel : ObservableObject
{
    private readonly IUnifiedAgendaService _agenda;
    private readonly ILoanEmiServicingService _loanServicing;
    private readonly ISubscriptionRenewalService _subscriptionRenewals;
    private readonly IRecurringContributionService _contributions;
    private readonly INavigationService? _navigation;
    private readonly ILocalNotificationCoordinator? _notifications;
    private readonly TimeProvider _timeProvider;
    private DateOnly _anchorDate;
    private int _loadVersion;
    private int _departureVersion;
    private CalendarBrowseState<OriginalAgendaQueryCapture, UnifiedAgendaItemViewModel> _calendarState = new();

    // Actual portable logical state only; original query/command Tasks and real view scopes remain original.
    internal object? CalendarPublication => CurrentCalendarSnapshot();
    internal CalendarBrowsePhase CalendarPhase => _calendarState.Phase;
    internal object? CalendarOriginalFailure => _calendarState.Snapshot?.OriginalFailure;
    internal bool IsCalendarPublicationCurrent(object publication)
        => publication is not null && ReferenceEquals(publication, CurrentCalendarSnapshot());

    private CalendarBrowseSnapshot<OriginalAgendaQueryCapture, UnifiedAgendaItemViewModel>? CurrentCalendarSnapshot()
    {
        var snapshot = _calendarState.Snapshot;
        return snapshot is { Phase: CalendarBrowsePhase.Ready or CalendarBrowsePhase.Partial }
            && _calendarState.IsCurrent(snapshot.Attempt) && !IsLoading && !HasLoadError
            && snapshot.Result is { } result && MatchesOriginalRows(result.Rows)
            && snapshot.Attempt.Capture.LoadVersion == _loadVersion
            && snapshot.Attempt.Capture.Anchor == _anchorDate && snapshot.Attempt.Capture.Period == SelectedPeriod
                ? snapshot : null;
    }

    private bool IsCurrentRow(UnifiedAgendaItemViewModel item)
        => CurrentCalendarSnapshot()?.Result is { } result
            && result.Rows.Any(current => ReferenceEquals(current, item))
            && Items.Any(current => ReferenceEquals(current, item));

    private sealed record OriginalAgendaQueryCapture(DateOnly Anchor, AgendaPeriod Period, int LoadVersion);

    [ObservableProperty]
    private AgendaPeriod _selectedPeriod = AgendaPeriod.Week;

    [ObservableProperty]
    private string _dateRangeText = string.Empty;

    [ObservableProperty]
    private string _summaryText = "No planned items";

    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    private bool _isStatusVisible;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _hasLoadError;

    [ObservableProperty]
    private string _loadErrorText = string.Empty;

    [ObservableProperty]
    private bool _isTruncated;

    public ObservableCollection<UnifiedAgendaItemViewModel> Items { get; } = new();

    public bool HasItems => Items.Count > 0;
    // Cues describe only this exact admitted result; old transport flags and row counts are not coverage.
    public bool IsEmpty => CurrentCalendarSnapshot() is
    { Phase: CalendarBrowsePhase.Ready, Result: { Coverage: CalendarReadCoverage.Complete, Count: 0 } };
    public bool IsPartialCoverageVisible => CurrentCalendarSnapshot() is
    { Phase: CalendarBrowsePhase.Partial, Result: { Coverage: CalendarReadCoverage.Truncated } };
    public bool IsCoverageSummaryVisible => !HasItems && CurrentCalendarSnapshot() is not null;
    public bool IsDaySelected => SelectedPeriod == AgendaPeriod.Day;
    public bool IsWeekSelected => SelectedPeriod == AgendaPeriod.Week;
    public bool IsMonthSelected => SelectedPeriod == AgendaPeriod.Month;

    public event Func<Task>? LocalRecordCompleted;

    public UnifiedAgendaViewModel(
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IUnifiedAgendaService agenda,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] ILoanEmiServicingService loanServicing,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] ISubscriptionRenewalService subscriptionRenewals,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IRecurringContributionService contributions,
        TimeProvider timeProvider,
        INavigationService? navigation = null,
        ILocalNotificationCoordinator? notifications = null)
    {
        _agenda = agenda;
        _loanServicing = loanServicing;
        _subscriptionRenewals = subscriptionRenewals;
        _contributions = contributions;
        _timeProvider = timeProvider;
        _navigation = navigation;
        _notifications = notifications;
        _anchorDate = Today();
        // Registered before outside listeners: a changed row set cannot retain old admission.
        Items.CollectionChanged += (_, _) =>
        {
            if (_calendarState.Phase is CalendarBrowsePhase.Ready or CalendarBrowsePhase.Partial)
            {
                _calendarState.Close(); // Loading assembly is unpresented; exact final rows are checked after Apply.
                NotifyCoverageCuesChanged();
            }
        };
    }

    partial void OnSelectedPeriodChanged(AgendaPeriod value)
    {
        OnPropertyChanged(nameof(IsDaySelected));
        OnPropertyChanged(nameof(IsWeekSelected));
        OnPropertyChanged(nameof(IsMonthSelected));
    }

    public async Task LoadAsync(CancellationToken ct = default)
    {
        _calendarState.Close(); // Retire before any observable loading callback or new capture.
        var version = ++_loadVersion;
        var state = new CalendarBrowseState<OriginalAgendaQueryCapture, UnifiedAgendaItemViewModel>();
        _calendarState = state;
        CalendarBrowseAttempt<OriginalAgendaQueryCapture>? attempt = null;
        CalendarReadResult<UnifiedAgendaItemViewModel>? readResult = null;
        UnifiedAgendaItemViewModel[]? originalRows = null;
        var originalAnchor = _anchorDate;
        var originalPeriod = SelectedPeriod;
        try
        {
            // Preserve the old fail-fast prefix: its failure still enters no original query.
            IsLoading = true;
            HasLoadError = false;
            LoadErrorText = string.Empty;
        }
        catch (Exception originalPrefixFailure)
        {
            var notifications = new PresentationCleanup(originalPrefixFailure);
            if (version == _loadVersion && ReferenceEquals(state, _calendarState) && IsLoading)
            {
                notifications.Attempt(() => OnPropertyChanging(nameof(IsLoading)));
                // A changing observer may start a newer load, depart, or already clear this value.
                if (version == _loadVersion && ReferenceEquals(state, _calendarState) && IsLoading)
                {
#pragma warning disable MVVMTK0034 // Only this still-owned failed prefix may clear its busy value.
                    _isLoading = false;
#pragma warning restore MVVMTK0034
                    notifications.Attempt(() => OnPropertyChanged(nameof(IsLoading)));
                }
            }
            NotifyCoverageCuesChanged(notifications);
            notifications.ThrowIfFailed();
            throw;
        }

        try
        {
            // These are the original arguments at the actual service call boundary.
            originalAnchor = _anchorDate;
            originalPeriod = SelectedPeriod;
            Exception? setupFailure = null;
            if (version == _loadVersion && ReferenceEquals(state, _calendarState))
            {
                try
                {
#if INNVT_FRAMEWORK_LOCALSOURCE
                    attempt = state.Begin(new OriginalAgendaQueryCapture(originalAnchor, originalPeriod, version),
                        AgendaDateRangeCalculator.CreateRequest(originalAnchor, originalPeriod));
#else
                    attempt = state.Begin(new OriginalAgendaQueryCapture(originalAnchor, originalPeriod, version),
                        PortableAgendaRequest.Create(originalPeriod));
#endif
                }
                catch (Exception failure) { setupFailure = failure; }
                // Retire actual bound cues before the original query, including refused setup.
                // A new observer failure still joins that SAME original query below.
                try { NotifyCoverageCuesChanged(); }
                catch (Exception failure)
                {
                    setupFailure = setupFailure is null ? failure
                        : new AggregateException("Agenda state setup and coverage notification failed.", setupFailure, failure);
                }
            }
            // A stale outer callback or a new logical setup failure never skips or orphans this original Task.
            UnifiedAgendaDto result;
            try { result = await _agenda.GetAsync(originalAnchor, originalPeriod, ct); }
            catch (Exception originalQueryFailure) when (setupFailure is not null)
            { throw new AggregateException("Agenda state setup and original query failed.", setupFailure, originalQueryFailure); }
            if (setupFailure is not null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(setupFailure).Throw();
            ct.ThrowIfCancellationRequested();
            if (version != _loadVersion)
                return;

            originalRows = Apply(result);
            if (version == _loadVersion && ReferenceEquals(state, _calendarState)
                && originalAnchor == _anchorDate && originalPeriod == SelectedPeriod
                && attempt is not null && state.IsCurrent(attempt))
                readResult = new CalendarReadResult<UnifiedAgendaItemViewModel>(originalRows,
                    result.IsTruncated ? CalendarReadCoverage.Truncated : CalendarReadCoverage.Complete,
                    attempt.Request.Configuration.MaximumRows);
        }
        catch (OperationCanceledException exception) when (ct.IsCancellationRequested)
        {
            if (version == _loadVersion && ReferenceEquals(state, _calendarState))
                RecordCalendarFailure(state, attempt, exception, CalendarBrowsePhase.Cancelled);
        }
        catch (Exception exception)
        {
            if (version != _loadVersion)
                return;
            RecordLoadFailure(state, attempt, exception, version, originalAnchor, originalPeriod);
        }
        finally
        {
            if (version == _loadVersion)
            {
                if (IsLoading)
                {
                    OnPropertyChanging(nameof(IsLoading));
                    // The callback may have handed loading to a newer original visit or already cleared it.
                    if (version == _loadVersion && ReferenceEquals(state, _calendarState) && IsLoading)
                    {
#pragma warning disable MVVMTK0034 // Only this still-owned normal transition may clear its busy value.
                        _isLoading = false;
#pragma warning restore MVVMTK0034
                        OnPropertyChanged(nameof(IsLoading));
                    }
                }
                NotifyCoverageCuesChanged();
                if (version == _loadVersion && ReferenceEquals(state, _calendarState) && !HasLoadError
                    && originalAnchor == _anchorDate && originalPeriod == SelectedPeriod
                    && attempt is not null && state.IsCurrent(attempt) && readResult is not null
                    && originalRows is not null && MatchesOriginalRows(originalRows))
                {
                    var applied = false;
                    try { applied = state.TryApply(attempt, readResult); }
                    catch (Exception exception) { RecordLoadFailure(state, attempt, exception, version, originalAnchor, originalPeriod); }
                    if (applied)
                    {
                        var notifications = new PresentationCleanup();
                        notifications.Attempt(() => OnPropertyChanged(nameof(CalendarPublication)));
                        NotifyCoverageCuesChanged(notifications); // Accepted coverage reaches every owned cue.
                        notifications.ThrowIfFailed();
                    }
                }
                else if (ReferenceEquals(state, _calendarState) && state.Phase == CalendarBrowsePhase.Loading)
                    state.Close(); // A returned result whose rows/context changed is never left presentable/loading.
            }
        }
    }

    private static void RecordCalendarFailure(
        CalendarBrowseState<OriginalAgendaQueryCapture, UnifiedAgendaItemViewModel> state,
        CalendarBrowseAttempt<OriginalAgendaQueryCapture>? attempt, Exception originalFailure, CalendarBrowsePhase phase)
    {
        try { state.TryFail(attempt, originalFailure, phase); }
        catch (Exception stateFailure)
        { throw new AggregateException("Agenda failure and logical state publication failed.", originalFailure, stateFailure); }
    }

    private void RecordLoadFailure(
        CalendarBrowseState<OriginalAgendaQueryCapture, UnifiedAgendaItemViewModel> state,
        CalendarBrowseAttempt<OriginalAgendaQueryCapture>? attempt, Exception exception, int version,
        DateOnly originalAnchor, AgendaPeriod originalPeriod)
    {
        RecordCalendarFailure(state, attempt, exception, CalendarBrowsePhase.Error);
        Items.Clear();
        NotifyCollectionStateChanged();
        // Owned cue observers may finish a newer original load; its state owns the remaining flags/text.
        if (version != _loadVersion || !ReferenceEquals(state, _calendarState)
            || originalAnchor != _anchorDate || originalPeriod != SelectedPeriod)
            return;
        HasLoadError = true;
        LoadErrorText = exception.Message;
        SummaryText = "Agenda unavailable";
    }

    public void ClearForDeparture()
    {
        _calendarState.Close(); // Retire before collection/property departure callbacks.
        _departureVersion++;
        _loadVersion++;
        var notifications = new PresentationCleanup();
        notifications.Attempt(() =>
        {
            // Keep the original departure body fail-fast; always retire the owned visibility cues.
            Items.Clear();
            IsLoading = false;
            HasLoadError = false;
            LoadErrorText = string.Empty;
            DateRangeText = string.Empty;
            SummaryText = "No planned items";
            StatusText = string.Empty;
            IsStatusVisible = false;
            IsTruncated = false;
        });
        notifications.Attempt(() => OnPropertyChanged(nameof(HasItems)));
        NotifyCoverageCuesChanged(notifications);
        notifications.ThrowIfFailed();
    }

    [RelayCommand]
    private async Task SelectDayAsync() => await SelectPeriodAsync(AgendaPeriod.Day);

    [RelayCommand]
    private async Task SelectWeekAsync() => await SelectPeriodAsync(AgendaPeriod.Week);

    [RelayCommand]
    private async Task SelectMonthAsync() => await SelectPeriodAsync(AgendaPeriod.Month);

    [RelayCommand]
    private async Task PreviousAsync()
    {
        _anchorDate = AgendaDateRangeCalculator.Move(_anchorDate, SelectedPeriod, -1);
        await LoadAsync();
    }

    [RelayCommand]
    private async Task NextAsync()
    {
        _anchorDate = AgendaDateRangeCalculator.Move(_anchorDate, SelectedPeriod, 1);
        await LoadAsync();
    }

    [RelayCommand]
    private async Task TodayAsync()
    {
        _anchorDate = Today();
        await LoadAsync();
    }

    private bool CanConfirmCurrent(UnifiedAgendaItemViewModel? item)
        => item is not null && IsCurrentRow(item) && item.CanConfirm
            && item.IsConfirmationVisible && !item.IsConfirming && !item.IsRecordedLocally;

    [RelayCommand(CanExecute = nameof(CanConfirmCurrent))]
    private async Task ConfirmAsync(UnifiedAgendaItemViewModel? item)
    {
        if (item is null || !CanConfirmCurrent(item))
            return;

        var departureVersion = _departureVersion;
        var sourceId = item.SourceId;
        var occurrenceDate = item.OccurrenceDate;
        var action = item.Action;
        var title = item.Title;
        if (action is not (AgendaAction.RecordLoanPayment or AgendaAction.RecordSubscriptionRenewal
            or AgendaAction.RecordSavingContribution or AgendaAction.RecordInvestmentContribution))
            return;

        item.IsConfirming = true;
        try
        {
            try
            {
                switch (action)
                {
                    case AgendaAction.RecordLoanPayment:
                        await _loanServicing.RecordScheduledPaymentAsync(sourceId, occurrenceDate);
                        break;
                    case AgendaAction.RecordSubscriptionRenewal:
                        await _subscriptionRenewals.RecordAsync(sourceId, occurrenceDate);
                        break;
                    case AgendaAction.RecordSavingContribution:
                        await _contributions.RecordSavingAsync(sourceId, occurrenceDate);
                        break;
                    case AgendaAction.RecordInvestmentContribution:
                        await _contributions.RecordInvestmentAsync(sourceId, occurrenceDate);
                        break;
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException or KeyNotFoundException or ArgumentException)
            {
                if (departureVersion == _departureVersion)
                {
                    StatusText = exception.Message;
                    IsStatusVisible = true;
                }
                return;
            }

            item.IsRecordedLocally = true;
            item.IsConfirmationVisible = false;
            if (departureVersion == _departureVersion)
            {
                StatusText = $"Recorded {title} locally for {occurrenceDate:dd MMM yyyy}.";
                IsStatusVisible = true;
            }

            var postSaveFailures = new List<Exception>();
            var hasUnexpectedPostSave = false;
            if (_notifications is not null)
            {
                try { await _notifications.RefreshAsync(); }
                catch (Exception exception) when (exception is InvalidOperationException or KeyNotFoundException or ArgumentException)
                {
                    postSaveFailures.Add(exception);
                }
                catch (Exception exception)
                {
                    hasUnexpectedPostSave = true;
                    postSaveFailures.Add(exception);
                }
            }

            if (departureVersion == _departureVersion)
            {
                try { await NotifyLocalRecordCompletedAsync(); }
                catch (Exception exception) when (exception is InvalidOperationException or KeyNotFoundException or ArgumentException)
                {
                    postSaveFailures.Add(exception);
                }
                catch (Exception exception)
                {
                    hasUnexpectedPostSave = true;
                    postSaveFailures.Add(exception);
                }
            }

            if (departureVersion == _departureVersion && postSaveFailures.Count > 0)
            {
                StatusText = $"Recorded {title} locally for {occurrenceDate:dd MMM yyyy}. Follow-up refresh did not finish: {postSaveFailures[0].Message}";
                IsStatusVisible = true;
            }

            if (hasUnexpectedPostSave)
            {
                if (postSaveFailures.Count == 1)
                    ExceptionDispatchInfo.Capture(postSaveFailures[0]).Throw();
                throw new AggregateException("Local agenda record saved, but follow-up notification and refresh failed.", postSaveFailures);
            }
        }
        finally
        {
            item.IsConfirming = false;
        }
    }

    private bool CanReviewCurrentGoal(UnifiedAgendaItemViewModel? item)
        => item is not null && IsCurrentRow(item) && item.Action == AgendaAction.ReviewGoal;

    [RelayCommand(CanExecute = nameof(CanReviewCurrentGoal))]
    private void ReviewGoal(UnifiedAgendaItemViewModel? item)
    {
        if (CanReviewCurrentGoal(item))
            _navigation?.NavigateTo<GoalListViewModel>();
    }

    private async Task SelectPeriodAsync(AgendaPeriod period)
    {
        if (SelectedPeriod == period)
            return;

        SelectedPeriod = period;
        await LoadAsync();
    }

    private UnifiedAgendaItemViewModel[] Apply(UnifiedAgendaDto result)
    {
        Items.Clear();
        var originalRows = new List<UnifiedAgendaItemViewModel>(result.Items.Count);
        foreach (var item in result.Items)
        {
            var row = new UnifiedAgendaItemViewModel(item, ConfirmCommand, ReviewGoalCommand, result.Today, IsCurrentRow);
            originalRows.Add(row);
            Items.Add(row);
        }

        IsTruncated = result.IsTruncated;
        DateRangeText = FormatRange(result);
        var summary = result.Items.Count switch
        {
            0 => "No planned items",
            1 when result.OverdueCount == 0 => "1 item",
            1 => "1 item, 1 overdue",
            _ when result.OverdueCount == 0 => $"{result.Items.Count} items",
            _ => $"{result.Items.Count} items, {result.OverdueCount} overdue",
        };
        SummaryText = result.IsTruncated
            ? result.Items.Count == 0 ? "Partial agenda" : $"Showing {summary}"
            : summary;
        NotifyCollectionStateChanged();
        return originalRows.ToArray();
    }

    private bool MatchesOriginalRows(IReadOnlyList<UnifiedAgendaItemViewModel> originalRows)
    {
        if (Items.Count != originalRows.Count) return false;
        for (var index = 0; index < originalRows.Count; index++)
            if (!ReferenceEquals(Items[index], originalRows[index])) return false;
        return true;
    }

    private void NotifyCollectionStateChanged()
    {
        var notifications = new PresentationCleanup();
        notifications.Attempt(() => OnPropertyChanged(nameof(HasItems)));
        NotifyCoverageCuesChanged(notifications);
        notifications.ThrowIfFailed();
    }

    private void NotifyCoverageCuesChanged()
    {
        var notifications = new PresentationCleanup();
        NotifyCoverageCuesChanged(notifications);
        notifications.ThrowIfFailed();
    }

    private void NotifyCoverageCuesChanged(PresentationCleanup notifications)
    {
        // Attempt all owned bindings even if an earlier observer fails; retain raw FIRST/order.
        notifications.Attempt(() => OnPropertyChanged(nameof(IsEmpty)));
        notifications.Attempt(() => OnPropertyChanged(nameof(IsPartialCoverageVisible)));
        notifications.Attempt(() => OnPropertyChanged(nameof(IsCoverageSummaryVisible)));
    }

    private static string FormatRange(UnifiedAgendaDto result)
    {
        if (result.Period == AgendaPeriod.Day)
            return result.PeriodStart.ToString("dddd, dd MMMM yyyy");
        if (result.PeriodStart.Year == result.PeriodEnd.Year &&
            result.PeriodStart.Month == result.PeriodEnd.Month)
        {
            return $"{result.PeriodStart:dd}-{result.PeriodEnd:dd MMMM yyyy}";
        }

        return $"{result.PeriodStart:dd MMM yyyy} - {result.PeriodEnd:dd MMM yyyy}";
    }

    private DateOnly Today() => DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);

    private async Task NotifyLocalRecordCompletedAsync()
    {
        if (LocalRecordCompleted is null)
        {
            await LoadAsync();
            return;
        }

        foreach (var callback in LocalRecordCompleted.GetInvocationList().Cast<Func<Task>>())
            await callback();
    }
}

public sealed partial class UnifiedAgendaItemViewModel : ObservableObject
{
    private readonly Func<UnifiedAgendaItemViewModel, bool> _isCurrent;
    public Guid SourceId { get; }
    public string Title { get; }
    public DateOnly OccurrenceDate { get; }
    public AgendaAction Action { get; }
    public string KindLabel { get; }
    public string DateLabel { get; }
    public string Context { get; }
    public string AmountText { get; }
    public bool HasAmount { get; }
    public bool IsOverdue { get; }
    public bool IsDueToday { get; }
    public bool IsPlanned => !IsOverdue && !IsDueToday;
    public bool CanConfirm { get; }
    public bool CanReviewGoal => Action == AgendaAction.ReviewGoal;
    public string ConfirmationText { get; }
    public IAsyncRelayCommand<UnifiedAgendaItemViewModel?> ConfirmCommand { get; }
    public IRelayCommand<UnifiedAgendaItemViewModel?> ReviewGoalCommand { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RequestConfirmationCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelConfirmationCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    [NotifyPropertyChangedFor(nameof(IsRequestVisible))]
    private bool _isConfirmationVisible;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RequestConfirmationCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelConfirmationCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    [NotifyPropertyChangedFor(nameof(IsRequestVisible))]
    private bool _isConfirming;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RequestConfirmationCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelConfirmationCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    [NotifyPropertyChangedFor(nameof(IsRequestVisible))]
    private bool _isRecordedLocally;

    public bool IsRequestVisible => CanConfirm && !IsConfirmationVisible && !IsConfirming && !IsRecordedLocally;

    public UnifiedAgendaItemViewModel(
        UnifiedAgendaItemDto item,
        IAsyncRelayCommand<UnifiedAgendaItemViewModel?> confirmCommand,
        IRelayCommand<UnifiedAgendaItemViewModel?> reviewGoalCommand,
        DateOnly today,
        Func<UnifiedAgendaItemViewModel, bool> isCurrent)
    {
        ArgumentNullException.ThrowIfNull(isCurrent);
        _isCurrent = isCurrent;
        SourceId = item.SourceId;
        Title = item.Title;
        OccurrenceDate = item.OccurrenceDate;
        Action = item.Action;
        KindLabel = Kind(item.Kind);
        DateLabel = Date(item.OccurrenceDate, today);
        Context = item.Context;
        HasAmount = item.Amount.HasValue && item.Currency.HasValue;
        AmountText = HasAmount
            ? Prefix(item.AmountDirection) + CurrencyFormatter.Format(item.Amount!.Value, item.Currency!.Value)
            : string.Empty;
        IsOverdue = item.IsOverdue;
        IsDueToday = item.OccurrenceDate == today;
        CanConfirm = item.CanActNow && item.Action is
            AgendaAction.RecordLoanPayment or
            AgendaAction.RecordSubscriptionRenewal or
            AgendaAction.RecordSavingContribution or
            AgendaAction.RecordInvestmentContribution;
        ConfirmationText = Confirmation(item.Action, item.OccurrenceDate);
        ConfirmCommand = confirmCommand;
        ReviewGoalCommand = reviewGoalCommand;
    }

    private bool CanRequestCurrentConfirmation()
        => _isCurrent(this) && CanConfirm && !IsConfirmationVisible && !IsConfirming && !IsRecordedLocally;
    private bool CanKeepCurrentPending() => _isCurrent(this) && IsConfirmationVisible && !IsConfirming;

    [RelayCommand(CanExecute = nameof(CanRequestCurrentConfirmation))]
    private void RequestConfirmation()
    {
        if (CanRequestCurrentConfirmation())
            IsConfirmationVisible = true;
    }

    [RelayCommand(CanExecute = nameof(CanKeepCurrentPending))]
    private void CancelConfirmation()
    {
        if (CanKeepCurrentPending()) IsConfirmationVisible = false;
    }

    private static string Kind(AgendaItemKind kind) => kind switch
    {
        AgendaItemKind.Income => "Income",
        AgendaItemKind.RecurringExpense => "Planned expense",
        AgendaItemKind.LoanEmi => "EMI",
        AgendaItemKind.Subscription => "Subscription",
        AgendaItemKind.RecurringSaving => "Savings",
        AgendaItemKind.RecurringInvestment => "Investment",
        AgendaItemKind.GoalReview => "Goal review",
        _ => "Plan",
    };

    private static string Date(DateOnly date, DateOnly today)
    {
        if (date == today)
            return "Today";
        if (date == today.AddDays(1))
            return "Tomorrow";
        if (date == today.AddDays(-1))
            return "Yesterday";
        return date.ToString("ddd, dd MMM");
    }

    private static string Prefix(AgendaAmountDirection direction) => direction switch
    {
        AgendaAmountDirection.Inflow => "+",
        AgendaAmountDirection.Outflow => "-",
        _ => string.Empty,
    };

    private static string Confirmation(AgendaAction action, DateOnly date) => action switch
    {
        AgendaAction.RecordLoanPayment =>
            $"Record the EMI due on {date:dd MMM yyyy} as paid locally? This creates a local expense and does not contact or pay the lender.",
        AgendaAction.RecordSubscriptionRenewal =>
            $"Record the renewal due on {date:dd MMM yyyy} as paid locally? This creates a local expense and does not contact or charge the merchant.",
        AgendaAction.RecordSavingContribution =>
            $"Record the saving contribution due on {date:dd MMM yyyy}? This creates the existing local transfer evidence and does not contact a bank.",
        AgendaAction.RecordInvestmentContribution =>
            $"Record the investment contribution due on {date:dd MMM yyyy}? This creates local contribution evidence and does not contact an investment provider.",
        _ => string.Empty,
    };
}

#if !INNVT_FRAMEWORK_LOCALSOURCE
internal enum CalendarReadCoverage { Complete, Truncated }

internal enum CalendarBrowsePhase { Unavailable, Loading, Ready, Partial, Error, Cancelled, Closed }

internal sealed class PortableAgendaConfiguration
{
    public int MaximumRows => 512;
}

internal sealed class PortableAgendaRequest
{
    public PortableAgendaConfiguration Configuration { get; } = new();

    public static PortableAgendaRequest Create(AgendaPeriod period)
    {
        if (period is not (AgendaPeriod.Day or AgendaPeriod.Week or AgendaPeriod.Month))
            throw new ArgumentOutOfRangeException(nameof(period), period, "Unknown agenda period.");
        return new PortableAgendaRequest();
    }
}

internal sealed class CalendarReadResult<TRow> where TRow : class
{
    private readonly TRow[] _rows;

    public CalendarReadResult(TRow[] source, CalendarReadCoverage coverage, int maximumRows)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (coverage is not (CalendarReadCoverage.Complete or CalendarReadCoverage.Truncated))
            throw new ArgumentOutOfRangeException(nameof(coverage));
        if (maximumRows is < 1 or > 10000)
            throw new ArgumentOutOfRangeException(nameof(maximumRows));
        if (source.Length > maximumRows)
            throw new ArgumentException("The original result exceeds the captured row limit.", nameof(source));
        _rows = new TRow[source.Length];
        Array.Copy(source, _rows, source.Length);
        for (var index = 0; index < _rows.Length; index++)
            if (_rows[index] is null)
                throw new ArgumentException("An original result row is null.", nameof(source));
        Rows = Array.AsReadOnly(_rows);
        Coverage = coverage;
    }

    public ReadOnlyCollection<TRow> Rows { get; }
    public int Count => _rows.Length;
    public CalendarReadCoverage Coverage { get; }
}

internal sealed class CalendarBrowseAttempt<TCapture> where TCapture : class
{
    internal CalendarBrowseAttempt(object owner, TCapture capture, PortableAgendaRequest request)
    {
        Owner = owner;
        Capture = capture;
        Request = request;
    }

    internal object Owner { get; }
    public TCapture Capture { get; }
    public PortableAgendaRequest Request { get; }
}

internal sealed class CalendarBrowseSnapshot<TCapture, TRow>
    where TCapture : class where TRow : class
{
    internal CalendarBrowseSnapshot(
        CalendarBrowseAttempt<TCapture> attempt,
        CalendarBrowsePhase phase,
        CalendarReadResult<TRow>? result,
        object? originalFailure)
    {
        Attempt = attempt;
        Phase = phase;
        Result = result;
        OriginalFailure = originalFailure;
    }

    public CalendarBrowseAttempt<TCapture> Attempt { get; }
    public CalendarBrowsePhase Phase { get; }
    public CalendarReadResult<TRow>? Result { get; }
    public object? OriginalFailure { get; }
}

internal sealed class CalendarBrowseState<TCapture, TRow>
    where TCapture : class where TRow : class
{
    private CalendarBrowseAttempt<TCapture>? _currentAttempt;
    private CalendarBrowseSnapshot<TCapture, TRow>? _snapshot;
    private bool _closed;

    public CalendarBrowseSnapshot<TCapture, TRow>? Snapshot => _snapshot;
    public CalendarBrowsePhase Phase => _closed ? CalendarBrowsePhase.Closed
        : _snapshot?.Phase ?? CalendarBrowsePhase.Unavailable;

    public CalendarBrowseAttempt<TCapture> Begin(TCapture capturedOriginal, PortableAgendaRequest request)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        _currentAttempt = null;
        _snapshot = null;
        ArgumentNullException.ThrowIfNull(capturedOriginal);
        ArgumentNullException.ThrowIfNull(request);
        var attempt = new CalendarBrowseAttempt<TCapture>(this, capturedOriginal, request);
        _snapshot = new CalendarBrowseSnapshot<TCapture, TRow>(attempt, CalendarBrowsePhase.Loading, null, null);
        _currentAttempt = attempt;
        return attempt;
    }

    public bool IsCurrent(CalendarBrowseAttempt<TCapture>? attempt) => !_closed && attempt is not null
        && ReferenceEquals(attempt.Owner, this) && ReferenceEquals(_currentAttempt, attempt);

    public bool TryApply(CalendarBrowseAttempt<TCapture>? attempt, CalendarReadResult<TRow> result)
    {
        if (attempt is null || !IsLoading(attempt))
            return false;
        ArgumentNullException.ThrowIfNull(result);
        if (result.Count > attempt.Request.Configuration.MaximumRows)
            throw new ArgumentException("The result exceeds this original request limit.", nameof(result));
        var phase = result.Coverage == CalendarReadCoverage.Complete
            ? CalendarBrowsePhase.Ready : CalendarBrowsePhase.Partial;
        _snapshot = new CalendarBrowseSnapshot<TCapture, TRow>(attempt, phase, result, null);
        return true;
    }

    public bool TryFail(
        CalendarBrowseAttempt<TCapture>? attempt,
        object? originalFailure,
        CalendarBrowsePhase phase = CalendarBrowsePhase.Error)
    {
        if (attempt is null || !IsLoading(attempt))
            return false;
        if (phase is not (CalendarBrowsePhase.Error or CalendarBrowsePhase.Cancelled or CalendarBrowsePhase.Unavailable))
            throw new ArgumentOutOfRangeException(nameof(phase));
        if (phase != CalendarBrowsePhase.Unavailable)
            ArgumentNullException.ThrowIfNull(originalFailure);
        _snapshot = new CalendarBrowseSnapshot<TCapture, TRow>(attempt, phase, null, originalFailure);
        return true;
    }

    public void Close()
    {
        _currentAttempt = null;
        _snapshot = null;
        _closed = true;
    }

    private bool IsLoading(CalendarBrowseAttempt<TCapture>? attempt)
        => IsCurrent(attempt) && _snapshot?.Phase == CalendarBrowsePhase.Loading;
}
#endif
