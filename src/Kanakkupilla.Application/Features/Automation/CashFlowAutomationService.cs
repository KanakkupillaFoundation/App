using System.Globalization;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Application.Services;

public sealed class CashFlowAutomationService : ICashFlowAutomationService
{
    private const string AuditEntityType = "CashFlowAutomation";
    private const string ConfirmedAction = "CashFlowSuggestionConfirmed";
    private const string UndoneAction = "CashFlowSuggestionUndone";
    private const int MaximumCategoryLength = 50;
    private const int MaximumNoteLength = 500;
    private const int MaximumOccurrenceScan = 6000;

    private readonly IRecurringTransactionRepository _rules;
    private readonly ITransactionRepository _transactions;
    private readonly IAccountRepository _accounts;
    private readonly IAuditLogRepository _audit;
    private readonly ICurrentUserProvider _currentUser;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public CashFlowAutomationService(
        IRecurringTransactionRepository rules,
        ITransactionRepository transactions,
        IAccountRepository accounts,
        IAuditLogRepository audit,
        ICurrentUserProvider currentUser,
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider)
    {
        _rules = rules;
        _transactions = transactions;
        _accounts = accounts;
        _audit = audit;
        _currentUser = currentUser;
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    public async Task<CashFlowAutomationSummaryDto> GetSummaryAsync(
        DateOnly throughDate,
        CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var accounts = (await _accounts.GetByUserIdAsync(userId, ct))
            .ToDictionary(account => account.Id);
        var rules = await _rules.GetByUserIdAsync(userId, ct);
        var ruleDtos = new List<CashFlowRuleDto>(rules.Count);
        var suggestions = new List<CashFlowSuggestionDto>();

        foreach (var rule in rules)
        {
            if (!accounts.TryGetValue(rule.AccountId, out var account))
                continue;

            var nextOccurrence = await FindNextOutstandingOccurrenceAsync(rule, ct);
            ruleDtos.Add(MapRule(rule, account, nextOccurrence));
            if (rule.IsActive
                && !account.IsArchived
                && nextOccurrence.HasValue
                && nextOccurrence.Value <= throughDate)
            {
                suggestions.Add(MapSuggestion(rule, account, nextOccurrence.Value));
            }
        }

        var now = _timeProvider.GetLocalNow();
        var monthStartUtc = ResolveLocalMonthStartUtc(now, _timeProvider.LocalTimeZone);
        var recentHistory = await _audit.GetRecentByUserAndEntityTypeAsync(
            userId,
            AuditEntityType,
            50,
            ct);
        var handledTransactions = await _transactions.GetRecurringByUserCreatedSinceAsync(
            userId,
            monthStartUtc,
            ct);
        var latestTransactions = await GetLatestTransactionsByRuleAsync(rules, ct);
        var relevantTransactionIds = handledTransactions
            .Select(transaction => transaction.Id)
            .Concat(latestTransactions.Values.Select(transaction => transaction.Id))
            .Distinct()
            .ToArray();
        var relevantHistory = await _audit.GetByUserAndEntityTypeAndEntityIdsAsync(
            userId,
            AuditEntityType,
            relevantTransactionIds,
            ct);
        var confirmedTransactionIds = relevantHistory
            .Where(entry => entry.Action == ConfirmedAction && entry.EntityId.HasValue)
            .Select(entry => entry.EntityId!.Value)
            .ToHashSet();
        var handledEventCount = handledTransactions.Count(transaction =>
            confirmedTransactionIds.Contains(transaction.Id));
        var time = TimeReclaimedCalculator.Calculate(handledEventCount);
        var undoableTransactionIds = GetUndoableTransactionIds(
            latestTransactions,
            relevantHistory);
        var visibleHistory = recentHistory
            .Concat(relevantHistory.Where(entry =>
                entry.Action == ConfirmedAction
                && entry.EntityId.HasValue
                && undoableTransactionIds.Contains(entry.EntityId.Value)))
            .DistinctBy(entry => entry.Id)
            .OrderByDescending(entry => entry.CreatedAtUtc)
            .ThenByDescending(entry => entry.Id)
            .ToList();

        return new CashFlowAutomationSummaryDto(
            ruleDtos,
            suggestions.OrderBy(item => item.OccurrenceDate).ThenBy(item => item.RuleId).ToList(),
            visibleHistory.Select(entry => MapAudit(entry, undoableTransactionIds)).ToList(),
            new TimeReclaimedDto(
                time.HandledEventCount,
                time.EstimatedMinutes,
                time.EstimatedHours,
                time.Formula,
                "Confirming a due suggestion adds one handled event; undoing it removes that event."));
    }

    public async Task<Guid> CreateRuleAsync(
        CashFlowRuleSetupDto setup,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(setup.Amount);
        if (setup.TransactionType is not (TransactionType.Income or TransactionType.Expense))
            throw new ArgumentException("A cash-flow rule must record income or expense.", nameof(setup));
        if (!IsSupportedFrequency(setup.Frequency))
            throw new ArgumentException("A supported recurrence frequency is required.", nameof(setup));
        if (setup.DayOfMonth is < 1 or > 28)
            throw new ArgumentException("Day of month must be between 1 and 28.", nameof(setup));
        if (setup.Frequency == Frequency.Weekly && setup.DayOfMonth.HasValue)
            throw new ArgumentException("Weekly rules do not use a day of month.", nameof(setup));
        if (setup.Frequency != Frequency.Weekly && !setup.DayOfMonth.HasValue)
            throw new ArgumentException("A day of month is required for month-based rules.", nameof(setup));
        if (setup.EndDate.HasValue && setup.EndDate.Value < setup.StartDate)
            throw new ArgumentException("End date cannot precede start date.", nameof(setup));

        var userId = await GetRequiredUserIdAsync(ct);
        var account = await GetRequiredOwnedActiveAccountAsync(setup.AccountId, userId, ct);
        var rule = new RecurringTransaction
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            Amount = setup.Amount,
            Currency = account.Currency,
            TransactionType = setup.TransactionType,
            Category = ValidateText(setup.Category, MaximumCategoryLength, nameof(setup.Category)),
            Note = ValidateOptionalText(setup.Note, MaximumNoteLength, nameof(setup.Note)),
            Frequency = setup.Frequency,
            StartDate = setup.StartDate,
            EndDate = setup.EndDate,
            DayOfMonth = setup.DayOfMonth,
            IsActive = true,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        };

        await _unitOfWork.ExecuteAsync(async transactionCt =>
        {
            await _rules.AddAsync(rule, transactionCt);
            await AddAuditAsync(
                userId,
                "CashFlowRuleCreated",
                rule.Id,
                $"Created a confirmation-only {rule.TransactionType.ToString().ToLowerInvariant()} rule for {account.Name}.",
                transactionCt);
        }, ct);

        return rule.Id;
    }

