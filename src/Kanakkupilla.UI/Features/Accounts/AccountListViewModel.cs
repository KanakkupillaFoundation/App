using Microsoft.Extensions.DependencyInjection;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.ExceptionServices;
using Innvt.Framework.Core.Lifetime;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using PresentationVisitSnapshot = Kanakkupilla.UI.Services.PresentationVisitSnapshot;

namespace Kanakkupilla.UI.ViewModels;

public enum AccountListQueryState
{
    NotStarted,
    Loading,
    Success,
    Failure,
}

/// <summary>
/// Adaptive account workspace. Compact layouts navigate to detail; expanded layouts retain a
/// grouped master list beside the same reusable detail state.
/// </summary>
public partial class AccountListViewModel : ViewModelBase
{
    private readonly INavigationService _navigationService;
    private readonly IAccountService _accountService;
    private readonly ICurrentUserProvider _currentUser;
    private readonly IAccountWorkspaceService? _workspaceService;
    private readonly ILiveExchangeRateSession? _liveRates;
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private AccountVisitWork _work;
    private long _selectionEpoch;
    private long _loadVersion;
    private RowInvocation? _rowInvocation;

    public override string Title => "Accounts";

    private readonly ObservablePublication<AccountListPresentation> _presentation;
    private object? _publicationStamp;
    private readonly HashSet<Exception> _publicationFailures = new(ReferenceEqualityComparer.Instance);
    private IAccountListPresentationView? _view;
    private object? _viewBinding;
    private readonly List<(IAccountListPresentationView View, object Binding)> _heldViews = [];

    public AccountListPresentation Presentation => _presentation.Value;
    public AccountListQueryState QueryState => Presentation.QueryState;
    public bool HasAcceptedQuery => Presentation.HasAcceptedQuery;
    public string QueryErrorText => Presentation.QueryErrorText;
    public bool HasQueryError => Presentation.HasQueryError;
    public bool IsStale => Presentation.IsStale;
    public bool HasAccounts => Presentation.HasAccounts;
    public bool ShowInitialLoading => Presentation.ShowInitialLoading;
    public string QueryFeedbackDetailText => Presentation.QueryFeedbackDetailText;
    public bool CanRetryQuery => Presentation.CanRetryQuery;
    public IAsyncRelayCommand RetryLoadCommand => Presentation.RetryLoadCommand;
    public bool IsLoading { get => Presentation.IsLoading; set => SetValue(root => root with { IsLoading = value }, nameof(IsLoading)); }
    public bool IsEmpty { get => Presentation.IsEmpty; set => SetValue(root => root with { IsEmpty = value }, nameof(IsEmpty)); }
    public string TotalBalanceFormatted { get => Presentation.TotalBalanceFormatted; set => SetValue(root => root with { TotalBalanceFormatted = value }, nameof(TotalBalanceFormatted)); }
    public string SummaryText { get => Presentation.SummaryText; set => SetValue(root => root with { SummaryText = value }, nameof(SummaryText)); }
    public string FxCompletenessText { get => Presentation.FxCompletenessText; set => SetValue(root => root with { FxCompletenessText = value }, nameof(FxCompletenessText)); }
    public string ExchangeRateProvenanceText { get => Presentation.ExchangeRateProvenanceText; set => SetValue(root => root with { ExchangeRateProvenanceText = value }, nameof(ExchangeRateProvenanceText)); }
    public string AccountActionStatus { get => Presentation.AccountActionStatus; set => SetValue(root => root with { AccountActionStatus = value }, nameof(AccountActionStatus)); }
    public bool ShowArchived { get => Presentation.ShowArchived; set => SetShowArchived(value); }
    public bool IsExpandedWorkspace { get => Presentation.IsExpandedWorkspace; set => SetExpandedValue(value); }
    public AccountWorkspaceDetailViewModel? SelectedAccount { get => Presentation.SelectedAccount; set => SetSelectedValue(value); }
    public bool HasSelectedAccount => SelectedAccount is not null;
    public ObservableCollection<AccountCardViewModel> Accounts => Presentation.Accounts;
    public ObservableCollection<AccountGroupViewModel> Groups => Presentation.Groups;

