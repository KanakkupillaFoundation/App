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
        _service = new ReportService(
            transactionRepo,
            currentUser,
            new PhaseOneRepository(_context, TimeProvider.System));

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

    private void SeedTransaction(
        decimal amount,
        TransactionType type,
        string category,
        DateOnly date,
        Currency currency = Currency.INR)
    {
        _context.Transactions.Add(new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = _accountId,
            Amount = amount,
            Currency = currency,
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
    public async Task GetMonthlyReportAsync_UsesPresentationMetadataWithoutFragmentingCategoryTotal()
    {
        SeedTransaction(5000m, TransactionType.Expense, "food", new DateOnly(2025, 3, 1));
        SeedTransaction(2000m, TransactionType.Expense, "food", new DateOnly(2025, 3, 2));
        var service = new ReportService(
            new TransactionRepository(_context, TimeProvider.System),
            new CurrentUserProvider(new UserRepository(_context, TimeProvider.System)),
            new PhaseOneRepository(_context, TimeProvider.System),
            new StubCategoryPresentationService(
                StubCategoryPresentationService.CreateItem(
                    TransactionType.Expense,
                    "food",
                    "Meals out",
                    "#0057B8")));

        var report = await service.GetMonthlyReportAsync(2025, 3);

        var category = Assert.Single(report.SpendingByCategory);
        Assert.Equal("food", category.CategoryKey);
        Assert.Equal("Meals out", category.CategoryDisplayName);
        Assert.Equal(7000m, category.TotalAmount);
        Assert.Equal("#0057B8", category.GradientStart);
    }

    [Fact]
    public async Task GetMonthlyReportAsync_ExpandsSplitCategoriesWithoutDoubleCounting()
    {
        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = _accountId,
            Amount = 1_000m,
            Currency = Currency.INR,
            TransactionType = TransactionType.Expense,
            Category = "split",
            TransactionDate = new DateOnly(2025, 3, 1),
        };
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
        _context.Transactions.Add(transaction);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var report = await _service.GetMonthlyReportAsync(2025, 3);

        Assert.Equal(1_000m, report.TotalExpense);
        Assert.Equal(1_000m, report.SpendingByCategory.Sum(item => item.TotalAmount));
        Assert.Contains(report.SpendingByCategory, item => item.CategoryKey == "food" && item.TotalAmount == 650m);
        Assert.Contains(report.SpendingByCategory, item => item.CategoryKey == "transport" && item.TotalAmount == 350m);
        Assert.DoesNotContain(report.SpendingByCategory, item => item.CategoryKey == "split");
    }

    [Fact]
    public async Task GetMonthlyReportAsync_NoUser_ReturnsEmptyReport()
    {
        var ctx = TestDbContextFactory.Create();
        var svc = new ReportService(
            new TransactionRepository(ctx, TimeProvider.System),
            new CurrentUserProvider(new UserRepository(ctx, TimeProvider.System)),
            new PhaseOneRepository(ctx, TimeProvider.System));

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
    public async Task GetMonthlyReportAsync_ExcludesOpeningBalanceFromCashFlowMetrics()
    {
        _context.Transactions.Add(new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = _accountId,
            Amount = 25_000m,
            Currency = Currency.INR,
            TransactionType = TransactionType.Income,
            Category = "opening-balance",
            TransactionDate = new DateOnly(2025, 3, 1),
            IsOpeningBalance = true,
        });
        await _context.SaveChangesAsync();
        SeedTransaction(5_000m, TransactionType.Income, "salary", new DateOnly(2025, 3, 2));
        SeedTransaction(1_500m, TransactionType.Expense, "food", new DateOnly(2025, 3, 3));

        var report = await _service.GetMonthlyReportAsync(2025, 3);

        Assert.Equal(5_000m, report.TotalIncome);
        Assert.Equal(1_500m, report.TotalExpense);
        Assert.Equal(3_500m, report.NetAmount);
        Assert.Equal(2, report.TransactionCount);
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

    [Fact]
    public async Task GetMonthlyReportAsync_ConvertsForeignTransactionsWithManualRate()
    {
        _context.ExchangeRates.Add(new ExchangeRate
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Currency = Currency.USD,
            RateToInr = 83m,
            Notes = "Manual report test rate",
        });
        await _context.SaveChangesAsync();
        SeedTransaction(100m, TransactionType.Income, "salary", new DateOnly(2025, 3, 1), Currency.USD);
        SeedTransaction(1_000m, TransactionType.Expense, "food", new DateOnly(2025, 3, 2));

        var report = await _service.GetMonthlyReportAsync(2025, 3);

        Assert.True(report.IsComplete);
        Assert.Equal(8_300m, report.TotalIncome);
        Assert.Equal(1_000m, report.TotalExpense);
        Assert.Equal(7_300m, report.NetAmount);
        Assert.Empty(report.MissingExchangeRates ?? []);
    }

    [Fact]
    public async Task GetMonthlyReportAsync_ExcludesRowsWithMissingRateAndMarksIncomplete()
    {
        SeedTransaction(100m, TransactionType.Expense, "travel", new DateOnly(2025, 3, 1), Currency.EUR);

        var report = await _service.GetMonthlyReportAsync(2025, 3);

        Assert.False(report.IsComplete);
        Assert.Equal(0m, report.TotalExpense);
        Assert.Equal(1, report.ExcludedTransactionCount);
        Assert.Contains(Currency.EUR, report.MissingExchangeRates ?? []);
        Assert.Empty(report.SpendingByCategory);
    }

    [Fact]
    public async Task GetMonthlyReportAsync_UsesOnlyCurrentCorrectionRecord()
    {
        var original = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = _accountId,
            Amount = 1_000m,
            TransactionType = TransactionType.Expense,
            Category = "food",
            TransactionDate = new DateOnly(2025, 3, 1),
        };
        var correctedAt = original.CreatedAtUtc.AddMinutes(1);
        _context.Transactions.AddRange(
            original,
            new Transaction
            {
                Id = Guid.NewGuid(),
                AccountId = _accountId,
                Amount = original.Amount,
                TransactionType = original.TransactionType,
                Category = original.Category,
                TransactionDate = original.TransactionDate,
                ReversalOfTransactionId = original.Id,
                CorrectionReason = "Receipt correction",
                CorrectionRecordedAtUtc = correctedAt,
                CreatedAtUtc = correctedAt,
            },
            new Transaction
            {
                Id = Guid.NewGuid(),
                AccountId = _accountId,
                Amount = 650m,
                TransactionType = TransactionType.Expense,
                Category = "food",
                TransactionDate = original.TransactionDate,
                SupersedesTransactionId = original.Id,
                CorrectionReason = "Receipt correction",
                CorrectionRecordedAtUtc = correctedAt,
                CreatedAtUtc = correctedAt,
            });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var report = await _service.GetMonthlyReportAsync(2025, 3);

        Assert.Equal(650m, report.TotalExpense);
        Assert.Equal(1, report.TransactionCount);
        Assert.Equal(650m, Assert.Single(report.SpendingByCategory).TotalAmount);
    }
}
