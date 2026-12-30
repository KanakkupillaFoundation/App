using Microsoft.Extensions.DependencyInjection;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Innvt.Framework.Core.Lifetime;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using PresentationVisitSnapshot = Kanakkupilla.UI.Services.PresentationVisitSnapshot;

namespace Kanakkupilla.UI.ViewModels;

public partial class AccountWorkspaceDetailViewModel : ObservableObject
{
    private readonly IAccountWorkspaceService _workspace;
    private readonly INavigationService _navigation;
    private readonly ILiveExchangeRateSession? _liveRates;
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private readonly ObservablePublication<AccountWorkspaceDetailPresentation> _publication;
    private readonly List<Exception> _publicationFailures = [];
    private readonly List<(IAccountDetailPresentationView View, object Binding)> _heldViews = [];
    private AccountVisitWork _work;
    private long _requestVersion;
    private IAccountDetailPresentationView? _view;
    private object? _viewBinding;
    private DetailInvocation? _commandInvocation;

    public AccountWorkspaceDetailPresentation Presentation => _publication.Value;
    public Guid AccountId => Presentation.AccountId;
    public string AccountName => Presentation.AccountName;
    public string AccountTypeText => Presentation.AccountTypeText;
    public string ReportRoleText => Presentation.ReportRoleText;
    public string CurrentBalanceText => Presentation.CurrentBalanceText;
    public string PreferredBalanceText => Presentation.PreferredBalanceText;
    public string ExchangeRateProvenanceText => Presentation.ExchangeRateProvenanceText;
    public bool HasPreferredBalanceText => Presentation.HasPreferredBalanceText;
    public string TrendPeriodText => Presentation.TrendPeriodText;
    public string OpeningBalanceText => Presentation.OpeningBalanceText;
    public string ClosingBalanceText => Presentation.ClosingBalanceText;
    public string NetChangeText => Presentation.NetChangeText;
    public string RangeText => Presentation.RangeText;
    public string FutureDatedStatusText => Presentation.FutureDatedStatusText;
    public bool HasFutureDatedEntries => Presentation.HasFutureDatedEntries;
    public string ThresholdStateText => Presentation.ThresholdStateText;
    public bool MinimumThresholdEnabled { get => Presentation.MinimumThresholdEnabled; set => Presentation.MinimumThresholdEnabled = value; }
    public string MinimumThresholdText { get => Presentation.MinimumThresholdText; set => Presentation.MinimumThresholdText = value; }
    public bool MaximumThresholdEnabled { get => Presentation.MaximumThresholdEnabled; set => Presentation.MaximumThresholdEnabled = value; }
    public string MaximumThresholdText { get => Presentation.MaximumThresholdText; set => Presentation.MaximumThresholdText = value; }
    public string ThresholdStatusText => Presentation.ThresholdStatusText;
    public string ActivityStatusText => Presentation.ActivityStatusText;
    public bool IsActivityEmpty => Presentation.IsActivityEmpty;
    public bool IsArchived => Presentation.IsArchived;
    public bool IsLoading => Presentation.IsLoading;
    public AccountTrendRangeChoice? SelectedRangeChoice { get => Presentation.SelectedRangeChoice; set => Presentation.SelectedRangeChoice = value; }
    public bool CanChangeActiveAccount => !IsArchived;
    public bool CanRestore => IsArchived;
    public ReadOnlyObservableCollection<decimal> TrendBalances => Presentation.TrendBalances;
    public ReadOnlyObservableCollection<AccountActivityItemViewModel> RecentActivity => Presentation.RecentActivity;
    public IReadOnlyList<AccountTrendRangeChoice> RangeChoices { get; } =
    [
        new(AccountTrendRange.ThirtyDays, "30 days"),
        new(AccountTrendRange.NinetyDays, "90 days"),
        new(AccountTrendRange.TwelveMonths, "12 months"),
        new(AccountTrendRange.All, "All activity"),
    ];

    public AccountWorkspaceDetailViewModel(
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IAccountWorkspaceService workspace,
        INavigationService navigation, ILiveExchangeRateSession? liveRates = null)
    {
        _workspace = workspace;
        _navigation = navigation;
        _liveRates = liveRates;
        _work = CreateVisit();
        _publication = new(this, new(this, new() { SelectedRangeChoice = RangeChoices[1] }));
    }

    private AccountVisitWork CreateVisit()
    {
        var work = new AccountVisitWork();
        work.RateBinding = new LiveExchangeRateVisitBinding(_liveRates,
            () => RefreshPreferredValuationAsync(work), work.Run);
        return work;
    }

    private bool IsCurrent(AccountVisitWork work, PresentationVisitSnapshot visit)
        => ReferenceEquals(_work, work) && !work.IsClosing && work.Visit.IsCurrent(visit);
    private bool IsCurrent(AccountVisitWork work) => IsCurrent(work, work.Visit.Capture());

    private DetailOrigin BeginRequest(AccountVisitWork work, Guid accountId, AccountTrendRangeChoice? range)
    {
        var stamp = _publication.Begin(this); // Invalidate before changing the original request.
        var request = ++_requestVersion;
        return new(work, work.Visit.Capture(), accountId, request, range, stamp);
    }

    private bool Original(DetailOrigin origin, bool requireAccount = true)
        => _heldViews.Count == 0 && IsCurrent(origin.Work, origin.Visit) && origin.Request == _requestVersion &&
           (!requireAccount || AccountId == origin.AccountId) &&
           (!requireAccount || ReferenceEquals(SelectedRangeChoice, origin.Range));

    internal bool OwnsInput(AccountWorkspaceDetailPresentation root)
    {
        var view = _view;
        var binding = _viewBinding;
        bool Current() => _publication.IsOpen && root.Origin is { } origin &&
            ReferenceEquals(Presentation, root) && _publication.IsCurrentValue(this, root.Identity) &&
            _publication.IsCurrent(this, origin.Stamp) && Original(origin) &&
            ReferenceEquals(root.InputBinding, binding) && ReferenceEquals(_viewBinding, binding) && ReferenceEquals(_view, view);
        if (!Current()) return false;
        if (view is not null && (binding is null || !view.Owns(this, binding))) return false;
        // The native ownership check is borrowed: finish with pure original authority checks.
        return Current();
    }

