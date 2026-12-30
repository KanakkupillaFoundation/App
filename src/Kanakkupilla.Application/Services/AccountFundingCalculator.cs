using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Application.Services;

/// <summary>Forecasts full scheduled cash movements in a calendar month, independently of recorded payments.</summary>
public static class AccountFundingCalculator
{
    public const string MethodVersion = "calendar-account-funding-v1";

    public static IReadOnlyList<AccountFundingRowDto> Calculate(
        IReadOnlyList<Account> accounts,
        IReadOnlyList<IncomeSource> incomes,
        IReadOnlyList<LoanEmi> emis,
        IReadOnlyList<Subscription> subscriptions,
        IReadOnlyList<RecurringExpense> expenses,
        IReadOnlyList<RecurringInvestment> investments,
        IReadOnlyList<RecurringSaving> savings,
        DateOnly selectedMonth,
        IReadOnlyDictionary<Currency, decimal> rates,
        IReadOnlyList<RecurringOccurrenceSkip>? skippedOccurrences = null)
    {
        var first = new DateOnly(selectedMonth.Year, selectedMonth.Month, 1);
        var last = new DateOnly(first.Year, first.Month, DateTime.DaysInMonth(first.Year, first.Month));
        var rows = new List<AccountFundingRowDto>();
        foreach (var account in accounts.Where(account => !account.IsArchived)
                     .OrderBy(account => account.SortOrder).ThenBy(account => account.Name).ThenBy(account => account.Id))
        {
            var inflow = 0m;
            var outflow = 0m;
            var missing = new HashSet<Currency>();
            void Add(decimal amount, Currency currency, int count, bool incoming)
            {
                if (count == 0)
                    return;
                if (!PhaseOneFinanceCalculator.TryConvertToInr(amount * count, currency, rates, out var converted))
                {
                    missing.Add(currency);
                    return;
                }
                if (incoming) inflow += converted;
                else outflow += converted;
            }

            int Count(DateOnly anchor, Frequency frequency, int? interval, int? day, DateOnly? end,
                Func<RecurringOccurrenceSkip, bool>? belongsToSchedule = null)
            {
                var count = 0;
                var skipped = belongsToSchedule is null ? new HashSet<DateOnly>() : (skippedOccurrences ?? [])
                    .Where(belongsToSchedule).Select(skip => skip.OccurrenceDate).ToHashSet();
                var occurrence = RecurrenceCalculator.GetNextOccurrence(anchor, first, frequency, interval, day, end);
                while (occurrence is { } date && date <= last)
                {
                    if (!skipped.Contains(date))
                        count++;
                    if (date == last || frequency == Frequency.OneTime)
                        break;
                    occurrence = RecurrenceCalculator.GetNextOccurrence(anchor, date.AddDays(1), frequency, interval, day, end);
                }
                return count;
            }

            foreach (var income in incomes.Where(item => item.IsActive && item.CreditAccountId == account.Id))
                Add(income.Amount, income.Currency,
                    Count(income.StartDate ?? DateOnly.FromDateTime(income.CreatedAtUtc), income.Frequency,
                        PhaseOneFinanceCalculator.EffectiveEveryNMonths(income.EveryNMonths, income.Frequency),
                        income.ExpectedDayOfMonth, income.EndDate), true);
            foreach (var emi in emis.Where(item => item.IsActive && !item.IsArchived && item.ClosureDate is null &&
                item.OutstandingAmount > 0m && item.RemainingMonths > 0 && item.DebitAccountId == account.Id))
                Add(emi.EmiAmount, emi.Currency, Count(emi.StartDate, Frequency.Monthly, 1, emi.DueDayOfMonth,
                    emi.EndDate, skip => skip.LoanEmiId == emi.Id), false);
            foreach (var subscription in subscriptions.Where(item => item.IsActive && !item.IsArchived && item.DebitAccountId == account.Id))
                Add(subscription.Amount, subscription.Currency,
                    Count(subscription.NextBillingDate, subscription.BillingFrequency,
                        PhaseOneFinanceCalculator.EffectiveEveryNMonths(subscription.EveryNMonths, subscription.BillingFrequency),
                        subscription.NextBillingDate.Day,
                        SubscriptionLifecycleCalculator.GetLastBillableDate(subscription.EndDate, subscription.CancellationEffectiveDate),
                        skip => skip.SubscriptionId == subscription.Id), false);
            foreach (var expense in expenses.Where(item => item.IsActive && !item.IsArchived && item.AccountId == account.Id))
                Add(expense.Amount, expense.Currency,
                    Count(expense.StartDate, expense.Frequency,
                        PhaseOneFinanceCalculator.EffectiveEveryNMonths(expense.EveryNMonths, expense.Frequency),
                        expense.DueDayOfMonth, expense.EndDate, skip => skip.RecurringExpenseId == expense.Id), false);
            foreach (var investment in investments.Where(item => item.IsActive && !item.IsArchived && item.DebitAccountId == account.Id))
                Add(investment.Amount, investment.Currency,
                    Count(investment.StartDate ?? DateOnly.FromDateTime(investment.CreatedAtUtc), Frequency.Monthly,
                        investment.EveryNMonths, null, investment.EndDate, skip => skip.RecurringInvestmentId == investment.Id), false);
            foreach (var saving in savings.Where(item => item.IsActive && !item.IsArchived && item.SourceAccountId.HasValue && item.BankAccountId.HasValue))
            {
                if (saving.SourceAccountId != account.Id && saving.BankAccountId != account.Id)
                    continue;
                var count = Count(saving.StartDate ?? DateOnly.FromDateTime(saving.CreatedAtUtc), Frequency.Monthly,
                    saving.EveryNMonths, null, saving.EndDate, skip => skip.RecurringSavingId == saving.Id);
                if (saving.SourceAccountId == account.Id) Add(saving.Amount, saving.Currency, count, false);
                if (saving.BankAccountId == account.Id) Add(saving.Amount, saving.Currency, count, true);
            }

            rows.Add(new AccountFundingRowDto(account.Id, account.Name, inflow, outflow, inflow - outflow,
                Math.Max(0m, outflow - inflow), missing.Count == 0, missing.OrderBy(currency => currency).ToArray(), MethodVersion));
        }
        return rows;
    }
}
