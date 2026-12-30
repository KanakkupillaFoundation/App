using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data.Repositories;

namespace Kanakkupilla.Infrastructure.Tests.Repositories;

public class BudgetRepositoryTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly BudgetRepository _repo;
    private readonly Guid _userId = Guid.NewGuid();

    public BudgetRepositoryTests()
    {
        _context = TestDbContextFactory.Create();
        _repo = new BudgetRepository(_context, TimeProvider.System);

        _context.Users.Add(new User { Id = _userId, DisplayName = "Test" });
        _context.SaveChanges();
    }

    public void Dispose() => _context.Dispose();

    private Budget CreateBudget(string category = "food", bool active = true) => new()
    {
        Id = Guid.NewGuid(),
        UserId = _userId,
        Category = category,
        LimitAmount = 5000m,
        StartDate = new DateOnly(2025, 6, 1),
        IsActive = active
    };

    [Fact]
    public async Task GetByIdAsync_ReturnsBudget()
    {
        var budget = CreateBudget();
        await _repo.AddAsync(budget);

        var result = await _repo.GetByIdAsync(budget.Id);
        Assert.NotNull(result);
        Assert.Equal("food", result.Category);
    }

    [Fact]
    public async Task GetActiveByUserIdAsync_ExcludesInactive()
    {
        await _repo.AddAsync(CreateBudget("food", active: true));
        await _repo.AddAsync(CreateBudget("rent", active: false));

        var result = await _repo.GetActiveByUserIdAsync(_userId);
        Assert.Single(result);
        Assert.Equal("food", result[0].Category);
    }

    [Fact]
    public async Task GetByCategoryAsync_ReturnsActiveBudgetForCategory()
    {
        await _repo.AddAsync(CreateBudget("food"));

        var result = await _repo.GetByCategoryAsync(_userId, "food");
        Assert.NotNull(result);
    }

    [Fact]
    public async Task GetByCategoryAsync_ReturnsNull_WhenNoMatch()
    {
        var result = await _repo.GetByCategoryAsync(_userId, "nonexistent");
        Assert.Null(result);
    }

    [Fact]
    public async Task UpdateAsync_PersistsMutableStateWithoutDeletingDefinition()
    {
        var budget = CreateBudget();
        await _repo.AddAsync(budget);
        _context.ChangeTracker.Clear();
        var detached = await _repo.GetByIdAsync(budget.Id);
        Assert.NotNull(detached);
        detached.LimitAmount = 7_500m;
        detached.IsActive = false;

        await _repo.UpdateAsync(detached);

        var persisted = await _repo.GetByIdAsync(budget.Id);
        Assert.NotNull(persisted);
        Assert.Equal(7_500m, persisted.LimitAmount);
        Assert.False(persisted.IsActive);
    }
}