    private bool OwnsAction(AccountWorkspaceDetailPresentation root, bool inputs)
        => root.Origin is { } origin && _publication.IsOpen && Original(origin) &&
           _publication.IsCurrent(this, origin.Stamp) && ReferenceEquals(root.InputBinding, _viewBinding) &&
           (!inputs || Presentation.Data.InputVersion == root.Data.InputVersion);

    internal void ChangeInput(AccountWorkspaceDetailPresentation root, Func<AccountDetailData, AccountDetailData> change, bool reload)
    {
        if (!OwnsInput(root)) return;
        var origin = root.Origin!;
        AccountTrendRangeChoice? acceptedRange = null;
        var outcome = Publish(origin, entry =>
        {
            var changed = change(entry.Data);
            acceptedRange = changed.SelectedRangeChoice;
            return changed == entry.Data ? entry : entry with { Data = changed with { InputVersion = entry.Data.InputVersion + 1 } };
        }, requireAccount: false, stillOriginal: () => Original(origin, false) && AccountId == origin.AccountId);
        if (reload && (outcome is ObservablePublicationResult.Committed or ObservablePublicationResult.CommittedThenInvalidated) &&
            _publication.IsOpen && Original(origin, false) && AccountId == origin.AccountId &&
            _publication.IsCurrent(this, origin.Stamp))
        {
            // The accepted input has changed the range axis; never reacquire a replacement visit.
            var current = Presentation;
            if (ReferenceEquals(current.Origin?.Work, origin.Work) && ReferenceEquals(current.SelectedRangeChoice, acceptedRange))
                _ = origin.Work.Run(() => LoadBodyAsync(origin.Work));
        }
    }

    public Task ConfigureAndLoadAsync(Guid accountId, AccountTrendRange range = AccountTrendRange.NinetyDays)
    {
        var old = _work;
        var oldRoot = Presentation;
        var next = CreateVisit();
        var retirement = RetireBacking(oldRoot);
        _work = next; // Own field only, after the old cohort is already closed/safe.
        // Cache and retain the original departure before any retirement notification can reenter.
        next.RetainRetirement(old.PrepareDeparture());
        CompleteDeparture(old, oldRoot, retirement);
        if (!IsCurrent(next)) return Task.CompletedTask;
        return next.Run(() =>
        {
            next.RateBinding!.Attach();
            if (!IsCurrent(next)) return Task.CompletedTask;
            var choice = RangeChoices.First(item => item.Value == range);
            var origin = BeginRequest(next, accountId, choice);
            Publish(origin, entry => entry with
            {
                Data = entry.Data with { AccountId = accountId, SelectedRangeChoice = choice },
            }, requireAccount: false);
            return Original(origin) && _publication.IsCurrent(this, origin.Stamp)
                ? LoadBodyAsync(next) : Task.CompletedTask;
        });
    }

    public Task ClearForDepartureAsync()
    {
        var work = _work;
        // A repeated departure must return the already owned result without creating a new
        // backing root or appending a notification failure after that result has settled.
        if (work.IsClosing) return work.PrepareDeparture();
        var root = Presentation;
        var retirement = RetireBacking(root);
        work.PrepareDeparture();
        return CompleteDeparture(work, root, retirement);
    }

    private Task CompleteDeparture(AccountVisitWork work, AccountWorkspaceDetailPresentation old, Retirement retirement)
        => work.CompleteDeparture(() =>
        {
            // CompleteDeparture establishes its cached cleanup boundary before this callout.
            work.Cleanup(() => NotifyRetirement(retirement));
            work.Cleanup(work.Visit.Leave);
            work.Cleanup(() => work.RateBinding?.Dispose());
            work.Cleanup(() => ClearReplacedCollections(old));
        });

    [RelayCommand]
    public Task LoadAsync()
    {
        var work = _work;
        return IsCurrent(work) && AccountId != Guid.Empty && _publication.IsOpen
            ? work.Run(() => LoadBodyAsync(work)) : Task.CompletedTask;
    }

    private async Task LoadBodyAsync(AccountVisitWork work)
    {
        if (!IsCurrent(work) || AccountId == Guid.Empty || !_publication.IsOpen) return;
        var origin = BeginRequest(work, AccountId, SelectedRangeChoice);
        var range = origin.Range?.Value ?? AccountTrendRange.NinetyDays;
        Publish(origin, entry => entry with { Data = entry.Data with { IsLoading = true } });
        if (!Original(origin) || !_publication.IsCurrent(this, origin.Stamp)) return;
        var entered = false;
        Exception? handled = null;
        Exception? first = null;
        var cleanup = new List<Exception>();
        try
        {
            await _loadGate.WaitAsync(origin.Visit.Token);
            entered = true;
            if (Original(origin) && _publication.IsCurrent(this, origin.Stamp))
            {
                var detail = await _workspace.GetDetailAsync(origin.AccountId, range, origin.Visit.Token);
                if (Original(origin) && _publication.IsCurrent(this, origin.Stamp))
                    Publish(origin, entry => detail is null
                        ? entry with { Data = entry.Data with { ActivityStatusText = "This account was not found.", IsActivityEmpty = true } }
                        : entry with { Data = MapDetail(entry.Data, detail) });
            }
        }
        catch (OperationCanceledException) when (origin.Visit.Token.IsCancellationRequested) { }
        catch (Exception error)
        {
            handled = error;
            if (_publicationFailures.Contains(error)) first = error;
            else try
                {
                    if (Original(origin) && _publication.IsCurrent(this, origin.Stamp))
                    {
                        var message = ReadErrorMessage(error);
                        Publish(origin, entry => entry with { Data = entry.Data with { ActivityStatusText = message } });
                    }
                }
                catch (Exception presentation) { first = error; cleanup.Add(presentation); }
        }
        finally
        {
            try { if (entered) _loadGate.Release(); } catch (Exception failure) { cleanup.Add(failure); }
            try
            {
                if (Original(origin) && _publication.IsCurrent(this, origin.Stamp))
                    Publish(origin, entry => entry with { Data = entry.Data with { IsLoading = false } });
            }
            catch (Exception failure) { cleanup.Add(failure); }
        }
        if (cleanup.Count != 0) first ??= handled;
        AccountVisitWork.RethrowBodyAndCleanup(first, cleanup);
    }

