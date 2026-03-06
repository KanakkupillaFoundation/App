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

        await _service.DeleteAsync(id);

        var dto = await _service.GetByIdAsync(id);
        Assert.Null(dto);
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
}
