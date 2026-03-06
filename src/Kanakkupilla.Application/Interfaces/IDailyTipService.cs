using Kanakkupilla.Application.DTOs;

namespace Kanakkupilla.Application.Interfaces;

public interface IDailyTipService
{
    /// <summary>Number of financial tips displayed per day in the carousel.</summary>
    const int TipsPerDay = 3;

    Task<IReadOnlyList<DailyTipDto>> GetTodaysTipsAsync(CancellationToken ct = default);
    Task SeedTipsIfNeededAsync(Stream jsonStream, CancellationToken ct = default);
}