    [RelayCommand]
    private void AddTransaction(AccountWorkspaceDetailPresentation? root)
    {
        root ??= Presentation;
        if (!OwnsInput(root)) return;
        var id = root.AccountId;
        _navigation.NavigateTo<AddEditTransactionViewModel>(viewModel => viewModel.SelectedAccountId = id);
    }

    [RelayCommand]
    private void EditAccount(AccountWorkspaceDetailPresentation? root)
    {
        root ??= Presentation;
        if (!OwnsInput(root)) return;
        var id = root.AccountId;
        var name = root.AccountName;
        var type = root.Data.AccountType;
        _navigation.NavigateTo<AddEditAccountViewModel>(viewModel =>
        {
            viewModel.EditingId = id;
            viewModel.Name = name;
            viewModel.AccountType = type;
        });
    }

    [RelayCommand]
    private Task SaveThresholdsAsync(AccountWorkspaceDetailPresentation? root)
    {
        root ??= Presentation;
        if (!OwnsInput(root)) return Task.CompletedTask;
        var original = root;
        return RunProducer(original, DetailAction.Save, () => SaveThresholdsBodyAsync(original));
    }

    private Task RunProducer(AccountWorkspaceDetailPresentation root, DetailAction action, Func<Task> producer)
    {
        if (_commandInvocation is { Consumed: false } invocation && invocation.Action == action && ReferenceEquals(invocation.Root, root))
        {
            invocation.Consumed = true;
            var actual = producer();
            invocation.Actual = actual;
            return actual;
        }
        return root.Origin!.Work.Run(producer);
    }

