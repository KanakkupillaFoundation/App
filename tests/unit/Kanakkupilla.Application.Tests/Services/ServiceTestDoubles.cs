using System.Reflection;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;

namespace Kanakkupilla.Application.Tests.Services;

public class ServiceTestProxy : DispatchProxy
{
    public Func<string, object?[], object?> Handler { get; set; } = null!;
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        => Handler(targetMethod!.Name, args ?? []);
}

internal static class ServiceTestDoubles
{
    public static T Proxy<T>(Func<string, object?[], object?> handler) where T : class
    {
        var result = DispatchProxy.Create<T, ServiceTestProxy>();
        ((ServiceTestProxy)(object)result).Handler = handler;
        return result;
    }

    public static T Repository<T, TEntity>(IReadOnlyList<TEntity> records) where T : class
        => Proxy<T>((method, _) => method switch
        {
            "GetByUserIdAsync" => Task.FromResult(records),
            "AddAsync" or "UpdateAsync" => Task.CompletedTask,
            _ => throw new NotSupportedException(method),
        });

    public sealed class User(Guid id, Currency currency = Currency.INR) : ICurrentUserProvider
    {
        public Task<CurrentUserSnapshot> GetSnapshotAsync(CancellationToken ct = default)
            => Task.FromResult(new CurrentUserSnapshot(id, currency, true));
        public Task<Guid?> GetUserIdAsync(CancellationToken ct = default) => Task.FromResult<Guid?>(id);
        public Task<Currency> GetPreferredCurrencyAsync(CancellationToken ct = default) => Task.FromResult(currency);
    }

