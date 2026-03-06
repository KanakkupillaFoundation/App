using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public class TransactionServiceTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly TransactionService _service;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _accountId = Guid.NewGuid();

    public TransactionServiceTests()
    {
        _context = TestDbContextFactory.Create();
        var txRepo = new TransactionRepository(_context, TimeProvider.System);
        var accountRepo = new AccountRepository(_context, TimeProvider.System);
        var tagRepo = new TagRepository(_context);
        var currentUser = new CurrentUserProvider(new UserRepository(_context, TimeProvider.System));
        _service = new TransactionService(txRepo, accountRepo, tagRepo, currentUser);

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
    public async Task AddAsync_CreatesTransaction()
    {
        var id = await _service.AddAsync(
            _accountId, 500m, TransactionType.Expense,
            "food", new DateOnly(2025, 3, 1), "Lunch");

        Assert.NotEqual(Guid.Empty, id);
        var dto = await _service.GetByIdAsync(id);
        Assert.NotNull(dto);
        Assert.Equal(500m, dto.Amount);
        Assert.Equal("food", dto.Category);
        Assert.Equal("Main", dto.AccountName);
    }

    [Fact]
    public async Task AddAsync_WithTags_AssociatesTags()
    {
        var id = await _service.AddAsync(
            _accountId, 1000m, TransactionType.Expense,
            "food", new DateOnly(2025, 3, 1),
            tagNames: new[] { "wedding", "party" });

        var dto = await _service.GetByIdAsync(id);
        Assert.NotNull(dto);
        Assert.Equal(2, dto.Tags.Count);
        Assert.Contains("wedding", dto.Tags);
        Assert.Contains("party", dto.Tags);
    }

    [Fact]
    public async Task GetByDateRangeAsync_FiltersCorrectly()
    {
        await _service.AddAsync(_accountId, 100m, TransactionType.Expense, "food", new DateOnly(2025, 1, 15));
        await _service.AddAsync(_accountId, 200m, TransactionType.Expense, "food", new DateOnly(2025, 2, 15));
        await _service.AddAsync(_accountId, 300m, TransactionType.Expense, "food", new DateOnly(2025, 3, 15));

        var result = await _service.GetByDateRangeAsync(
            new DateOnly(2025, 2, 1), new DateOnly(2025, 2, 28));

        Assert.Single(result);
        Assert.Equal(200m, result[0].Amount);
    }

    [Fact]
    public async Task GetByDateRangeAsync_NoUser_ReturnsEmpty()
    {
        var ctx = TestDbContextFactory.Create();
        var svc = new TransactionService(
            new TransactionRepository(ctx, TimeProvider.System), new AccountRepository(ctx, TimeProvider.System),
            new TagRepository(ctx), new CurrentUserProvider(new UserRepository(ctx, TimeProvider.System)));

        var result = await svc.GetByDateRangeAsync(
            new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31));

        Assert.Empty(result);
        ctx.Dispose();
    }

    [Fact]
    public async Task UpdateAsync_ChangesFields()
    {
        var id = await _service.AddAsync(
            _accountId, 500m, TransactionType.Expense,
            "food", new DateOnly(2025, 3, 1));
        ClearTracker();

        await _service.UpdateAsync(id, 750m, TransactionType.Expense,
            "dining", new DateOnly(2025, 3, 2), "Dinner");

        var dto = await _service.GetByIdAsync(id);
        Assert.NotNull(dto);
        Assert.Equal(750m, dto.Amount);
        Assert.Equal("dining", dto.Category);
        Assert.Equal(new DateOnly(2025, 3, 2), dto.TransactionDate);
    }

    [Fact]
    public async Task DeleteAsync_RemovesTransaction()
    {
        var id = await _service.AddAsync(
            _accountId, 500m, TransactionType.Expense,
            "food", new DateOnly(2025, 3, 1));

        await _service.DeleteAsync(id);

        Assert.Null(await _service.GetByIdAsync(id));
    }

    [Fact]
    public async Task GetSpendingBreakdownAsync_GroupsByCategory()
    {
        await _service.AddAsync(_accountId, 500m, TransactionType.Expense, "food", new DateOnly(2025, 3, 1));
        await _service.AddAsync(_accountId, 300m, TransactionType.Expense, "transport", new DateOnly(2025, 3, 2));
        await _service.AddAsync(_accountId, 200m, TransactionType.Expense, "food", new DateOnly(2025, 3, 3));
        // Income should be excluded from breakdown
        await _service.AddAsync(_accountId, 50000m, TransactionType.Income, "salary", new DateOnly(2025, 3, 1));

        var result = await _service.GetSpendingBreakdownAsync(
            new DateOnly(2025, 3, 1), new DateOnly(2025, 3, 31));

        Assert.Equal(2, result.Count);
        // Food = 700, Transport = 300 → food should be first (ordered desc)
        Assert.Equal("food", result[0].CategoryKey);
        Assert.Equal(700m, result[0].TotalAmount);
        Assert.Equal("transport", result[1].CategoryKey);
    }

    [Fact]
    public async Task UpdateAsync_NonExistent_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.UpdateAsync(Guid.NewGuid(), 100m, TransactionType.Expense,
                "food", new DateOnly(2025, 1, 1)));
    }

    [Fact]
    public async Task GetByIdAsync_NonExistent_ReturnsNull()
    {
        Assert.Null(await _service.GetByIdAsync(Guid.NewGuid()));
    }
}
