using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public class AccountServiceTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly AccountService _service;
    private readonly Guid _userId = Guid.NewGuid();

    public AccountServiceTests()
    {
        _context = TestDbContextFactory.Create();
        var accountRepo = new AccountRepository(_context, TimeProvider.System);
        var currentUser = new CurrentUserProvider(new UserRepository(_context, TimeProvider.System));
        _service = new AccountService(accountRepo, currentUser);

        _context.Users.Add(new User { Id = _userId, DisplayName = "Test" });
        _context.SaveChanges();
    }

    public void Dispose() => _context.Dispose();

    /// <summary>
    /// Clears EF change tracker between operations to prevent tracking conflicts
    /// when AsNoTracking reads + Update writes use different entity instances.
    /// </summary>
    private void ClearTracker() => _context.ChangeTracker.Clear();

    [Fact]
    public async Task GetAllAsync_NoUser_ReturnsEmpty()
    {
        // Create service with no user seeded
        var ctx = TestDbContextFactory.Create();
        var svc = new AccountService(new AccountRepository(ctx, TimeProvider.System), new CurrentUserProvider(new UserRepository(ctx, TimeProvider.System)));

        var result = await svc.GetAllAsync();

        Assert.Empty(result);
        ctx.Dispose();
    }

    [Fact]
    public async Task AddAsync_CreatesAccount_ReturnsId()
    {
        var id = await _service.AddAsync("SBI Savings", AccountType.Savings, 10000m);

        Assert.NotEqual(Guid.Empty, id);
        var dto = await _service.GetByIdAsync(id);
        Assert.NotNull(dto);
        Assert.Equal("SBI Savings", dto.Name);
        Assert.Equal(AccountType.Savings, dto.AccountType);
        Assert.Equal(Currency.INR, dto.Currency);
        Assert.Equal(10000m, dto.CurrentBalance);
        var opening = Assert.Single(_context.Transactions, transaction => transaction.IsOpeningBalance);
        Assert.Equal(id, opening.AccountId);
        Assert.Equal(10000m, opening.Amount);
        Assert.Equal(TransactionType.Income, opening.TransactionType);
        var posting = Assert.Single(_context.LedgerEntries);
        Assert.Equal(opening.Id, posting.TransactionId);
        Assert.Equal(LedgerDirection.Credit, posting.Direction);
    }

    [Fact]
    public async Task GetAllAsync_ReturnsAllAccounts()
    {
        await _service.AddAsync("Savings", AccountType.Savings, 5000m);
        await _service.AddAsync("Wallet", AccountType.Wallet, 500m);

        var result = await _service.GetAllAsync();

        Assert.Equal(2, result.Count);
    }

    [Fact]
    public async Task UpdateAsync_ChangesNameAndType()
    {
        var id = await _service.AddAsync("Old Name", AccountType.Savings, 1000m);
        ClearTracker();

        await _service.UpdateAsync(id, "New Name", AccountType.Current);

        var dto = await _service.GetByIdAsync(id);
        Assert.NotNull(dto);
        Assert.Equal("New Name", dto.Name);
        Assert.Equal(AccountType.Current, dto.AccountType);
    }

    [Fact]
    public async Task ArchiveAsync_SetsArchiveFlag()
    {
        var id = await _service.AddAsync("Archive Me", AccountType.Savings, 1000m);
        ClearTracker();

        await _service.ArchiveAsync(id);

        var dto = await _service.GetByIdAsync(id);
        Assert.NotNull(dto);
        Assert.True(dto.IsArchived);
    }

    [Fact]
    public async Task DeleteAsync_RemovesAccount()
    {
        var id = await _service.AddAsync("Delete Me", AccountType.Savings, 1000m);

        var result = await _service.DeleteAsync(id);

        Assert.Equal(Application.Interfaces.AccountDeletionResult.Deleted, result);
        var dto = await _service.GetByIdAsync(id);
        Assert.Null(dto);
        Assert.DoesNotContain(_context.Transactions, transaction => transaction.AccountId == id);
        Assert.DoesNotContain(_context.LedgerEntries, entry => entry.AccountId == id);
    }

    [Fact]
    public async Task DeleteAsync_WithLedgerHistory_ArchivesAndPreservesHistory()
    {
        var id = await _service.AddAsync("Keep History", AccountType.Savings, 1000m);
        var transactionId = Guid.NewGuid();
        _context.Transactions.Add(new Transaction
        {
            Id = transactionId,
            AccountId = id,
            Amount = 250m,
            Currency = Currency.INR,
            TransactionType = TransactionType.Expense,
            Category = "food",
            TransactionDate = new DateOnly(2026, 7, 18),
        });
        _context.SaveChanges();
        ClearTracker();

        var result = await _service.DeleteAsync(id);

        Assert.Equal(Application.Interfaces.AccountDeletionResult.Archived, result);
        var account = await _service.GetByIdAsync(id);
        Assert.NotNull(account);
        Assert.True(account.IsArchived);
        Assert.True(_context.Transactions.Any(transaction => transaction.Id == transactionId));
    }

    [Fact]
    public async Task DeleteAsync_WhenAccountIsTransferDestination_ArchivesBothLedgerSides()
    {
        var sourceId = await _service.AddAsync("Source", AccountType.Savings, 1000m);
        var destinationId = await _service.AddAsync("Destination", AccountType.Savings, 0m);
        _context.Transactions.Add(new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = sourceId,
            TransferToAccountId = destinationId,
            Amount = 250m,
            Currency = Currency.INR,
            TransactionType = TransactionType.Transfer,
            Category = "transfer",
            TransactionDate = new DateOnly(2026, 7, 18),
        });
        _context.SaveChanges();
        ClearTracker();

        var result = await _service.DeleteAsync(destinationId);

        Assert.Equal(Application.Interfaces.AccountDeletionResult.Archived, result);
        Assert.True((await _service.GetByIdAsync(destinationId))!.IsArchived);
        Assert.Single(_context.Transactions, transaction => transaction.IsOpeningBalance);
        Assert.Single(_context.Transactions, transaction => !transaction.IsOpeningBalance);
    }

    [Fact]
    public async Task GetTotalBalanceAsync_SumsActiveAccountBalances()
    {
        await _service.AddAsync("A1", AccountType.Savings, 10000m);
        await _service.AddAsync("A2", AccountType.Savings, 5000m);

        var total = await _service.GetTotalBalanceAsync();

        Assert.Equal(15000m, total);
    }

    [Fact]
    public async Task GetTotalBalanceAsync_ExcludesArchivedAccounts()
    {
        var id1 = await _service.AddAsync("Active", AccountType.Savings, 10000m);
        var id2 = await _service.AddAsync("Archived", AccountType.Savings, 5000m);
        ClearTracker();
        await _service.ArchiveAsync(id2);
        ClearTracker();

        var total = await _service.GetTotalBalanceAsync();

        Assert.Equal(10000m, total);
    }

    [Fact]
    public async Task GetByIdAsync_NonExistent_ReturnsNull()
    {
        var dto = await _service.GetByIdAsync(Guid.NewGuid());
        Assert.Null(dto);
    }

    [Fact]
    public async Task AddAsync_NoUser_ThrowsInvalidOperation()
    {
        var ctx = TestDbContextFactory.Create();
        var svc = new AccountService(new AccountRepository(ctx, TimeProvider.System), new CurrentUserProvider(new UserRepository(ctx, TimeProvider.System)));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => svc.AddAsync("Test", AccountType.Savings, 1000m));
        ctx.Dispose();
    }

    [Fact]
    public async Task UpdateAsync_NonExistent_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.UpdateAsync(Guid.NewGuid(), "X", AccountType.Savings));
    }

    [Fact]
    public async Task ArchiveAsync_NonExistent_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.ArchiveAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task AccountOperations_EnforceCurrentProfileBoundary()
    {
        var otherUserId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        _context.Users.Add(new User { Id = otherUserId, DisplayName = "Other" });
        _context.Accounts.Add(new Account
        {
            Id = accountId,
            UserId = otherUserId,
            Name = "Other account",
            AccountType = AccountType.Savings,
        });
        _context.SaveChanges();
        ClearTracker();

        Assert.Null(await _service.GetByIdAsync(accountId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.UpdateAsync(accountId, "Changed", AccountType.Current));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.ArchiveAsync(accountId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => _service.DeleteAsync(accountId));

        Assert.False(_context.Accounts.Single(account => account.Id == accountId).IsArchived);
    }

    [Fact]
    public async Task AddAndUpdateAsync_NormalizeAndBoundText()
    {
        var id = await _service.AddAsync(
            "  Main account  ",
            AccountType.Savings,
            100m,
            iconKey: "  bank  ");

        var created = _context.Accounts.Single(account => account.Id == id);
        Assert.Equal("Main account", created.Name);
        Assert.Equal("bank", created.IconKey);
        ClearTracker();

        await _service.UpdateAsync(id, "  Updated  ", AccountType.Current, "  card  ");
        var updated = _context.Accounts.Single(account => account.Id == id);
        Assert.Equal("Updated", updated.Name);
        Assert.Equal("card", updated.IconKey);

        await Assert.ThrowsAsync<ArgumentException>(
            () => _service.AddAsync(new string('a', 101), AccountType.Savings, 0m));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => _service.AddAsync("Invalid", (AccountType)999, 0m));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => _service.AddAsync("Invalid", AccountType.Savings, 0m, (Currency)999));
    }
}
