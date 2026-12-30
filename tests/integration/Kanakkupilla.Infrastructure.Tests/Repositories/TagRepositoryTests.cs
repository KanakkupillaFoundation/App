using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Infrastructure.Data.Repositories;

namespace Kanakkupilla.Infrastructure.Tests.Repositories;

public class TagRepositoryTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly TagRepository _repo;

    public TagRepositoryTests()
    {
        _context = TestDbContextFactory.Create();
        _repo = new TagRepository(_context);
    }

    public void Dispose() => _context.Dispose();

    private static Tag CreateTag(string name, string? color = null) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        ColorHex = color
    };

    [Fact]
    public async Task GetAllAsync_ReturnsSortedByName()
    {
        await _repo.AddAsync(CreateTag("Wedding"));
        await _repo.AddAsync(CreateTag("Diwali"));
        await _repo.AddAsync(CreateTag("Medical"));

        var result = await _repo.GetAllAsync();
        Assert.Equal(3, result.Count);
        Assert.Equal("Diwali", result[0].Name);
        Assert.Equal("Medical", result[1].Name);
        Assert.Equal("Wedding", result[2].Name);
    }

    [Fact]
    public async Task GetByNameAsync_ReturnsByExactName()
    {
        await _repo.AddAsync(CreateTag("Wedding", "#FF5722"));

        var result = await _repo.GetByNameAsync("Wedding");
        Assert.NotNull(result);
        Assert.Equal("#FF5722", result.ColorHex);
    }

    [Fact]
    public async Task GetByNameAsync_ReturnsNull_WhenNotFound()
    {
        var result = await _repo.GetByNameAsync("Nonexistent");
        Assert.Null(result);
    }

    [Fact]
    public async Task DeleteAsync_RemovesTag()
    {
        var tag = CreateTag("Temp");
        await _repo.AddAsync(tag);

        await _repo.DeleteAsync(tag.Id);
        Assert.Null(await _repo.GetByIdAsync(tag.Id));
    }
}

