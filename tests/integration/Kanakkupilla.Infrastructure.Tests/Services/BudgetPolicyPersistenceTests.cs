using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Infrastructure.Data.Repositories;
using Kanakkupilla.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class BudgetPolicyPersistenceTests
{
    [Fact]
    public async Task Create_NormalizesCategoryAndRecordsInitialRevision()
    {
        using var fixture = new Fixture();
        var start = new DateOnly(2026, 7, 4);

        var id = await fixture.Budgets.AddAsync(
            " FOOD ",
            2_500m,
            Frequency.Biweekly,
            Currency.USD,
            start,
            start.AddMonths(3));

        var budget = await fixture.Context.Budgets.FindAsync(id);
        var revision = Assert.Single(await fixture.Budgets.GetHistoryAsync(id));
        Assert.NotNull(budget);
        Assert.Equal("food", budget.Category);
        Assert.Equal(start, budget.StartDate);
        Assert.Equal(Currency.USD, budget.Currency);
        Assert.Equal(BudgetRevisionKind.Created, revision.RevisionKind);
        Assert.Equal(1, revision.Sequence);
        Assert.Equal(start, revision.EffectiveFromDate);
    }

    [Theory]
    [InlineData("salary")]
    [InlineData("refund")]
    [InlineData("transfer")]
    [InlineData("custom category")]
    public async Task Create_RejectsNonExpenseOrFreeTextCategory(string category)
    {
        using var fixture = new Fixture();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            fixture.Budgets.AddAsync(category, 1_000m));

        Assert.Empty(fixture.Context.Budgets);
        Assert.Empty(fixture.Context.BudgetRevisions);
    }

    [Fact]
    public async Task DuplicateActiveCategory_IsRejectedButArchivedCategoryCanBeRecreated()
    {
        using var fixture = new Fixture();
        var firstId = await fixture.Budgets.AddAsync("food", 1_000m);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Budgets.AddAsync("FOOD", 2_000m));

        await fixture.Budgets.ArchiveAsync(firstId);
        var secondId = await fixture.Budgets.AddAsync("food", 2_000m);

        Assert.NotEqual(firstId, secondId);
        Assert.Equal(2, fixture.Context.Budgets.Count());
        Assert.Single(await fixture.Budgets.GetAllStatusAsync());
    }

    [Fact]
    public async Task UpdateAndArchive_PreserveImmutableIdentityAndAppendOrderedHistory()
    {
        using var fixture = new Fixture();
        var start = new DateOnly(2026, 7, 4);
        var id = await fixture.Budgets.AddAsync(
            "food",
            1_000m,
            Frequency.Monthly,
            Currency.USD,
            start,
            start.AddMonths(2));

        await fixture.Budgets.UpdateAsync(
            id,
            1_500m,
            Frequency.Weekly,
            start.AddMonths(4));
        await fixture.Budgets.UpdateAsync(
            id,
            1_500m,
            Frequency.Weekly,
            start.AddMonths(4));
        await fixture.Budgets.ArchiveAsync(id);

        var history = await fixture.Budgets.GetHistoryAsync(id);
        Assert.Equal([1, 2, 3], history.Select(item => item.Sequence));
        Assert.Equal(
            [BudgetRevisionKind.Created, BudgetRevisionKind.Updated, BudgetRevisionKind.Archived],
            history.Select(item => item.RevisionKind));
        Assert.All(history, item => Assert.Equal("food", item.Category));
        Assert.All(history, item => Assert.Equal(Currency.USD, item.Currency));
        Assert.All(history, item => Assert.Equal(start, item.StartDate));
        Assert.False(history[^1].IsActive);
        Assert.False((await fixture.Context.Budgets.FindAsync(id))!.IsActive);
    }

    [Fact]
    public async Task SpendingAcrossCurrencies_RequiresManualRateAndConvertsEachCurrencySubtotal()
    {
        using var fixture = new Fixture();
        var id = await fixture.Budgets.AddAsync(
            "food",
            100m,
            Frequency.Monthly,
            Currency.USD,
            new DateOnly(2026, 7, 1));
        fixture.Context.Transactions.AddRange(
            fixture.Expense(fixture.UsdAccountId, 50m, Currency.USD),
            fixture.Expense(fixture.InrAccountId, 1_000m, Currency.INR));
        await fixture.Context.SaveChangesAsync();

        var incomplete = await fixture.Budgets.GetStatusByIdAsync(id);
        Assert.NotNull(incomplete);
        Assert.False(incomplete.IsCurrencyComplete);
        Assert.Equal([Currency.USD], incomplete.MissingExchangeRates);
        Assert.Equal(BudgetAlertState.CurrencyIncomplete, incomplete.AlertState);

        fixture.Context.ExchangeRates.Add(new ExchangeRate
        {
            Id = Guid.NewGuid(),
            UserId = fixture.UserId,
            Currency = Currency.USD,
            RateToInr = 80m,
            Notes = "Test bank quote",
        });
        await fixture.Context.SaveChangesAsync();

        var complete = await fixture.Budgets.GetStatusByIdAsync(id);
        Assert.NotNull(complete);
        Assert.True(complete.IsCurrencyComplete);
        Assert.Equal(62.50m, complete.SpentAmount);
        Assert.Equal(37.50m, complete.RemainingAmount);
    }

    [Fact]
    public async Task BudgetAlert_PreservesDismissalEscalatesAndResolvesFromRecordedSpending()
    {
        using var fixture = new Fixture();
        await fixture.Budgets.AddAsync(
            "food",
            1_000m,
            Frequency.Monthly,
            Currency.INR,
            new DateOnly(2026, 7, 1));
        fixture.Context.Transactions.Add(fixture.Expense(fixture.InrAccountId, 800m, Currency.INR));
        await fixture.Context.SaveChangesAsync();

        var warning = Assert.Single(await fixture.Alerts.GetActiveAlertsAsync());
        Assert.Equal(AlertSeverity.Warning, warning.Severity);

        fixture.Context.Transactions.Add(fixture.Expense(fixture.InrAccountId, 100m, Currency.INR));
        await fixture.Context.SaveChangesAsync();
        var refreshedWarning = Assert.Single(await fixture.Alerts.GetActiveAlertsAsync());
        Assert.Equal(warning.Id, refreshedWarning.Id);
        Assert.Contains("90%", refreshedWarning.Message, StringComparison.Ordinal);

        await fixture.Alerts.DismissAlertAsync(warning.Id);
        fixture.Context.Transactions.Add(fixture.Expense(fixture.InrAccountId, 50m, Currency.INR));
        await fixture.Context.SaveChangesAsync();
        Assert.Empty(await fixture.Alerts.GetActiveAlertsAsync());
        var dismissed = await fixture.Context.FinancialAlerts.FindAsync(warning.Id);
        Assert.NotNull(dismissed);
        Assert.True(dismissed.IsDismissed);
        Assert.Contains("95%", dismissed.Message, StringComparison.Ordinal);

        fixture.Context.Transactions.Add(fixture.Expense(fixture.InrAccountId, 100m, Currency.INR));
        await fixture.Context.SaveChangesAsync();

        var critical = Assert.Single(await fixture.Alerts.GetActiveAlertsAsync());
        Assert.Equal(warning.Id, critical.Id);
        Assert.Equal(AlertSeverity.Critical, critical.Severity);

        fixture.Context.Transactions.RemoveRange(fixture.Context.Transactions);
        await fixture.Context.SaveChangesAsync();

        Assert.Empty(await fixture.Alerts.GetActiveAlertsAsync());
        Assert.True((await fixture.Context.FinancialAlerts.FindAsync(warning.Id))!.IsDismissed);
    }

    [Fact]
    public async Task BudgetAlert_NewPeriodUsesNewDeterministicAlertAndDismissesPriorPeriod()
    {
        using var fixture = new Fixture();
        await fixture.Budgets.AddAsync(
            "food",
            1_000m,
            Frequency.Monthly,
            Currency.INR,
            new DateOnly(2026, 7, 1));
        fixture.Context.Transactions.Add(fixture.Expense(fixture.InrAccountId, 900m, Currency.INR));
        await fixture.Context.SaveChangesAsync();
        var july = Assert.Single(await fixture.Alerts.GetActiveAlertsAsync());

        fixture.Clock.Now = new DateTimeOffset(2026, 8, 2, 12, 0, 0, Fixture.Offset);
        fixture.Context.Transactions.Add(
            fixture.Expense(
                fixture.InrAccountId,
                900m,
                Currency.INR,
                new DateOnly(2026, 8, 2)));
        await fixture.Context.SaveChangesAsync();

        var august = Assert.Single(await fixture.Alerts.GetActiveAlertsAsync());
        Assert.NotEqual(july.Id, august.Id);
        Assert.True((await fixture.Context.FinancialAlerts.FindAsync(july.Id))!.IsDismissed);
        Assert.Equal(new DateOnly(2026, 8, 31), august.DueDate);
    }

    [Fact]
    public async Task RestoreInvariant_RejectsCurrentDefinitionThatDoesNotMatchLatestRevision()
    {
        using var fixture = new Fixture();
        var id = await fixture.Budgets.AddAsync("food", 1_000m);
        fixture.Context.ChangeTracker.Clear();
        var budget = await fixture.Context.Budgets.FindAsync(id);
        Assert.NotNull(budget);
        budget.LimitAmount = 999m;
        await fixture.Context.SaveChangesAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DatabaseInvariantValidator.ValidateAsync(fixture.Context, CancellationToken.None));
    }

    [Fact]
    public async Task Create_WhenRevisionWriteFails_RollsBackDefinitionAndRevision()
    {
        await using var database = await SqliteFixture.CreateAsync();
        var service = database.CreateBudgetService(failAfterRevisionWrite: true);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.AddAsync("food", 1_000m));

        database.Context.ChangeTracker.Clear();
        Assert.Empty(await database.Context.Budgets.ToListAsync());
        Assert.Empty(await database.Context.BudgetRevisions.ToListAsync());
    }

    [Fact]
    public async Task Update_WhenRevisionWriteFails_RollsBackDefinitionAndRevision()
    {
        await using var database = await SqliteFixture.CreateAsync();
        var id = await database.CreateBudgetService().AddAsync("food", 1_000m);
        database.Context.ChangeTracker.Clear();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            database.CreateBudgetService(failAfterRevisionWrite: true)
                .UpdateAsync(id, 2_000m, Frequency.Weekly));

        database.Context.ChangeTracker.Clear();
        var budget = await database.Context.Budgets.SingleAsync();
        Assert.Equal(1_000m, budget.LimitAmount);
        Assert.Equal(Frequency.Monthly, budget.Frequency);
        Assert.Single(await database.Context.BudgetRevisions.ToListAsync());
    }

    private sealed class Fixture : IDisposable
    {
        public static readonly TimeSpan Offset = TimeSpan.FromHours(5.5);

        public Fixture()
        {
            Context = TestDbContextFactory.Create();
            Clock = new MutableTimeProvider(new DateTimeOffset(2026, 7, 19, 12, 0, 0, Offset));
            UserId = Guid.NewGuid();
            InrAccountId = Guid.NewGuid();
            UsdAccountId = Guid.NewGuid();
            Context.Users.Add(new User { Id = UserId, DisplayName = "Budget policy" });
            Context.Accounts.AddRange(
                new Account
                {
                    Id = InrAccountId,
                    UserId = UserId,
                    Name = "INR account",
                    AccountType = AccountType.Savings,
                    Currency = Currency.INR,
                },
                new Account
                {
                    Id = UsdAccountId,
                    UserId = UserId,
                    Name = "USD account",
                    AccountType = AccountType.Savings,
                    Currency = Currency.USD,
                });
            Context.SaveChanges();

            var phaseOneRepo = new PhaseOneRepository(Context, Clock);
            var currentUser = new CurrentUserProvider(new UserRepository(Context, Clock));
            Budgets = new BudgetService(
                new BudgetRepository(Context, Clock),
                new BudgetRevisionRepository(Context),
                new TransactionRepository(Context, Clock),
                phaseOneRepo,
                phaseOneRepo,
                currentUser,
                new InlineUnitOfWork(),
                Clock);
            Alerts = new PhaseOneAlertService(currentUser, phaseOneRepo, Budgets, Clock);
        }

        public Data.KanakkupillaDbContext Context { get; }
        public MutableTimeProvider Clock { get; }
        public Guid UserId { get; }
        public Guid InrAccountId { get; }
        public Guid UsdAccountId { get; }
        public BudgetService Budgets { get; }
        public PhaseOneAlertService Alerts { get; }

        public Transaction Expense(
            Guid accountId,
            decimal amount,
            Currency currency,
            DateOnly? date = null)
            => new()
            {
                Id = Guid.NewGuid(),
                AccountId = accountId,
                Amount = amount,
                Currency = currency,
                TransactionType = TransactionType.Expense,
                Category = "food",
                TransactionDate = date ?? new DateOnly(2026, 7, 19),
                CreatedAtUtc = Clock.GetUtcNow().UtcDateTime,
            };

        public void Dispose() => Context.Dispose();
    }

    private sealed class MutableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone(
            "BudgetPolicyTestZone",
            Fixture.Offset,
            "Budget policy test zone",
            "Budget policy test zone");

        public DateTimeOffset Now { get; set; } = now;
        public override TimeZoneInfo LocalTimeZone => Zone;
        public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();
    }

    private sealed class SqliteFixture : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;

        private SqliteFixture(
            SqliteConnection connection,
            Data.KanakkupillaDbContext context)
        {
            _connection = connection;
            Context = context;
        }

        public Data.KanakkupillaDbContext Context { get; }

        public static async Task<SqliteFixture> CreateAsync()
        {
            var connection = SqlCipherTestRuntime.CreateConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var options = new DbContextOptionsBuilder<Data.KanakkupillaDbContext>()
                .UseSqlite(connection)
                .Options;
            var context = new Data.KanakkupillaDbContext(options);
            await context.Database.EnsureCreatedAsync();
            var userId = Guid.NewGuid();
            context.Users.Add(new User { Id = userId, DisplayName = "Budget rollback" });
            await context.SaveChangesAsync();
            return new SqliteFixture(connection, context);
        }

        public BudgetService CreateBudgetService(bool failAfterRevisionWrite = false)
        {
            var clock = new MutableTimeProvider(
                new DateTimeOffset(2026, 7, 19, 12, 0, 0, Fixture.Offset));
            var phaseOneRepo = new PhaseOneRepository(Context, clock);
            IBudgetRevisionRepository revisions = new BudgetRevisionRepository(Context);
            if (failAfterRevisionWrite)
                revisions = new FailingAfterWriteBudgetRevisionRepository(revisions);

            return new BudgetService(
                new BudgetRepository(Context, clock),
                revisions,
                new TransactionRepository(Context, clock),
                phaseOneRepo,
                phaseOneRepo,
                new CurrentUserProvider(new UserRepository(Context, clock)),
                new EfUnitOfWork(Context),
                clock);
        }

        public async ValueTask DisposeAsync()
        {
            await Context.DisposeAsync();
            await _connection.DisposeAsync();
        }
    }

    private sealed class FailingAfterWriteBudgetRevisionRepository(
        IBudgetRevisionRepository inner) : IBudgetRevisionRepository
    {
        public Task<IReadOnlyList<BudgetRevision>> GetByBudgetIdAsync(
            Guid budgetId,
            CancellationToken ct = default)
            => inner.GetByBudgetIdAsync(budgetId, ct);

        public async Task AddAsync(BudgetRevision revision, CancellationToken ct = default)
        {
            await inner.AddAsync(revision, ct);
            throw new InvalidOperationException("Injected budget revision failure.");
        }
    }
}
