namespace Kanakkupilla.UI.ViewModels;

/// <summary>A UI-only goal name and icon prefill with no financial assumptions.</summary>
public sealed record GoalTemplateOption(
    string Key,
    string DisplayName,
    string IconKey)
{
    public override string ToString() => DisplayName;
}
