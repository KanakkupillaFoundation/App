using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data.Repositories;

namespace Kanakkupilla.Infrastructure.Tests.Repositories;

public class UserRepositoryTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly UserRepository _repo;

    public UserRepositoryTests()
    {
        _context = TestDbContextFactory.Create();
        _repo = new UserRepository(_context, TimeProvider.System);
    }

    public void Dispose() => _context.Dispose();

    private static User CreateUser(string name = "Test User") => new()
    {
        Id = Guid.NewGuid(),
        DisplayName = name,
        PreferredCurrency = Currency.INR
    };

    [Fact]
    public async Task GetAsync_EmptyDb_ReturnsNull()
    {
        var result = await _repo.GetAsync();
        Assert.Null(result);
    }

    [Fact]
    public async Task AddAsync_ThenGet_ReturnsUser()
    {
        var user = CreateUser("Kanakkupilla");
        await _repo.AddAsync(user);

        var result = await _repo.GetAsync();
        Assert.NotNull(result);
        Assert.Equal("Kanakkupilla", result.DisplayName);
        Assert.Equal(Currency.INR, result.PreferredCurrency);
    }

    [Fact]
    public async Task UpdateAsync_SetsLastModified()
    {
        var user = CreateUser();
        await _repo.AddAsync(user);

        user.DisplayName = "Updated Name";
        await _repo.UpdateAsync(user);

        var result = await _repo.GetAsync();
        Assert.NotNull(result);
        Assert.Equal("Updated Name", result.DisplayName);
        Assert.NotNull(result.LastModifiedAtUtc);
    }
}