    internal Task RunBoundCommand(AccountWorkspaceDetailPresentation root, DetailAction action,
        IAsyncRelayCommand shared, bool useExecute)
    {
        if (!OwnsInput(root)) return Task.CompletedTask;
        var work = root.Origin!.Work;
        var invocation = new DetailInvocation(root, action, _commandInvocation);
        _commandInvocation = invocation;
        try
        {
            Exception? tail = null;
            var actual = work.Run(() =>
            {
                try
                {
                    if (!useExecute) return shared.ExecuteAsync(root);
                    shared.Execute(root);
                    return invocation.Actual ?? shared.ExecutionTask ??
                        throw new InvalidOperationException("The original Detail command returned no Task.");
                }
                catch (Exception failure) when (invocation.Actual is not null)
                {
                    tail = failure;
                    work.Cleanup(() => System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw());
                    return invocation.Actual;
                }
            });
            if (tail is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(tail).Throw();
            return actual;
        }
        finally
        {
            if (ReferenceEquals(_commandInvocation, invocation)) _commandInvocation = invocation.Previous;
        }
    }

    private sealed class DetailInvocation(AccountWorkspaceDetailPresentation root, DetailAction action, DetailInvocation? previous)
    {
        internal AccountWorkspaceDetailPresentation Root { get; } = root;
        internal DetailAction Action { get; } = action;
        internal DetailInvocation? Previous { get; } = previous;
        internal bool Consumed { get; set; }
        internal Task? Actual { get; set; }
    }

    private async Task SaveThresholdsBodyAsync(AccountWorkspaceDetailPresentation root)
    {
        var origin = root.Origin!;
        var data = root.Data; // Capture all real inputs before the first status callback.
        bool Current() => OwnsAction(root, inputs: true);
        if (!Current()) return;
        Publish(origin, entry => entry with { Data = entry.Data with { ThresholdStatusText = string.Empty } }, stillOriginal: Current);
        if (!Current()) return;
        if (!TryParseThreshold(origin, data.MinimumThresholdEnabled, data.MinimumThresholdText, "minimum", out var minimum) ||
            !TryParseThreshold(origin, data.MaximumThresholdEnabled, data.MaximumThresholdText, "maximum", out var maximum) || !Current()) return;
        try
        {
            await _workspace.SaveThresholdsAsync(origin.AccountId, minimum, maximum);
            if (!Current() || !_publication.IsCurrent(this, origin.Stamp)) return;
            Publish(origin, entry => entry with { Data = entry.Data with { ThresholdStatusText = "Local balance thresholds saved." } }, stillOriginal: Current);
            if (Current() && _publication.IsCurrent(this, origin.Stamp)) await LoadBodyAsync(origin.Work);
        }
        catch (Exception error)
        {
            if (_publicationFailures.Contains(error)) throw;
            AccountVisitWork.PresentHandledError(error, () =>
            {
                if (!Current() || !_publication.IsCurrent(this, origin.Stamp)) return;
                var message = ReadErrorMessage(error);
                Publish(origin, entry => entry with { Data = entry.Data with { ThresholdStatusText = message } }, stillOriginal: Current);
            });
        }
    }

    [RelayCommand]
    private Task RestoreAsync(AccountWorkspaceDetailPresentation? root)
    {
        root ??= Presentation;
        if (!OwnsInput(root)) return Task.CompletedTask;
        var original = root;
        return RunProducer(original, DetailAction.Restore, () => RestoreBodyAsync(original));
    }

    private async Task RestoreBodyAsync(AccountWorkspaceDetailPresentation root)
    {
        var origin = root.Origin!;
        bool Current() => OwnsAction(root, inputs: false);
        if (!Current()) return;
        try
        {
            await _workspace.RestoreArchivedAsync(origin.AccountId);
            if (!Current()) return;
            Publish(origin, entry => entry with { Data = entry.Data with { ThresholdStatusText = "Account restored with its ledger history unchanged." } }, stillOriginal: Current);
            if (Current()) await LoadBodyAsync(origin.Work);
        }
        catch (Exception error)
        {
            if (_publicationFailures.Contains(error)) throw;
            AccountVisitWork.PresentHandledError(error, () =>
            {
                if (!Current()) return;
                var message = ReadErrorMessage(error);
                Publish(origin, entry => entry with { Data = entry.Data with { ThresholdStatusText = message } });
            });
        }
    }

    private async Task RefreshPreferredValuationAsync(AccountVisitWork work)
    {
        var root = Presentation;
        if (!IsCurrent(work) || root.AccountId == Guid.Empty || root.Origin is not { } origin || !_publication.IsCurrent(this, origin.Stamp)) return;
        var range = root.SelectedRangeChoice?.Value ?? AccountTrendRange.NinetyDays;
        await _loadGate.WaitAsync(origin.Visit.Token);
        Exception? first = null;
        var cleanup = new List<Exception>();
        try
        {
            if (Original(origin) && _publication.IsCurrent(this, origin.Stamp))
            {
                var detail = await _workspace.GetDetailAsync(origin.AccountId, range, origin.Visit.Token);
                if (Original(origin) && _publication.IsCurrent(this, origin.Stamp) && detail is not null)
                    Publish(origin, entry => entry with { Data = Preferred(entry.Data, detail) });
            }
        }
        catch (Exception failure) { first = failure; }
        finally { try { _loadGate.Release(); } catch (Exception failure) { cleanup.Add(failure); } }
        AccountVisitWork.RethrowBodyAndCleanup(first, cleanup);
    }

    private string ReadErrorMessage(Exception first)
    {
        var old = Presentation;
        try { return first.Message; }
        catch (Exception presentation)
        {
            FailPresentation(presentation, old, []);
            throw;
        }
    }

    private void FailPresentation(Exception first, AccountWorkspaceDetailPresentation old, List<Exception> cleanup)
    {
        // Keep raw FIRST before virtual Message, retirement notifications or collection cleanup.
        var visible = Presentation;
        try { NotifyRetirement(RetireBacking(visible)); }
        catch (Exception failure) { if (!ReferenceEquals(failure, first)) cleanup.Add(failure); }
        try { ClearReplacedCollections(old); }
        catch (Exception failure) { if (!ReferenceEquals(failure, first)) cleanup.Add(failure); }
        var error = cleanup.Count == 0 ? first : new AggregateException(new[] { first }.Concat(cleanup));
        _publicationFailures.Add(error);
        AccountVisitWork.RethrowBodyAndCleanup(error, []);
    }

    private bool TryParseThreshold(DetailOrigin origin, bool enabled, string text, string label, out decimal? value)
    {
        value = null;
        if (!enabled) return true;
        var normalized = text.Trim();
        if (!decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.CurrentCulture, out var parsed) &&
            !decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out parsed))
        {
            Publish(origin, entry => entry with { Data = entry.Data with { ThresholdStatusText = $"Enter a valid {label} balance threshold." } });
            return false;
        }
        value = parsed;
        return true;
    }

    private static AccountDetailData Preferred(AccountDetailData entry, AccountWorkspaceDetailDto detail)
        => entry with
        {
            HasPreferredBalanceText = detail.Account.Currency != detail.PreferredCurrency,
            PreferredBalanceText = detail.Account.PreferredCurrencyBalance.HasValue
                ? $"Preferred estimate {CurrencyFormatter.Format(detail.Account.PreferredCurrencyBalance.Value, detail.PreferredCurrency)}"
                : "Manual exchange rate needed",
            ExchangeRateProvenanceText = ExchangeRatePresentation.Describe(detail.ExchangeRateProvenance),
        };

    private static AccountDetailData MapDetail(AccountDetailData entry, AccountWorkspaceDetailDto detail)
    {
        var account = detail.Account;
        var trend = new ObservableCollection<decimal>(detail.TrendPoints.Select(point => point.Balance));
        var activity = new ObservableCollection<AccountActivityItemViewModel>(detail.RecentActivity.Select(MapActivity));
        return Preferred(entry, detail) with
        {
            AccountType = account.AccountType,
            AccountName = account.Name,
            AccountTypeText = FormatAccountType(account.AccountType),
            ReportRoleText = FormatReportRole(account.ReportRole),
            CurrentBalanceText = CurrencyFormatter.Format(account.CurrentBalance, account.Currency),
            IsArchived = account.IsArchived,
            TrendPeriodText = $"{detail.StartDate:dd MMM yyyy} to {detail.EndDate:dd MMM yyyy}",
            OpeningBalanceText = CurrencyFormatter.Format(detail.OpeningBalance, account.Currency),
            ClosingBalanceText = CurrencyFormatter.Format(detail.ClosingBalance, account.Currency),
            NetChangeText = FormatSigned(detail.NetChange, account.Currency),
            RangeText = $"Lowest {CurrencyFormatter.Format(detail.LowestBalance, account.Currency)} · Highest {CurrencyFormatter.Format(detail.HighestBalance, account.Currency)}",
            HasFutureDatedEntries = detail.FutureDatedEntryCount > 0,
            FutureDatedStatusText = detail.FutureDatedEntryCount > 0
                ? $"{detail.FutureDatedEntryCount} future-dated ledger entr{(detail.FutureDatedEntryCount == 1 ? "y is" : "ies are")} included in the current balance but not this through-today trend."
                : string.Empty,
            Trend = trend,
            TrendView = new(trend),
            Activity = activity,
            ActivityView = new(activity),
            MinimumThresholdEnabled = account.MinimumBalanceThreshold.HasValue,
            MinimumThresholdText = account.MinimumBalanceThreshold?.ToString(CultureInfo.CurrentCulture) ?? string.Empty,
            MaximumThresholdEnabled = account.MaximumBalanceThreshold.HasValue,
            MaximumThresholdText = account.MaximumBalanceThreshold?.ToString(CultureInfo.CurrentCulture) ?? string.Empty,
            ThresholdStateText = FormatThresholdState(account),
            IsActivityEmpty = activity.Count == 0,
            ActivityStatusText = activity.Count == 0 ? "No canonical ledger activity for this account yet." : "Latest immutable ledger evidence",
        };
    }

    private ObservablePublicationResult Publish(DetailOrigin origin,
        Func<AccountWorkspaceDetailPresentation, AccountWorkspaceDetailPresentation> prepare,
        bool requireAccount = true, Func<bool>? stillOriginal = null)
    {
        var binding = _viewBinding;
        var old = Presentation;
        var notices = Array.Empty<string>();
        object? entryIdentity = null;
        bool Current() => ReferenceEquals(_viewBinding, binding) && Original(origin, requireAccount) && (stillOriginal?.Invoke() ?? true);
        try
        {
            var result = _publication.TryPublish(this, origin.Stamp, entry =>
            {
                entryIdentity = _publication.ValueIdentity;
                var prepared = prepare(entry);
                var candidate = prepared with
                {
                    Origin = origin with { Range = prepared.SelectedRangeChoice },
                    InputBinding = binding,
                };
                notices = Notices(entry.Data, candidate.Data).Append(nameof(Presentation)).ToArray();
                return candidate;
            }, [nameof(Presentation)], Current,
            (a, b) => a.Data == b.Data && a.Origin == b.Origin && ReferenceEquals(a.InputBinding, b.InputBinding),
            _ =>
            {
                foreach (var name in notices)
                {
                    if (!_publication.IsCurrent(this, origin.Stamp) || !_publication.IsCurrentValue(this, entryIdentity) || !Current()) break;
                    OnPropertyChanging(name);
                    if (!_publication.IsCurrent(this, origin.Stamp) || !_publication.IsCurrentValue(this, entryIdentity) || !Current()) break;
                }
            },
            _ =>
            {
                var root = Presentation;
                var identity = _publication.ValueIdentity;
                root.Identity = identity;
                Handover(root, identity);
                foreach (var name in notices)
                {
                    if (!_publication.IsCurrent(this, origin.Stamp) || !_publication.IsCurrentValue(this, identity) || !Current()) break;
                    OnPropertyChanged(name);
                    if (!_publication.IsCurrent(this, origin.Stamp) || !_publication.IsCurrentValue(this, identity) || !Current()) break;
                }
            });
            if (result is ObservablePublicationResult.Committed or ObservablePublicationResult.CommittedThenInvalidated)
                ClearReplacedCollections(old);
            return result;
        }
        catch (Exception first)
        {
            // Core closes on a raw borrowed failure; install safe backing before cleanup.
            FailPresentation(first, old, []);
            throw;
        }
    }

    private Retirement RetireBacking(AccountWorkspaceDetailPresentation old)
    {
        AccountWorkspaceDetailPresentation? safe = null;
        object? identity = null;
        var failures = new List<Exception>();
        try
        {
            safe = new(this, new() { SelectedRangeChoice = old.SelectedRangeChoice }) { InputBinding = _viewBinding };
            identity = _publication.Retire(this, safe);
        }
        catch (Exception first)
        {
            failures.Add(first);
            try { identity = _publication.Retire(this); } catch (Exception cleanup) { failures.Add(cleanup); }
            safe = Presentation;
        }
        ++_requestVersion;
        safe!.Identity = identity;
        return new(safe, identity, failures);
    }

    private void NotifyRetirement(Retirement retirement)
    {
        var failures = retirement.Failures;
        if (ReferenceEquals(Presentation, retirement.Root) && _publication.IsCurrentValue(this, retirement.Identity))
        {
            try { Handover(retirement.Root, retirement.Identity); } catch (Exception failure) { failures.Add(failure); }
            foreach (var name in AllNames)
            {
                if (!ReferenceEquals(Presentation, retirement.Root) || !_publication.IsCurrentValue(this, retirement.Identity)) break;
                try { OnPropertyChanged(name); } catch (Exception failure) { failures.Add(failure); }
            }
        }
        else if (retirement.Identity is null && _view is { } view && _viewBinding is { } binding)
            try { ReleaseView(view, binding); } catch (Exception failure) { failures.Add(failure); }
        AccountVisitWork.RethrowBodyAndCleanup(null, failures);
    }

    private void ClearReplacedCollections(AccountWorkspaceDetailPresentation old)
    {
        var failures = new List<Exception>();
        if (!ReferenceEquals(old.TrendBalances, TrendBalances))
            try { old.Data.Trend.Clear(); } catch (Exception failure) { failures.Add(failure); }
        if (!ReferenceEquals(old.RecentActivity, RecentActivity))
            try { old.Data.Activity.Clear(); } catch (Exception failure) { failures.Add(failure); }
        AccountVisitWork.RethrowBodyAndCleanup(null, failures);
    }

    internal void AttachView(IAccountDetailPresentationView view, object binding)
    {
        if (_heldViews.Count != 0 || _view is not null)
            throw new InvalidOperationException("The previous Account Detail view binding has not returned.");
        _view = view;
        _viewBinding = binding;
        if (_publication.IsOpen && Presentation.Origin is { } origin)
            Publish(origin, entry => entry with { InputBinding = binding });
        else
            NotifyRetirement(RetireBacking(Presentation));
    }

    internal void ReleaseView(IAccountDetailPresentationView view, object binding)
    {
        if (!ReferenceEquals(_view, view) || !ReferenceEquals(_viewBinding, binding)) return;
        _view = null;
        _viewBinding = null;
        try { view.Detach(this, binding); }
        catch { _heldViews.Add((view, binding)); throw; }
    }

    internal void ReturnHeldView(IAccountDetailPresentationView view, object binding)
        => _heldViews.RemoveAll(item => ReferenceEquals(item.View, view) && ReferenceEquals(item.Binding, binding));

    internal bool OwnsView(IAccountDetailPresentationView view, object binding,
        AccountWorkspaceDetailPresentation root, object identity)
        => ReferenceEquals(_view, view) && ReferenceEquals(_viewBinding, binding) &&
           ReferenceEquals(Presentation, root) && _publication.IsCurrentValue(this, identity);

    private void Handover(AccountWorkspaceDetailPresentation root, object? identity)
    {
        if (_view is not { } view || _viewBinding is not { } binding || identity is null) return;
        if (!OwnsView(view, binding, root, identity) || !view.Owns(this, binding) || !OwnsView(view, binding, root, identity)) return;
        try { view.Apply(this, binding, root, identity); }
        catch (Exception first)
        {
            try { ReleaseView(view, binding); } catch (Exception cleanup) { throw new AggregateException(first, cleanup); }
            throw;
        }
    }

    private sealed record Retirement(AccountWorkspaceDetailPresentation Root, object? Identity, List<Exception> Failures);
    private static readonly string[] AllNames = [nameof(AccountId), nameof(AccountName), nameof(AccountTypeText), nameof(ReportRoleText), nameof(CurrentBalanceText), nameof(PreferredBalanceText), nameof(ExchangeRateProvenanceText), nameof(HasPreferredBalanceText), nameof(TrendPeriodText), nameof(OpeningBalanceText), nameof(ClosingBalanceText), nameof(NetChangeText), nameof(RangeText), nameof(FutureDatedStatusText), nameof(HasFutureDatedEntries), nameof(ThresholdStateText), nameof(MinimumThresholdEnabled), nameof(MinimumThresholdText), nameof(MaximumThresholdEnabled), nameof(MaximumThresholdText), nameof(ThresholdStatusText), nameof(ActivityStatusText), nameof(IsActivityEmpty), nameof(IsArchived), nameof(IsLoading), nameof(SelectedRangeChoice), nameof(TrendBalances), nameof(RecentActivity), nameof(CanRestore), nameof(CanChangeActiveAccount), nameof(Presentation)];
    private static IEnumerable<string> Notices(AccountDetailData a, AccountDetailData b)
    {
        if (a.AccountId != b.AccountId) yield return nameof(AccountId);
        if (a.AccountName != b.AccountName) yield return nameof(AccountName);
        if (a.AccountTypeText != b.AccountTypeText) yield return nameof(AccountTypeText);
        if (a.ReportRoleText != b.ReportRoleText) yield return nameof(ReportRoleText);
        if (a.CurrentBalanceText != b.CurrentBalanceText) yield return nameof(CurrentBalanceText);
        if (a.PreferredBalanceText != b.PreferredBalanceText) yield return nameof(PreferredBalanceText);
        if (a.ExchangeRateProvenanceText != b.ExchangeRateProvenanceText) yield return nameof(ExchangeRateProvenanceText);
        if (a.HasPreferredBalanceText != b.HasPreferredBalanceText) yield return nameof(HasPreferredBalanceText);
        if (a.TrendPeriodText != b.TrendPeriodText) yield return nameof(TrendPeriodText);
        if (a.OpeningBalanceText != b.OpeningBalanceText) yield return nameof(OpeningBalanceText);
        if (a.ClosingBalanceText != b.ClosingBalanceText) yield return nameof(ClosingBalanceText);
        if (a.NetChangeText != b.NetChangeText) yield return nameof(NetChangeText);
        if (a.RangeText != b.RangeText) yield return nameof(RangeText);
        if (a.FutureDatedStatusText != b.FutureDatedStatusText) yield return nameof(FutureDatedStatusText);
        if (a.HasFutureDatedEntries != b.HasFutureDatedEntries) yield return nameof(HasFutureDatedEntries);
        if (a.ThresholdStateText != b.ThresholdStateText) yield return nameof(ThresholdStateText);
        if (a.MinimumThresholdEnabled != b.MinimumThresholdEnabled) yield return nameof(MinimumThresholdEnabled);
        if (a.MinimumThresholdText != b.MinimumThresholdText) yield return nameof(MinimumThresholdText);
        if (a.MaximumThresholdEnabled != b.MaximumThresholdEnabled) yield return nameof(MaximumThresholdEnabled);
        if (a.MaximumThresholdText != b.MaximumThresholdText) yield return nameof(MaximumThresholdText);
        if (a.ThresholdStatusText != b.ThresholdStatusText) yield return nameof(ThresholdStatusText);
        if (a.ActivityStatusText != b.ActivityStatusText) yield return nameof(ActivityStatusText);
        if (a.IsActivityEmpty != b.IsActivityEmpty) yield return nameof(IsActivityEmpty);
        if (a.IsArchived != b.IsArchived) yield return nameof(IsArchived);
        if (a.IsLoading != b.IsLoading) yield return nameof(IsLoading);
        if (a.SelectedRangeChoice != b.SelectedRangeChoice) yield return nameof(SelectedRangeChoice);
        if (!ReferenceEquals(a.TrendView, b.TrendView)) yield return nameof(TrendBalances);
        if (!ReferenceEquals(a.ActivityView, b.ActivityView)) yield return nameof(RecentActivity);
        if (a.IsArchived != b.IsArchived) { yield return nameof(CanRestore); yield return nameof(CanChangeActiveAccount); }
    }
    private static AccountActivityItemViewModel MapActivity(AccountActivityDto activity)
    {
        var title = activity.IsOpeningBalance
            ? "Opening balance"
            : activity.CategoryDisplayName;
        var evidence = activity switch
        {
            { IsReversal: true } => $"Reversal · {activity.CorrectionReason}",
            { IsReplacement: true } => $"Replacement · {activity.CorrectionReason}",
            { IsCorrected: true } => $"Corrected · {activity.CorrectionReason}",
            { IsVoided: true } => $"Voided · {activity.CorrectionReason}",
            { TransactionType: TransactionType.Transfer, SignedMovement: < 0m } =>
                $"Transfer to {activity.TransferAccountName ?? "another account"}",
            { TransactionType: TransactionType.Transfer } =>
                $"Transfer from {activity.TransferAccountName ?? "another account"}",
            _ => activity.Note ?? activity.TransactionType.ToString(),
        };
        if (activity.IsStatementImported)
            evidence = $"{evidence} · Statement {activity.StatementReference}";
        return new AccountActivityItemViewModel(
            title,
            evidence,
            FormatSigned(activity.SignedMovement, activity.Currency),
            activity.TransactionDate.ToString("dd MMM yyyy"),
            activity.SignedMovement < 0m);
    }

    private static string FormatThresholdState(AccountWorkspaceAccountDto account)
        => account.ThresholdState switch
        {
            AccountBalanceThresholdState.Disabled => "No local balance thresholds",
            AccountBalanceThresholdState.WithinRange => "Current canonical balance is within the configured range",
            AccountBalanceThresholdState.BelowMinimum =>
                $"Current balance is below the local minimum of {CurrencyFormatter.Format(account.MinimumBalanceThreshold!.Value, account.Currency)}",
            AccountBalanceThresholdState.AboveMaximum =>
                $"Current balance is above the local maximum of {CurrencyFormatter.Format(account.MaximumBalanceThreshold!.Value, account.Currency)}",
            _ => "Balance threshold state unavailable",
        };

    private static string FormatSigned(decimal value, Currency currency)
    {
        var sign = value > 0m ? "+" : value < 0m ? "-" : string.Empty;
        return $"{sign}{CurrencyFormatter.Format(Math.Abs(value), currency)}";
    }

    private static string FormatAccountType(AccountType accountType) => accountType switch
    {
        AccountType.CreditCard => "Credit card",
        AccountType.FixedDeposit => "Fixed deposit",
        AccountType.RecurringDeposit => "Recurring deposit",
        AccountType.PostOffice => "Post office / PPF",
        AccountType.ChitFund => "Chit fund",
        _ => accountType.ToString(),
    };

    private static string FormatReportRole(AccountReportRole role) => role switch
    {
        AccountReportRole.LiquidAsset => "Liquid account · included once in account reports",
        AccountReportRole.CreditLiability => "Credit balance · signed ledger value retained",
        AccountReportRole.SavingsAsset => "Savings asset · included once in account reports",
        _ => role.ToString(),
    };
}

