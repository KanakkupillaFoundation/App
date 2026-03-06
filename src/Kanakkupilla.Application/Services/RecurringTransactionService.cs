using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Application.Services;

/// <summary>
/// Application service for managing recurring transaction rules and generating transactions.
/// On each call to <see cref="GeneratePendingTransactionsAsync"/>, it walks forward from
/// the last generated date (or start date) and creates Transaction records for each occurrence.
/// </summary>
public sealed class RecurringTransactionService : IRecurringTransactionService
{
    private readonly IRecurringTransactionRepository _recurringRepo;
    private readonly ITransactionRepository _transactionRepo;

    public RecurringTransactionService(
        IRecurringTransactionRepository recurringRepo,
        ITransactionRepository transactionRepo)
    {
        _recurringRepo = recurringRepo;
        _transactionRepo = transactionRepo;
    }

    public async Task<int> GeneratePendingTransactionsAsync(
        DateOnly upToDate, CancellationToken ct = default)
    {
        var dueRules = await _recurringRepo.GetDueRulesAsync(upToDate, ct);
        var totalGenerated = 0;

        foreach (var rule in dueRules)
        {
            var nextDate = GetNextOccurrence(rule);

            while (nextDate <= upToDate && (!rule.EndDate.HasValue || nextDate <= rule.EndDate.Value))
            {
                var tx = new Transaction
                {
                    Id = Guid.NewGuid(),
                    AccountId = rule.AccountId,
                    Amount = rule.Amount,
                    Currency = rule.Currency,
                    TransactionType = rule.TransactionType,
                    Category = rule.Category,
                    Note = rule.Note,
                    TransactionDate = nextDate,
                    RecurringTransactionId = rule.Id,
                };

                await _transactionRepo.AddAsync(tx, ct);
                rule.LastGeneratedDate = nextDate;
                totalGenerated++;

                nextDate = RecurrenceCalculator.GetNextDate(nextDate, rule.Frequency, rule.DayOfMonth);
            }

            await _recurringRepo.UpdateAsync(rule, ct);
        }

        return totalGenerated;
    }

    public async Task<Guid> AddRuleAsync(
        Guid accountId, decimal amount, TransactionType type,
        string category, Frequency frequency,
        DateOnly startDate,
        string? note = null,
        int? dayOfMonth = null,
        DateOnly? endDate = null,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        ArgumentException.ThrowIfNullOrWhiteSpace(category);

        var rule = new RecurringTransaction
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            Amount = amount,
            TransactionType = type,
            Category = category,
            Frequency = frequency,
            StartDate = startDate,
            Note = note,
            DayOfMonth = dayOfMonth.HasValue ? Math.Clamp(dayOfMonth.Value, 1, 28) : null,
            EndDate = endDate,
        };

        await _recurringRepo.AddAsync(rule, ct);
        return rule.Id;
    }

    public async Task UpdateRuleAsync(
        Guid id, decimal amount, string category,
        Frequency frequency, string? note = null,
        int? dayOfMonth = null,
        DateOnly? endDate = null,
        CancellationToken ct = default)
    {
        var rule = await _recurringRepo.GetByIdAsync(id, ct)
            ?? throw new KeyNotFoundException($"Recurring rule {id} not found.");

        rule.Amount = amount;
        rule.Category = category;
        rule.Frequency = frequency;
        rule.Note = note;
        rule.DayOfMonth = dayOfMonth.HasValue ? Math.Clamp(dayOfMonth.Value, 1, 28) : null;
        rule.EndDate = endDate;

        await _recurringRepo.UpdateAsync(rule, ct);
    }

    public async Task DeactivateRuleAsync(Guid id, CancellationToken ct = default)
    {
        var rule = await _recurringRepo.GetByIdAsync(id, ct)
            ?? throw new KeyNotFoundException($"Recurring rule {id} not found.");

        rule.IsActive = false;
        await _recurringRepo.UpdateAsync(rule, ct);
    }

    public async Task DeleteRuleAsync(Guid id, CancellationToken ct = default)
    {
        await _recurringRepo.DeleteAsync(id, ct);
    }

    private static DateOnly GetNextOccurrence(RecurringTransaction rule)
    {
        if (rule.LastGeneratedDate is null)
            return rule.StartDate;

        return RecurrenceCalculator.GetNextDate(rule.LastGeneratedDate.Value, rule.Frequency, rule.DayOfMonth);
    }
}
