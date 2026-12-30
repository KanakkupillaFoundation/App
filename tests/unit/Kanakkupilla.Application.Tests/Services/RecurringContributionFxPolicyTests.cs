using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class RecurringContributionFxPolicyTests
{
    [Theory]
    [InlineData(false, true, "USD")]
    [InlineData(true, false, "EUR")]
    public async Task InactiveManualRate_CannotBeFrozenIntoContributionEvidence(
        bool sourceActive, bool goalActive, string missingCurrency)
    {
        var data = new ContributionData(sourceActive, goalActive);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            data.Service.RecordInvestmentAsync(data.Investment.Id, new(2026, 8, 1)));
        Assert.Contains(missingCurrency, failure.Message);
        Assert.Empty(data.Transactions);
        Assert.Empty(data.Contributions);
        Assert.Equal(20m, data.Goal.SavedAmount);
    }

    [Fact]
    public async Task ActiveManualRates_AreFrozenAndUpdateCanonicalGoalTotal()
    {
        var data = new ContributionData(true, true);
        var id = await data.Service.RecordInvestmentAsync(data.Investment.Id, new(2026, 8, 1));
        var contribution = Assert.Single(data.Contributions);
        Assert.Equal(id, contribution.Id);
        Assert.Equal(85m, contribution.SourceRateToInr);
        Assert.Equal(100m, contribution.GoalRateToInr);
        Assert.Equal(85m, contribution.GoalAmount);
        Assert.Equal(Currency.EUR, contribution.GoalCurrency);
        Assert.Equal(105m, data.Goal.SavedAmount);
        Assert.Equal(20m, data.Goal.ManualSavedAmount);
        Assert.Equal(Assert.Single(data.Transactions).Id, contribution.TransactionId);
    }

    private sealed class ContributionData
    {
        public Goal Goal { get; }
        public RecurringInvestment Investment { get; }
        public List<Transaction> Transactions { get; } = [];
        public List<RecurringContribution> Contributions { get; } = [];
        public RecurringContributionService Service { get; }

        public ContributionData(bool sourceActive, bool goalActive)
        {
            var userId = Guid.NewGuid();
            var account = new Account { Id = Guid.NewGuid(), UserId = userId, Currency = Currency.USD };
            Goal = new Goal
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                Name = "Home",
                Currency = Currency.EUR,
                TargetAmount = 1_000m,
                ManualSavedAmount = 20m,
                SavedAmount = 20m
            };
            Investment = new RecurringInvestment
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                Name = "Fund",
                Currency = Currency.USD,
                Amount = 100m,
                DebitAccountId = account.Id,
                GoalId = Goal.Id,
                StartDate = new(2026, 8, 1),
                EveryNMonths = 1
            };
            Service = new RecurringContributionService(
                new ServiceTestDoubles.User(userId),
                ServiceTestDoubles.Repository<IRecurringInvestmentRepository, RecurringInvestment>([Investment]),
                ServiceTestDoubles.Repository<IRecurringSavingRepository, RecurringSaving>([]),
                ServiceTestDoubles.Proxy<IRecurringContributionRepository>((method, args) => method switch
                {
                    "GetByUserIdAsync" => Task.FromResult<IReadOnlyList<RecurringContribution>>(Contributions),
                    "ExistsForInvestmentOccurrenceAsync" => Task.FromResult(false),
                    "AddAsync" => AddContribution((RecurringContribution)args[0]!),
                    _ => throw new NotSupportedException(method),
                }),
                ServiceTestDoubles.Proxy<ITransactionRepository>((method, args) => method == "AddAsync"
                    ? AddTransaction((Transaction)args[0]!) : throw new NotSupportedException(method)),
                ServiceTestDoubles.Proxy<IAccountRepository>((method, _) => method == "GetByIdAsync"
                    ? Task.FromResult<Account?>(account) : throw new NotSupportedException(method)),
                ServiceTestDoubles.Proxy<IGoalRepository>((method, _) => method switch
                {
                    "GetByIdAsync" => Task.FromResult<Goal?>(Goal),
                    "UpdateAsync" => Task.CompletedTask,
                    _ => throw new NotSupportedException(method),
                }),
                ServiceTestDoubles.Repository<IExchangeRateRepository, ExchangeRate>([
                    new ExchangeRate { UserId = userId, Currency = Currency.USD, RateToInr = 85m, IsActive = sourceActive },
                    new ExchangeRate { UserId = userId, Currency = Currency.EUR, RateToInr = 100m, IsActive = goalActive },
                ]),
                new ServiceTestDoubles.UnitOfWork(), new ServiceTestDoubles.Clock());
        }

        private Task AddTransaction(Transaction transaction) { Transactions.Add(transaction); return Task.CompletedTask; }
        private Task AddContribution(RecurringContribution contribution) { Contributions.Add(contribution); return Task.CompletedTask; }
    }
}
