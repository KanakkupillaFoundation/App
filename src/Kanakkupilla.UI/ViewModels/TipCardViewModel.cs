using Kanakkupilla.Application.DTOs;

namespace Kanakkupilla.UI.ViewModels;

/// <summary>
/// Immutable projection of a DailyTipDto for display in the onboarding carousel.
/// No observable properties — values are set once at construction and never change.
/// </summary>
public sealed class TipCardViewModel
{
    public string CategoryDisplayName { get; }
    public string Title { get; }
    public string Content { get; }
    public string GradientStart { get; }
    public string GradientEnd { get; }
    public string IconKey { get; }

    public TipCardViewModel(DailyTipDto dto)
    {
        CategoryDisplayName = dto.CategoryDisplayName;
        Title = dto.Title;
        Content = dto.Content;
        GradientStart = dto.GradientStart;
        GradientEnd = dto.GradientEnd;
        IconKey = dto.IconKey;
    }
}
