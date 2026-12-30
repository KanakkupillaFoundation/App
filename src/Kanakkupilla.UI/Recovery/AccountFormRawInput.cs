using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.UI.Recovery;

/// <summary>Exact immutable memory input; it grants no recovered save or replay permission.</summary>
public sealed record AccountFormRawInput(Guid? EditingId, string? Name, AccountType AccountType,
    AccountType? SelectedAccountType, string? SelectedAccountTypeLabel,
    string? InitialBalanceText, decimal CachedInitialBalance, Currency Currency)
{
    public override string ToString() => "AccountFormRawInput (memory input)";
}
