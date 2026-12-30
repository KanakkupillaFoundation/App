using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Infrastructure.Data.Repositories;

namespace Kanakkupilla.Infrastructure.Tests.Repositories;

public class GoalRepositoryTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly GoalRepository _repo;
    private readonly Guid _userId = Guid.NewGuid();

    public GoalRepositoryTests()
    {
        _context = TestDbContextFactory.Create();
        _repo = new GoalRepository(_context, TimeProvider.System);

        _context.Users.Add(new User { Id = _userId, DisplayName = "Test" });
        _context.SaveChanges();
    }

    public void Dispose() => _context.Dispose();

    private Goal CreateGoal(string name = "Emergency Fund", bool completed = false, bool archived = false) => new()
    {
        Id = Guid.NewGuid(),
        UserId = _userId,
        Name = name,
        TargetAmount = 100000m,
        SavedAmount = completed ? 100000m : 25000m,
        ManualSavedAmount = completed ? 100000m : 25000m,
        StartDate = new DateOnly(2026, 1, 1),
        IsCompleted = completed,
        IsArchived = archived
    };

    [Fact]
    public async Task GetByIdAsync_ReturnsGoal()
    {
        var goal = CreateGoal();
        await _repo.AddAsync(goal);

        var result = await _repo.GetByIdAsync(goal.Id);
        Assert.NotNull(result);
        Assert.Equal("Emergency Fund", result.Name);
    }

    [Fact]
    public async Task GetVisibleByUserIdAsync_IncludesCompletedAndExcludesArchived()
    {
        await _repo.AddAsync(CreateGoal("Active"));
        await _repo.AddAsync(CreateGoal("Done", completed: true));
        await _repo.AddAsync(CreateGoal("Old", archived: true));

        var result = await _repo.GetVisibleByUserIdAsync(_userId);
        Assert.Equal(2, result.Count);
        Assert.Equal("Active", result[0].Name);
        Assert.Equal("Done", result[1].Name);
    }

    [Fact]
    public async Task UpdateAsync_SetsLastModified()
    {
        var goal = CreateGoal();
        await _repo.AddAsync(goal);

        goal.SavedAmount = 50000m;
        await _repo.UpdateAsync(goal);

        var result = await _repo.GetByIdAsync(goal.Id);
        Assert.NotNull(result);
        Assert.Equal(50000m, result.SavedAmount);
        Assert.NotNull(result.LastModifiedAtUtc);
    }

    [Fact]
    public async Task UpdateAsync_ArchivesWithoutRemovingGoal()
    {
        var goal = CreateGoal();
        await _repo.AddAsync(goal);

        goal.IsArchived = true;
        await _repo.UpdateAsync(goal);

        var stored = await _repo.GetByIdAsync(goal.Id);
        Assert.NotNull(stored);
        Assert.True(stored.IsArchived);
    }
}