public sealed record AccountTrendRangeChoice(AccountTrendRange Value, string Label) : LabeledChoice(Label);

public sealed record AccountActivityItemViewModel(
    string Title,
    string Subtitle,
    string AmountText,
    string DateText,
    bool IsExpense);

internal sealed record DetailOrigin(AccountVisitWork Work, PresentationVisitSnapshot Visit, Guid AccountId,
    long Request, AccountTrendRangeChoice? Range, object Stamp);

internal sealed record AccountDetailData
{
    internal AccountType AccountType { get; init; }
    internal long InputVersion { get; init; }
    internal ObservableCollection<decimal> Trend { get; init; } = [];
    internal ObservableCollection<AccountActivityItemViewModel> Activity { get; init; } = [];
    internal ReadOnlyObservableCollection<decimal> TrendView { get; init; }
    internal ReadOnlyObservableCollection<AccountActivityItemViewModel> ActivityView { get; init; }
    internal AccountDetailData() { TrendView = new(Trend); ActivityView = new(Activity); }
    internal Guid AccountId { get; init; } = Guid.Empty;
    internal string AccountName { get; init; } = "Account";
    internal string AccountTypeText { get; init; } = string.Empty;
    internal string ReportRoleText { get; init; } = string.Empty;
    internal string CurrentBalanceText { get; init; } = string.Empty;
    internal string PreferredBalanceText { get; init; } = string.Empty;
    internal string ExchangeRateProvenanceText { get; init; } = string.Empty;
    internal bool HasPreferredBalanceText { get; init; } = false;
    internal string TrendPeriodText { get; init; } = string.Empty;
    internal string OpeningBalanceText { get; init; } = string.Empty;
    internal string ClosingBalanceText { get; init; } = string.Empty;
    internal string NetChangeText { get; init; } = string.Empty;
    internal string RangeText { get; init; } = string.Empty;
    internal string FutureDatedStatusText { get; init; } = string.Empty;
    internal bool HasFutureDatedEntries { get; init; } = false;
    internal string ThresholdStateText { get; init; } = "No local balance thresholds";
    internal bool MinimumThresholdEnabled { get; init; } = false;
    internal string MinimumThresholdText { get; init; } = string.Empty;
    internal bool MaximumThresholdEnabled { get; init; } = false;
    internal string MaximumThresholdText { get; init; } = string.Empty;
    internal string ThresholdStatusText { get; init; } = string.Empty;
    internal string ActivityStatusText { get; init; } = string.Empty;
    internal bool IsActivityEmpty { get; init; } = true;
    internal bool IsArchived { get; init; } = false;
    internal bool IsLoading { get; init; } = false;
    internal AccountTrendRangeChoice? SelectedRangeChoice { get; init; } = null;
}

