using System.Globalization;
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

    public async Task SynchronizeApprovedContentAsync(
        Stream manifestStream,
        CancellationToken ct = default)
    {
        var manifest = await JsonSerializer.DeserializeAsync(
            manifestStream,
            ContentJsonContext.Default.FinancialLiteracyManifest,
            ct) ?? throw new InvalidOperationException(
                "Failed to deserialize the financial-literacy manifest.");
        ValidateManifest(manifest);

        var entities = manifest.Items.Select(item => new FinancialTip
        {
            Id = item.Id,
            Category = item.Category,
            Title = item.Title,
            Content = item.Content,
            IsShown = false,
            ShownDate = null
        });

        await _repository.SynchronizeAsync(entities, ct);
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

    private static void ValidateManifest(FinancialLiteracyManifest manifest)
    {
        if (manifest.SchemaVersion != 1)
            throw InvalidManifest("schemaVersion must be 1");
        if (!Version.TryParse(manifest.ContentVersion, out _))
            throw InvalidManifest("contentVersion must be a numeric semantic version");
        if (!string.Equals(manifest.Locale, "en-IN", StringComparison.Ordinal))
            throw InvalidManifest("locale must be en-IN for this manifest");
        if (!string.Equals(manifest.Status, "approved", StringComparison.Ordinal))
            throw InvalidManifest("status must be approved");
        if (!DateOnly.TryParseExact(
                manifest.ReviewedOn,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out _))
        {
            throw InvalidManifest("reviewedOn must use yyyy-MM-dd");
        }
        if (string.IsNullOrWhiteSpace(manifest.ReviewOwner))
            throw InvalidManifest("reviewOwner is required");
        if (string.IsNullOrWhiteSpace(manifest.AdviceBoundary))
            throw InvalidManifest("adviceBoundary is required");
        if (manifest.Sources is not { Count: > 0 } sources)
            throw InvalidManifest("at least one source is required");
        if (manifest.Items is not { Count: > 0 } items)
            throw InvalidManifest("at least one approved item is required");

        var sourceIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in sources)
        {
            if (string.IsNullOrWhiteSpace(source.Id) || !sourceIds.Add(source.Id))
                throw InvalidManifest("source IDs must be non-empty and unique");
            if (string.IsNullOrWhiteSpace(source.Title)
                || string.IsNullOrWhiteSpace(source.Publisher)
                || !Uri.TryCreate(source.Url, UriKind.Absolute, out var sourceUri)
                || sourceUri.Scheme != Uri.UriSchemeHttps)
            {
                throw InvalidManifest("every source requires a title, publisher, and HTTPS URL");
            }
            if (!DateOnly.TryParseExact(
                    source.AccessedOn,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out _))
            {
                throw InvalidManifest("every source accessedOn value must use yyyy-MM-dd");
            }
        }

        var itemIds = new HashSet<int>();
        foreach (var item in items)
        {
            if (item.Id <= 0 || !itemIds.Add(item.Id))
                throw InvalidManifest("item IDs must be positive and unique");
            if (string.IsNullOrWhiteSpace(item.Category)
                || !CategoryThemeConfig.Categories.ContainsKey(item.Category))
                throw InvalidManifest($"item {item.Id} has an unknown category");
            if (string.IsNullOrWhiteSpace(item.Title) || item.Title.Length > 200)
                throw InvalidManifest($"item {item.Id} title must contain 1-200 characters");
            if (string.IsNullOrWhiteSpace(item.Content) || item.Content.Length > 1000)
                throw InvalidManifest($"item {item.Id} content must contain 1-1000 characters");
            if (item.SourceIds is not { Count: > 0 }
                || item.SourceIds.Any(sourceId => !sourceIds.Contains(sourceId)))
            {
                throw InvalidManifest($"item {item.Id} must reference only declared sources");
            }
            if (item.ContextKeys is not { Count: > 0 }
                || item.ContextKeys.Any(string.IsNullOrWhiteSpace))
            {
                throw InvalidManifest($"item {item.Id} must declare at least one context key");
            }
        }
    }

    private static InvalidOperationException InvalidManifest(string reason)
        => new($"Financial-literacy manifest is invalid: {reason}.");

    private sealed record FinancialLiteracyManifest(
        int SchemaVersion,
        string ContentVersion,
        string Locale,
        string Status,
        string ReviewedOn,
        string ReviewOwner,
        string AdviceBoundary,
        List<ContentSource> Sources,
        List<ContentItem> Items);

    private sealed record ContentSource(
        string Id,
        string Publisher,
        string Title,
        string Url,
        string AccessedOn);

    private sealed record ContentItem(
        int Id,
        string Category,
        string Title,
        string Content,
        List<string> SourceIds,
        List<string> ContextKeys);

    /// <summary>
    /// AOT/trimmer-safe JSON source generator for approved content deserialization.
    /// Eliminates reflection-based serialization at publish time.
    /// </summary>
    [JsonSerializable(typeof(FinancialLiteracyManifest))]
    [JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
    private partial class ContentJsonContext : JsonSerializerContext;
}
