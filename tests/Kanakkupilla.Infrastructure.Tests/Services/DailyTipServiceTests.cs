using System.Text;
using System.Text.Json;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;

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

    private static Stream CreateSeedStream(IEnumerable<object> tips)
    {
        var json = JsonSerializer.Serialize(tips);
        return new MemoryStream(Encoding.UTF8.GetBytes(json));
    }

    [Fact]
    public async Task SeedTipsIfNeededAsync_SeedsFromJson()
    {
        var seedData = Enumerable.Range(1, 5).Select(i => new
        {
            Id = i,
            Category = "saving",
            Title = $"Tip {i}",
            Content = $"Content {i}"
        });

        using var stream = CreateSeedStream(seedData);
        await _service.SeedTipsIfNeededAsync(stream);

        Assert.Equal(5, await _repo.GetCountAsync());
    }

    [Fact]
    public async Task SeedTipsIfNeededAsync_DoesNotReseed_WhenDataExists()
    {
        await _repo.BulkInsertAsync(new[] { CreateTip(1) });

        var seedData = Enumerable.Range(10, 5).Select(i => new
        {
            Id = i,
            Category = "saving",
            Title = $"Tip {i}",
            Content = $"Content {i}"
        });
        using var stream = CreateSeedStream(seedData);
        await _service.SeedTipsIfNeededAsync(stream);

        // Should still have only 1 tip (the original), not 6
        Assert.Equal(1, await _repo.GetCountAsync());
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
