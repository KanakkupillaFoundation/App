using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>
/// Single transaction row item for the list.
/// </summary>
public partial class TransactionItemViewModel : ObservableObject
{
    public Guid Id { get; init; }
    public string Category { get; init; } = string.Empty;
    public string CategoryDisplayName { get; init; } = string.Empty;
    public string AccountName { get; init; } = string.Empty;
    public string? TransferToAccountName { get; init; }
    public string AccountSummary => TransferToAccountName is null
        ? AccountName
        : $"{AccountName} -> {TransferToAccountName}";
    public string? Note { get; init; }
    public string SplitSummary { get; init; } = string.Empty;
    public bool HasSplits => !string.IsNullOrWhiteSpace(SplitSummary);
    public string StatementSource { get; init; } = string.Empty;
    public bool IsStatementImported => !string.IsNullOrWhiteSpace(StatementSource);
    public string FormattedAmount { get; init; } = string.Empty;
    public TransactionType TransactionType { get; init; }
    public bool IsExpense => TransactionType == TransactionType.Expense;
    public bool IsOpeningBalance { get; init; }
    public bool IsContribution { get; init; }
    public bool IsSubscriptionRenewal { get; init; }
    public bool IsLoanPayment { get; init; }
    public bool IsReversal { get; init; }
    public bool IsReplacement { get; init; }
    public bool IsCorrected { get; init; }
    public bool IsVoided { get; init; }
    public string? CorrectionReason { get; init; }
    public string CorrectionStatusText { get; init; } = string.Empty;
    public bool HasCorrectionStatus => IsReversal || IsReplacement || IsCorrected || IsVoided;
    public bool CanModify => !IsOpeningBalance && !IsContribution && !IsSubscriptionRenewal &&
        !IsLoanPayment && !IsReversal && !IsCorrected && !IsVoided;
    public IReadOnlyList<string> Tags { get; init; } = [];
    public string TagsSummary => string.Join(" | ", Tags);
    public bool HasTags => Tags.Count > 0;
    public IRelayCommand<TransactionItemViewModel> EditCommand { get; init; } = null!;
    public IAsyncRelayCommand<TransactionItemViewModel> VoidCommand { get; init; } = null!;
    public string VoidActionLabel { get; init; } = "Void";
    public string ConfirmVoidActionLabel { get; init; } = "Confirm void";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VoidLabel))]
    private bool _isVoidPending;

    [ObservableProperty]
    private string _voidReason = string.Empty;

    public string VoidLabel => IsVoidPending ? ConfirmVoidActionLabel : VoidActionLabel;
}
