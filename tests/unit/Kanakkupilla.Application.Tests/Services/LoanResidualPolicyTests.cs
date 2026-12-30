using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;

namespace Kanakkupilla.Application.Tests.Services;

public sealed class LoanResidualPolicyTests
{
    [Fact]
    public async Task FinalScheduledPaymentLeavesResidualThatCanBePaidOffWithEvidence()
    {
        var data = new LoanData();
        data.Loan.OutstandingAmount = 200m;
        data.Loan.EmiAmount = 75m;
        data.Loan.RemainingMonths = 1;
        await data.Service.RecordScheduledPaymentAsync(data.Loan.Id, data.Loan.StartDate);
        var scheduled = Assert.Single(data.Events);
        Assert.Equal(125m, data.Loan.OutstandingAmount);
        Assert.Equal(0, data.Loan.RemainingMonths);
        var amortization = await data.Service.GetAmortizationAsync(data.Loan.Id);
        Assert.False(amortization!.IsFullyAmortized);
        Assert.Equal(125m, amortization.RemainingBalance);
        Assert.Contains("tenure", amortization.Warning!, StringComparison.OrdinalIgnoreCase);

        await data.Service.RecordPrepaymentAsync(data.Loan.Id,
            new(125m, new(2026, 8, 2), LoanPrepaymentStrategy.ReduceEmi));

        Assert.Equal(0m, data.Loan.OutstandingAmount);
        Assert.Equal(LoanClosureKind.PaidOff, data.Loan.ClosureKind);
        Assert.False(data.Loan.IsActive);
        Assert.Equal(2, data.Transactions.Count);
        Assert.Equal(200m, data.Transactions.Sum(transaction => transaction.Amount));
        Assert.Equal(125m, data.Events[1].PreviousOutstandingAmount);
        Assert.Equal(0, data.Events[1].PreviousRemainingMonths);
        Assert.Equal(0m, data.Events[1].InterestComponent);
        Assert.Equal(200m, scheduled.PreviousOutstandingAmount);
        Assert.Equal(125m, scheduled.NewOutstandingAmount);
    }

    [Fact]
    public async Task ResidualPartialPrepaymentCanRecalculateTenure()
    {
        var data = new LoanData();
        await data.Service.RecordPrepaymentAsync(data.Loan.Id,
            new(25m, new(2026, 8, 2), LoanPrepaymentStrategy.ReduceTenure));
        Assert.Equal(100m, data.Loan.OutstandingAmount);
        Assert.Equal(2, data.Loan.RemainingMonths);
        Assert.Null(data.Loan.ClosureDate);
        Assert.Equal(0, Assert.Single(data.Events).PreviousRemainingMonths);
        Assert.Equal(25m, Assert.Single(data.Transactions).Amount);
    }

    [Fact]
    public async Task ResidualRateChangeKeepingEmiCanRecalculateTenureWithoutPayment()
    {
        var data = new LoanData();
        await data.Service.ChangeRateAsync(data.Loan.Id,
            new(6m, new(2026, 8, 2), LoanRateChangeStrategy.KeepEmi, "Recorded lender rate change"));
        Assert.Equal(125m, data.Loan.OutstandingAmount);
        Assert.Equal(2, data.Loan.RemainingMonths);
        Assert.Equal(6m, data.Loan.AnnualInterestRate);
        Assert.Empty(data.Transactions);
        Assert.Equal(LoanEmiEventType.RateChanged, Assert.Single(data.Events).EventType);
    }