    public async Task SetRuleEnabledAsync(
        Guid ruleId,
        bool isEnabled,
        CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var rule = await GetRequiredOwnedRuleAsync(ruleId, userId, ct);
        if (rule.IsActive == isEnabled)
            return;
        if (isEnabled)
        {
            await GetRequiredOwnedActiveAccountAsync(rule.AccountId, userId, ct);
            var nextOccurrence = await FindNextOutstandingOccurrenceAsync(rule, ct);
            if (!nextOccurrence.HasValue)
                throw new InvalidOperationException("This rule has no remaining occurrence to enable.");
        }

        rule.IsActive = isEnabled;
        await _unitOfWork.ExecuteAsync(async transactionCt =>
        {
            await _rules.UpdateAsync(rule, transactionCt);
            await AddAuditAsync(
                userId,
                isEnabled ? "CashFlowRuleEnabled" : "CashFlowRulePaused",
                rule.Id,
                isEnabled ? "Enabled a local cash-flow rule." : "Paused a local cash-flow rule.",
                transactionCt);
        }, ct);
    }

    public async Task<Guid> ConfirmSuggestionAsync(
        Guid ruleId,
        DateOnly occurrenceDate,
        CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var rule = await GetRequiredOwnedRuleAsync(ruleId, userId, ct);
        if (!rule.IsActive)
            throw new InvalidOperationException("The cash-flow rule is paused.");
        var account = await GetRequiredOwnedActiveAccountAsync(rule.AccountId, userId, ct);
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        if (occurrenceDate > today)
            throw new InvalidOperationException("A future cash-flow suggestion cannot be confirmed.");

        var expected = await FindNextOutstandingOccurrenceAsync(rule, ct);
        if (!expected.HasValue || expected.Value != occurrenceDate)
            throw new InvalidOperationException("The suggestion is stale. Refresh before confirming it.");

        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = rule.AccountId,
            Amount = rule.Amount,
            Currency = rule.Currency,
            TransactionType = rule.TransactionType,
            Category = rule.Category,
            Note = rule.Note,
            TransactionDate = occurrenceDate,
            RecurringTransactionId = rule.Id,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        };
        foreach (var entry in LedgerEntryFactory.Create(transaction))
            transaction.LedgerEntries.Add(entry);