    public AccountListViewModel(
        INavigationService navigationService,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IAccountService accountService,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] ICurrentUserProvider currentUser,
        [FromKeyedServices(LocalDataServiceKeys.Ui)] IAccountWorkspaceService? workspaceService = null,
        ILiveExchangeRateSession? liveRates = null)
    {
        _navigationService = navigationService;
        _accountService = accountService;
        _currentUser = currentUser;
        _workspaceService = workspaceService;
        _liveRates = liveRates;
        _work = CreateVisit();
        _presentation = new(this, new AccountListPresentation(this));
        _publicationStamp = _presentation.Begin(this);
    }

    private AccountVisitWork CreateVisit()
    {
        var work = new AccountVisitWork();
        work.RateBinding = new LiveExchangeRateVisitBinding(_liveRates,
            () => LoadAccountsBodyAsync(work, preserveSelectedDetail: true), work.Run);
        return work;
    }

    private bool IsCurrent(AccountVisitWork work, PresentationVisitSnapshot visit)
        => ReferenceEquals(_work, work) && !work.IsClosing && work.Visit.IsCurrent(visit);

    private bool IsCurrent(AccountVisitWork work) => IsCurrent(work, work.Visit.Capture());

    public override Task OnNavigatedToAsync()
    {
        var old = _work;
        var next = CreateVisit();
        next.RetainRetirement(old.PrepareDeparture());
        _work = next;
        CompleteDeparture(old, next);
        if (!IsCurrent(next)) return Task.CompletedTask;
        _publicationStamp = _presentation.Begin(this);
        return next.Run(() =>
        {
            next.RateBinding!.Attach();
            if (!IsCurrent(next)) return Task.CompletedTask;
            SelectedAccount = null;
            return IsCurrent(next) ? LoadAccountsBodyAsync(next) : Task.CompletedTask;
        });
    }

    public override Task OnNavigatedFromAsync()
    {
        var work = _work;
        work.PrepareDeparture();
        return CompleteDeparture(work, work);
    }

    private Task CompleteDeparture(AccountVisitWork work, AccountVisitWork visibleOwner)
        => work.CompleteDeparture(() =>
        {
            // Retain the old receivers before logical retirement or any borrowed callback.
            var old = Presentation;
            if (old.SelectedAccount is not null) work.RetainChild(old.SelectedAccount);
            if (ReferenceEquals(_work, visibleOwner))
            {
                _loadVersion++;
                _selectionEpoch++;
                work.Cleanup(() => RetirePresentation(work, old));
            }
            work.Cleanup(work.Visit.Leave);
            work.Cleanup(() => work.RateBinding?.Dispose());
            // These are OLD aliases. Failed Reset is not the current privacy-clear proof.
            work.Cleanup(old.Accounts.Clear);
            work.Cleanup(old.Groups.Clear);
        });

    public Task SetExpandedWorkspaceAsync(bool expanded)
    {
        var work = _work;
        return IsCurrent(work) ? work.Run(() => SetExpandedWorkspaceBodyAsync(work, expanded)) : Task.CompletedTask;
    }

    private async Task SetExpandedWorkspaceBodyAsync(AccountVisitWork work, bool expanded)
    {
        if (IsExpandedWorkspace == expanded) return;
        var visit = work.Visit.Capture();
        var request = _loadVersion;
        var selection = unchecked(_selectionEpoch + 1);
        var outcome = SetExpandedValue(expanded);
        if (outcome is not ObservablePublicationResult.Committed and not ObservablePublicationResult.Unchanged ||
            !IsCurrent(work, visit) || request != _loadVersion || selection != _selectionEpoch || IsExpandedWorkspace != expanded) return;
        if (expanded && SelectedAccount is null && Accounts.Count > 0)
        {
            var initial = Accounts.FirstOrDefault(account => !account.IsArchived) ?? Accounts[0];
            await SelectAccountAsync(work, initial);
        }
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAccountsAsync();

    internal bool CanRetryPresentation(AccountListPresentation snapshot)
        => ReferenceEquals(Presentation, snapshot)
            && _publicationStamp is not null
            && _presentation.IsCurrent(this, _publicationStamp)
            && IsCurrent(_work)
            && !snapshot.IsLoading
            && snapshot.QueryState == AccountListQueryState.Failure
            && (_view is null
                ? snapshot.InputBinding is null && _viewBinding is null
                : _viewBinding is not null && ReferenceEquals(snapshot.InputBinding, _viewBinding) && _view.Owns(this, _viewBinding));

    internal Task RetryLoadFromPresentationAsync(AccountListPresentation snapshot)
        => CanRetryPresentation(snapshot)
            ? LoadAccountsAsync(preserveSelectedDetail: true)
            : Task.CompletedTask;

    private Task LoadAccountsAsync(bool preserveSelectedDetail = false)
    {
        var work = _work;
        return IsCurrent(work) ? work.Run(() => LoadAccountsBodyAsync(work, preserveSelectedDetail)) : Task.CompletedTask;
    }

    private async Task LoadAccountsBodyAsync(AccountVisitWork work, bool preserveSelectedDetail = false)
    {
        var visit = work.Visit.Capture();
        if (!IsCurrent(work, visit)) return;
        var publication = _publicationStamp;
        var request = ++_loadVersion;
        var showArchived = ShowArchived;
        var selection = _selectionEpoch;
        var entered = false;
        Exception? handled = null;
        Exception? first = null;
        var cleanup = new List<Exception>();
        try
        {
            var loadingOutcome = Publish(work, publication, () => IsCurrentLoad(work, visit, request) && selection == _selectionEpoch,
                entry => entry with { IsLoading = true, QueryState = AccountListQueryState.Loading },
                entry => QueryStateNotices(
                    nameof(IsLoading), nameof(QueryState), nameof(HasQueryError),
                    nameof(ShowInitialLoading), nameof(QueryFeedbackDetailText),
                    nameof(CanRetryQuery), nameof(RetryLoadCommand)));
            if (loadingOutcome is not ObservablePublicationResult.Committed and not ObservablePublicationResult.Unchanged)
                return;
            if (IsCurrentLoad(work, visit, request) && selection == _selectionEpoch)
            {
                await _loadGate.WaitAsync(visit.Token);
                entered = true;
                if (IsCurrentLoad(work, visit, request))
                    await LoadAccountsCoreAsync(work, publication, visit, request, selection, showArchived, preserveSelectedDetail);
            }
        }
        catch (OperationCanceledException) when (visit.Token.IsCancellationRequested) { }
        catch (Exception error) when (_publicationFailures.Contains(error)) { first = error; }
        catch (Exception error)
        {
            handled = error;
            try
            {
                if (IsCurrentLoad(work, visit, request)) Publish(work, publication, () => IsCurrentLoad(work, visit, request),
                    entry => entry with
                    {
                        QueryState = AccountListQueryState.Failure,
                        QueryErrorText = error.Message,
                        IsStale = entry.HasAcceptedQuery && entry.Accounts.Count > 0,
                        IsEmpty = false,
                    },
                    entry => QueryStateNotices(
                        nameof(QueryState), nameof(QueryErrorText), nameof(HasQueryError),
                        nameof(IsStale), nameof(IsEmpty), nameof(QueryFeedbackDetailText),
                        nameof(CanRetryQuery), nameof(RetryLoadCommand)));
            }
            catch (Exception presentation) { first = error; cleanup.Add(presentation); }
        }
        finally
        {
            try { if (entered) _loadGate.Release(); }
            catch (Exception failure) { cleanup.Add(failure); }
            try
            {
                if (IsCurrentLoad(work, visit, request)) Publish(work, publication, () => IsCurrentLoad(work, visit, request),
                    entry => entry with { IsLoading = false },
                    entry => QueryStateNotices(
                        nameof(IsLoading), nameof(ShowInitialLoading),
                        nameof(CanRetryQuery), nameof(RetryLoadCommand)));
            }
            catch (Exception failure) { cleanup.Add(failure); }
        }
        if (cleanup.Count != 0) first ??= handled;
        AccountVisitWork.RethrowBodyAndCleanup(first, cleanup);
    }

    private bool IsCurrentLoad(AccountVisitWork work, PresentationVisitSnapshot visit, long request)
        => IsCurrent(work, visit) && request == _loadVersion;

    private async Task LoadAccountsCoreAsync(AccountVisitWork work, object? publication, PresentationVisitSnapshot visit, long request, long selection, bool showArchived,
        bool preserveSelectedDetail)
    {
        if (_workspaceService is null)
        {
            await LoadLegacyAccountsAsync(work, publication, visit, request, selection);
            return;
        }

        var workspace = await _workspaceService.GetWorkspaceAsync(showArchived, visit.Token);
        if (!IsCurrentLoad(work, visit, request) || showArchived != ShowArchived)
            return;
        var before = Presentation;
        if (before.SelectedAccount is not null) work.RetainChild(before.SelectedAccount);
        var outcome = Publish(work, publication,
            () => IsCurrentLoad(work, visit, request) && selection == _selectionEpoch && showArchived == ShowArchived,
            entry =>
            {
                var groups = MapWorkspaceGroups(workspace);
                var cards = groups.SelectMany(group => group.Accounts).ToArray();
                return WithCards(entry with
                {
                    QueryState = AccountListQueryState.Success,
                    HasAcceptedQuery = true,
                    IsStale = false,
                    QueryErrorText = string.Empty,
                    TotalBalanceFormatted = workspace.ActiveTotalInPreferredCurrency.HasValue
                        ? CurrencyFormatter.Format(workspace.ActiveTotalInPreferredCurrency.Value, workspace.PreferredCurrency) : "Incomplete total",
                    SummaryText = $"{workspace.ActiveAccountCount} active · {workspace.ArchivedAccountCount} archived",
                    FxCompletenessText = FormatMissingRates(workspace.MissingExchangeRates),
                    ExchangeRateProvenanceText = ExchangeRatePresentation.Describe(workspace.ExchangeRateProvenance),
                    IsEmpty = cards.Length == 0,
                    SelectedAccount = cards.Length == 0 ? null : entry.SelectedAccount,
                }, cards, groups);
            }, entry => AllNotices(), handlePreparationFailure: true);
        if (outcome is not ObservablePublicationResult.Committed and not ObservablePublicationResult.Unchanged) return;
        ClearReplacedCollections(work, before);
        if (before.SelectedAccount is not null && !ReferenceEquals(before.SelectedAccount, SelectedAccount)) work.RetireChild(before.SelectedAccount);
        if (!IsCurrentLoad(work, visit, request) || selection != _selectionEpoch || showArchived != ShowArchived) return;
        if (IsExpandedWorkspace && Accounts.Count > 0)
        {
            var selectedId = SelectedAccount?.AccountId;
            var card = Accounts.FirstOrDefault(account => account.Id == selectedId) ??
                Accounts.FirstOrDefault(account => !account.IsArchived) ?? Accounts[0];
            if (!preserveSelectedDetail || SelectedAccount?.AccountId != card.Id)
                await SelectAccountAsync(work, card);
        }
        else if (Accounts.Count == 0) SetSelectedValue(null);
    }

    private async Task LoadLegacyAccountsAsync(AccountVisitWork work, object? publication, PresentationVisitSnapshot visit, long request, long selection)
    {
        var accounts = await _accountService.GetAllAsync(visit.Token);
        if (!IsCurrentLoad(work, visit, request)) return;
        var totalBalance = await _accountService.GetTotalBalanceAsync(visit.Token);
        if (!IsCurrentLoad(work, visit, request)) return;
        var currency = await _currentUser.GetPreferredCurrencyAsync(visit.Token);
        if (!IsCurrentLoad(work, visit, request)) return;
        var before = Presentation;
        if (before.SelectedAccount is not null) work.RetainChild(before.SelectedAccount);
        var outcome = Publish(work, publication, () => IsCurrentLoad(work, visit, request) && selection == _selectionEpoch, entry =>
        {
            var cards = accounts.Select(MapLegacyCard).ToArray();
            return WithCards(entry with
            {
                QueryState = AccountListQueryState.Success,
                HasAcceptedQuery = true,
                IsStale = false,
                QueryErrorText = string.Empty,
                TotalBalanceFormatted = CurrencyFormatter.Format(totalBalance, currency),
                SummaryText = $"{cards.Length} active",
                FxCompletenessText = string.Empty,
                ExchangeRateProvenanceText = ExchangeRatePresentation.Describe(null),
                IsEmpty = cards.Length == 0,
                SelectedAccount = cards.Length == 0 ? null : entry.SelectedAccount,
            }, cards, cards.Length == 0 ? [] : [new AccountGroupViewModel("Accounts", string.Empty, string.Empty, cards)]);
        }, entry => AllNotices(), handlePreparationFailure: true);
        if (outcome is ObservablePublicationResult.Committed)
        {
            ClearReplacedCollections(work, before);
            if (before.SelectedAccount is not null && !ReferenceEquals(before.SelectedAccount, SelectedAccount)) work.RetireChild(before.SelectedAccount);
        }
    }

    [RelayCommand]
    private Task ViewDetailsAsync(AccountCardViewModel account)
    {
        var prior = ViewDetailsCommand.ExecutionTask;
        var row = TakeRowInvocation(account, AccountRowAction.Details);
        var work = row?.Work ?? _work;
        if (row is not null ? !IsCurrentRow(row) : !IsCurrent(work)) return prior ?? Task.CompletedTask;
        return row is null
            ? work.Run(() => ViewDetailsBodyAsync(work, account))
            : NoteReturnedRowTask(row, ViewDetailsBodyAsync(work, account));
    }

    private async Task ViewDetailsBodyAsync(AccountVisitWork work, AccountCardViewModel account)
    {
        if (!IsCurrent(work) || !ContainsCard(Presentation, account)) return;
        if (IsExpandedWorkspace && _workspaceService is not null)
        {
            await SelectAccountAsync(work, account);
            return;
        }

        _navigationService.NavigateTo<AccountDetailViewModel>(viewModel =>
            viewModel.Configure(account.Id));
    }

    [RelayCommand]
    private void AddAccount() => _navigationService.NavigateTo<AddEditAccountViewModel>();

    [RelayCommand]
    private void EditAccount(AccountCardViewModel account)
    {
        var row = TakeRowInvocation(account, AccountRowAction.Edit);
        if (row is not null && !IsCurrentRow(row)) return;
        _navigationService.NavigateTo<AddEditAccountViewModel>(viewModel =>
        {
            viewModel.EditingId = account.Id;
            viewModel.Name = account.Name;
            viewModel.AccountType = account.AccountType;
        });
    }

    [RelayCommand]
    private Task ArchiveAccountAsync(Guid id)
        => RunAccountMutationAsync(async () =>
        {
            await _accountService.ArchiveAsync(id);
            return "Account archived locally with its ledger history unchanged.";
        });

    [RelayCommand]
    private Task ChangeLifecycleAsync(AccountCardViewModel account)
    {
        var prior = ChangeLifecycleCommand.ExecutionTask;
        var row = TakeRowInvocation(account, AccountRowAction.Lifecycle);
        var work = row?.Work ?? _work;
        if (row is not null ? !IsCurrentRow(row) : !IsCurrent(work) || !ContainsCard(Presentation, account))
            return prior ?? Task.CompletedTask;
        return row is null
            ? work.Run(() => ChangeLifecycleBodyAsync(work, account))
            : NoteReturnedRowTask(row, ChangeLifecycleBodyAsync(work, account));
    }

    [RelayCommand]
    private Task DeleteAccountAsync(AccountCardViewModel account)
    {
        var prior = DeleteAccountCommand.ExecutionTask;
        var row = TakeRowInvocation(account, AccountRowAction.Delete);
        var work = row?.Work ?? _work;
        if (row is not null ? !IsCurrentRow(row) : !IsCurrent(work)) return prior ?? Task.CompletedTask;
        return row is null
            ? work.Run(() => DeleteAccountBodyAsync(work, account))
            : NoteReturnedRowTask(row, DeleteAccountBodyAsync(work, account));
    }

    private async Task DeleteAccountBodyAsync(AccountVisitWork work, AccountCardViewModel account)
    {
        if (!IsCurrent(work) || !ContainsCard(Presentation, account)) return;
        if (!account.IsDeletePending)
        {
            var visit = work.Visit.Capture();
            var selection = _selectionEpoch;
            var request = _loadVersion;
            Publish(work, _publicationStamp, () => IsCurrent(work, visit) && request == _loadVersion && selection == _selectionEpoch && ContainsCard(Presentation, account),
                entry => WithFlags(entry with
                {
                    AccountActionStatus = $"Confirm removal of {account.Name}. Accounts with financial history are archived to preserve the ledger."
                }, card => new AccountCardFlags(GetFlags(entry, card).IsSelected, ReferenceEquals(card, account))),
                entry => CardNotices(entry.Accounts, selected: false, delete: true, nameof(AccountActionStatus)));
            return;
        }

        var id = account.Id;
        var name = account.Name;
        await RunAccountMutationBodyAsync(work, async () =>
        {
            var result = await _accountService.DeleteAsync(id);
            return result == AccountDeletionResult.Deleted
                ? $"{name} deleted locally."
                : $"{name} has financial history and was archived instead.";
        });
    }

    private Task RunAccountMutationAsync(Func<Task<string?>> mutation)
    {
        var work = _work;
        return IsCurrent(work) ? work.Run(() => RunAccountMutationBodyAsync(work, mutation)) : Task.CompletedTask;
    }

    private async Task RunAccountMutationBodyAsync(AccountVisitWork work, Func<Task<string?>> mutation)
    {
        var publication = _publicationStamp;
        var visit = work.Visit.Capture();
        if (!IsCurrent(work, visit)) return;
        try
        {
            var status = await mutation();
            if (!IsCurrent(work, visit) || status is null) return;
            var request = _loadVersion;
            var selection = _selectionEpoch;
            var published = Publish(work, publication, () => IsCurrent(work, visit) && request == _loadVersion && selection == _selectionEpoch,
                entry => entry with { AccountActionStatus = status }, entry => [new(this, nameof(AccountActionStatus))]);
            if (published is not ObservablePublicationResult.Committed and not ObservablePublicationResult.Unchanged ||
                !IsCurrent(work, visit) || request != _loadVersion || selection != _selectionEpoch) return;
            await LoadAccountsBodyAsync(work);
        }
        catch (Exception ex) when (!_publicationFailures.Contains(ex))
        {
            AccountVisitWork.PresentHandledError(ex, () =>
            {
                if (IsCurrent(work, visit)) Publish(work, publication, () => IsCurrent(work, visit),
                    entry => entry with { AccountActionStatus = ex.Message }, entry => [new(this, nameof(AccountActionStatus))]);
            });
        }
    }

    private async Task SelectAccountAsync(AccountVisitWork work, AccountCardViewModel account)
    {
        if (!IsCurrent(work) || _workspaceService is null || !ContainsCard(Presentation, account))
            return;
        var selection = ++_selectionEpoch;
        var publication = _publicationStamp;
        var visit = work.Visit.Capture();
        var request = _loadVersion;
        var old = SelectedAccount;
        if (old is not null) work.RetainChild(old);
        var detail = new AccountWorkspaceDetailViewModel(_workspaceService, _navigationService, _liveRates);
        work.RetainChild(detail); // A refused prepared child still belongs to this original work.
        var outcome = Publish(work, publication,
            () => IsCurrent(work, visit) && request == _loadVersion && selection == _selectionEpoch && ContainsCard(Presentation, account),
            entry => WithFlags(entry with { SelectedAccount = detail },
                card => new AccountCardFlags(ReferenceEquals(card, account), GetFlags(entry, card).IsDeletePending)),
            entry => CardNotices(entry.Accounts, selected: true, delete: false, nameof(SelectedAccount), nameof(HasSelectedAccount)));
        if (outcome is not ObservablePublicationResult.Committed || !IsCurrent(work, visit) || request != _loadVersion ||
            selection != _selectionEpoch || !ReferenceEquals(SelectedAccount, detail))
        {
            work.RetireChild(detail);
            return;
        }
        if (old is not null && !ReferenceEquals(old, detail)) work.RetireChild(old);
        if (!IsCurrent(work, visit) || request != _loadVersion || selection != _selectionEpoch || !ReferenceEquals(SelectedAccount, detail)) return;
        var original = detail.ConfigureAndLoadAsync(account.Id);
        await original;
    }

    private AccountCardViewModel MapCard(
        AccountWorkspaceAccountDto account,
        Currency preferredCurrency)
        => OwnCard(new()
        {
            Id = account.Id,
            Name = account.Name,
            AccountType = account.AccountType,
            FormattedBalance = CurrencyFormatter.Format(account.CurrentBalance, account.Currency),
            PreferredBalanceText = account.PreferredCurrencyBalance.HasValue &&
                account.Currency != preferredCurrency
                ? $"Preferred {CurrencyFormatter.Format(account.PreferredCurrencyBalance.Value, preferredCurrency)}"
                : account.PreferredCurrencyBalance.HasValue
                    ? string.Empty
                    : "Manual exchange rate needed",
            ThresholdStatusText = FormatThreshold(account.ThresholdState),
            IconKey = account.IconKey,
            IsArchived = account.IsArchived,
            ViewDetailsCommand = ViewDetailsCommand,
            EditCommand = EditAccountCommand,
            ArchiveCommand = ArchiveAccountCommand,
            LifecycleCommand = ChangeLifecycleCommand,
            DeleteCommand = DeleteAccountCommand,
        });

    private AccountCardViewModel MapLegacyCard(AccountSummaryDto account)
        => OwnCard(new()
        {
            Id = account.Id,
            Name = account.Name,
            AccountType = account.AccountType,
            FormattedBalance = CurrencyFormatter.Format(account.CurrentBalance, account.Currency),
            IconKey = account.IconKey,
            IsArchived = account.IsArchived,
            ViewDetailsCommand = ViewDetailsCommand,
            EditCommand = EditAccountCommand,
            ArchiveCommand = ArchiveAccountCommand,
            LifecycleCommand = ChangeLifecycleCommand,
            DeleteCommand = DeleteAccountCommand,
        });

    private AccountListPresentation PrepareRows(AccountListPresentation candidate, AccountVisitWork work,
        PresentationVisitSnapshot visit, long request, long selection, object stamp)
    {
        // Only unexposed containers are populated here; public aliases are not deeply immutable.
        var groups = new ObservableCollection<AccountGroupViewModel>();
        var root = candidate with { Groups = groups };
        foreach (var group in candidate.Groups)
        {
            var rows = group.Accounts.Select(card => new AccountCardPresentation(this, root, work, visit,
                request, selection, stamp, card)).ToArray();
            groups.Add(new AccountGroupViewModel(group.DisplayName, group.ActiveTotalText, group.CompletenessText,
                group.Accounts)
            { PresentationAccounts = rows });
        }
        return root;
    }

    internal bool IsCurrentRow(AccountCardPresentation row)
    {
        var root = Presentation;
        if (!ReferenceEquals(root, row.Root) || !_presentation.IsCurrent(this, row.PublicationStamp) || !IsCurrent(row.Work, row.Visit) ||
            row.Request != _loadVersion || row.Selection != _selectionEpoch || !ContainsCard(root, row.Card) ||
            root.InputBinding is null || !ReferenceEquals(root.InputBinding, _viewBinding) || _view is not { } view)
            return false;
        return view.Owns(this, root.InputBinding) && ReferenceEquals(Presentation, root) &&
            ReferenceEquals(root.InputBinding, _viewBinding) && _presentation.IsCurrent(this, row.PublicationStamp) && IsCurrent(row.Work, row.Visit) &&
            row.Request == _loadVersion && row.Selection == _selectionEpoch && ContainsCard(root, row.Card);
    }

    // A synchronous call-stack argument, consumed by the original producer before callbacks.
    // This does not own Tasks or replace the shared command's running/execution state.
    private sealed class RowInvocation(AccountCardPresentation row, AccountRowAction action, RowInvocation? previous)
    {
        internal AccountCardPresentation Row { get; } = row;
        internal AccountRowAction Action { get; } = action;
        internal RowInvocation? Previous { get; } = previous;
        internal bool Consumed { get; set; }
        internal Task? Actual { get; set; }
    }

    private Task NoteReturnedRowTask(AccountCardPresentation? row, Task actual)
    {
        // The outer original Work reservation already exists. Retain the SAME Task here before
        // toolkit notifications; the facade binds it after that synchronous call tail returns.
        if (row is not null && _rowInvocation is { Consumed: true } invocation && ReferenceEquals(invocation.Row, row))
            invocation.Actual = actual;
        return actual;
    }

    private AccountCardPresentation? TakeRowInvocation(AccountCardViewModel card, AccountRowAction action)
    {
        var invocation = _rowInvocation;
        if (invocation is null || invocation.Consumed || invocation.Action != action ||
            !ReferenceEquals(invocation.Row.Card, card)) return null;
        invocation.Consumed = true; // Nested direct command calls cannot reuse this input origin.
        return invocation.Row;
    }

    internal void ExecuteRowCommand(AccountCardPresentation row, AccountRowAction action,
        IRelayCommand<AccountCardViewModel> shared)
    {
        if (shared is IAsyncRelayCommand<AccountCardViewModel> asynchronous)
        {
            // Invoke original Execute too: its existing default async exception behavior is retained.
            _ = RunSharedRowCommand(row, action, asynchronous, useExecute: true);
            return;
        }
        if (!IsCurrentRow(row)) return;
        var invocation = new RowInvocation(row, action, _rowInvocation);
        _rowInvocation = invocation;
        try { shared.Execute(row.Card); } // Edit remains the original honest synchronous call.
        finally { if (ReferenceEquals(_rowInvocation, invocation)) _rowInvocation = invocation.Previous; }
    }

    internal Task ExecuteRowCommandAsync(AccountCardPresentation row, AccountRowAction action,
        IRelayCommand<AccountCardViewModel> shared)
    {
        if (shared is IAsyncRelayCommand<AccountCardViewModel> asynchronous)
            return RunSharedRowCommand(row, action, asynchronous, useExecute: false);
        ExecuteRowCommand(row, action, shared);
        return Task.CompletedTask;
    }

    private Task RunSharedRowCommand(AccountCardPresentation row, AccountRowAction action,
        IAsyncRelayCommand<AccountCardViewModel> shared, bool useExecute)
    {
        if (!IsCurrentRow(row)) return Task.CompletedTask;
        var work = row.Work;
        var invocation = new RowInvocation(row, action, _rowInvocation);
        _rowInvocation = invocation;
        try
        {
            Exception? tail = null;
            // ONE original reservation spans producer AND synchronous toolkit notifications.
            // A terminal Task cannot let departure settle before a later notification failure.
            var actual = work.Run(() =>
            {
                try
                {
                    if (!useExecute) return shared.ExecuteAsync(row.Card);
                    shared.Execute(row.Card);
                    return invocation.Actual ?? shared.ExecutionTask ??
                        throw new InvalidOperationException("The original Account command returned no Task.");
                }
                catch (Exception failure) when (invocation.Actual is not null)
                {
                    tail = failure;
                    work.Cleanup(() => ExceptionDispatchInfo.Capture(failure).Throw());
                    // Do not abandon a real Task merely because later command notification failed.
                    return invocation.Actual;
                }
            });
            if (tail is not null) ExceptionDispatchInfo.Capture(tail).Throw();
            return actual;
        }
        finally { if (ReferenceEquals(_rowInvocation, invocation)) _rowInvocation = invocation.Previous; }
    }

    private Task ChangeLifecycleBodyAsync(AccountVisitWork work, AccountCardViewModel account)
    {
        if (!IsCurrent(work) || !ContainsCard(Presentation, account)) return Task.CompletedTask;
        var id = account.Id;
        var name = account.Name;
        var archived = account.IsArchived;
        return RunAccountMutationBodyAsync(work, async () =>
        {
            if (archived)
            {
                if (_workspaceService is null) return null;
                await _workspaceService.RestoreArchivedAsync(id);
                return $"{name} restored with its ledger history unchanged.";
            }
            await _accountService.ArchiveAsync(id);
            return $"{name} archived with its ledger history unchanged.";
        });
    }

    private AccountCardViewModel OwnCard(AccountCardViewModel card)
    {
        card.AttachPresentation(this);
        return card;
    }

    private static bool ContainsCard(AccountListPresentation root, AccountCardViewModel card)
        => root.Accounts.Any(item => ReferenceEquals(item, card));

    internal AccountCardFlags GetCardFlags(AccountCardViewModel card) => GetFlags(Presentation, card);
    private static AccountCardFlags GetFlags(AccountListPresentation root, AccountCardViewModel card)
        => ContainsCard(root, card) && root.CardFlags.TryGetValue(card, out var flags) ? flags : default;

    internal void SetCardFlag(AccountCardViewModel card, bool value, bool selected)
    {
        var work = _work;
        var visit = work.Visit.Capture();
        var epoch = _selectionEpoch;
        var request = _loadVersion;
        if (!IsCurrent(work, visit) || !ContainsCard(Presentation, card)) return;
        Publish(work, _publicationStamp, () => IsCurrent(work, visit) && request == _loadVersion && epoch == _selectionEpoch && ContainsCard(Presentation, card),
            entry => WithFlags(entry, item =>
            {
                var old = GetFlags(entry, item);
                return !ReferenceEquals(item, card) ? old : selected
                    ? old with { IsSelected = value } : old with { IsDeletePending = value };
            }), entry => CardNotices([card], selected, !selected));
    }

    private void SetValue(Func<AccountListPresentation, AccountListPresentation> prepare, string property)
    {
        var work = _work;
        var visit = work.Visit.Capture();
        var request = _loadVersion;
        var selection = _selectionEpoch;
        Publish(work, _publicationStamp, () => IsCurrent(work, visit) && request == _loadVersion && selection == _selectionEpoch,
            prepare, entry => [new(this, property)]);
    }

    internal void AddFromPresentation(AccountListPresentation snapshot)
    {
        var publication = _publicationStamp;
        var work = _work;
        var visit = work.Visit.Capture();
        var request = _loadVersion;
        var selection = _selectionEpoch;
        var view = _view;
        var binding = _viewBinding;
        if (!ReferenceEquals(Presentation, snapshot) || binding is null || view is null ||
            !ReferenceEquals(snapshot.InputBinding, binding) || !_presentation.IsCurrent(this, publication) || !IsCurrent(work, visit)) return;
        if (!view.Owns(this, binding)) return;
        if (!ReferenceEquals(Presentation, snapshot) || !ReferenceEquals(view, _view) || !ReferenceEquals(binding, _viewBinding) ||
            !_presentation.IsCurrent(this, publication) || !IsCurrent(work, visit) || request != _loadVersion || selection != _selectionEpoch) return;
        AddAccount(); // Preserve the original entered navigation policy; host-action admission is separate.
    }

    internal void SetShowArchived(AccountListPresentation snapshot, bool value)
    {
        var publication = _publicationStamp;
        var work = _work;
        var visit = work.Visit.Capture();
        var request = _loadVersion;
        var selection = _selectionEpoch;
        var binding = _viewBinding;
        var view = _view;
        if (!ReferenceEquals(Presentation, snapshot) || snapshot.InputBinding is null ||
            !ReferenceEquals(snapshot.InputBinding, binding) || view is null || !_presentation.IsCurrent(this, publication) || !IsCurrent(work, visit)) return;
        if (!view.Owns(this, binding!)) return;
        if (!ReferenceEquals(Presentation, snapshot) || !ReferenceEquals(binding, _viewBinding) ||
            !ReferenceEquals(view, _view) || !_presentation.IsCurrent(this, publication) || !IsCurrent(work, visit) || request != _loadVersion || selection != _selectionEpoch) return;
        SetShowArchived(work, publication, visit, value);
    }

    private void SetShowArchived(bool value)
    {
        var publication = _publicationStamp;
        var work = _work;
        var visit = work.Visit.Capture();
        SetShowArchived(work, publication, visit, value);
    }

    private void SetShowArchived(AccountVisitWork work, object? publication, PresentationVisitSnapshot visit, bool value)
    {
        if (!IsCurrent(work, visit) || ShowArchived == value) return;
        // Invalidate old input intent BEFORE any PropertyChanging callback, including ABA.
        var request = ++_loadVersion;
        var result = Publish(work, publication, () => IsCurrent(work, visit) && request == _loadVersion,
            entry => entry with { Archived = value }, entry => [new(this, nameof(ShowArchived))]);
        if (result is ObservablePublicationResult.Committed && IsCurrent(work, visit) && request == _loadVersion && ShowArchived == value)
            _ = LoadAccountsAsync(); // Its exact full Task is owned by the original Work.Run.
    }

    private ObservablePublicationResult SetExpandedValue(bool value)
    {
        var work = _work;
        var visit = work.Visit.Capture();
        if (!IsCurrent(work, visit)) return ObservablePublicationResult.Refused;
        if (IsExpandedWorkspace == value) return ObservablePublicationResult.Unchanged;
        var epoch = ++_selectionEpoch;
        var request = _loadVersion;
        var old = SelectedAccount;
        if (!value && old is not null) work.RetainChild(old);
        var result = Publish(work, _publicationStamp, () => IsCurrent(work, visit) && request == _loadVersion && epoch == _selectionEpoch,
            entry => value ? entry with { IsExpandedWorkspace = true }
                : WithFlags(entry with { IsExpandedWorkspace = false, SelectedAccount = null },
                    card => GetFlags(entry, card) with { IsSelected = false }),
            entry => CardNotices(entry.Accounts, selected: !value, delete: false,
                nameof(IsExpandedWorkspace), nameof(SelectedAccount), nameof(HasSelectedAccount)));
        if (!value && result is ObservablePublicationResult.Committed && old is not null) work.RetireChild(old);
        return result;
    }

    private void SetSelectedValue(AccountWorkspaceDetailViewModel? value)
    {
        var work = _work;
        var visit = work.Visit.Capture();
        if (!IsCurrent(work, visit) || ReferenceEquals(SelectedAccount, value)) return;
        var epoch = ++_selectionEpoch;
        var request = _loadVersion;
        var old = SelectedAccount;
        if (old is not null) work.RetainChild(old);
        if (value is not null) work.RetainChild(value);
        var result = Publish(work, _publicationStamp, () => IsCurrent(work, visit) && request == _loadVersion && epoch == _selectionEpoch,
            entry => WithFlags(entry with { SelectedAccount = value },
                card => GetFlags(entry, card) with { IsSelected = value is not null && card.Id == value.AccountId }),
            entry => CardNotices(entry.Accounts, true, false, nameof(SelectedAccount), nameof(HasSelectedAccount)));
        if (result is ObservablePublicationResult.Committed && old is not null) work.RetireChild(old);
        if (value is not null && !ReferenceEquals(SelectedAccount, value)) work.RetireChild(value);
    }

    private AccountGroupViewModel[] MapWorkspaceGroups(AccountWorkspaceDto workspace)
        => workspace.Groups.Select(group =>
        {
            var cards = group.Accounts.Select(account => MapCard(account, workspace.PreferredCurrency)).ToArray();
            return new AccountGroupViewModel(group.DisplayName,
                group.ActiveTotalInPreferredCurrency.HasValue
                    ? CurrencyFormatter.Format(group.ActiveTotalInPreferredCurrency.Value, workspace.PreferredCurrency) : "Incomplete total",
                FormatMissingRates(group.MissingExchangeRates), cards);
        }).ToArray();

    private AccountListPresentation WithCards(AccountListPresentation entry, IReadOnlyList<AccountCardViewModel> cards,
        IReadOnlyList<AccountGroupViewModel> groups)
    {
        var flags = new Dictionary<AccountCardViewModel, AccountCardFlags>(ReferenceEqualityComparer.Instance);
        foreach (var card in cards) flags.Add(card, new(card.Id == entry.SelectedAccount?.AccountId, false));
        return entry with { Accounts = new(cards), Groups = new(groups), CardFlags = flags };
    }

    private AccountListPresentation WithFlags(AccountListPresentation entry, Func<AccountCardViewModel, AccountCardFlags> prepare)
    {
        var flags = new Dictionary<AccountCardViewModel, AccountCardFlags>(ReferenceEqualityComparer.Instance);
        foreach (var card in entry.Accounts) flags.Add(card, prepare(card));
        if (flags.Count == entry.CardFlags.Count && flags.All(pair => entry.CardFlags.TryGetValue(pair.Key, out var old) && old == pair.Value))
            return entry;
        // Preserve SAME public Cards while creating fresh binding projections for actual reused containers.
        return entry with
        {
            Accounts = new(entry.Accounts),
            Groups = new(entry.Groups.Select(group => new AccountGroupViewModel(group.DisplayName, group.ActiveTotalText,
                group.CompletenessText, group.Accounts.ToArray()))),
            CardFlags = flags,
        };
    }

    private ObservablePublicationResult Publish(AccountVisitWork work, object? stamp, Func<bool> stillOriginal,
        Func<AccountListPresentation, AccountListPresentation> prepare,
        Func<AccountListPresentation, PublicationNotice[]> prepareNotices, bool handlePreparationFailure = false)
    {
        var binding = _viewBinding;
        var originalRoot = Presentation;
        if (originalRoot.SelectedAccount is not null) work.RetainChild(originalRoot.SelectedAccount);
        if (stamp is null) return ObservablePublicationResult.Refused;
        bool Original() => ReferenceEquals(_viewBinding, binding) && stillOriginal();
        Exception? preparationFailure = null;
        PublicationNotice[] notices = [];
        object? notificationEntryIdentity = null;
        try
        {
            var visit = work.Visit.Capture();
            var request = _loadVersion;
            var selection = _selectionEpoch;
            return _presentation.TryPublish(this, stamp, entry =>
            {
                try
                {
                    notificationEntryIdentity = _presentation.ValueIdentity;
                    notices = prepareNotices(entry);
                    var candidate = prepare(entry) with { InputBinding = binding };
                    return Equivalent(entry, candidate) ? entry : PrepareRows(candidate, work, visit, request, selection, stamp);
                }
                catch (Exception failure) { preparationFailure = failure; throw; }
            }, [nameof(Presentation)], Original, Equivalent,
                _ =>
                {
                    foreach (var notice in notices)
                    {
                        if (!_presentation.IsCurrent(this, stamp) || !_presentation.IsCurrentValue(this, notificationEntryIdentity) || !Original()) break;
                        notice.Changing();
                        if (!_presentation.IsCurrent(this, stamp) || !_presentation.IsCurrentValue(this, notificationEntryIdentity) || !Original()) break;
                    }
                },
                _ =>
                {
                    var root = Presentation;
                    var identity = _presentation.ValueIdentity;
                    Handover(root, identity);
                    foreach (var notice in notices)
                    {
                        if (!_presentation.IsCurrent(this, stamp) || !_presentation.IsCurrentValue(this, identity) || !Original()) break;
                        notice.Changed();
                        if (!_presentation.IsCurrent(this, stamp) || !_presentation.IsCurrentValue(this, identity) || !Original()) break;
                    }
                });
        }
        catch (Exception first)
        {
            var cleanup = new List<Exception>();
            var handled = handlePreparationFailure && ReferenceEquals(first, preparationFailure);
            var visibleWork = _work;
            var visibleRoot = Presentation;
            try { RetirePresentation(visibleWork, visibleRoot); }
            catch (Exception failure) { if (!ReferenceEquals(first, failure)) cleanup.Add(failure); }
            // Message is virtual/borrowed. First install safe backing/view state, then prepare
            // optional status; never let a throwing getter replace the raw preparation error.
            if (handled && cleanup.Count == 0 && Original())
            {
                var safe = Presentation;
                var safeIdentity = _presentation.ValueIdentity;
                try
                {
                    var status = first.Message;
                    if (ReferenceEquals(Presentation, safe) && _presentation.IsCurrentValue(this, safeIdentity) && Original())
                        RetirePresentation(visibleWork, safe, status);
                }
                catch (Exception failure) { if (!ReferenceEquals(first, failure)) cleanup.Add(failure); }
            }
            if (originalRoot.SelectedAccount is not null) work.RetireChild(originalRoot.SelectedAccount);
            if (visibleRoot.SelectedAccount is not null && !ReferenceEquals(visibleRoot.SelectedAccount, originalRoot.SelectedAccount))
                visibleWork.RetireChild(visibleRoot.SelectedAccount);
            // Mapping failures retain the ordinary handled UI outcome only when safe/status
            // retirement itself returned. Raw FIRST remains in Core.FirstFailure; no reopening.
            if (handled && cleanup.Count == 0) return ObservablePublicationResult.Refused;
            Exception result = cleanup.Count == 0 ? first : new AggregateException(new[] { first }.Concat(cleanup));
            _publicationFailures.Add(result);
            ExceptionDispatchInfo.Capture(result).Throw();
            throw;
        }
    }

    private void RetirePresentation(AccountVisitWork work, AccountListPresentation old, string? handledQueryError = null)
    {
        _publicationStamp = null;
        if (old.SelectedAccount is not null) work.RetainChild(old.SelectedAccount);
        AccountListPresentation? safe = null;
        Exception? preparationFailure = null;
        Exception? retirementFailure = null;
        object? identity = null;
        AccountCardViewModel[] oldCards = [];
        try
        {
            oldCards = old.Accounts.ToArray();
            safe = new AccountListPresentation(this)
            {
                Archived = old.ShowArchived,
                IsExpandedWorkspace = old.IsExpandedWorkspace,
                InputBinding = _viewBinding,
                QueryState = handledQueryError is not null ? AccountListQueryState.Failure : AccountListQueryState.NotStarted,
                QueryErrorText = handledQueryError ?? string.Empty,
                HasAcceptedQuery = false,
                IsStale = false,
                IsEmpty = false,
                AccountActionStatus = string.Empty,
            };
        }
        catch (Exception first)
        {
            preparationFailure = first;
            // Constructor fallback is already owned. Lose optional input preferences honestly,
            // but install safe state BEFORE any cancellation, event removal or other cleanup.
            try { identity = _presentation.Retire(this); }
            catch (Exception cleanup) { retirementFailure = cleanup; }
            safe = Presentation;
        }
        if (preparationFailure is null)
        {
            try { identity = _presentation.Retire(this, safe!); }
            catch (Exception cleanup) { retirementFailure = cleanup; }
        }
        var failures = new List<Exception>();
        if (preparationFailure is not null) failures.Add(preparationFailure);
        if (retirementFailure is not null) failures.Add(retirementFailure);
        if (identity is not null)
        {
            try { Handover(safe!, identity); } catch (Exception failure) { failures.Add(failure); }
        }
        else if (_view is { } view && _viewBinding is { } binding)
        {
            // Logical retirement preceded marker allocation; missing marker is not binding success.
            try { ReleaseView(view, binding); } catch (Exception failure) { failures.Add(failure); }
        }
        foreach (var notice in RetirementNotices(old, safe!, oldCards))
        {
            if (!ReferenceEquals(Presentation, safe)) break;
            try { notice.Changed(); } catch (Exception failure) { failures.Add(failure); }
        }
        AccountVisitWork.RethrowBodyAndCleanup(null, failures);
    }

    private PublicationNotice[] RetirementNotices(
        AccountListPresentation old,
        AccountListPresentation safe,
        AccountCardViewModel[] oldCards)
    {
        var notices = new List<PublicationNotice>();
        if (!ReferenceEquals(old, safe))
            notices.Add(new(this, nameof(Presentation)));
        if (!ReferenceEquals(old.Accounts, safe.Accounts) || oldCards.Length > 0)
            notices.Add(new(this, nameof(Accounts)));
        if (!ReferenceEquals(old.Groups, safe.Groups) || old.Groups.Count > 0)
            notices.Add(new(this, nameof(Groups)));
        if (old.IsLoading != safe.IsLoading) notices.Add(new(this, nameof(IsLoading)));
        if (old.IsEmpty != safe.IsEmpty) notices.Add(new(this, nameof(IsEmpty)));
        if (old.QueryState != safe.QueryState) notices.Add(new(this, nameof(QueryState)));
        if (old.HasAcceptedQuery != safe.HasAcceptedQuery) notices.Add(new(this, nameof(HasAcceptedQuery)));
        if (!string.Equals(old.QueryErrorText, safe.QueryErrorText, StringComparison.Ordinal))
            notices.Add(new(this, nameof(QueryErrorText)));
        if (old.HasQueryError != safe.HasQueryError) notices.Add(new(this, nameof(HasQueryError)));
        if (old.IsStale != safe.IsStale) notices.Add(new(this, nameof(IsStale)));
        if (old.HasAccounts != safe.HasAccounts) notices.Add(new(this, nameof(HasAccounts)));
        if (old.ShowInitialLoading != safe.ShowInitialLoading) notices.Add(new(this, nameof(ShowInitialLoading)));
        if (!string.Equals(old.QueryFeedbackDetailText, safe.QueryFeedbackDetailText, StringComparison.Ordinal))
            notices.Add(new(this, nameof(QueryFeedbackDetailText)));
        if (old.CanRetryQuery != safe.CanRetryQuery) notices.Add(new(this, nameof(CanRetryQuery)));
        if (old.QueryState != safe.QueryState || old.IsLoading != safe.IsLoading)
            notices.Add(new(this, nameof(RetryLoadCommand)));
        if (!string.Equals(old.TotalBalanceFormatted, safe.TotalBalanceFormatted, StringComparison.Ordinal))
            notices.Add(new(this, nameof(TotalBalanceFormatted)));
        if (!string.Equals(old.SummaryText, safe.SummaryText, StringComparison.Ordinal))
            notices.Add(new(this, nameof(SummaryText)));
        if (!string.Equals(old.FxCompletenessText, safe.FxCompletenessText, StringComparison.Ordinal))
            notices.Add(new(this, nameof(FxCompletenessText)));
        if (!string.Equals(old.ExchangeRateProvenanceText, safe.ExchangeRateProvenanceText, StringComparison.Ordinal))
            notices.Add(new(this, nameof(ExchangeRateProvenanceText)));
        if (!string.Equals(old.AccountActionStatus, safe.AccountActionStatus, StringComparison.Ordinal))
            notices.Add(new(this, nameof(AccountActionStatus)));
        if (old.ShowArchived != safe.ShowArchived) notices.Add(new(this, nameof(ShowArchived)));
        if (old.IsExpandedWorkspace != safe.IsExpandedWorkspace) notices.Add(new(this, nameof(IsExpandedWorkspace)));
        if (!ReferenceEquals(old.SelectedAccount, safe.SelectedAccount)) notices.Add(new(this, nameof(SelectedAccount)));
        if (old.HasSelectedAccount != safe.HasSelectedAccount) notices.Add(new(this, nameof(HasSelectedAccount)));
        foreach (var card in oldCards)
        {
            notices.Add(new(card, nameof(AccountCardViewModel.IsSelected)));
            notices.Add(new(card, nameof(AccountCardViewModel.IsDeletePending)));
            notices.Add(new(card, nameof(AccountCardViewModel.DeleteLabel)));
        }
        return notices.ToArray();
    }

    private void ClearReplacedCollections(AccountVisitWork work, AccountListPresentation old)
    {
        var failures = new List<Exception>();
        if (!ReferenceEquals(old.Accounts, Accounts))
            try { old.Accounts.Clear(); } catch (Exception failure) { failures.Add(failure); }
        if (!ReferenceEquals(old.Groups, Groups))
            try { old.Groups.Clear(); } catch (Exception failure) { failures.Add(failure); }
        if (failures.Count != 0)
        {
            Exception first = failures.Count == 1 ? failures[0] : new AggregateException(failures);
            try { RetirePresentation(_work, Presentation); } catch (Exception cleanup) { first = new AggregateException(first, cleanup); }
            _publicationFailures.Add(first);
            ExceptionDispatchInfo.Capture(first).Throw();
        }
    }

    internal void AttachView(IAccountListPresentationView view, object binding)
    {
        if (_heldViews.Count != 0 || _view is not null)
            throw new InvalidOperationException("The previous Account view binding has not returned.");
        _view = view;
        _viewBinding = binding;
        var work = _work;
        var visit = work.Visit.Capture();
        if (_presentation.IsOpen)
            Publish(work, _publicationStamp, () => IsCurrent(work, visit) && ReferenceEquals(_view, view) && ReferenceEquals(_viewBinding, binding) && view.Owns(this, binding),
                entry => entry with { InputBinding = binding }, entry => [new(this, nameof(Presentation))]);
        else
        {
            var safe = new AccountListPresentation(this) { Archived = ShowArchived, IsExpandedWorkspace = IsExpandedWorkspace, InputBinding = binding };
            var identity = _presentation.Retire(this, safe);
            Handover(safe, identity);
        }
    }

    internal void ReleaseView(IAccountListPresentationView view, object binding)
    {
        if (!ReferenceEquals(_view, view) || !ReferenceEquals(_viewBinding, binding)) return;
        // Invalidate BEFORE borrowed detach; retained exact receivers survive a failed return.
        _view = null;
        _viewBinding = null;
        try { view.Detach(this, binding); }
        catch { _heldViews.Add((view, binding)); throw; }
    }

    internal bool OwnsView(IAccountListPresentationView view, object binding, AccountListPresentation root, object identity)
        => ReferenceEquals(_view, view) && ReferenceEquals(_viewBinding, binding) && ReferenceEquals(Presentation, root)
            && _presentation.IsCurrentValue(this, identity);

    private void Handover(AccountListPresentation root, object? identity)
    {
        if (_view is not { } view || _viewBinding is not { } binding || identity is null) return;
        if (!OwnsView(view, binding, root, identity) || !view.Owns(this, binding)) return;
        if (!OwnsView(view, binding, root, identity)) return;
        try { view.Apply(this, binding, root, identity); }
        catch (Exception first)
        {
            try { ReleaseView(view, binding); }
            catch (Exception cleanup) { throw new AggregateException(first, cleanup); }
            throw;
        }
    }

    private static bool Equivalent(AccountListPresentation a, AccountListPresentation b)
        => a.QueryState == b.QueryState && a.HasAcceptedQuery == b.HasAcceptedQuery &&
            a.QueryErrorText == b.QueryErrorText && a.IsStale == b.IsStale &&
            a.IsLoading == b.IsLoading && a.IsEmpty == b.IsEmpty && a.TotalBalanceFormatted == b.TotalBalanceFormatted &&
            a.SummaryText == b.SummaryText && a.FxCompletenessText == b.FxCompletenessText &&
            a.ExchangeRateProvenanceText == b.ExchangeRateProvenanceText && a.AccountActionStatus == b.AccountActionStatus &&
            a.ShowArchived == b.ShowArchived && a.IsExpandedWorkspace == b.IsExpandedWorkspace &&
            ReferenceEquals(a.SelectedAccount, b.SelectedAccount) && ReferenceEquals(a.InputBinding, b.InputBinding) &&
            ReferenceEquals(a.Accounts, b.Accounts) && ReferenceEquals(a.Groups, b.Groups) &&
            a.CardFlags.Count == b.CardFlags.Count && a.CardFlags.All(pair => b.CardFlags.TryGetValue(pair.Key, out var value) && value == pair.Value);

    private PublicationNotice[] QueryStateNotices(params string[] properties)
        => properties.Select(name => new PublicationNotice(this, name)).ToArray();

    private PublicationNotice[] AllNotices() => new[] { nameof(Presentation), nameof(Accounts), nameof(Groups), nameof(IsLoading), nameof(IsEmpty),
        nameof(QueryState), nameof(HasAcceptedQuery), nameof(QueryErrorText), nameof(HasQueryError), nameof(IsStale),
        nameof(HasAccounts), nameof(ShowInitialLoading), nameof(QueryFeedbackDetailText), nameof(CanRetryQuery), nameof(RetryLoadCommand),
        nameof(TotalBalanceFormatted), nameof(SummaryText), nameof(FxCompletenessText), nameof(ExchangeRateProvenanceText),
        nameof(AccountActionStatus), nameof(ShowArchived), nameof(IsExpandedWorkspace), nameof(SelectedAccount), nameof(HasSelectedAccount) }
        .Select(name => new PublicationNotice(this, name)).ToArray();

    private PublicationNotice[] CardNotices(IEnumerable<AccountCardViewModel> cards, bool selected, bool delete, params string[] properties)
    {
        var notices = properties.Concat([nameof(Accounts), nameof(Groups)]).Select(name => new PublicationNotice(this, name)).ToList();
        foreach (var card in cards)
        {
            if (selected) notices.Add(new(card, nameof(AccountCardViewModel.IsSelected)));
            if (delete) { notices.Add(new(card, nameof(AccountCardViewModel.IsDeletePending))); notices.Add(new(card, nameof(AccountCardViewModel.DeleteLabel))); }
        }
        return notices.ToArray();
    }

    private readonly record struct PublicationNotice(object Target, string Name)
    {
        internal void Changing()
        {
            if (Target is AccountListViewModel list) list.OnPropertyChanging(Name);
            else ((AccountCardViewModel)Target).NotifyChanging(Name);
        }
        internal void Changed()
        {
            if (Target is AccountListViewModel list) list.OnPropertyChanged(Name);
            else ((AccountCardViewModel)Target).NotifyChanged(Name);
        }
    }

    private static string FormatMissingRates(IReadOnlyList<Currency> missingRates)
        => missingRates.Count == 0
            ? string.Empty
            : $"Manual exchange rate needed: {string.Join(", ", missingRates)}";

    private static string FormatThreshold(AccountBalanceThresholdState state) => state switch
    {
        AccountBalanceThresholdState.BelowMinimum => "Below local minimum",
        AccountBalanceThresholdState.AboveMaximum => "Above local maximum",
        AccountBalanceThresholdState.WithinRange => "Within local range",
        _ => string.Empty,
    };
}


