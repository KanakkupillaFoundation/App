using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public class GoalServiceTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly GoalService _service;
    private readonly Guid _userId = Guid.NewGuid();

    public GoalServiceTests()
    {
        _context = TestDbContextFactory.Create();
        var goalRepo = new GoalRepository(_context, TimeProvider.System);
        var currentUser = new CurrentUserProvider(new UserRepository(_context, TimeProvider.System));
        _service = new GoalService(goalRepo, currentUser, TimeProvider.System);

        _context.Users.Add(new User { Id = _userId, DisplayName = "Test" });
        _context.SaveChanges();
    }

    public void Dispose() => _context.Dispose();

    private void ClearTracker() => _context.ChangeTracker.Clear();

    [Fact]
    public async Task AddAsync_CreatesGoal_ReturnsId()
    {
        var id = await _service.AddAsync("Emergency Fund", 100000m);

        Assert.NotEqual(Guid.Empty, id);
        var dto = await _service.GetProgressByIdAsync(id);
        Assert.NotNull(dto);
        Assert.Equal("Emergency Fund", dto.Name);
        Assert.Equal(100000m, dto.TargetAmount);
        Assert.Equal(0m, dto.SavedAmount);
        Assert.Equal(0.0, dto.CompletionPercentage);
    }

    [Fact]
    public async Task GetAllProgressAsync_ReturnsActiveGoals()
    {
        await _service.AddAsync("Goal 1", 10000m);
        await _service.AddAsync("Goal 2", 20000m);

        var result = await _service.GetAllProgressAsync();

        Assert.Equal(2, result.Count);
    }

    [Fact]
    public async Task GetAllProgressAsync_NoUser_ReturnsEmpty()
    {
        var ctx = TestDbContextFactory.Create();
        var svc = new GoalService(new GoalRepository(ctx, TimeProvider.System), new CurrentUserProvider(new UserRepository(ctx, TimeProvider.System)), TimeProvider.System);

        var result = await svc.GetAllProgressAsync();

        Assert.Empty(result);
        ctx.Dispose();
    }

    [Fact]
    public async Task ContributeAsync_IncreasesSavedAmount()
    {
        var id = await _service.AddAsync("Vacation", 50000m);
        ClearTracker();

        await _service.ContributeAsync(id, 10000m);

        var dto = await _service.GetProgressByIdAsync(id);
        Assert.NotNull(dto);
        Assert.Equal(10000m, dto.SavedAmount);
        Assert.Equal(40000m, dto.RemainingAmount);
        Assert.False(dto.IsCompleted);
    }

    [Fact]
    public async Task ContributeAsync_ReachesTarget_MarksCompleted()
    {
        var id = await _service.AddAsync("Small Goal", 1000m);
        ClearTracker();

        await _service.ContributeAsync(id, 1000m);

        var dto = await _service.GetProgressByIdAsync(id);
        Assert.NotNull(dto);
        Assert.True(dto.IsCompleted);
        Assert.Equal(1.0, dto.CompletionPercentage);
    }

    [Fact]
    public async Task ContributeAsync_NegativeAmount_Throws()
    {
        var id = await _service.AddAsync("Test", 1000m);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => _service.ContributeAsync(id, -100m));
    }

    [Fact]
    public async Task ContributeAsync_ZeroAmount_Throws()
    {
        var id = await _service.AddAsync("Test", 1000m);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => _service.ContributeAsync(id, 0m));
    }

    [Fact]
    public async Task UpdateAsync_ChangesFields()
    {
        var id = await _service.AddAsync("Old Name", 10000m);
        ClearTracker();

        await _service.UpdateAsync(id, "New Name", 20000m,
            targetDate: new DateOnly(2026, 12, 31), iconKey: "star");

        var dto = await _service.GetProgressByIdAsync(id);
        Assert.NotNull(dto);
        Assert.Equal("New Name", dto.Name);
        Assert.Equal(20000m, dto.TargetAmount);
        Assert.Equal(new DateOnly(2026, 12, 31), dto.TargetDate);
        Assert.Equal("star", dto.IconKey);
    }

    [Fact]
    public async Task ArchiveAsync_SetsArchiveFlag()
    {
        var id = await _service.AddAsync("Archive Me", 10000m);
        ClearTracker();

        await _service.ArchiveAsync(id);

        // Archived goals should not appear in GetAllProgressAsync (active only)
        var all = await _service.GetAllProgressAsync();
        Assert.Empty(all);
    }

    [Fact]
    public async Task DeleteAsync_RemovesGoal()
    {
        var id = await _service.AddAsync("Delete Me", 10000m);

        await _service.DeleteAsync(id);

        Assert.Null(await _service.GetProgressByIdAsync(id));
    }

    [Fact]
    public async Task AddAsync_NoUser_ThrowsInvalidOperation()
    {
        var ctx = TestDbContextFactory.Create();
        var svc = new GoalService(new GoalRepository(ctx, TimeProvider.System), new CurrentUserProvider(new UserRepository(ctx, TimeProvider.System)), TimeProvider.System);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => svc.AddAsync("Test", 1000m));
        ctx.Dispose();
    }
}