/// <summary>One source-owned Detail binding root; its inputs retain their exact original context.</summary>
public sealed record AccountWorkspaceDetailPresentation
{
    private readonly AccountWorkspaceDetailViewModel _owner;
    internal AccountDetailData Data { get; init; }
    internal DetailOrigin? Origin { get; init; }
    internal object? InputBinding { get; init; }
    internal object? Identity { get; set; }
    internal AccountWorkspaceDetailPresentation(AccountWorkspaceDetailViewModel owner, AccountDetailData data)
    {
        _owner = owner; Data = data;
        AddTransactionCommand = new(owner, this, DetailAction.Add, owner.AddTransactionCommand);
        EditAccountCommand = new(owner, this, DetailAction.Edit, owner.EditAccountCommand);
        SaveThresholdsCommand = new(owner, this, DetailAction.Save, owner.SaveThresholdsCommand);
        RestoreCommand = new(owner, this, DetailAction.Restore, owner.RestoreCommand);
    }
    private AccountWorkspaceDetailPresentation(AccountWorkspaceDetailPresentation original)
    {
        _owner = original._owner; Data = original.Data;
        Origin = original.Origin; InputBinding = original.InputBinding; Identity = original.Identity;
        AddTransactionCommand = new(_owner, this, DetailAction.Add, _owner.AddTransactionCommand);
        EditAccountCommand = new(_owner, this, DetailAction.Edit, _owner.EditAccountCommand);
        SaveThresholdsCommand = new(_owner, this, DetailAction.Save, _owner.SaveThresholdsCommand);
        RestoreCommand = new(_owner, this, DetailAction.Restore, _owner.RestoreCommand);
    }
    public Guid AccountId => Data.AccountId;
    public string AccountName => Data.AccountName;
    public string AccountTypeText => Data.AccountTypeText;
    public string ReportRoleText => Data.ReportRoleText;
    public string CurrentBalanceText => Data.CurrentBalanceText;
    public string PreferredBalanceText => Data.PreferredBalanceText;
    public string ExchangeRateProvenanceText => Data.ExchangeRateProvenanceText;
    public bool HasPreferredBalanceText => Data.HasPreferredBalanceText;
    public string TrendPeriodText => Data.TrendPeriodText;
    public string OpeningBalanceText => Data.OpeningBalanceText;
    public string ClosingBalanceText => Data.ClosingBalanceText;
    public string NetChangeText => Data.NetChangeText;
    public string RangeText => Data.RangeText;
    public string FutureDatedStatusText => Data.FutureDatedStatusText;
    public bool HasFutureDatedEntries => Data.HasFutureDatedEntries;
    public string ThresholdStateText => Data.ThresholdStateText;
    public bool MinimumThresholdEnabled { get => Data.MinimumThresholdEnabled; set => _owner.ChangeInput(this, entry => entry with { MinimumThresholdEnabled = value }, reload: false); }
    public string MinimumThresholdText { get => Data.MinimumThresholdText; set => _owner.ChangeInput(this, entry => entry with { MinimumThresholdText = value }, reload: false); }
    public bool MaximumThresholdEnabled { get => Data.MaximumThresholdEnabled; set => _owner.ChangeInput(this, entry => entry with { MaximumThresholdEnabled = value }, reload: false); }
    public string MaximumThresholdText { get => Data.MaximumThresholdText; set => _owner.ChangeInput(this, entry => entry with { MaximumThresholdText = value }, reload: false); }
    public string ThresholdStatusText => Data.ThresholdStatusText;
    public string ActivityStatusText => Data.ActivityStatusText;
    public bool IsActivityEmpty => Data.IsActivityEmpty;
    public bool IsArchived => Data.IsArchived;
    public bool IsLoading => Data.IsLoading;
    public AccountTrendRangeChoice? SelectedRangeChoice { get => Data.SelectedRangeChoice; set => _owner.ChangeInput(this, entry => entry with { SelectedRangeChoice = value }, reload: true); }
    public bool CanChangeActiveAccount => !IsArchived;
    public bool CanRestore => IsArchived;
    public IReadOnlyList<AccountTrendRangeChoice> RangeChoices => _owner.RangeChoices;
    public ReadOnlyObservableCollection<decimal> TrendBalances => Data.TrendView;
    public ReadOnlyObservableCollection<AccountActivityItemViewModel> RecentActivity => Data.ActivityView;
    public AccountDetailCommand AddTransactionCommand { get; }
    public AccountDetailCommand EditAccountCommand { get; }
    public AccountDetailCommand SaveThresholdsCommand { get; }
    public AccountDetailCommand RestoreCommand { get; }
}

