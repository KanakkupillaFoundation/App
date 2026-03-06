using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public class RecurringTransactionServiceTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly RecurringTransactionService _service;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _accountId = Guid.NewGuid();

    public RecurringTransactionServiceTests()
    {
        _context = TestDbContextFactory.Create();
        var recurringRepo = new RecurringTransactionRepository(_context, TimeProvider.System);
        var transactionRepo = new TransactionRepository(_context, TimeProvider.System);
        _service = new RecurringTransactionService(recurringRepo, transactionRepo);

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
    public async Task AddRuleAsync_CreatesRule()
    {
        var id = await _service.AddRuleAsync(
            _accountId, 15000m, TransactionType.Expense,
            "rent", Frequency.Monthly, new DateOnly(2025, 1, 1));

        Assert.NotEqual(Guid.Empty, id);
    }

    [Fact]
    public async Task GeneratePendingTransactionsAsync_GeneratesFromStartDate()
    {
        await _service.AddRuleAsync(
            _accountId, 15000m, TransactionType.Expense,
            "rent", Frequency.Monthly, new DateOnly(2025, 1, 1));
        ClearTracker();

        // Generate up to March 2025 → should create Jan, Feb, Mar = 3 transactions
        var count = await _service.GeneratePendingTransactionsAsync(new DateOnly(2025, 3, 31));

        Assert.Equal(3, count);
        Assert.Equal(3, _context.Transactions.Count());
    }

    [Fact]
    public async Task GeneratePendingTransactionsAsync_DoesNotDuplicate()
    {
        await _service.AddRuleAsync(
            _accountId, 15000m, TransactionType.Expense,
            "rent", Frequency.Monthly, new DateOnly(2025, 1, 1));
        ClearTracker();

        await _service.GeneratePendingTransactionsAsync(new DateOnly(2025, 2, 28));
        ClearTracker();
        var count2 = await _service.GeneratePendingTransactionsAsync(new DateOnly(2025, 2, 28));

        // Second call should generate 0 — already caught up
        Assert.Equal(0, count2);
        Assert.Equal(2, _context.Transactions.Count());
    }

    [Fact]
    public async Task GeneratePendingTransactionsAsync_RespectsEndDate()
    {
        await _service.AddRuleAsync(
            _accountId, 15000m, TransactionType.Expense,
            "rent", Frequency.Monthly, new DateOnly(2025, 1, 1),
            endDate: new DateOnly(2025, 2, 28));
        ClearTracker();

        // upToDate must be <= endDate for GetDueRulesAsync to include the rule
        var count = await _service.GeneratePendingTransactionsAsync(new DateOnly(2025, 2, 28));

        // Only Jan and Feb should be generated (endDate = Feb 28)
        Assert.Equal(2, count);
    }

    [Fact]
    public async Task GeneratePendingTransactionsAsync_WeeklyFrequency()
    {
        await _service.AddRuleAsync(
            _accountId, 500m, TransactionType.Expense,
            "groceries", Frequency.Weekly, new DateOnly(2025, 3, 1));
        ClearTracker();

        // 4 weeks in March: Mar 1, 8, 15, 22, 29 = 5 occurrences
        var count = await _service.GeneratePendingTransactionsAsync(new DateOnly(2025, 3, 31));

        Assert.Equal(5, count);
    }

    [Fact]
    public async Task UpdateRuleAsync_ChangesFields()
    {
        var id = await _service.AddRuleAsync(
            _accountId, 15000m, TransactionType.Expense,
            "rent", Frequency.Monthly, new DateOnly(2025, 1, 1));
        ClearTracker();

        await _service.UpdateRuleAsync(id, 18000m, "housing", Frequency.Monthly,
            note: "Increased rent");

        var rule = await _context.RecurringTransactions.FindAsync(id);
        Assert.NotNull(rule);
        Assert.Equal(18000m, rule.Amount);
        Assert.Equal("housing", rule.Category);
    }

    [Fact]
    public async Task DeactivateRuleAsync_StopsGeneration()
    {
        var id = await _service.AddRuleAsync(
            _accountId, 15000m, TransactionType.Expense,
            "rent", Frequency.Monthly, new DateOnly(2025, 1, 1));
        ClearTracker();

        await _service.DeactivateRuleAsync(id);
        ClearTracker();

        // Deactivated rule should not generate transactions
        var count = await _service.GeneratePendingTransactionsAsync(new DateOnly(2025, 12, 31));
        Assert.Equal(0, count);
    }

    [Fact]
    public async Task DeleteRuleAsync_RemovesRule()
    {
        var id = await _service.AddRuleAsync(
            _accountId, 15000m, TransactionType.Expense,
            "rent", Frequency.Monthly, new DateOnly(2025, 1, 1));

        await _service.DeleteRuleAsync(id);

        Assert.Null(await _context.RecurringTransactions.FindAsync(id));
    }

    [Fact]
    public async Task AddRuleAsync_ClampsDayOfMonth()
    {
        var id = await _service.AddRuleAsync(
            _accountId, 1000m, TransactionType.Expense,
            "test", Frequency.Monthly, new DateOnly(2025, 1, 1),
            dayOfMonth: 31);

        var rule = await _context.RecurringTransactions.FindAsync(id);
        Assert.NotNull(rule);
        Assert.Equal(28, rule.DayOfMonth); // Clamped to 28
    }

    [Fact]
    public async Task UpdateRuleAsync_NonExistent_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.UpdateRuleAsync(Guid.NewGuid(), 1000m, "test", Frequency.Monthly));
    }

    [Fact]
    public async Task DeactivateRuleAsync_NonExistent_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.DeactivateRuleAsync(Guid.NewGuid()));
    }
}
