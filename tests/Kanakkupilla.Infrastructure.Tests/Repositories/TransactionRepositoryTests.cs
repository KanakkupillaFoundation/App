using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data.Repositories;

namespace Kanakkupilla.Infrastructure.Tests.Repositories;

public class TransactionRepositoryTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly TransactionRepository _repo;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _accountId = Guid.NewGuid();

    public TransactionRepositoryTests()
    {
        _context = TestDbContextFactory.Create();
        _repo = new TransactionRepository(_context, TimeProvider.System);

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

    private Transaction CreateTx(string category, decimal amount, TransactionType type, DateOnly? date = null) => new()
    {
        Id = Guid.NewGuid(),
        AccountId = _accountId,
        Amount = amount,
        TransactionType = type,
        Category = category,
        TransactionDate = date ?? new DateOnly(2025, 6, 15)
    };

    [Fact]
    public async Task GetByIdAsync_ReturnsTransaction()
    {
        var tx = CreateTx("food", 500m, TransactionType.Expense);
        await _repo.AddAsync(tx);

        var result = await _repo.GetByIdAsync(tx.Id);
        Assert.NotNull(result);
        Assert.Equal(500m, result.Amount);
    }

    [Fact]
    public async Task GetByAccountIdAsync_ReturnsOrderedByDate()
    {
        await _repo.AddAsync(CreateTx("food", 100m, TransactionType.Expense, new DateOnly(2025, 6, 1)));
        await _repo.AddAsync(CreateTx("rent", 200m, TransactionType.Expense, new DateOnly(2025, 6, 15)));

        var result = await _repo.GetByAccountIdAsync(_accountId);
        Assert.Equal(2, result.Count);
        Assert.Equal(new DateOnly(2025, 6, 15), result[0].TransactionDate); // newest first
    }

    [Fact]
    public async Task GetByDateRangeAsync_FiltersCorrectly()
    {
        await _repo.AddAsync(CreateTx("food", 100m, TransactionType.Expense, new DateOnly(2025, 5, 15)));
        await _repo.AddAsync(CreateTx("rent", 200m, TransactionType.Expense, new DateOnly(2025, 6, 15)));
        await _repo.AddAsync(CreateTx("salary", 50000m, TransactionType.Income, new DateOnly(2025, 6, 1)));

        var result = await _repo.GetByDateRangeAsync(
            _userId, new DateOnly(2025, 6, 1), new DateOnly(2025, 6, 30));
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public async Task GetByDateRangeAsync_FiltersByType()
    {
        await _repo.AddAsync(CreateTx("rent", 200m, TransactionType.Expense, new DateOnly(2025, 6, 15)));
        await _repo.AddAsync(CreateTx("salary", 50000m, TransactionType.Income, new DateOnly(2025, 6, 1)));

        var result = await _repo.GetByDateRangeAsync(
            _userId, new DateOnly(2025, 6, 1), new DateOnly(2025, 6, 30), type: TransactionType.Income);
        Assert.Single(result);
        Assert.Equal("salary", result[0].Category);
    }

    [Fact]
    public async Task GetExpensesByCategoryAsync_ReturnsMatchingExpenses()
    {
        await _repo.AddAsync(CreateTx("food", 100m, TransactionType.Expense, new DateOnly(2025, 6, 1)));
        await _repo.AddAsync(CreateTx("food", 200m, TransactionType.Expense, new DateOnly(2025, 6, 15)));
        await _repo.AddAsync(CreateTx("rent", 15000m, TransactionType.Expense, new DateOnly(2025, 6, 1)));

        var result = await _repo.GetExpensesByCategoryAsync(
            _userId, "food", new DateOnly(2025, 6, 1), new DateOnly(2025, 6, 30));
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public async Task GetSpendingByCategoryAsync_GroupsCorrectly()
    {
        await _repo.AddAsync(CreateTx("food", 100m, TransactionType.Expense, new DateOnly(2025, 6, 1)));
        await _repo.AddAsync(CreateTx("food", 200m, TransactionType.Expense, new DateOnly(2025, 6, 15)));
        await _repo.AddAsync(CreateTx("rent", 15000m, TransactionType.Expense, new DateOnly(2025, 6, 1)));
        await _repo.AddAsync(CreateTx("salary", 50000m, TransactionType.Income, new DateOnly(2025, 6, 1)));

        var result = await _repo.GetSpendingByCategoryAsync(
            _userId, new DateOnly(2025, 6, 1), new DateOnly(2025, 6, 30));
        Assert.Equal(2, result.Count);
        Assert.Contains(result, r => r.Category == "food" && r.Total == 300m);
        Assert.Contains(result, r => r.Category == "rent" && r.Total == 15000m);
    }

    [Fact]
    public async Task DeleteAsync_RemovesTransaction()
    {
        var tx = CreateTx("food", 100m, TransactionType.Expense);
        await _repo.AddAsync(tx);

        await _repo.DeleteAsync(tx.Id);
        var result = await _repo.GetByIdAsync(tx.Id);
        Assert.Null(result);
    }
}
