using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public class ReportServiceTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly ReportService _service;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _accountId = Guid.NewGuid();

    public ReportServiceTests()
    {
        _context = TestDbContextFactory.Create();
        var transactionRepo = new TransactionRepository(_context, TimeProvider.System);
        var currentUser = new CurrentUserProvider(new UserRepository(_context, TimeProvider.System));
        _service = new ReportService(transactionRepo, currentUser);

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

    private void SeedTransaction(decimal amount, TransactionType type, string category, DateOnly date)
    {
        _context.Transactions.Add(new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = _accountId,
            Amount = amount,
            TransactionType = type,
            Category = category,
            TransactionDate = date
        });
        _context.SaveChanges();
    }

    [Fact]
    public async Task GetMonthlyReportAsync_CalculatesIncomeExpenseNet()
    {
        SeedTransaction(50000m, TransactionType.Income, "salary", new DateOnly(2025, 3, 1));
        SeedTransaction(15000m, TransactionType.Expense, "rent", new DateOnly(2025, 3, 5));
        SeedTransaction(5000m, TransactionType.Expense, "food", new DateOnly(2025, 3, 10));

        var report = await _service.GetMonthlyReportAsync(2025, 3);

        Assert.Equal(50000m, report.TotalIncome);
        Assert.Equal(20000m, report.TotalExpense);
        Assert.Equal(30000m, report.NetAmount);
        Assert.Equal(3, report.TransactionCount);
    }

    [Fact]
    public async Task GetMonthlyReportAsync_CalculatesSavingsRate()
    {
        SeedTransaction(100000m, TransactionType.Income, "salary", new DateOnly(2025, 3, 1));
        SeedTransaction(40000m, TransactionType.Expense, "rent", new DateOnly(2025, 3, 5));

        var report = await _service.GetMonthlyReportAsync(2025, 3);

        Assert.NotNull(report.SavingsRate);
        Assert.Equal(0.6, report.SavingsRate.Value, 2); // 60% savings rate
    }

    [Fact]
    public async Task GetMonthlyReportAsync_NoIncome_NullSavingsRate()
    {
        SeedTransaction(5000m, TransactionType.Expense, "food", new DateOnly(2025, 3, 1));

        var report = await _service.GetMonthlyReportAsync(2025, 3);

        Assert.Null(report.SavingsRate);
    }

    [Fact]
    public async Task GetMonthlyReportAsync_CategoryBreakdown()
    {
        SeedTransaction(5000m, TransactionType.Expense, "food", new DateOnly(2025, 3, 1));
        SeedTransaction(3000m, TransactionType.Expense, "transport", new DateOnly(2025, 3, 2));
        SeedTransaction(2000m, TransactionType.Expense, "food", new DateOnly(2025, 3, 3));

        var report = await _service.GetMonthlyReportAsync(2025, 3);

        Assert.Equal(2, report.SpendingByCategory.Count);
        // Food = 7000, Transport = 3000 → food first (desc order)
        Assert.Equal("food", report.SpendingByCategory[0].CategoryKey);
        Assert.Equal(7000m, report.SpendingByCategory[0].TotalAmount);
    }

    [Fact]
    public async Task GetMonthlyReportAsync_NoUser_ReturnsEmptyReport()
    {
        var ctx = TestDbContextFactory.Create();
        var svc = new ReportService(new TransactionRepository(ctx, TimeProvider.System), new CurrentUserProvider(new UserRepository(ctx, TimeProvider.System)));

        var report = await svc.GetMonthlyReportAsync(2025, 3);

        Assert.Equal(0m, report.TotalIncome);
        Assert.Equal(0m, report.TotalExpense);
        Assert.Equal(0, report.TransactionCount);
        ctx.Dispose();
    }

    [Fact]
    public async Task GetMonthlyReportAsync_EmptyMonth_ReturnsZeros()
    {
        var report = await _service.GetMonthlyReportAsync(2025, 3);

        Assert.Equal(0m, report.TotalIncome);
        Assert.Equal(0m, report.TotalExpense);
        Assert.Equal(0m, report.NetAmount);
        Assert.Empty(report.SpendingByCategory);
    }

    [Fact]
    public async Task GetMonthlyTrendAsync_ReturnsMultipleMonths()
    {
        SeedTransaction(50000m, TransactionType.Income, "salary", new DateOnly(2025, 1, 1));
        SeedTransaction(50000m, TransactionType.Income, "salary", new DateOnly(2025, 2, 1));
        SeedTransaction(50000m, TransactionType.Income, "salary", new DateOnly(2025, 3, 1));

        var trend = await _service.GetMonthlyTrendAsync(2025, 1, 2025, 3);

        Assert.Equal(3, trend.Count);
        Assert.Equal(1, trend[0].Month);
        Assert.Equal(2, trend[1].Month);
        Assert.Equal(3, trend[2].Month);
        Assert.All(trend, r => Assert.Equal(50000m, r.TotalIncome));
    }
}