internal interface IAccountDetailPresentationView
{
    bool Owns(AccountWorkspaceDetailViewModel source, object binding);
    void Apply(AccountWorkspaceDetailViewModel source, object binding, AccountWorkspaceDetailPresentation root, object identity);
    void Detach(AccountWorkspaceDetailViewModel source, object binding);
}

internal enum DetailAction { Add, Edit, Save, Restore }

/// <summary>Retains real Detail input while delegating the original command family and busy state.</summary>
public sealed class AccountDetailCommand : ICommand
{
    private readonly AccountWorkspaceDetailViewModel _owner;
    private readonly AccountWorkspaceDetailPresentation _root;
    private readonly DetailAction _action;
    private readonly IRelayCommand _shared;
    internal AccountDetailCommand(AccountWorkspaceDetailViewModel owner, AccountWorkspaceDetailPresentation root,
        DetailAction action, IRelayCommand shared) => (_owner, _root, _action, _shared) = (owner, root, action, shared);
    public event EventHandler? CanExecuteChanged
    {
        add => _shared.CanExecuteChanged += value;
        remove => _shared.CanExecuteChanged -= value;
    }
    public bool CanExecute(object? parameter) => _shared.CanExecute(_root) && _owner.OwnsInput(_root);
    public void Execute(object? parameter)
    {
        if (_shared is IAsyncRelayCommand asynchronous)
            _ = _owner.RunBoundCommand(_root, _action, asynchronous, useExecute: true);
        else if (_owner.OwnsInput(_root)) _shared.Execute(_root);
    }
    public Task ExecuteAsync(object? parameter)
    {
        if (_shared is IAsyncRelayCommand asynchronous)
            return _owner.RunBoundCommand(_root, _action, asynchronous, useExecute: false);
        Execute(parameter);
        return Task.CompletedTask;
    }
}
