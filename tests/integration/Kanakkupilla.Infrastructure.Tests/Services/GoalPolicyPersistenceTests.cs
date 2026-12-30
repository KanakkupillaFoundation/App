using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class GoalPolicyPersistenceTests
{
    [Fact]
    public async Task Create_WhenRevisionWriteFails_RollsBackGoalAndRevision()
    {
        await using var fixture = await SqliteFixture.CreateAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.CreateService(failAfterRevisionWrite: true)
                .AddAsync("Emergency fund", 100_000m, manualSavedAmount: 10_000m));

        fixture.Context.ChangeTracker.Clear();
        Assert.Empty(await fixture.Context.Goals.ToListAsync());
        Assert.Empty(await fixture.Context.GoalRevisions.ToListAsync());
    }

    [Fact]
    public async Task Update_WhenRevisionWriteFails_RollsBackDefinitionAndRevision()
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        var id = await fixture.CreateService()
            .AddAsync("Emergency fund", 100_000m, manualSavedAmount: 10_000m);
        fixture.Context.ChangeTracker.Clear();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.CreateService(failAfterRevisionWrite: true)
                .UpdateAsync(id, "Emergency fund", 120_000m, manualSavedAmount: 10_000m));

        fixture.Context.ChangeTracker.Clear();
        var goal = await fixture.Context.Goals.SingleAsync();
        Assert.Equal("Emergency fund", goal.Name);
        Assert.Equal(100_000m, goal.TargetAmount);
        Assert.Equal(10_000m, goal.ManualSavedAmount);
        Assert.Equal(10_000m, goal.SavedAmount);
        Assert.Single(await fixture.Context.GoalRevisions.ToListAsync());
    }

    [Fact]
    public async Task Archive_WhenRevisionWriteFails_RollsBackArchiveAndRevision()
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        var id = await fixture.CreateService().AddAsync("Emergency fund", 100_000m);
        fixture.Context.ChangeTracker.Clear();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.CreateService(failAfterRevisionWrite: true).ArchiveAsync(id));

        fixture.Context.ChangeTracker.Clear();
        Assert.False((await fixture.Context.Goals.SingleAsync()).IsArchived);
        Assert.Single(await fixture.Context.GoalRevisions.ToListAsync());
    }

    private sealed class SqliteFixture : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;

        private SqliteFixture(
            SqliteConnection connection,
            Data.KanakkupillaDbContext context)
        {
            _connection = connection;
            Context = context;
        }

        public Data.KanakkupillaDbContext Context { get; }

        public static async Task<SqliteFixture> CreateAsync()
        {
            var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var options = new DbContextOptionsBuilder<Data.KanakkupillaDbContext>()
                .UseSqlite(connection)
                .Options;
            var context = new Data.KanakkupillaDbContext(options);
            await context.Database.EnsureCreatedAsync();
            context.Users.Add(new User { Id = Guid.NewGuid(), DisplayName = "Goal rollback" });
            await context.SaveChangesAsync();
            return new SqliteFixture(connection, context);
        }

        public GoalService CreateService(bool failAfterRevisionWrite = false)
        {
            var clock = TimeProvider.System;
            var phaseOneRepository = new PhaseOneRepository(Context, clock);
            IGoalRevisionRepository revisions = new GoalRevisionRepository(Context);
            if (failAfterRevisionWrite)
                revisions = new FailingAfterWriteGoalRevisionRepository(revisions);

            return new GoalService(
                new GoalRepository(Context, clock),
                revisions,
                new RecurringContributionRepository(Context),
                phaseOneRepository,
                new CurrentUserProvider(new UserRepository(Context, clock)),
                new EfUnitOfWork(Context),
                clock);
        }

        public async ValueTask DisposeAsync()
        {
            await Context.DisposeAsync();
            await _connection.DisposeAsync();
        }
    }

    private sealed class FailingAfterWriteGoalRevisionRepository(
        IGoalRevisionRepository inner) : IGoalRevisionRepository
    {
        public Task<IReadOnlyList<GoalRevision>> GetByGoalIdAsync(
            Guid goalId,
            CancellationToken ct = default)
            => inner.GetByGoalIdAsync(goalId, ct);

        public Task<IReadOnlyList<GoalRevision>> GetByUserIdAsync(
            Guid userId,
            CancellationToken ct = default)
            => inner.GetByUserIdAsync(userId, ct);

        public async Task AddAsync(GoalRevision revision, CancellationToken ct = default)
        {
            await inner.AddAsync(revision, ct);
            throw new InvalidOperationException("Injected goal revision failure.");
        }
    }
}
