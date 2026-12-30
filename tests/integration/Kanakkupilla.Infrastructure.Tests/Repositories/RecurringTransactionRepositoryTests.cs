using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Data.Repositories;

namespace Kanakkupilla.Infrastructure.Tests.Repositories;

public class RecurringTransactionRepositoryTests : IDisposable
{
    private readonly Data.KanakkupillaDbContext _context;
    private readonly RecurringTransactionRepository _repo;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _accountId = Guid.NewGuid();

    public RecurringTransactionRepositoryTests()
    {
        _context = TestDbContextFactory.Create();
        _repo = new RecurringTransactionRepository(_context, TimeProvider.System);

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

    private RecurringTransaction CreateRule(
        string category = "rent",
        bool active = true,
        DateOnly? startDate = null,
        DateOnly? lastGenerated = null,
        DateOnly? endDate = null) => new()
        {
            Id = Guid.NewGuid(),
            AccountId = _accountId,
            Amount = 15000m,
            TransactionType = TransactionType.Expense,
            Category = category,
            Frequency = Frequency.Monthly,
            StartDate = startDate ?? new DateOnly(2025, 1, 1),
            LastGeneratedDate = lastGenerated,
            EndDate = endDate,
            IsActive = active
        };

    [Fact]
    public async Task GetActiveByAccountIdAsync_ExcludesInactive()
    {
        await _repo.AddAsync(CreateRule("rent", active: true));
        await _repo.AddAsync(CreateRule("sip", active: false));

        var result = await _repo.GetActiveByAccountIdAsync(_accountId);
        Assert.Single(result);
        Assert.Equal("rent", result[0].Category);
    }

    [Fact]
    public async Task GetDueRulesAsync_ReturnsNeverGeneratedRules()
    {
        await _repo.AddAsync(CreateRule(startDate: new DateOnly(2025, 1, 1)));

        var result = await _repo.GetDueRulesAsync(new DateOnly(2025, 6, 1));
        Assert.Single(result);
    }

    [Fact]
    public async Task GetDueRulesAsync_ReturnsRulesWithPendingOccurrences()
    {
        await _repo.AddAsync(CreateRule(
            startDate: new DateOnly(2025, 1, 1),
            lastGenerated: new DateOnly(2025, 5, 1)));

        var result = await _repo.GetDueRulesAsync(new DateOnly(2025, 6, 1));
        Assert.Single(result);
    }

    [Fact]
    public async Task GetDueRulesAsync_ExcludesFullyGeneratedRules()
    {
        await _repo.AddAsync(CreateRule(
            startDate: new DateOnly(2025, 1, 1),
            lastGenerated: new DateOnly(2025, 6, 1)));

        var result = await _repo.GetDueRulesAsync(new DateOnly(2025, 6, 1));
        Assert.Empty(result);
    }

    [Fact]
    public async Task GetDueRulesAsync_ReturnsExpiredRulesThatNeedFinalization()
    {
        await _repo.AddAsync(CreateRule(
            startDate: new DateOnly(2025, 1, 1),
            endDate: new DateOnly(2025, 3, 31)));

        var result = await _repo.GetDueRulesAsync(new DateOnly(2025, 6, 1));
        Assert.Single(result);
    }

    [Fact]
    public async Task GetDueRulesAsync_ExcludesInactiveRules()
    {
        await _repo.AddAsync(CreateRule(active: false));

        var result = await _repo.GetDueRulesAsync(new DateOnly(2025, 6, 1));
        Assert.Empty(result);
    }

    [Fact]
    public async Task DeleteAsync_RemovesRule()
    {
        var rule = CreateRule();
        await _repo.AddAsync(rule);

        await _repo.DeleteAsync(rule.Id);
        Assert.Null(await _repo.GetByIdAsync(rule.Id));
    }
}
