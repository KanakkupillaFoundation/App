using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public class GoalServiceTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly GoalService _service;
    private readonly Guid _userId = Guid.NewGuid();

    public GoalServiceTests()
    {
        _context = TestDbContextFactory.Create();
        _context.Users.Add(new User { Id = _userId, DisplayName = "Test" });
        _context.SaveChanges();
        _service = CreateService(_context);
    }

    public void Dispose() => _context.Dispose();

    private void ClearTracker() => _context.ChangeTracker.Clear();

    [Fact]
    public async Task AddAsync_CreatesAuditableGoalAndReturnsId()
    {
        var id = await _service.AddAsync(
            " Emergency Fund ",
            100000m,
            targetDate: DateOnly.FromDateTime(DateTime.Today).AddYears(1),
            manualSavedAmount: 10000m);

        var dto = await _service.GetProgressByIdAsync(id);
        Assert.NotNull(dto);
        Assert.Equal("Emergency Fund", dto.Name);
        Assert.Equal(100000m, dto.TargetAmount);
        Assert.Equal(10000m, dto.SavedAmount);
        Assert.Equal(10000m, dto.ManualSavedAmount);
        Assert.Equal(0m, dto.RecordedContributionAmount);
        Assert.Equal(0.1, dto.CompletionPercentage, precision: 4);
        Assert.Equal(GoalLifecycleState.Active, dto.LifecycleState);
        Assert.Equal(GoalProgressCalculator.MethodVersion, dto.CalculationMethodVersion);
        Assert.Equal(1, dto.RevisionCount);
        var revision = Assert.Single(await _service.GetHistoryAsync(id));
        Assert.Equal(GoalRevisionKind.Created, revision.RevisionKind);
        Assert.Equal(10000m, revision.ManualSavedAmount);
    }

    [Fact]
    public async Task GetAllProgressAsync_IncludesCompletedGoals()
    {
        await _service.AddAsync("Active", 10000m);
        await _service.AddAsync("Done", 20000m, manualSavedAmount: 20000m);

        var result = await _service.GetAllProgressAsync();

        Assert.Equal(2, result.Count);
        Assert.Contains(result, goal => goal.Name == "Done" && goal.IsCompleted);
    }

    [Fact]
    public async Task GetAllProgressAsync_NoUser_ReturnsEmpty()
    {
        using var context = TestDbContextFactory.Create();
        var service = CreateService(context);

        Assert.Empty(await service.GetAllProgressAsync());
    }

    [Fact]
    public async Task UpdateAsync_ChangesTargetAndDateAndAppendsRevision()
    {
        var id = await _service.AddAsync("Vacation", 50000m, manualSavedAmount: 5000m);
        ClearTracker();

        await _service.UpdateAsync(
            id,
            "Vacation",
            60000m,
            DateOnly.FromDateTime(DateTime.Today).AddYears(2),
            null,
            5000m);

        var dto = await _service.GetProgressByIdAsync(id);
        Assert.NotNull(dto);
        Assert.Equal("Vacation", dto.Name);
        Assert.Equal(5000m, dto.SavedAmount);
        Assert.Equal(55000m, dto.RemainingAmount);
        Assert.False(dto.IsCompleted);
        Assert.Equal(2, dto.RevisionCount);
        Assert.Equal(
            [GoalRevisionKind.Created, GoalRevisionKind.Updated],
            (await _service.GetHistoryAsync(id)).Select(item => item.RevisionKind));
    }

    [Fact]
    public async Task UpdateAsync_RejectsChangesToCreationEvidence()
    {
        var id = await _service.AddAsync(
            "Vacation",
            50000m,
            iconKey: "IconTravel",
            manualSavedAmount: 12000m);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.UpdateAsync(id, "Trip", 50000m, iconKey: "IconTravel", manualSavedAmount: 12000m));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.UpdateAsync(id, "Vacation", 50000m, iconKey: "IconHome", manualSavedAmount: 12000m));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.UpdateAsync(id, "Vacation", 50000m, iconKey: "IconTravel", manualSavedAmount: 13000m));

        Assert.Single(await _service.GetHistoryAsync(id));
    }

    [Fact]
    public async Task UpdateAsync_NoChange_DoesNotAppendRevision()
    {
        var id = await _service.AddAsync("Reserve", 10000m, manualSavedAmount: 1000m);
        var original = await _service.GetProgressByIdAsync(id);

        await _service.UpdateAsync(
            id,
            original!.Name,
            original.TargetAmount,
            original.TargetDate,
            original.IconKey,
            original.ManualSavedAmount);

        Assert.Single(await _service.GetHistoryAsync(id));
    }

    [Fact]
    public async Task ArchiveAsync_PreservesGoalAndAppendsArchiveRevision()
    {
        var id = await _service.AddAsync("Archive Me", 10000m);
        ClearTracker();

        await _service.ArchiveAsync(id);
        await _service.ArchiveAsync(id);

        Assert.Empty(await _service.GetAllProgressAsync());
        var stored = await _context.Goals.AsNoTracking().SingleAsync(goal => goal.Id == id);
        Assert.True(stored.IsArchived);
        var history = await _service.GetHistoryAsync(id);
        Assert.Equal(2, history.Count);
        Assert.Equal(GoalRevisionKind.Archived, history[^1].RevisionKind);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task AddAsync_InvalidTarget_Throws(decimal target)
        => await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => _service.AddAsync("Test", target));

    [Fact]
    public async Task AddAsync_TargetBeforeStart_Throws()
        => await Assert.ThrowsAsync<ArgumentException>(
            () => _service.AddAsync(
                "Past",
                1000m,
                targetDate: DateOnly.FromDateTime(DateTime.Today).AddDays(-1)));

    [Fact]
    public async Task AddAsync_NoUser_ThrowsInvalidOperation()
    {
        using var context = TestDbContextFactory.Create();
        var service = CreateService(context);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.AddAsync("Test", 1000m));
    }

    [Fact]
    public async Task DirectLifecycleCalls_RejectGoalOwnedByAnotherProfile()
    {
        var foreignGoal = new Goal
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            Name = "Foreign goal",
            TargetAmount = 10000m,
            Currency = Currency.INR,
            StartDate = DateOnly.FromDateTime(DateTime.Today),
        };
        _context.Users.Add(new User { Id = foreignGoal.UserId, DisplayName = "Other" });
        _context.Goals.Add(foreignGoal);
        await _context.SaveChangesAsync();
        ClearTracker();

        Assert.Null(await _service.GetProgressByIdAsync(foreignGoal.Id));
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            _service.UpdateAsync(foreignGoal.Id, "Changed", 20000m));
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            _service.ArchiveAsync(foreignGoal.Id));
        Assert.NotNull(await _context.Goals.FindAsync(foreignGoal.Id));
    }

    private static GoalService CreateService(Data.KanakkupillaDbContext context)
    {
        var clock = TimeProvider.System;
        var currentUser = new CurrentUserProvider(new UserRepository(context, clock));
        var phaseOneRepository = new PhaseOneRepository(context, clock);
        return new GoalService(
            new GoalRepository(context, clock),
            new GoalRevisionRepository(context),
            new RecurringContributionRepository(context),
            phaseOneRepository,
            currentUser,
            new InlineUnitOfWork(),
            clock);
    }
}
