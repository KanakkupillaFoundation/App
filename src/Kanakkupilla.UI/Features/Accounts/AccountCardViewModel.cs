using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>
/// Account card for the accounts list.
/// </summary>
public partial class AccountCardViewModel : ObservableObject
{
    public Guid Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public AccountType AccountType { get; init; }
    public string AccountTypeLabel => AccountType.ToString();
    public string FormattedBalance { get; init; } = string.Empty;
    public string PreferredBalanceText { get; init; } = string.Empty;
    public bool HasPreferredBalanceText => !string.IsNullOrWhiteSpace(PreferredBalanceText);
    public string ThresholdStatusText { get; init; } = string.Empty;
    public bool HasThresholdStatus => !string.IsNullOrWhiteSpace(ThresholdStatusText);
    public string? IconKey { get; init; }
    public bool IsArchived { get; init; }
    public bool IsActive => !IsArchived;
    public string LifecycleLabel => IsArchived ? "Restore" : "Archive";
    public IAsyncRelayCommand<AccountCardViewModel> ViewDetailsCommand { get; init; } = null!;
    public IRelayCommand<AccountCardViewModel> EditCommand { get; init; } = null!;
    public IAsyncRelayCommand<Guid> ArchiveCommand { get; init; } = null!;
    public IAsyncRelayCommand<AccountCardViewModel> LifecycleCommand { get; init; } = null!;
    public IAsyncRelayCommand<AccountCardViewModel> DeleteCommand { get; init; } = null!;

    private AccountListViewModel? _presentationOwner;
    private bool _standaloneIsSelected;
    private bool _standaloneIsDeletePending;

    public bool IsSelected
    {
        get => _presentationOwner is { } owner ? owner.GetCardFlags(this).IsSelected : _standaloneIsSelected;
        set
        {
            if (_presentationOwner is { } owner) { owner.SetCardFlag(this, value, selected: true); return; }
            SetProperty(ref _standaloneIsSelected, value);
        }
    }

    public bool IsDeletePending
    {
        get => _presentationOwner is { } owner ? owner.GetCardFlags(this).IsDeletePending : _standaloneIsDeletePending;
        set
        {
            if (_presentationOwner is { } owner) { owner.SetCardFlag(this, value, selected: false); return; }
            if (SetProperty(ref _standaloneIsDeletePending, value)) OnPropertyChanged(nameof(DeleteLabel));
        }
    }

    public string DeleteLabel => IsDeletePending ? "Confirm" : "Delete";

    internal void AttachPresentation(AccountListViewModel owner)
    {
        if (_presentationOwner is not null) throw new InvalidOperationException("The Card already has its original presentation owner.");
        _presentationOwner = owner; // Attached once, before exposure; no fallback after membership is lost.
    }

    internal void NotifyChanging(string property) => OnPropertyChanging(property);
    internal void NotifyChanged(string property) => OnPropertyChanged(property);

}

public sealed record AccountGroupViewModel(
    string DisplayName,
    string ActiveTotalText,
    string CompletenessText,
    IReadOnlyList<AccountCardViewModel> Accounts)
{
    public IReadOnlyList<AccountCardPresentation> PresentationAccounts { get; internal init; } = [];
}

internal readonly record struct AccountCardFlags(bool IsSelected, bool IsDeletePending);
internal enum AccountRowAction { Details, Edit, Lifecycle, Delete }

/// <summary>A new reference-identity binding context, retaining the SAME public Card.</summary>
public sealed class AccountCardPresentation
{
    internal AccountListPresentation Root { get; }
    internal AccountVisitWork Work { get; }
    internal Kanakkupilla.UI.Services.PresentationVisitSnapshot Visit { get; }
    internal long Request { get; }
    internal long Selection { get; }
    internal object PublicationStamp { get; }
    public AccountCardViewModel Card { get; }
    public bool IsSelected => Flags.IsSelected;
    public bool IsDeletePending => Flags.IsDeletePending;
    private AccountCardFlags Flags => Root.Accounts.Any(item => ReferenceEquals(item, Card)) && Root.CardFlags.TryGetValue(Card, out var flags) ? flags : default;
    public string DeleteLabel => IsDeletePending ? "Confirm" : "Delete";
    public AccountRowCommand DetailsCommand { get; }
    public AccountRowCommand EditCommand { get; }
    public AccountRowCommand LifecycleCommand { get; }
    public AccountRowCommand DeleteCommand { get; }

    internal AccountCardPresentation(AccountListViewModel owner, AccountListPresentation root, AccountVisitWork work,
        Kanakkupilla.UI.Services.PresentationVisitSnapshot visit, long request, long selection, object publicationStamp, AccountCardViewModel card)
    {
        Root = root; Work = work; Visit = visit; Request = request; Selection = selection; PublicationStamp = publicationStamp; Card = card;
        DetailsCommand = new(owner, this, AccountRowAction.Details, card.ViewDetailsCommand);
        EditCommand = new(owner, this, AccountRowAction.Edit, card.EditCommand);
        LifecycleCommand = new(owner, this, AccountRowAction.Lifecycle, card.LifecycleCommand);
        DeleteCommand = new(owner, this, AccountRowAction.Delete, card.DeleteCommand);
    }
}

/// <summary>Retains row input identity while using the original shared command's busy state.</summary>
public sealed class AccountRowCommand : System.Windows.Input.ICommand
{
    private readonly AccountListViewModel _owner;
    private readonly AccountCardPresentation _row;
    private readonly AccountRowAction _action;
    private readonly IRelayCommand<AccountCardViewModel> _shared;

    internal AccountRowCommand(AccountListViewModel owner, AccountCardPresentation row,
        AccountRowAction action, IRelayCommand<AccountCardViewModel> shared)
        => (_owner, _row, _action, _shared) = (owner, row, action, shared);

    public event EventHandler? CanExecuteChanged
    {
        add => _shared.CanExecuteChanged += value;
        remove => _shared.CanExecuteChanged -= value;
    }

    public bool CanExecute(object? parameter) => _shared.CanExecute(_row.Card) && _owner.IsCurrentRow(_row);

    // Preserve the toolkit's original Execute/exception behavior; do not create another async command.
    public void Execute(object? parameter) => _owner.ExecuteRowCommand(_row, _action, _shared);

    // Like the original command, direct ExecuteAsync does not impose an extra CanExecute refusal.
    public Task ExecuteAsync(object? parameter) => _owner.ExecuteRowCommandAsync(_row, _action, _shared);
}
