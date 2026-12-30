using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;

namespace Kanakkupilla.Infrastructure.Tests.Repositories;

public class PhaseOneRepositoryTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly PhaseOneRepository _repo;
    private readonly Guid _userId = Guid.NewGuid();

    public PhaseOneRepositoryTests()
    {
        _context = TestDbContextFactory.Create();
        _repo = new PhaseOneRepository(_context, TimeProvider.System);
        _context.Users.Add(new User { Id = _userId, DisplayName = "Phase One" });
        _context.SaveChanges();
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task IncomeSourceRepository_AddAndGetByUser_ReturnsActiveIncome()
    {
        IIncomeSourceRepository repo = _repo;
        await repo.AddAsync(new IncomeSource
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Name = "Salary",
            Amount = 90000m,
            Frequency = Frequency.Monthly,
        });

        var result = await repo.GetByUserIdAsync(_userId);

        Assert.Single(result);
        Assert.Equal("Salary", result[0].Name);
    }

    [Fact]
    public async Task FinancialAlertRepository_DismissAsync_HidesAlert()
    {
        IFinancialAlertRepository repo = _repo;
        var id = Guid.NewGuid();
        await repo.AddAsync(new FinancialAlert
        {
            Id = id,
            UserId = _userId,
            AlertType = AlertType.SubscriptionDue,
            Severity = AlertSeverity.Warning,
            Title = "Subscription due",
            Message = "Netflix renews this week.",
        });

        await repo.DismissAsync(id);

        var result = await repo.GetActiveByUserIdAsync(_userId);
        Assert.Empty(result);
    }

    [Fact]
    public async Task PhaseOneAlertService_DismissAlert_RemovesAlertFromCenter()
    {
        IFinancialAlertRepository repo = _repo;
        var id = Guid.NewGuid();
        await repo.AddAsync(new FinancialAlert
        {
            Id = id,
            UserId = _userId,
            AlertType = AlertType.EmiDue,
            Severity = AlertSeverity.Warning,
            Title = "EMI due",
            Message = "Loan EMI is due soon.",
        });
        var currentUser = new CurrentUserProvider(new UserRepository(_context, TimeProvider.System));
        var budgetService = new BudgetService(
            new BudgetRepository(_context, TimeProvider.System),
            new BudgetRevisionRepository(_context),
            new TransactionRepository(_context, TimeProvider.System),
            _repo,
            _repo,
            currentUser,
            new InlineUnitOfWork(),
            TimeProvider.System);
        var service = new PhaseOneAlertService(currentUser, repo, budgetService, TimeProvider.System);

        Assert.Single(await service.GetActiveAlertsAsync());

        await service.DismissAlertAsync(id);

        Assert.Empty(await service.GetActiveAlertsAsync());
    }
}
