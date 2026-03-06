using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data.Repositories;

namespace Kanakkupilla.Infrastructure.Tests.Repositories;

public class AccountRepositoryTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly AccountRepository _repo;
    private readonly Guid _userId = Guid.NewGuid();

    public AccountRepositoryTests()
    {
        _context = TestDbContextFactory.Create();
        _repo = new AccountRepository(_context, TimeProvider.System);

        // Seed a user
        _context.Users.Add(new User { Id = _userId, DisplayName = "Test" });
        _context.SaveChanges();
    }

    public void Dispose() => _context.Dispose();

    private Account CreateAccount(string name = "Savings", bool archived = false, int sortOrder = 0) => new()
    {
        Id = Guid.NewGuid(),
        UserId = _userId,
        Name = name,
        AccountType = AccountType.Savings,
        InitialBalance = 10000m,
        IsArchived = archived,
        SortOrder = sortOrder
    };

    [Fact]
    public async Task GetByIdAsync_ReturnsCorrectAccount()
    {
        var account = CreateAccount();
        await _repo.AddAsync(account);

        var result = await _repo.GetByIdAsync(account.Id);
        Assert.NotNull(result);
        Assert.Equal("Savings", result.Name);
    }

    [Fact]
    public async Task GetByIdAsync_NotFound_ReturnsNull()
    {
        var result = await _repo.GetByIdAsync(Guid.NewGuid());
        Assert.Null(result);
    }

    [Fact]
    public async Task GetByUserIdAsync_ReturnsSortedAccounts()
    {
        await _repo.AddAsync(CreateAccount("B", sortOrder: 2));
        await _repo.AddAsync(CreateAccount("A", sortOrder: 1));

        var result = await _repo.GetByUserIdAsync(_userId);
        Assert.Equal(2, result.Count);
        Assert.Equal("A", result[0].Name);
        Assert.Equal("B", result[1].Name);
    }

    [Fact]
    public async Task GetActiveByUserIdAsync_ExcludesArchived()
    {
        await _repo.AddAsync(CreateAccount("Active"));
        await _repo.AddAsync(CreateAccount("Archived", archived: true));

        var result = await _repo.GetActiveByUserIdAsync(_userId);
        Assert.Single(result);
        Assert.Equal("Active", result[0].Name);
    }

    [Fact]
    public async Task DeleteAsync_RemovesAccount()
    {
        var account = CreateAccount();
        await _repo.AddAsync(account);

        await _repo.DeleteAsync(account.Id);

        var result = await _repo.GetByIdAsync(account.Id);
        Assert.Null(result);
    }

    [Fact]
    public async Task DeleteAsync_NonExistent_DoesNotThrow()
    {
        await _repo.DeleteAsync(Guid.NewGuid());
    }

    [Fact]
    public async Task GetCurrentBalanceAsync_ReturnsInitialBalance_WhenNoTransactions()
    {
        var account = CreateAccount();
        await _repo.AddAsync(account);

        var balance = await _repo.GetCurrentBalanceAsync(account.Id);
        Assert.Equal(10000m, balance);
    }

    [Fact]
    public async Task GetCurrentBalanceAsync_CalculatesCorrectly()
    {
        var account = CreateAccount();
        await _repo.AddAsync(account);

        // Add income +5000, expense -2000
        _context.Transactions.Add(new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            Amount = 5000m,
            TransactionType = TransactionType.Income,
            Category = "salary",
            TransactionDate = DateOnly.FromDateTime(DateTime.Today)
        });
        _context.Transactions.Add(new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            Amount = 2000m,
            TransactionType = TransactionType.Expense,
            Category = "food",
            TransactionDate = DateOnly.FromDateTime(DateTime.Today)
        });
        await _context.SaveChangesAsync();

        var balance = await _repo.GetCurrentBalanceAsync(account.Id);
        // 10000 + 5000 - 2000 = 13000
        Assert.Equal(13000m, balance);
    }
}
