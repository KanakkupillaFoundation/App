using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Microsoft.EntityFrameworkCore;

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
    public async Task GetByDateRangeAsync_SearchesCategoryNoteAccountAndLoadedTagsOnSqlite()
    {
        await using var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<KanakkupillaDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var context = new KanakkupillaDbContext(options);
        await context.Database.EnsureCreatedAsync();
        var userId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var tag = new Tag { Id = Guid.NewGuid(), Name = "Family" };
        context.Users.Add(new User { Id = userId, DisplayName = "Search" });
        context.Accounts.Add(new Account
        {
            Id = accountId,
            UserId = userId,
            Name = "Main Wallet",
            AccountType = AccountType.Wallet,
        });
        context.Tags.Add(tag);
        await context.SaveChangesAsync();

        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            Amount = 750m,
            Currency = Currency.INR,
            TransactionType = TransactionType.Expense,
            Category = "Dining",
            Note = "Sunday dinner",
            TransactionDate = new DateOnly(2025, 6, 15),
        };
        transaction.TransactionTags.Add(new TransactionTag
        {
            TransactionId = transaction.Id,
            TagId = tag.Id,
        });
        context.Transactions.Add(transaction);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var repository = new TransactionRepository(context, TimeProvider.System);
        var from = new DateOnly(2025, 6, 1);
        var to = new DateOnly(2025, 6, 30);

        Assert.Single(await repository.GetByDateRangeAsync(userId, from, to, category: "DINING"));
        Assert.Single(await repository.GetByDateRangeAsync(userId, from, to, searchText: "dinner"));
        Assert.Single(await repository.GetByDateRangeAsync(userId, from, to, searchText: "wallet"));
        var tagMatch = Assert.Single(await repository.GetByDateRangeAsync(
            userId,
            from,
            to,
            searchText: "family"));
        Assert.Equal("Family", Assert.Single(tagMatch.TransactionTags).Tag.Name);
        Assert.Empty(await repository.GetByDateRangeAsync(userId, from, to, searchText: "missing"));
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
    public async Task SplitExpense_ParticipatesInCategorySearchBudgetQueryAndBreakdown()
    {
        var transaction = CreateTx("split", 1_000m, TransactionType.Expense);
        transaction.Splits.Add(new TransactionSplit
        {
            Id = Guid.NewGuid(),
            TransactionId = transaction.Id,
            Category = "food",
            Amount = 650m,
            SortOrder = 0,
            CreatedAtUtc = transaction.CreatedAtUtc,
        });
        transaction.Splits.Add(new TransactionSplit
        {
            Id = Guid.NewGuid(),
            TransactionId = transaction.Id,
            Category = "transport",
            Amount = 350m,
            SortOrder = 1,
            CreatedAtUtc = transaction.CreatedAtUtc,
        });
        await _repo.AddAsync(transaction);

        var from = new DateOnly(2025, 6, 1);
        var to = new DateOnly(2025, 6, 30);
        Assert.Single(await _repo.GetByDateRangeAsync(_userId, from, to, category: "FOOD"));
        Assert.Single(await _repo.GetByDateRangeAsync(_userId, from, to, searchText: "transport"));

        var budgetRows = await _repo.GetExpensesByCategoryAsync(_userId, "food", from, to);
        Assert.Equal(650m, BudgetCalculationService.CalculateSpent(
            new Budget { Category = "food", Currency = Currency.INR },
            budgetRows).Amount);

        var breakdown = await _repo.GetSpendingByCategoryAsync(_userId, from, to);
        Assert.Contains(breakdown, item => item.Category == "food" && item.Total == 650m);
        Assert.Contains(breakdown, item => item.Category == "transport" && item.Total == 350m);
        Assert.DoesNotContain(breakdown, item => item.Category == "split");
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
