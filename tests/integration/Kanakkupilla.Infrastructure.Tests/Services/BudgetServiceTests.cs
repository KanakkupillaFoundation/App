using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public class BudgetServiceTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly BudgetService _service;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _accountId = Guid.NewGuid();

    public BudgetServiceTests()
    {
        _context = TestDbContextFactory.Create();
        _service = CreateService(_context);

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
    public async Task AddAsync_CreatesBudget_ReturnsId()
    {
        var endDate = DateOnly.FromDateTime(DateTime.Today).AddMonths(6);
        var id = await _service.AddAsync("food", 5000m, endDate: endDate);

        Assert.NotEqual(Guid.Empty, id);
        var dto = await _service.GetStatusByIdAsync(id);
        Assert.NotNull(dto);
        Assert.Equal("food", dto.Category);
        Assert.Equal(5000m, dto.LimitAmount);
        Assert.Equal(endDate, dto.ConfiguredEndDate);
    }

    [Fact]
    public async Task GetStatusByIdAsync_UsesPresentationLabelWithoutChangingCanonicalCategory()
    {
        var id = await _service.AddAsync("food", 5000m);
        var decoratedService = CreateService(
            _context,
            categoryPresentation: new StubCategoryPresentationService(
                StubCategoryPresentationService.CreateItem(
                    TransactionType.Expense,
                    "food",
                    "Household meals")));

        var dto = await decoratedService.GetStatusByIdAsync(id);

        Assert.NotNull(dto);
        Assert.Equal("food", dto.Category);
        Assert.Equal("Household meals", dto.CategoryDisplayName);
    }

    [Fact]
    public async Task GetAllStatusAsync_ReturnsBudgets()
    {
        await _service.AddAsync("food", 5000m);
        await _service.AddAsync("transport", 3000m);

        var result = await _service.GetAllStatusAsync();

        Assert.Equal(2, result.Count);
    }

    [Fact]
    public async Task GetAllStatusAsync_NoUser_ReturnsEmpty()
    {
        var ctx = TestDbContextFactory.Create();
        var svc = CreateService(ctx);

        var result = await svc.GetAllStatusAsync();

        Assert.Empty(result);
        ctx.Dispose();
    }

    [Fact]
    public async Task GetStatusByIdAsync_CalculatesSpentFromTransactions()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var id = await _service.AddAsync("food", 5000m, startDate: new DateOnly(today.Year, today.Month, 1));

        // Add expense transactions in the current month
        _context.Transactions.Add(new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = _accountId,
            Amount = 1500m,
            TransactionType = TransactionType.Expense,
            Category = "food",
            TransactionDate = today
        });
        _context.Transactions.Add(new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = _accountId,
            Amount = 500m,
            TransactionType = TransactionType.Expense,
            Category = "food",
            TransactionDate = today
        });
        await _context.SaveChangesAsync();

        var dto = await _service.GetStatusByIdAsync(id);

        Assert.NotNull(dto);
        Assert.Equal(2000m, dto.SpentAmount);
        Assert.Equal(3000m, dto.RemainingAmount);
    }

    [Fact]
    public async Task GetStatusByIdAsync_ExposesLiteralPaceAndPreviousPeriodComparison()
    {
        var clock = new FixedTimeProvider(
            new DateTimeOffset(2026, 8, 15, 12, 0, 0, TimeSpan.FromHours(5.5)));
        var service = CreateService(_context, clock);
        var id = await service.AddAsync(
            "food",
            5_000m,
            startDate: new DateOnly(2026, 7, 1));
        _context.Transactions.AddRange(
            new Transaction
            {
                Id = Guid.NewGuid(),
                AccountId = _accountId,
                Amount = 600m,
                Currency = Currency.INR,
                TransactionType = TransactionType.Expense,
                Category = "food",
                TransactionDate = new DateOnly(2026, 7, 20),
            },
            new Transaction
            {
                Id = Guid.NewGuid(),
                AccountId = _accountId,
                Amount = 1_000m,
                Currency = Currency.INR,
                TransactionType = TransactionType.Expense,
                Category = "food",
                TransactionDate = new DateOnly(2026, 8, 10),
            });
        await _context.SaveChangesAsync();

        var status = await service.GetStatusByIdAsync(id);

        Assert.NotNull(status);
        var pacing = Assert.IsType<Kanakkupilla.Application.DTOs.BudgetPacingDto>(status.Pacing);
        Assert.Equal(new DateOnly(2026, 8, 15), pacing.AsOfDate);
        Assert.Equal(15, pacing.ElapsedDays);
        Assert.Equal(31, pacing.TotalDays);
        Assert.Equal(15d / 31d, pacing.ElapsedPercentage, precision: 6);
        Assert.Equal("category-budget-pacing-v1", pacing.CalculationMethodVersion);
        var previous = Assert.IsType<Kanakkupilla.Application.DTOs.BudgetPeriodComparisonDto>(
            pacing.PreviousPeriod);
        Assert.Equal(new DateOnly(2026, 7, 1), previous.PeriodStart);
        Assert.Equal(new DateOnly(2026, 7, 31), previous.PeriodEnd);
        Assert.True(previous.IsCurrencyComplete);
        Assert.Equal(600m, previous.SpentAmount);
        Assert.Equal(400m, previous.DifferenceFromCurrentAmount);
    }

    [Fact]
    public async Task GetStatusByIdAsync_PreviousPeriodMissingRateSuppressesDifference()
    {
        var clock = new FixedTimeProvider(
            new DateTimeOffset(2026, 8, 15, 12, 0, 0, TimeSpan.FromHours(5.5)));
        var service = CreateService(_context, clock);
        var id = await service.AddAsync(
            "food",
            5_000m,
            startDate: new DateOnly(2026, 7, 1));
        _context.Transactions.AddRange(
            new Transaction
            {
                Id = Guid.NewGuid(),
                AccountId = _accountId,
                Amount = 10m,
                Currency = Currency.USD,
                TransactionType = TransactionType.Expense,
                Category = "food",
                TransactionDate = new DateOnly(2026, 7, 20),
            },
            new Transaction
            {
                Id = Guid.NewGuid(),
                AccountId = _accountId,
                Amount = 500m,
                Currency = Currency.INR,
                TransactionType = TransactionType.Expense,
                Category = "food",
                TransactionDate = new DateOnly(2026, 8, 10),
            });
        await _context.SaveChangesAsync();

        var status = await service.GetStatusByIdAsync(id);

        Assert.NotNull(status);
        Assert.True(status.IsCurrencyComplete);
        var previous = Assert.IsType<Kanakkupilla.Application.DTOs.BudgetPeriodComparisonDto>(
            status.Pacing?.PreviousPeriod);
        Assert.False(previous.IsCurrencyComplete);
        Assert.Equal(0m, previous.SpentAmount);
        Assert.Null(previous.DifferenceFromCurrentAmount);
        Assert.Equal([Currency.USD], previous.MissingExchangeRates);
    }

    [Fact]
    public async Task GetStatusByIdAsync_UsesOnlyCurrentCorrectionRecord()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var budgetId = await _service.AddAsync(
            "food",
            5_000m,
            startDate: new DateOnly(today.Year, today.Month, 1));
        var original = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = _accountId,
            Amount = 1_000m,
            TransactionType = TransactionType.Expense,
            Category = "food",
            TransactionDate = today,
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

        var status = await _service.GetStatusByIdAsync(budgetId);

        Assert.NotNull(status);
        Assert.Equal(650m, status.SpentAmount);
        Assert.Equal(4_350m, status.RemainingAmount);
    }

    [Fact]
    public async Task UpdateAsync_ChangesLimitAndFrequency()
    {
        var id = await _service.AddAsync("food", 5000m);
        ClearTracker();

        await _service.UpdateAsync(id, 8000m, Frequency.Weekly);

        var dto = await _service.GetStatusByIdAsync(id);
        Assert.NotNull(dto);
        Assert.Equal(8000m, dto.LimitAmount);
        Assert.Equal(Frequency.Weekly, dto.Frequency);
    }

    [Fact]
    public async Task ArchiveAsync_HidesBudgetButPreservesDefinitionAndHistory()
    {
        var id = await _service.AddAsync("food", 5000m);

        await _service.ArchiveAsync(id);

        Assert.Empty(await _service.GetAllStatusAsync());
        Assert.False((await _context.Budgets.FindAsync(id))!.IsActive);
        Assert.Equal(2, (await _service.GetHistoryAsync(id)).Count);
        Assert.NotNull(await _service.GetStatusByIdAsync(id));
    }

    [Fact]
    public async Task AddAsync_NoUser_ThrowsInvalidOperation()
    {
        var ctx = TestDbContextFactory.Create();
        var svc = CreateService(ctx);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => svc.AddAsync("food", 5000m));
        ctx.Dispose();
    }

    [Fact]
    public async Task UpdateAsync_NonExistent_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _service.UpdateAsync(Guid.NewGuid(), 1000m, Frequency.Monthly));
    }

    [Fact]
    public async Task GetStatusByIdAsync_NonExistent_ReturnsNull()
    {
        Assert.Null(await _service.GetStatusByIdAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task ReadUpdateAndArchive_RejectBudgetOwnedByAnotherProfile()
    {
        var foreignBudget = new Budget
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            Category = "foreign",
            LimitAmount = 1_000m,
            Currency = Currency.INR,
            Frequency = Frequency.Monthly,
            StartDate = new DateOnly(2026, 7, 1),
        };
        _context.Budgets.Add(foreignBudget);
        await _context.SaveChangesAsync();
        ClearTracker();

        Assert.Null(await _service.GetStatusByIdAsync(foreignBudget.Id));
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            _service.GetHistoryAsync(foreignBudget.Id));
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            _service.UpdateAsync(foreignBudget.Id, 2_000m, Frequency.Monthly));
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            _service.ArchiveAsync(foreignBudget.Id));
        Assert.NotNull(await _context.Budgets.FindAsync(foreignBudget.Id));
    }

    private static BudgetService CreateService(
        Data.KanakkupillaDbContext context,
        TimeProvider? timeProvider = null,
        Kanakkupilla.Application.Interfaces.ICategoryPresentationService? categoryPresentation = null)
    {
        var clock = timeProvider ?? TimeProvider.System;
        var phaseOneRepo = new PhaseOneRepository(context, clock);
        return new BudgetService(
            new BudgetRepository(context, clock),
            new BudgetRevisionRepository(context),
            new TransactionRepository(context, clock),
            phaseOneRepo,
            phaseOneRepo,
            new CurrentUserProvider(new UserRepository(context, clock)),
            new InlineUnitOfWork(),
            clock,
            categoryPresentation);
    }

    private sealed class FixedTimeProvider(DateTimeOffset localNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => localNow.ToUniversalTime();
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.CreateCustomTimeZone(
            "Budget test time",
            localNow.Offset,
            "Budget test time",
            "Budget test time");
    }
}