/// <summary>The sole Account backing root. Public collections remain observable, not deeply immutable.</summary>
public sealed record AccountListPresentation
{
    private readonly AccountListViewModel _owner;
    internal AccountListPresentation(AccountListViewModel owner) => _owner = owner;
    internal object? InputBinding { get; init; }
    internal bool Archived { get; init; }
    internal IReadOnlyDictionary<AccountCardViewModel, AccountCardFlags> CardFlags { get; init; }
        = new Dictionary<AccountCardViewModel, AccountCardFlags>(ReferenceEqualityComparer.Instance);
    public bool ShowArchived { get => Archived; set => _owner.SetShowArchived(this, value); }
    public bool IsExpandedWorkspace { get; init; }
    public AccountListQueryState QueryState { get; init; } = AccountListQueryState.NotStarted;
    public bool HasAcceptedQuery { get; init; }
    public string QueryErrorText { get; init; } = string.Empty;
    public bool HasQueryError => QueryState == AccountListQueryState.Failure && !string.IsNullOrEmpty(QueryErrorText);
    public bool IsStale { get; init; }
    public bool IsLoading { get; init; }
    public bool IsEmpty { get; init; }
    public bool HasAccounts => Accounts.Count > 0;
    public bool ShowInitialLoading => IsLoading && !HasAcceptedQuery;
    public string QueryFeedbackDetailText => !HasQueryError
        ? string.Empty
        : IsStale
            ? "Showing previously loaded accounts (may be outdated). Loading failed; this does not mean zero balance or that a recent save had no effect."
            : "Accounts could not be loaded. This does not mean zero balance or that a recent save had no effect.";
    public bool CanRetryQuery => QueryState == AccountListQueryState.Failure && !IsLoading && _owner.CanRetryPresentation(this);
    public IAsyncRelayCommand RetryLoadCommand => new AsyncRelayCommand(() => _owner.RetryLoadFromPresentationAsync(this), () => CanRetryQuery);
    public string TotalBalanceFormatted { get; init; } = string.Empty;
    public string SummaryText { get; init; } = string.Empty;
    public string FxCompletenessText { get; init; } = string.Empty;
    public string ExchangeRateProvenanceText { get; init; } = string.Empty;
    public string AccountActionStatus { get; init; } = string.Empty;
    public AccountWorkspaceDetailViewModel? SelectedAccount { get; init; }
    public bool HasSelectedAccount => SelectedAccount is not null;
    public ObservableCollection<AccountCardViewModel> Accounts { get; init; } = new();
    public ObservableCollection<AccountGroupViewModel> Groups { get; init; } = new();
    public IRelayCommand AddAccountCommand => new RelayCommand(() => _owner.AddFromPresentation(this));
}

internal interface IAccountListPresentationView
{
    bool Owns(AccountListViewModel source, object binding);
    void Apply(AccountListViewModel source, object binding, AccountListPresentation root, object identity);
    void Detach(AccountListViewModel source, object binding);
}
