using System.Text;
using System.Text.Json;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public class DailyTipServiceTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly FinancialTipRepository _repo;
    private readonly DailyTipService _service;

    public DailyTipServiceTests()
    {
        _context = TestDbContextFactory.Create();
        _repo = new FinancialTipRepository(_context);
        _service = new DailyTipService(_repo, TimeProvider.System);
    }

    public void Dispose() => _context.Dispose();

    private static FinancialTip CreateTip(int id, string category = "saving") => new()
    {
        Id = id,
        Category = category,
        Title = $"Tip {id}",
        Content = $"Content {id}"
    };

    private static Stream CreateManifestStream(IEnumerable<object> tips, string status = "approved")
    {
        var json = JsonSerializer.Serialize(new
        {
            SchemaVersion = 1,
            ContentVersion = "2026.7.1",
            Locale = "en-IN",
            Status = status,
            ReviewedOn = "2026-07-19",
            ReviewOwner = "Test reviewers",
            AdviceBoundary = "General education only.",
            Sources = new[]
            {
                new
                {
                    Id = "official-source",
                    Publisher = "Official publisher",
                    Title = "Official education material",
                    Url = "https://example.test/education",
                    AccessedOn = "2026-07-19"
                }
            },
            Items = tips
        });
        return new MemoryStream(Encoding.UTF8.GetBytes(json));
    }

    private static object CreateManifestItem(
        int id,
        string category = "saving",
        string? title = null,
        string? content = null) => new
        {
            Id = id,
            Category = category,
            Title = title ?? $"Tip {id}",
            Content = content ?? $"Content {id}",
            SourceIds = new[] { "official-source" },
            ContextKeys = new[] { "test" }
        };

    [Fact]
    public async Task SynchronizeApprovedContentAsync_SeedsFromManifest()
    {
        var content = Enumerable.Range(1, 5).Select(i => CreateManifestItem(i));

        using var stream = CreateManifestStream(content);
        await _service.SynchronizeApprovedContentAsync(stream);

        Assert.Equal(5, await _repo.GetCountAsync());
    }

    [Fact]
    public async Task SynchronizeApprovedContentAsync_ReplacesObsoleteContentAndPreservesHistory()
    {
        var shownDate = new DateOnly(2026, 7, 18);
        await _repo.BulkInsertAsync(new[]
        {
            new FinancialTip
            {
                Id = 1,
                Category = "saving",
                Title = "Old title",
                Content = "Old content",
                IsShown = true,
                ShownDate = shownDate
            },
            CreateTip(99)
        });

        var approved = new[]
        {
            CreateManifestItem(1, title: "Revised title", content: "Revised content"),
            CreateManifestItem(2)
        };
        using var stream = CreateManifestStream(approved);
        await _service.SynchronizeApprovedContentAsync(stream);

        var rows = await _context.FinancialTips.OrderBy(tip => tip.Id).ToListAsync();
        Assert.Equal(new[] { 1, 2 }, rows.Select(tip => tip.Id).ToArray());
        Assert.Equal("Revised title", rows[0].Title);
        Assert.True(rows[0].IsShown);
        Assert.Equal(shownDate, rows[0].ShownDate);
        Assert.False(rows[1].IsShown);
    }

    [Fact]
    public async Task SynchronizeApprovedContentAsync_RejectsUnapprovedManifest()
    {
        using var stream = CreateManifestStream([CreateManifestItem(1)], status: "draft");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.SynchronizeApprovedContentAsync(stream));

        Assert.Contains("status must be approved", exception.Message);
        Assert.Equal(0, await _repo.GetCountAsync());
    }

    [Fact]
    public async Task SynchronizeApprovedContentAsync_RejectsUndeclaredSource()
    {
        var item = new
        {
            Id = 1,
            Category = "saving",
            Title = "Title",
            Content = "Content",
            SourceIds = new[] { "missing-source" },
            ContextKeys = new[] { "test" }
        };
        using var stream = CreateManifestStream([item]);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.SynchronizeApprovedContentAsync(stream));

        Assert.Contains("declared sources", exception.Message);
    }

    [Fact]
    public async Task GetTodaysTipsAsync_ReturnsTipsPerDay()
    {
        // Seed enough tips
        var tips = Enumerable.Range(1, 20).Select(i => CreateTip(i)).ToList();
        await _repo.BulkInsertAsync(tips);

        var result = await _service.GetTodaysTipsAsync();

        Assert.Equal(IDailyTipService.TipsPerDay, result.Count);
    }

    [Fact]
    public async Task GetTodaysTipsAsync_ReturnsSameTips_OnSecondCall()
    {
        var tips = Enumerable.Range(1, 20).Select(i => CreateTip(i)).ToList();
        await _repo.BulkInsertAsync(tips);

        var first = await _service.GetTodaysTipsAsync();
        var second = await _service.GetTodaysTipsAsync();

        Assert.Equal(first.Select(t => t.Id).OrderBy(x => x), second.Select(t => t.Id).OrderBy(x => x));
    }

    [Fact]
    public async Task GetTodaysTipsAsync_MapsThemeCorrectly()
    {
        // Seed enough tips with a known category
        var tips = Enumerable.Range(1, 10).Select(i => CreateTip(i, "budgeting")).ToList();
        await _repo.BulkInsertAsync(tips);

        var result = await _service.GetTodaysTipsAsync();

        // All returned DTOs should have valid theme data from CategoryThemeConfig
        Assert.All(result, dto =>
        {
            Assert.False(string.IsNullOrWhiteSpace(dto.GradientStart));
            Assert.False(string.IsNullOrWhiteSpace(dto.GradientEnd));
            Assert.False(string.IsNullOrWhiteSpace(dto.IconKey));
            Assert.Equal("Budgeting", dto.CategoryDisplayName);
        });
    }

    [Fact]
    public async Task GetTodaysTipsAsync_HandlesFullCycleReset()
    {
        // Create exactly TipsPerDay tips — after showing them all, cycle should reset
        var count = IDailyTipService.TipsPerDay;
        var tips = Enumerable.Range(1, count).Select(i => CreateTip(i)).ToList();
        await _repo.BulkInsertAsync(tips);

        // First call marks all as shown
        var first = await _service.GetTodaysTipsAsync();
        Assert.Equal(count, first.Count);

        // Mark them for yesterday to simulate next day
        var yesterday = DateOnly.FromDateTime(DateTime.Now).AddDays(-1);
        foreach (var tip in _context.FinancialTips)
        {
            tip.ShownDate = yesterday;
        }
        await _context.SaveChangesAsync();

        // Second call should trigger a reset and still return tips
        var second = await _service.GetTodaysTipsAsync();
        Assert.Equal(count, second.Count);
    }
}
