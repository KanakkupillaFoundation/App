using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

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
        _service = CreateService();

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
    public async Task GeneratePendingTransactionsAsync_NewServiceInstanceAndRepeatedDateRemainIdempotent()
    {
        await _service.AddRuleAsync(
            _accountId,
            15_000m,
            TransactionType.Expense,
            "rent",
            Frequency.Monthly,
            new DateOnly(2025, 1, 31),
            dayOfMonth: 28);
        ClearTracker();

        Assert.Equal(3, await _service.GeneratePendingTransactionsAsync(new DateOnly(2025, 3, 31)));
        ClearTracker();
        var restartedService = CreateService();

        Assert.Equal(0, await restartedService.GeneratePendingTransactionsAsync(new DateOnly(2025, 3, 31)));
        Assert.Equal(3, _context.Transactions.Count());
        Assert.Equal(3, _context.Transactions.Select(item => item.TransactionDate).Distinct().Count());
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

    [Fact]
    public async Task AddRuleAsync_UsesAccountCurrencyAndNormalizesText()
    {
        var account = await _context.Accounts.FindAsync(_accountId);
        Assert.NotNull(account);
        account.Currency = Currency.USD;
        await _context.SaveChangesAsync();

        var id = await _service.AddRuleAsync(
            _accountId,
            100m,
            TransactionType.Income,
            " salary ",
            Frequency.Monthly,
            new DateOnly(2025, 1, 1),
            note: " monthly ");

        var rule = await _context.RecurringTransactions.FindAsync(id);
        Assert.NotNull(rule);
        Assert.Equal(Currency.USD, rule.Currency);
        Assert.Equal("salary", rule.Category);
        Assert.Equal("monthly", rule.Note);
    }

    [Fact]
    public async Task AddRuleAsync_RejectsTransferAndForeignAccount()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _service.AddRuleAsync(
            _accountId,
            100m,
            TransactionType.Transfer,
            "transfer",
            Frequency.Monthly,
            new DateOnly(2025, 1, 1)));

        var otherUserId = Guid.NewGuid();
        var otherAccountId = Guid.NewGuid();
        _context.Users.Add(new User { Id = otherUserId, DisplayName = "Other" });
        _context.Accounts.Add(new Account
        {
            Id = otherAccountId,
            UserId = otherUserId,
            Name = "Other",
            AccountType = AccountType.Savings,
        });
        await _context.SaveChangesAsync();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.AddRuleAsync(
            otherAccountId,
            100m,
            TransactionType.Expense,
            "food",
            Frequency.Monthly,
            new DateOnly(2025, 1, 1)));
    }

    [Fact]
    public async Task GeneratePendingTransactionsAsync_CatchesUpThroughExpiredEndDate()
    {
        await _service.AddRuleAsync(
            _accountId,
            100m,
            TransactionType.Expense,
            "food",
            Frequency.Monthly,
            new DateOnly(2025, 1, 1),
            endDate: new DateOnly(2025, 3, 1));
        ClearTracker();

        var count = await _service.GeneratePendingTransactionsAsync(new DateOnly(2025, 12, 31));

        Assert.Equal(3, count);
        Assert.Equal(
            [new DateOnly(2025, 1, 1), new DateOnly(2025, 2, 1), new DateOnly(2025, 3, 1)],
            _context.Transactions.OrderBy(transaction => transaction.TransactionDate)
                .Select(transaction => transaction.TransactionDate)
                .ToList());
        Assert.False((await _context.RecurringTransactions.SingleAsync()).IsActive);
    }

    [Fact]
    public async Task GeneratePendingTransactionsAsync_RepairsStaleCursorWithoutDuplicate()
    {
        var ruleId = await _service.AddRuleAsync(
            _accountId,
            100m,
            TransactionType.Expense,
            "food",
            Frequency.Monthly,
            new DateOnly(2025, 1, 1));
        _context.Transactions.Add(new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = _accountId,
            Amount = 100m,
            TransactionType = TransactionType.Expense,
            Category = "food",
            TransactionDate = new DateOnly(2025, 1, 1),
            RecurringTransactionId = ruleId,
        });
        await _context.SaveChangesAsync();
        ClearTracker();

        var count = await _service.GeneratePendingTransactionsAsync(new DateOnly(2025, 2, 28));

        Assert.Equal(1, count);
        Assert.Equal(2, _context.Transactions.Count());
        var rule = await _context.RecurringTransactions.FindAsync(ruleId);
        Assert.Equal(new DateOnly(2025, 2, 1), rule!.LastGeneratedDate);
    }

    [Fact]
    public async Task UpdateRuleAsync_RejectsInvalidAmountAndDateRange()
    {
        var id = await _service.AddRuleAsync(
            _accountId,
            100m,
            TransactionType.Expense,
            "food",
            Frequency.Monthly,
            new DateOnly(2025, 1, 1));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _service.UpdateRuleAsync(
            id, 0m, "food", Frequency.Monthly));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.UpdateRuleAsync(
            id,
            100m,
            "food",
            Frequency.Monthly,
            endDate: new DateOnly(2024, 12, 31)));
    }

    private RecurringTransactionService CreateService()
        => new(
            new RecurringTransactionRepository(_context, TimeProvider.System),
            new TransactionRepository(_context, TimeProvider.System),
            new AccountRepository(_context, TimeProvider.System),
            new CurrentUserProvider(new UserRepository(_context, TimeProvider.System)),
            new InlineUnitOfWork());
}
