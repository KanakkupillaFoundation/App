using System.Collections.Immutable;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.UI.Recovery;

/// <summary>Immutable memory copy of original editor input, not a restored review or permission.</summary>
public sealed record TransactionFormRawInput(
    string AmountText, string TransactionDateText, string Category, string? Note,
    string CorrectionReason, string TagInput, string TemplateName, string CalculatorContext,
    Guid? EditingId, decimal CachedAmount, DateOnly CachedTransactionDate,
    TransactionType TransactionType, TransactionType? SelectedTransactionType,
    Guid? SelectedAccountId, TransactionAccountRawInput? SelectedAccount,
    TransactionAccountRawInput? SelectedTransferAccount, TransactionCategoryRawInput? SelectedCategory,
    bool IsSplit, bool IsAdvancedExpanded, bool IsConfirming, bool IsRecordSaved, bool IsSaving,
    decimal? CalculatorAccumulator, string? CalculatorOperator, bool CalculatorStartsNewEntry,
    ImmutableArray<string> SelectedTags, ImmutableArray<TransactionSplitRawInput> SplitAllocations)
{
    public override string ToString() => "TransactionFormRawInput (memory input)";
}

public sealed record TransactionAccountRawInput(Guid Id, string Label, decimal Balance, Currency Currency)
{
    public override string ToString() => "TransactionAccountRawInput";
}

public sealed record TransactionCategoryRawInput(string Key, string Label, bool IsVisible)
{
    public override string ToString() => "TransactionCategoryRawInput";
}

public sealed record TransactionSplitRawInput(int Ordinal, TransactionCategoryRawInput? SelectedCategory,
    string AmountText, decimal CachedParsedAmount)
{
    public override string ToString() => "TransactionSplitRawInput";
}
