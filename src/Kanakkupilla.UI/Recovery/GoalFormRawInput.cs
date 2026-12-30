using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.UI.Recovery;

/// <summary>Exact immutable Goal editor input; no save, replay or durable recovery permission.</summary>
public sealed record GoalFormRawInput(Guid? EditingId, string? Name,
    string? TemplateKey, string? TemplateDisplayName, string? TemplateIconKey,
    string? TargetAmountText, decimal CachedTargetAmount,
    string? ManualSavedAmountText, decimal CachedManualSavedAmount,
    Currency Currency, DateTimeOffset StartDate, bool HasTargetDate,
    DateTimeOffset TargetDate, string? IconKey)
{
    public override string ToString() => "GoalFormRawInput (memory input)";
}
