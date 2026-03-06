using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public class BudgetServiceTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly BudgetService _service;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _accountId = Guid.NewGuid();

    public BudgetServiceTests()
    {
        _context = TestDbContextFactory.Create();
        var budgetRepo = new BudgetRepository(_context, TimeProvider.System);
        var transactionRepo = new TransactionRepository(_context, TimeProvider.System);
        var currentUser = new CurrentUserProvider(new UserRepository(_context, TimeProvider.System));
        _service = new BudgetService(budgetRepo, transactionRepo, currentUser, TimeProvider.System);

        _context.Users.Add(new User { Id = _userId, DisplayName = "Test" });
        _context.Accounts.Add(new Account
        {
            Id = _accountId,
            UserId = _userId,
            Name = "Main",
            AccountType = AccountType.Savings
        });
        _context.SaveChanges();
    }

    public void Dispose() => _context.Dispose();

    private void ClearTracker() => _context.ChangeTracker.Clear();

    [Fact]
    public async Task AddAsync_CreatesBudget_ReturnsId()
    {
        var id = await _service.AddAsync("food", 5000m);

        Assert.NotEqual(Guid.Empty, id);
        var dto = await _service.GetStatusByIdAsync(id);
        Assert.NotNull(dto);
        Assert.Equal("food", dto.Category);
        Assert.Equal(5000m, dto.LimitAmount);
    }

    [Fact]
    public async Task GetAllStatusAsync_ReturnsBudgets()
    {
        await _service.AddAsync("food", 5000m);
        await _service.AddAsync("transport", 3000m);

        var result = await _service.GetAllStatusAsync();

        Assert.Equal(2, result.Count);
    }

    [Fact]
    public async Task GetAllStatusAsync_NoUser_ReturnsEmpty()
    {
        var ctx = TestDbContextFactory.Create();
        var svc = new BudgetService(
            new BudgetRepository(ctx, TimeProvider.System), new TransactionRepository(ctx, TimeProvider.System),
            new CurrentUserProvider(new UserRepository(ctx, TimeProvider.System)), TimeProvider.System);

        var result = await svc.GetAllStatusAsync();

        Assert.Empty(result);
        ctx.Dispose();
    }

    [Fact]
    public async Task GetStatusByIdAsync_CalculatesSpentFromTransactions()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var id = await _service.AddAsync("food", 5000m, startDate: new DateOnly(today.Year, today.Month, 1));

        // Add expense transactions in the current month
        _context.Transactions.Add(new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = _accountId,
            Amount = 1500m,
            TransactionType = TransactionType.Expense,
            Category = "food",
            TransactionDate = today
        });
        _context.Transactions.Add(new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = _accountId,
            Amount = 500m,
            TransactionType = TransactionType.Expense,
            Category = "food",
            TransactionDate = today
        });
        await _context.SaveChangesAsync();

        var dto = await _service.GetStatusByIdAsync(id);

        Assert.NotNull(dto);
        Assert.Equal(2000m, dto.SpentAmount);
        Assert.Equal(3000m, dto.RemainingAmount);
    }

    [Fact]
    public async Task UpdateAsync_ChangesLimitAndFrequency()
    {
        var id = await _service.AddAsync("food", 5000m);
        ClearTracker();

        await _service.UpdateAsync(id, 8000m, Frequency.Weekly);

        var dto = await _service.GetStatusByIdAsync(id);
        Assert.NotNull(dto);
        Assert.Equal(8000m, dto.LimitAmount);
        Assert.Equal(Frequency.Weekly, dto.Frequency);
    }

    [Fact]
    public async Task DeleteAsync_RemovesBudget()
    {
        var id = await _service.AddAsync("food", 5000m);

        await _service.DeleteAsync(id);

        Assert.Null(await _service.GetStatusByIdAsync(id));
    }

    [Fact]
    public async Task AddAsync_NoUser_ThrowsInvalidOperation()
    {
        var ctx = TestDbContextFactory.Create();
        var svc = new BudgetService(
            new BudgetRepository(ctx, TimeProvider.System), new TransactionRepository(ctx, TimeProvider.System),
            new CurrentUserProvider(new UserRepository(ctx, TimeProvider.System)), TimeProvider.System);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => svc.AddAsync("food", 5000m));
        ctx.Dispose();
    }

    [Fact]
    public async Task UpdateAsync_NonExistent_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.UpdateAsync(Guid.NewGuid(), 1000m, Frequency.Monthly));
    }

    [Fact]
    public async Task GetStatusByIdAsync_NonExistent_ReturnsNull()
    {
        Assert.Null(await _service.GetStatusByIdAsync(Guid.NewGuid()));
    }
}
