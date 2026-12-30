using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.UI.Recovery;

/// <summary>Immutable local memory copy; invalid text and cached metadata remain distinct.</summary>
public sealed record BudgetFormRawInput(Guid? EditingId, string? Category,
    bool HasSelectedCategory, string? SelectedCategoryKey, string? SelectedCategoryLabel,
    string? LimitAmountText, decimal CachedLimitAmount, Frequency Frequency, Currency Currency,
    DateTimeOffset StartDate, bool HasEndDate, DateTimeOffset EndDate)
{
    public override string ToString() => "BudgetFormRawInput (private local fields)";
}
