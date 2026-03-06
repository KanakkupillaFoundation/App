using System.Text.Json;
using System.Text.Json.Serialization;
using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Interfaces.Repositories;

namespace Kanakkupilla.Infrastructure.Services;

public partial class DailyTipService : IDailyTipService
{
    private readonly IFinancialTipRepository _repository;
    private readonly TimeProvider _timeProvider;

    public DailyTipService(IFinancialTipRepository repository, TimeProvider timeProvider)
    {
        _repository = repository;
        _timeProvider = timeProvider;
    }

    public async Task<IReadOnlyList<DailyTipDto>> GetTodaysTipsAsync(CancellationToken ct = default)
    {
        // GetLocalNow() — tips should reset at midnight local time (IST),
        // not UTC midnight (5:30 AM IST). Users see "today's tips" based on their local day.
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);

        // Check if we already have today's tips
        var todaysTips = await _repository.GetTodaysShownAsync(today, ct);
        if (todaysTips.Count >= IDailyTipService.TipsPerDay)
            return todaysTips.Take(IDailyTipService.TipsPerDay).Select(MapToDto).ToList();

        // Pick up to TipsPerDay random unshown tips (may be fewer if cycle is nearly complete)
        var selected = (await _repository.GetRandomUnshownAsync(IDailyTipService.TipsPerDay, ct)).ToList();

        // If we got fewer than TipsPerDay, the current cycle is exhausted.
        // Use whatever remains, then reset and pick more from the fresh cycle.
        if (selected.Count < IDailyTipService.TipsPerDay)
        {
            var remaining = IDailyTipService.TipsPerDay - selected.Count;
            var alreadySelectedIds = selected.Select(t => t.Id).ToList();

            // Reset all shown flags to start a new cycle
            await _repository.ResetAllShownAsync(ct);

            // Pick additional tips from the fresh cycle, excluding the ones we already grabbed
            // (those were unshown before reset, so they're still unshown — exclude by ID)
            var additional = await _repository.GetRandomUnshownExcludingAsync(remaining, alreadySelectedIds, ct);
            selected.AddRange(additional);
        }

        // Mark all selected tips as shown with today's date
        await _repository.MarkAsShownAsync(selected.Select(t => t.Id), today, ct);

        return selected.Select(MapToDto).ToList();
    }

    public async Task SeedTipsIfNeededAsync(Stream jsonStream, CancellationToken ct = default)
    {
        var count = await _repository.GetCountAsync(ct);
        if (count > 0)
            return; // Already seeded

        var seedTips = await JsonSerializer.DeserializeAsync(jsonStream, SeedJsonContext.Default.ListSeedTip, ct)
            ?? throw new InvalidOperationException("Failed to deserialize financial tips JSON.");

        var entities = seedTips.Select(s => new FinancialTip
        {
            Id = s.Id,
            Category = s.Category,
            Title = s.Title,
            Content = s.Content,
            IsShown = false,
            ShownDate = null
        });

        await _repository.BulkInsertAsync(entities, ct);
    }

    private static DailyTipDto MapToDto(FinancialTip tip)
    {
        var theme = CategoryThemeConfig.GetTheme(tip.Category);

        return new DailyTipDto(
            tip.Id,
            tip.Category,
            theme.DisplayName,
            tip.Title,
            tip.Content,
            theme.GradientStart,
            theme.GradientEnd,
            theme.IconKey);
    }

    private record SeedTip(int Id, string Category, string Title, string Content);

    /// <summary>
    /// AOT/trimmer-safe JSON source generator for seed data deserialization.
    /// Eliminates reflection-based serialization at publish time.
    /// </summary>
    [JsonSerializable(typeof(List<SeedTip>))]
    [JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
    private partial class SeedJsonContext : JsonSerializerContext;
}
