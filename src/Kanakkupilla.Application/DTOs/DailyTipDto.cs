namespace Kanakkupilla.Application.DTOs;

public record DailyTipDto(
    int Id,
    string Category,
    string CategoryDisplayName,
    string Title,
    string Content,
    string GradientStart,
    string GradientEnd,
    string IconKey);