    [Theory]
    [InlineData("scheduled")]
    [InlineData("reduce-emi")]
    [InlineData("keep-tenure")]
    public async Task ResidualRejectsOperationsRequiringPositiveConfiguredTenure(string mode)
    {
        var data = new LoanData();
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => mode switch
        {
            "scheduled" => data.Service.RecordScheduledPaymentAsync(data.Loan.Id, data.Loan.StartDate),
            "reduce-emi" => data.Service.RecordPrepaymentAsync(data.Loan.Id,
                new(25m, new(2026, 8, 2), LoanPrepaymentStrategy.ReduceEmi)),
            _ => data.Service.ChangeRateAsync(data.Loan.Id,
                new(6m, new(2026, 8, 2), LoanRateChangeStrategy.KeepTenure, "Recorded lender rate change")),
        });
        Assert.Contains("tenure", failure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(125m, data.Loan.OutstandingAmount);
        Assert.Equal(0, data.Loan.RemainingMonths);
        Assert.Empty(data.Transactions);
        Assert.Empty(data.Events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExternalResidualSettlementAndReopenPreservePriorPrincipalAndPause(bool paused)
    {
        var data = new LoanData();
        data.Loan.IsActive = !paused;
        data.Loan.EmiAmount = 0m;
        await data.Service.CloseExternallyAsync(data.Loan.Id, new(new(2026, 8, 2), "Settled with lender"));
        var closure = Assert.Single(data.Events);
        Assert.Equal(125m, closure.PreviousOutstandingAmount);
        Assert.Equal(0, closure.PreviousRemainingMonths);
        Assert.Equal(0m, data.Loan.OutstandingAmount);
        Assert.Equal(LoanClosureKind.SettledExternally, data.Loan.ClosureKind);
        Assert.Empty(data.Transactions);

        await data.Service.ReopenExternalClosureAsync(data.Loan.Id);
        Assert.Equal(125m, data.Loan.OutstandingAmount);
        Assert.Equal(0, data.Loan.RemainingMonths);
        Assert.Equal(!paused, data.Loan.IsActive);
        Assert.Null(data.Loan.ClosureDate);
        Assert.Equal(LoanEmiEventType.Reopened, data.Events[1].EventType);
        Assert.Equal(0m, closure.NewOutstandingAmount);
        Assert.Empty(data.Transactions);
    }

    private sealed class LoanData
    {
        public LoanEmi Loan { get; }
        public List<LoanEmiServicingEvent> Events { get; } = [];
        public List<Transaction> Transactions { get; } = [];
        public LoanEmiServicingService Service { get; }

        public LoanData()
        {
            var userId = Guid.NewGuid();
            var account = new Account { Id = Guid.NewGuid(), UserId = userId, Name = "Main" };
            Loan = new LoanEmi
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                DebitAccountId = account.Id,
                Name = "Loan",
                PrincipalAmount = 200m,
                OutstandingAmount = 125m,
                EmiAmount = 75m,
                OriginalTenureMonths = 1,
                RemainingMonths = 0,
                StartDate = new(2026, 1, 5),
                DueDayOfMonth = 5
            };
            Service = new(new ServiceTestDoubles.User(userId),
                ServiceTestDoubles.Repository<ILoanEmiRepository, LoanEmi>([Loan]),
                ServiceTestDoubles.Proxy<ILoanEmiServicingEventRepository>((method, args) => method switch
                {
                    "GetByUserIdAsync" => Task.FromResult<IReadOnlyList<LoanEmiServicingEvent>>(Events),
                    "ExistsScheduledPaymentAsync" => Task.FromResult(Events.Any(item => item.EventType == LoanEmiEventType.ScheduledPayment && item.EffectiveDate == (DateOnly)args[1]!)),
                    "AddAsync" => AddEvent((LoanEmiServicingEvent)args[0]!),
                    _ => throw new NotSupportedException(method),
                }),
                ServiceTestDoubles.Repository<IRecurringOccurrenceSkipRepository, RecurringOccurrenceSkip>([]),
                ServiceTestDoubles.Proxy<ITransactionRepository>((method, args) => method == "AddAsync"
                    ? AddTransaction((Transaction)args[0]!) : throw new NotSupportedException(method)),
                ServiceTestDoubles.Proxy<IAccountRepository>((method, _) => method == "GetByIdAsync"
                    ? Task.FromResult<Account?>(account) : throw new NotSupportedException(method)),
                ServiceTestDoubles.Proxy<IFinancialAlertRepository>((method, _) => method switch
                {
                    "GetByRelatedEntityAsync" => Task.FromResult<FinancialAlert?>(null),
                    "AddAsync" or "UpdateAsync" or "DismissByRelatedEntityAsync" => Task.CompletedTask,
                    _ => throw new NotSupportedException(method),
                }), new ServiceTestDoubles.UnitOfWork(), new ServiceTestDoubles.Clock());
        }

        private Task AddEvent(LoanEmiServicingEvent item) { Events.Add(item); return Task.CompletedTask; }
        private Task AddTransaction(Transaction item) { Transactions.Add(item); return Task.CompletedTask; }
    }
}
