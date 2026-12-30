using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Microsoft.EntityFrameworkCore;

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
    public async Task DeleteAsync_WithLedgerHistory_IsRejectedByDatabase()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var context = new KanakkupillaDbContext(options);
        await context.Database.EnsureCreatedAsync();
        var repository = new AccountRepository(context, TimeProvider.System);
        var account = CreateAccount("Protected");
        context.Users.Add(new User { Id = _userId, DisplayName = "SQLite user" });
        context.Accounts.Add(account);
        AddTransaction(context, new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            Amount = 100m,
            TransactionType = TransactionType.Expense,
            Category = "food",
            TransactionDate = new DateOnly(2026, 7, 18),
        });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        await Assert.ThrowsAsync<DbUpdateException>(() => repository.DeleteAsync(account.Id));

        context.ChangeTracker.Clear();
        Assert.NotNull(await repository.GetByIdAsync(account.Id));
        Assert.Single(context.Transactions);
    }

    [Fact]
    public async Task GetCurrentBalanceAsync_ReturnsCanonicalOpeningPosting_WhenNoActivity()
    {
        var account = CreateAccount();
        await _repo.AddAsync(account);

        var balance = await _repo.GetCurrentBalanceAsync(account.Id);
        Assert.Equal(10000m, balance);
        var opening = Assert.Single(_context.Transactions, transaction => transaction.IsOpeningBalance);
        Assert.Equal(account.Id, opening.AccountId);
        Assert.Equal(account.InitialBalance, opening.Amount);
        Assert.Single(opening.LedgerEntries);
    }

    [Fact]
    public async Task UpdateAsync_SynchronizesOneOpeningTransactionAcrossSignAndZeroChanges()
    {
        var account = CreateAccount();
        await _repo.AddAsync(account);
        var openingId = _context.Transactions.Single(transaction => transaction.IsOpeningBalance).Id;
        _context.ChangeTracker.Clear();

        account.InitialBalance = -2_000m;
        account.Currency = Currency.USD;
        await _repo.UpdateAsync(account);

        var changed = Assert.Single(_context.Transactions, transaction => transaction.IsOpeningBalance);
        Assert.Equal(openingId, changed.Id);
        Assert.Equal(2_000m, changed.Amount);
        Assert.Equal(Currency.USD, changed.Currency);
        Assert.Equal(TransactionType.Expense, changed.TransactionType);
        var posting = Assert.Single(changed.LedgerEntries);
        Assert.Equal(LedgerDirection.Debit, posting.Direction);
        Assert.Equal(-2_000m, await _repo.GetCurrentBalanceAsync(account.Id));

        _context.ChangeTracker.Clear();
        account.InitialBalance = 0m;
        await _repo.UpdateAsync(account);

        Assert.DoesNotContain(_context.Transactions, transaction => transaction.IsOpeningBalance);
        Assert.Equal(0m, await _repo.GetCurrentBalanceAsync(account.Id));
    }

    [Fact]
    public async Task GetCurrentBalanceAsync_CalculatesCorrectly()
    {
        var account = CreateAccount();
        await _repo.AddAsync(account);

        // Add income +5000, expense -2000
        AddTransaction(_context, new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            Amount = 5000m,
            TransactionType = TransactionType.Income,
            Category = "salary",
            TransactionDate = DateOnly.FromDateTime(DateTime.Today)
        });
        AddTransaction(_context, new Transaction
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

    private static void AddTransaction(KanakkupillaDbContext context, Transaction transaction)
    {
        foreach (var entry in LedgerEntryFactory.Create(transaction))
            transaction.LedgerEntries.Add(entry);
        context.Transactions.Add(transaction);
    }
}