    public sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 8, 2, 9, 0, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    public sealed class UnitOfWork : IUnitOfWork
    {
        public Task ExecuteAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default)
            => operation(ct);
    }

    public sealed class FinancialData
    {
        public Guid UserId { get; } = Guid.NewGuid();
        public List<Account> Accounts { get; } = [];
        public List<IncomeSource> Income { get; } = [];
        public List<LoanEmi> Loans { get; } = [];
        public List<Subscription> Subscriptions { get; } = [];
        public List<RecurringExpense> Expenses { get; } = [];
        public List<RecurringInvestment> Investments { get; } = [];
        public List<RecurringSaving> Savings { get; } = [];
        public List<ExchangeRate> Rates { get; } = [];
        public List<Asset> Assets { get; } = [];
        public List<HouseholdMember> Members { get; } = [];
        public List<Liability> Liabilities { get; } = [];
        public List<SubscriptionPriceChange> PriceHistory { get; } = [];
        public List<RecurringOccurrenceSkip> OccurrenceSkips { get; } = [];
        public int DismissedAlertCount { get; private set; }
        public Dictionary<Guid, decimal> Balances { get; } = [];

        public IAccountRepository AccountRepository => Proxy<IAccountRepository>((method, args) => method switch
        {
            "GetActiveByUserIdAsync" or "GetByUserIdAsync" => Task.FromResult<IReadOnlyList<Account>>(Accounts),
            "GetByIdAsync" => Task.FromResult(Accounts.FirstOrDefault(account => account.Id == (Guid)args[0]!)),
            "GetCurrentBalancesAsync" => Task.FromResult<IReadOnlyDictionary<Guid, decimal>>(Balances),
            _ => throw new NotSupportedException(method),
        });

        public IBalanceSheetRepository BalanceSheetRepository => Proxy<IBalanceSheetRepository>((method, args) => method switch
        {
            "GetAssetsByUserIdAsync" => Task.FromResult<IReadOnlyList<Asset>>(Assets),
            "GetLiabilitiesByUserIdAsync" => Task.FromResult<IReadOnlyList<Liability>>(Liabilities),
            "GetLiabilityByIdAsync" => Task.FromResult(Liabilities.FirstOrDefault(item => item.Id == (Guid)args[1]!)),
            "UpdateLiabilityAsync" => Task.CompletedTask,
            "GetAssetByIdAsync" => Task.FromResult(Assets.FirstOrDefault(asset => asset.Id == (Guid)args[1]!)),
            "AddAssetAsync" => AddAsset((Asset)args[0]!, (IReadOnlyCollection<AssetOwnership>)args[1]!),
            "UpdateAssetAsync" => Task.CompletedTask,
            _ => throw new NotSupportedException(method),
        });

        public IFinancialAlertRepository AlertRepository => Proxy<IFinancialAlertRepository>((method, _) => method switch
        {
            "GetActiveByUserIdAsync" => Task.FromResult<IReadOnlyList<FinancialAlert>>([]),
            "GetByRelatedEntityAsync" => Task.FromResult<FinancialAlert?>(null),
            "AddAsync" or "UpdateAsync" or "UpsertAsync" => Task.CompletedTask,
            "DismissByRelatedEntityAsync" => DismissAlert(),
            _ => throw new NotSupportedException(method),
        });

        public BalanceSheetService CreateBalanceSheet() => new(new User(UserId), BalanceSheetRepository,
            AccountRepository, Repository<ILoanEmiRepository, LoanEmi>(Loans),
            Repository<IExchangeRateRepository, ExchangeRate>(Rates),
            Repository<IHouseholdMemberRepository, HouseholdMember>(Members), new Clock());

        public PhaseOneDashboardService CreateDashboard(IBalanceSheetService? balanceSheet = null)
            => new(new User(UserId), AccountRepository, Repository<IIncomeSourceRepository, IncomeSource>(Income),
                Repository<ILoanEmiRepository, LoanEmi>(Loans), Repository<ISubscriptionRepository, Subscription>(Subscriptions),
                Repository<IRecurringExpenseRepository, RecurringExpense>(Expenses),
                Repository<IRecurringInvestmentRepository, RecurringInvestment>(Investments),
                Repository<IRecurringSavingRepository, RecurringSaving>(Savings),
                Repository<IExchangeRateRepository, ExchangeRate>(Rates), AlertRepository,
                Repository<IGoalRepository, Goal>([]), balanceSheet ?? CreateBalanceSheet(), new Clock());

        public PhaseOnePlanService CreatePlan(bool hasRenewals = false)
            => new(CreateDashboard(), new User(UserId), Repository<ILoanEmiRepository, LoanEmi>(Loans),
                Repository<ISubscriptionRepository, Subscription>(Subscriptions),
                Repository<IRecurringExpenseRepository, RecurringExpense>(Expenses),
                Repository<IIncomeSourceRepository, IncomeSource>(Income),
                Repository<IRecurringInvestmentRepository, RecurringInvestment>(Investments),
                Repository<IRecurringSavingRepository, RecurringSaving>(Savings),
                Repository<IExchangeRateRepository, ExchangeRate>(Rates), AlertRepository,
                Proxy<IGoalService>((method, _) => throw new NotSupportedException(method)),
                Repository<IGoalRepository, Goal>([]), AccountRepository, new Clock(),
                Proxy<ISubscriptionHistoryRepository>((method, args) => method switch
                {
                    "GetPriceHistoryByUserIdAsync" => Task.FromResult<IReadOnlyList<SubscriptionPriceChange>>(PriceHistory),
                    "GetLifecycleEventsByUserIdAsync" => Task.FromResult<IReadOnlyList<SubscriptionLifecycleEvent>>([]),
                    "AddPriceChangeAsync" => AddPrice((SubscriptionPriceChange)args[0]!),
                    "AddLifecycleEventAsync" => Task.CompletedTask,
                    _ => throw new NotSupportedException(method),
                }), new UnitOfWork(), occurrenceSkips: Proxy<IRecurringOccurrenceSkipRepository>((method, args) => method switch
                {
                    "GetByUserIdAsync" => Task.FromResult<IReadOnlyList<RecurringOccurrenceSkip>>(OccurrenceSkips),
                    "AnyForScheduleAsync" => Task.FromResult(OccurrenceSkips.Count > 0),
                    "AddAsync" => AddSkip((RecurringOccurrenceSkip)args[0]!),
                    _ => throw new NotSupportedException(method),
                }), subscriptionRenewals: Proxy<ISubscriptionRenewalRepository>((method, _) => method switch
                {
                    "AnyForSubscriptionAsync" => Task.FromResult(hasRenewals),
                    "GetByUserIdAsync" => Task.FromResult<IReadOnlyList<SubscriptionRenewal>>([]),
                    _ => throw new NotSupportedException(method),
                }));

        private Task AddPrice(SubscriptionPriceChange price)
        {
            PriceHistory.Add(price);
            return Task.CompletedTask;
        }

        private Task AddSkip(RecurringOccurrenceSkip skip)
        {
            OccurrenceSkips.Add(skip);
            return Task.CompletedTask;
        }

        private Task AddAsset(Asset asset, IReadOnlyCollection<AssetOwnership> ownerships)
        {
            foreach (var ownership in ownerships)
                asset.Ownerships.Add(ownership);
            Assets.Add(asset);
            return Task.CompletedTask;
        }

        private Task DismissAlert()
        {
            DismissedAlertCount++;
            return Task.CompletedTask;
        }
    }
}
