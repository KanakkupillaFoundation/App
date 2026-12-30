using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class GoalAlertLifecycleTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly MutableTimeProvider _clock;
    private readonly GoalService _goals;
    private readonly PhaseOneAlertService _alerts;

    public GoalAlertLifecycleTests()
    {
        _context = TestDbContextFactory.Create();
        _clock = new MutableTimeProvider(
            new DateTimeOffset(2026, 7, 19, 12, 0, 0, TimeSpan.Zero));
        _context.Users.Add(new User { Id = Guid.NewGuid(), DisplayName = "Goal alerts" });
        _context.SaveChanges();

        var phaseOneRepository = new PhaseOneRepository(_context, _clock);
        var currentUser = new CurrentUserProvider(new UserRepository(_context, _clock));
        var unitOfWork = new InlineUnitOfWork();
        _goals = new GoalService(
            new GoalRepository(_context, _clock),
            new GoalRevisionRepository(_context),
            new RecurringContributionRepository(_context),
            phaseOneRepository,
            currentUser,
            unitOfWork,
            _clock);
        var budgets = new BudgetService(
            new BudgetRepository(_context, _clock),
            new BudgetRevisionRepository(_context),
            new TransactionRepository(_context, _clock),
            phaseOneRepository,
            phaseOneRepository,
            currentUser,
            unitOfWork,
            _clock);
        _alerts = new PhaseOneAlertService(
            currentUser,
            phaseOneRepository,
            budgets,
            _clock,
            _goals);
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task GoalRisk_DismissalPersistsUntilStateEscalatesAndCompletionResolvesIt()
    {
        var targetDate = new DateOnly(2026, 8, 18);
        var goalId = await _goals.AddAsync(
            "Emergency reserve",
            10_000m,
            targetDate: targetDate,
            manualSavedAmount: 1_000m);
        _clock.SetLocalDate(new DateOnly(2026, 8, 3));

        var behind = Assert.Single(await _alerts.GetActiveAlertsAsync());
        Assert.Equal(AlertType.GoalRisk, behind.AlertType);
        Assert.Equal(AlertSeverity.Warning, behind.Severity);
        Assert.Contains("behind pace", behind.Title, StringComparison.OrdinalIgnoreCase);

        await _alerts.DismissAlertAsync(behind.Id);
        await _goals.UpdateAsync(
            goalId,
            "Emergency reserve",
            11_000m,
            targetDate,
            manualSavedAmount: 1_000m);
        Assert.Empty(await _alerts.GetActiveAlertsAsync());

        _clock.SetLocalDate(targetDate);
        var due = Assert.Single(await _alerts.GetActiveAlertsAsync());
        Assert.Equal(AlertSeverity.Critical, due.Severity);
        Assert.Contains("due today", due.Title, StringComparison.OrdinalIgnoreCase);

        await _alerts.DismissAlertAsync(due.Id);
        _clock.SetLocalDate(targetDate.AddDays(1));
        var overdue = Assert.Single(await _alerts.GetActiveAlertsAsync());
        Assert.Equal(AlertSeverity.Critical, overdue.Severity);
        Assert.Contains("overdue", overdue.Title, StringComparison.OrdinalIgnoreCase);

        await _goals.UpdateAsync(
            goalId,
            "Emergency reserve",
            1_000m,
            targetDate,
            manualSavedAmount: 1_000m);
        Assert.Empty(await _alerts.GetActiveAlertsAsync());
    }

    private sealed class MutableTimeProvider(DateTimeOffset localNow) : TimeProvider
    {
        private DateTimeOffset _localNow = localNow;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override DateTimeOffset GetUtcNow() => _localNow.ToUniversalTime();

        public void SetLocalDate(DateOnly date)
            => _localNow = new DateTimeOffset(
                date.ToDateTime(TimeOnly.FromTimeSpan(_localNow.TimeOfDay)),
                _localNow.Offset);
    }
}