        await _unitOfWork.ExecuteAsync(async transactionCt =>
        {
            if (await _transactions.ExistsForRecurringOccurrenceAsync(
                    rule.Id,
                    occurrenceDate,
                    transactionCt))
            {
                throw new InvalidOperationException("This cash-flow occurrence was already recorded.");
            }

            await _transactions.AddAsync(transaction, transactionCt);
            rule.LastGeneratedDate = occurrenceDate;
            var followingDate = RecurrenceCalculator.GetNextDate(
                occurrenceDate,
                rule.Frequency,
                rule.DayOfMonth);
            if (rule.EndDate.HasValue && followingDate > rule.EndDate.Value)
                rule.IsActive = false;
            await _rules.UpdateAsync(rule, transactionCt);
            await AddAuditAsync(
                userId,
                ConfirmedAction,
                transaction.Id,
                $"Recorded {DescribeAmount(rule.Amount, rule.Currency)} {rule.TransactionType.ToString().ToLowerInvariant()} "
                + $"for {occurrenceDate:yyyy-MM-dd} in {account.Name} after confirmation.",
                transactionCt);
        }, ct);

        return transaction.Id;
    }

    public async Task UndoConfirmedOccurrenceAsync(
        Guid transactionId,
        CancellationToken ct = default)
    {
        var userId = await GetRequiredUserIdAsync(ct);
        var transaction = await _transactions.GetForUpdateAsync(transactionId, ct)
            ?? throw new KeyNotFoundException($"Transaction {transactionId} not found.");
        if (!transaction.RecurringTransactionId.HasValue)
            throw new InvalidOperationException("Only a confirmed cash-flow suggestion can be undone here.");
        await GetRequiredOwnedActiveOrArchivedAccountAsync(transaction.AccountId, userId, ct);
        var rule = await GetRequiredOwnedRuleAsync(transaction.RecurringTransactionId.Value, userId, ct);
        var transactionHistory = await _audit.GetByUserAndEntityTypeAndEntityIdsAsync(
            userId,
            AuditEntityType,
            [transaction.Id],
            ct);
        if (!transactionHistory.Any(entry => entry.Action == ConfirmedAction)
            || transactionHistory.Any(entry => entry.Action == UndoneAction))
        {
            throw new InvalidOperationException(
                "Only an active, confirmed cash-flow suggestion can be undone here.");
        }
        var latest = await _transactions.GetLatestForRecurringRuleAsync(rule.Id, ct);
        if (latest?.Id != transaction.Id)
            throw new InvalidOperationException("Undo the latest confirmed occurrence for this rule first.");

        await _unitOfWork.ExecuteAsync(async transactionCt =>
        {
            await _transactions.DeleteAsync(transaction.Id, transactionCt);
            var previous = await _transactions.GetLatestForRecurringRuleAsync(rule.Id, transactionCt);
            rule.LastGeneratedDate = previous?.TransactionDate;
            if (rule.EndDate.HasValue)
            {
                var next = rule.LastGeneratedDate.HasValue
                    ? RecurrenceCalculator.GetNextDate(
                        rule.LastGeneratedDate.Value,
                        rule.Frequency,
                        rule.DayOfMonth)
                    : rule.StartDate;
                if (next <= rule.EndDate.Value)
                    rule.IsActive = true;
            }
            await _rules.UpdateAsync(rule, transactionCt);
            await AddAuditAsync(
                userId,
                UndoneAction,
                transaction.Id,
                $"Undid the confirmed cash-flow entry for {transaction.TransactionDate:yyyy-MM-dd}.",
                transactionCt);
        }, ct);
    }

    private async Task<DateOnly?> FindNextOutstandingOccurrenceAsync(
        RecurringTransaction rule,
        CancellationToken ct)
    {
        var candidate = rule.LastGeneratedDate.HasValue
            ? RecurrenceCalculator.GetNextDate(
                rule.LastGeneratedDate.Value,
                rule.Frequency,
                rule.DayOfMonth)
            : rule.StartDate;

        for (var scan = 0; scan < MaximumOccurrenceScan; scan++)
        {
            if (rule.EndDate.HasValue && candidate > rule.EndDate.Value)
                return null;
            if (!await _transactions.ExistsForRecurringOccurrenceAsync(rule.Id, candidate, ct))
                return candidate;

            candidate = RecurrenceCalculator.GetNextDate(
                candidate,
                rule.Frequency,
                rule.DayOfMonth);
        }

        throw new InvalidOperationException("The recurring occurrence scan exceeded its safety limit.");
    }

    private async Task<Dictionary<Guid, Transaction>> GetLatestTransactionsByRuleAsync(
        IReadOnlyList<RecurringTransaction> rules,
        CancellationToken ct)
    {
        var result = new Dictionary<Guid, Transaction>();
        foreach (var rule in rules)
        {
            var latestTransaction = await _transactions.GetLatestForRecurringRuleAsync(rule.Id, ct);
            if (latestTransaction is not null)
                result.Add(rule.Id, latestTransaction);
        }

        return result;
    }

    private static HashSet<Guid> GetUndoableTransactionIds(
        IReadOnlyDictionary<Guid, Transaction> latestTransactions,
        IReadOnlyList<AuditLogEntry> history)
    {
        var confirmedIds = history
            .Where(entry => entry.Action == ConfirmedAction && entry.EntityId.HasValue)
            .Select(entry => entry.EntityId!.Value)
            .ToHashSet();
        var undoneIds = history
            .Where(entry => entry.Action == UndoneAction && entry.EntityId.HasValue)
            .Select(entry => entry.EntityId!.Value)
            .ToHashSet();
        var result = new HashSet<Guid>();
        foreach (var latestTransaction in latestTransactions.Values)
        {
            if (confirmedIds.Contains(latestTransaction.Id)
                && !undoneIds.Contains(latestTransaction.Id))
            {
                result.Add(latestTransaction.Id);
            }
        }

        return result;
    }

    private static CashFlowRuleDto MapRule(
        RecurringTransaction rule,
        Account account,
        DateOnly? nextOccurrence)
        => new(
            rule.Id,
            account.Name,
            rule.Amount,
            rule.Currency,
            rule.TransactionType,
            rule.Category,
            DescribeTrigger(rule),
            "The linked account must be active, the occurrence must be due, and no matching entry may exist.",
            $"Record {DescribeAmount(rule.Amount, rule.Currency)} {rule.TransactionType.ToString().ToLowerInvariant()} "
            + $"in {account.Name}. No bank payment is initiated.",
            rule.IsActive,
            nextOccurrence);

    private static CashFlowSuggestionDto MapSuggestion(
        RecurringTransaction rule,
        Account account,
        DateOnly occurrenceDate)
        => new(
            rule.Id,
            occurrenceDate,
            account.Name,
            rule.Amount,
            rule.Currency,
            rule.TransactionType,
            rule.Category,
            $"Due from the saved {DescribeTrigger(rule).ToLowerInvariant()}. "
            + "Confirm to record it locally; this does not move money.");

    private static CashFlowAuditDto MapAudit(
        AuditLogEntry entry,
        IReadOnlySet<Guid> undoableTransactionIds)
    {
        var isTransactionAction = entry.Action is ConfirmedAction or UndoneAction;
        var transactionId = isTransactionAction ? entry.EntityId : null;
        return new CashFlowAuditDto(
            entry.Id,
            entry.Action switch
            {
                ConfirmedAction => "Confirmed",
                UndoneAction => "Undone",
                "CashFlowRuleCreated" => "Rule created",
                "CashFlowRuleEnabled" => "Rule enabled",
                "CashFlowRulePaused" => "Rule paused",
                _ => "Rule updated",
            },
            entry.Summary,
            entry.CreatedAtUtc,
            transactionId,
            transactionId.HasValue && undoableTransactionIds.Contains(transactionId.Value));
    }

    private static string DescribeTrigger(RecurringTransaction rule)
    {
        var frequency = rule.Frequency switch
        {
            Frequency.Weekly => "Weekly",
            Frequency.Monthly => "Monthly",
            Frequency.Quarterly => "Quarterly",
            Frequency.HalfYearly => "Half-yearly",
            Frequency.Yearly => "Yearly",
            _ => rule.Frequency.ToString(),
        };
        var day = rule.DayOfMonth.HasValue ? $" on day {rule.DayOfMonth.Value}" : string.Empty;
        var end = rule.EndDate.HasValue ? $" through {rule.EndDate.Value:yyyy-MM-dd}" : string.Empty;
        return $"{frequency}{day}, starting {rule.StartDate:yyyy-MM-dd}{end}";
    }

    private static bool IsSupportedFrequency(Frequency frequency)
        => frequency is Frequency.Weekly
            or Frequency.Monthly
            or Frequency.Quarterly
            or Frequency.HalfYearly
            or Frequency.Yearly;

    private static string DescribeAmount(decimal amount, Currency currency)
        => $"{currency} {amount.ToString("0.##", CultureInfo.InvariantCulture)}";

    private static DateTime ResolveLocalMonthStartUtc(
        DateTimeOffset localNow,
        TimeZoneInfo timeZone)
    {
        var localMonthStart = new DateTime(
            localNow.Year,
            localNow.Month,
            1,
            0,
            0,
            0,
            DateTimeKind.Unspecified);
        while (timeZone.IsInvalidTime(localMonthStart))
            localMonthStart = localMonthStart.AddMinutes(1);

        if (timeZone.IsAmbiguousTime(localMonthStart))
        {
            var earliestOffset = timeZone.GetAmbiguousTimeOffsets(localMonthStart).Max();
            return new DateTimeOffset(localMonthStart, earliestOffset).UtcDateTime;
        }

        return TimeZoneInfo.ConvertTimeToUtc(localMonthStart, timeZone);
    }

    private async Task<Guid> GetRequiredUserIdAsync(CancellationToken ct)
        => await _currentUser.GetUserIdAsync(ct)
            ?? throw new InvalidOperationException("Create a local profile before adding cash-flow rules.");

    private async Task<RecurringTransaction> GetRequiredOwnedRuleAsync(
        Guid ruleId,
        Guid userId,
        CancellationToken ct)
    {
        var rule = await _rules.GetByIdAsync(ruleId, ct)
            ?? throw new KeyNotFoundException($"Cash-flow rule {ruleId} not found.");
        await GetRequiredOwnedActiveOrArchivedAccountAsync(rule.AccountId, userId, ct);
        return rule;
    }

    private async Task<Account> GetRequiredOwnedActiveAccountAsync(
        Guid accountId,
        Guid userId,
        CancellationToken ct)
    {
        var account = await GetRequiredOwnedActiveOrArchivedAccountAsync(accountId, userId, ct);
        if (account.IsArchived)
            throw new InvalidOperationException("The cash-flow rule account is archived.");
        return account;
    }

    private async Task<Account> GetRequiredOwnedActiveOrArchivedAccountAsync(
        Guid accountId,
        Guid userId,
        CancellationToken ct)
    {
        if (accountId == Guid.Empty)
            throw new ArgumentException("An account is required.", nameof(accountId));
        var account = await _accounts.GetByIdAsync(accountId, ct)
            ?? throw new KeyNotFoundException($"Account {accountId} not found.");
        if (account.UserId != userId)
            throw new UnauthorizedAccessException("The cash-flow rule account belongs to another profile.");
        return account;
    }

    private Task AddAuditAsync(
        Guid userId,
        string action,
        Guid entityId,
        string summary,
        CancellationToken ct)
        => _audit.AddAsync(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Action = action,
            EntityType = AuditEntityType,
            EntityId = entityId,
            Summary = summary,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        }, ct);

    private static string ValidateText(string value, int maximumLength, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);
        var normalized = value.Trim();
        if (normalized.Length > maximumLength)
            throw new ArgumentException($"Value cannot exceed {maximumLength} characters.", parameterName);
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
            throw new ArgumentException($"Value cannot exceed {maximumLength} characters.", parameterName);
        return normalized;
    }
}
