using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Infrastructure.Data.Repositories;

namespace Kanakkupilla.Infrastructure.Tests.Repositories;

public class FinancialTipRepositoryTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly FinancialTipRepository _repo;

    public FinancialTipRepositoryTests()
    {
        _context = TestDbContextFactory.Create();
        _repo = new FinancialTipRepository(_context);
    }

    public void Dispose() => _context.Dispose();

    private static FinancialTip CreateTip(int id, string category = "saving") => new()
    {
        Id = id,
        Category = category,
        Title = $"Tip {id}",
        Content = $"Content {id}"
    };

    [Fact]
    public async Task GetCountAsync_EmptyDb_ReturnsZero()
    {
        Assert.Equal(0, await _repo.GetCountAsync());
    }

    [Fact]
    public async Task BulkInsertAsync_InsertsAll()
    {
        var tips = Enumerable.Range(1, 5).Select(i => CreateTip(i)).ToList();
        await _repo.BulkInsertAsync(tips);
        Assert.Equal(5, await _repo.GetCountAsync());
    }

    [Fact]
    public async Task GetTodaysShownAsync_ReturnsOnlyTodaysTips()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var yesterday = today.AddDays(-1);

        var tips = new[]
        {
            new FinancialTip { Id = 1, Category = "a", Title = "T1", Content = "C1", IsShown = true, ShownDate = today },
            new FinancialTip { Id = 2, Category = "a", Title = "T2", Content = "C2", IsShown = true, ShownDate = yesterday },
            new FinancialTip { Id = 3, Category = "a", Title = "T3", Content = "C3", IsShown = false },
        };
        await _repo.BulkInsertAsync(tips);

        var result = await _repo.GetTodaysShownAsync(today);
        Assert.Single(result);
        Assert.Equal(1, result[0].Id);
    }

    [Fact]
    public async Task GetRandomUnshownAsync_ReturnsOnlyUnshown()
    {
        var tips = Enumerable.Range(1, 10).Select(i =>
        {
            var tip = CreateTip(i);
            tip.IsShown = i <= 5; // First 5 are shown
            return tip;
        }).ToList();
        await _repo.BulkInsertAsync(tips);

        var result = await _repo.GetRandomUnshownAsync(3);
        Assert.Equal(3, result.Count);
        Assert.All(result, t => Assert.True(t.Id > 5));
    }

    [Fact]
    public async Task GetRandomUnshownExcludingAsync_ExcludesSpecifiedIds()
    {
        var tips = Enumerable.Range(1, 5).Select(i => CreateTip(i)).ToList();
        await _repo.BulkInsertAsync(tips);

        var result = await _repo.GetRandomUnshownExcludingAsync(3, new[] { 1, 2 });
        Assert.Equal(3, result.Count);
        Assert.DoesNotContain(result, t => t.Id == 1);
        Assert.DoesNotContain(result, t => t.Id == 2);
    }

    [Fact]
    public async Task MarkAsShownAsync_SetsShownFlagAndDate()
    {
        var tips = Enumerable.Range(1, 3).Select(i => CreateTip(i)).ToList();
        await _repo.BulkInsertAsync(tips);

        var today = DateOnly.FromDateTime(DateTime.Now);
        await _repo.MarkAsShownAsync(new[] { 1, 2 }, today);

        var shown = await _repo.GetTodaysShownAsync(today);
        Assert.Equal(2, shown.Count);
    }

    [Fact]
    public async Task ResetAllShownAsync_ClearsAllShownFlags()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var tips = Enumerable.Range(1, 5).Select(i =>
        {
            var tip = CreateTip(i);
            tip.IsShown = true;
            tip.ShownDate = today;
            return tip;
        }).ToList();
        await _repo.BulkInsertAsync(tips);

        await _repo.ResetAllShownAsync();

        var unshown = await _repo.GetRandomUnshownAsync(10);
        Assert.Equal(5, unshown.Count);
    }

    [Fact]
    public async Task MarkAsShownAsync_EmptyList_DoesNotThrow()
    {
        await _repo.MarkAsShownAsync(Array.Empty<int>(), DateOnly.FromDateTime(DateTime.Now));
    }
}

