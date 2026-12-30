using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Application.Services;

/// <summary>
/// Legacy recurring-rule maintenance and batch materialization service.
/// It is intentionally absent from the production composition root; the user-facing workflow
/// uses <see cref="ICashFlowAutomationService"/> and explicit confirmation.
/// </summary>
public sealed class RecurringTransactionService : IRecurringTransactionService
{
    private const int MaximumCategoryLength = 50;
    private const int MaximumNoteLength = 500;

    private readonly IRecurringTransactionRepository _recurringRepo;
    private readonly ITransactionRepository _transactionRepo;
    private readonly IAccountRepository _accountRepo;
    private readonly ICurrentUserProvider _currentUser;
    private readonly IUnitOfWork _unitOfWork;

    public RecurringTransactionService(
        IRecurringTransactionRepository recurringRepo,
        ITransactionRepository transactionRepo,
        IAccountRepository accountRepo,
        ICurrentUserProvider currentUser,
        IUnitOfWork unitOfWork)
    {
        _recurringRepo = recurringRepo;
        _transactionRepo = transactionRepo;
        _accountRepo = accountRepo;
        _currentUser = currentUser;
        _unitOfWork = unitOfWork;
    }

    public async Task<int> GeneratePendingTransactionsAsync(
        DateOnly upToDate, CancellationToken ct = default)
    {
        var dueRules = await _recurringRepo.GetDueRulesAsync(upToDate, ct);
        var totalGenerated = 0;

        foreach (var rule in dueRules)
        {
            await ValidateOwnedActiveAccountAsync(rule.AccountId, ct);
            var generatedForRule = 0;
            await _unitOfWork.ExecuteAsync(async transactionCt =>
            {
                var nextDate = GetNextOccurrence(rule);

                while (nextDate <= upToDate &&
                       (!rule.EndDate.HasValue || nextDate <= rule.EndDate.Value))
                {
                    var exists = await _transactionRepo.ExistsForRecurringOccurrenceAsync(
                        rule.Id,
                        nextDate,
                        transactionCt);
                    if (!exists)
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

                        foreach (var entry in LedgerEntryFactory.Create(tx))
                            tx.LedgerEntries.Add(entry);

                        await _transactionRepo.AddAsync(tx, transactionCt);
                        generatedForRule++;
                    }

                    rule.LastGeneratedDate = nextDate;
                    nextDate = RecurrenceCalculator.GetNextDate(
                        nextDate,
                        rule.Frequency,
                        rule.DayOfMonth);
                }

                if (rule.EndDate.HasValue && nextDate > rule.EndDate.Value)
                    rule.IsActive = false;

                await _recurringRepo.UpdateAsync(rule, transactionCt);
            }, ct);
            totalGenerated += generatedForRule;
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
        if (type is TransactionType.Transfer or TransactionType.Investment)
            throw new ArgumentException(
                "Recurring transfers and investments require their explicit confirmation workflows.",
                nameof(type));
        if (!Enum.IsDefined(type))
            throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown transaction type.");
        var normalizedCategory = ValidateText(category, MaximumCategoryLength, nameof(category));
        var normalizedNote = ValidateOptionalText(note, MaximumNoteLength, nameof(note));
        if (endDate.HasValue && endDate.Value < startDate)
            throw new ArgumentException("End date cannot precede start date.", nameof(endDate));
        var account = await ValidateOwnedActiveAccountAsync(accountId, ct);

        var rule = new RecurringTransaction
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            Amount = amount,
            Currency = account.Currency,
            TransactionType = type,
            Category = normalizedCategory,
            Frequency = frequency,
            StartDate = startDate,
            Note = normalizedNote,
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
        await ValidateOwnedActiveAccountAsync(rule.AccountId, ct);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        var normalizedCategory = ValidateText(category, MaximumCategoryLength, nameof(category));
        var normalizedNote = ValidateOptionalText(note, MaximumNoteLength, nameof(note));
        if (endDate.HasValue && endDate.Value < rule.StartDate)
            throw new ArgumentException("End date cannot precede start date.", nameof(endDate));

        rule.Amount = amount;
        rule.Category = normalizedCategory;
        rule.Frequency = frequency;
        rule.Note = normalizedNote;
        rule.DayOfMonth = dayOfMonth.HasValue ? Math.Clamp(dayOfMonth.Value, 1, 28) : null;
        rule.EndDate = endDate;

        await _recurringRepo.UpdateAsync(rule, ct);
    }

    public async Task DeactivateRuleAsync(Guid id, CancellationToken ct = default)
    {
        var rule = await _recurringRepo.GetByIdAsync(id, ct)
            ?? throw new KeyNotFoundException($"Recurring rule {id} not found.");
        await ValidateOwnedActiveAccountAsync(rule.AccountId, ct);

        rule.IsActive = false;
        await _recurringRepo.UpdateAsync(rule, ct);
    }

    public async Task DeleteRuleAsync(Guid id, CancellationToken ct = default)
    {
        var rule = await _recurringRepo.GetByIdAsync(id, ct);
        if (rule is null)
            return;
        await ValidateOwnedActiveAccountAsync(rule.AccountId, ct);
        await _recurringRepo.DeleteAsync(id, ct);
    }

    private async Task<Account> ValidateOwnedActiveAccountAsync(
        Guid accountId,
        CancellationToken ct)
    {
        if (accountId == Guid.Empty)
            throw new ArgumentException("An account is required.", nameof(accountId));

        var userId = await _currentUser.GetUserIdAsync(ct)
            ?? throw new InvalidOperationException("No user profile found. Complete onboarding first.");
        var account = await _accountRepo.GetByIdAsync(accountId, ct)
            ?? throw new KeyNotFoundException($"Account {accountId} not found.");
        if (account.UserId != userId)
            throw new UnauthorizedAccessException(
                "The recurring transaction account does not belong to the current profile.");
        if (account.IsArchived)
            throw new InvalidOperationException("The recurring transaction account is archived.");

        return account;
    }

    private static string ValidateText(string value, int maximumLength, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);
        var normalized = value.Trim();
        if (normalized.Length > maximumLength)
            throw new ArgumentException(
                $"Value cannot exceed {maximumLength} characters.",
                parameterName);
        return normalized;
    }

    private static string? ValidateOptionalText(
        string? value,
        int maximumLength,
        string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var normalized = value.Trim();
        if (normalized.Length > maximumLength)
            throw new ArgumentException(
                $"Value cannot exceed {maximumLength} characters.",
                parameterName);
        return normalized;
    }

    private static DateOnly GetNextOccurrence(RecurringTransaction rule)
    {
        if (rule.LastGeneratedDate is null)
            return rule.StartDate;

        return RecurrenceCalculator.GetNextDate(rule.LastGeneratedDate.Value, rule.Frequency, rule.DayOfMonth);
    }
}
