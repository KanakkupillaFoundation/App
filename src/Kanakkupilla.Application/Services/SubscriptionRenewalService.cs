using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Application.Services;

/// <summary>Records user-confirmed subscription renewals in the canonical local ledger.</summary>
public sealed class SubscriptionRenewalService : ISubscriptionRenewalService
{
    private readonly ICurrentUserProvider _currentUser;
    private readonly ISubscriptionRepository _subscriptions;
    private readonly ISubscriptionRenewalRepository _renewals;
    private readonly IRecurringOccurrenceSkipRepository _occurrenceSkips;
    private readonly ITransactionRepository _transactions;
    private readonly IAccountRepository _accounts;
    private readonly IFinancialAlertRepository _alerts;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public SubscriptionRenewalService(
        ICurrentUserProvider currentUser,
        ISubscriptionRepository subscriptions,
        ISubscriptionRenewalRepository renewals,
        IRecurringOccurrenceSkipRepository occurrenceSkips,
        ITransactionRepository transactions,
        IAccountRepository accounts,
        IFinancialAlertRepository alerts,
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider)
    {
        _currentUser = currentUser;
        _subscriptions = subscriptions;
        _renewals = renewals;
        _occurrenceSkips = occurrenceSkips;
        _transactions = transactions;
        _accounts = accounts;
        _alerts = alerts;
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
    }

    public async Task<IReadOnlyList<SubscriptionRenewalDto>> GetHistoryAsync(
        Guid? subscriptionId = null,
        CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (!userId.HasValue)
            return [];

        return (await _renewals.GetByUserIdAsync(userId.Value, ct))
            .Where(renewal => !subscriptionId.HasValue || renewal.SubscriptionId == subscriptionId)
            .Select(Map)
            .ToList();
    }

    public async Task<Guid> RecordAsync(
        Guid subscriptionId,
        DateOnly occurrenceDate,
        CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct)
            ?? throw new InvalidOperationException("No user profile found. Complete onboarding first.");
        var subscription = (await _subscriptions.GetByUserIdAsync(userId, ct))
            .FirstOrDefault(item => item.Id == subscriptionId)
            ?? throw new KeyNotFoundException($"Subscription {subscriptionId} not found.");
        EnsureConfirmable(subscription);

        var account = subscription.DebitAccountId is { } accountId
            ? await _accounts.GetByIdAsync(accountId, ct)
            : null;
        if (account is null || account.UserId != userId || account.IsArchived)
            throw new InvalidOperationException("Select an active subscription debit account before recording a renewal.");
        if (account.Currency != subscription.Currency)
            throw new InvalidOperationException("Subscription currency must match its debit account.");

        var resolved = (await _renewals.GetByUserIdAsync(userId, ct))
            .Where(renewal => renewal.SubscriptionId == subscription.Id)
            .Select(renewal => renewal.OccurrenceDate)
            .ToHashSet();
        resolved.UnionWith((await _occurrenceSkips.GetByUserIdAsync(userId, ct))
            .Where(skip => skip.SubscriptionId == subscription.Id)
            .Select(skip => skip.OccurrenceDate));
        var expected = GetNextOutstanding(subscription, resolved);
        if (!expected.HasValue || expected.Value != occurrenceDate)
            throw new InvalidOperationException("The subscription renewal is stale. Refresh before recording it.");

        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        if (occurrenceDate > today)
            throw new InvalidOperationException("A future subscription renewal cannot be recorded yet.");

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            Amount = subscription.Amount,
            Currency = subscription.Currency,
            TransactionType = TransactionType.Expense,
            Category = string.IsNullOrWhiteSpace(subscription.Category)
                ? "subscription"
                : subscription.Category,
            Note = $"{subscription.Name} renewal",
            TransactionDate = occurrenceDate,
            CreatedAtUtc = now,
        };
        foreach (var entry in LedgerEntryFactory.Create(transaction))
            transaction.LedgerEntries.Add(entry);

        var renewal = new SubscriptionRenewal
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            SubscriptionId = subscription.Id,
            TransactionId = transaction.Id,
            OccurrenceDate = occurrenceDate,
            Amount = subscription.Amount,
            Currency = subscription.Currency,
            RecordedAtUtc = now,
        };

        await _unitOfWork.ExecuteAsync(async transactionCt =>
        {
            if (await _renewals.ExistsForOccurrenceAsync(subscription.Id, occurrenceDate, transactionCt))
                throw new InvalidOperationException("This subscription renewal was already recorded.");

            await _transactions.AddAsync(transaction, transactionCt);
            await _renewals.AddAsync(renewal, transactionCt);
            resolved.Add(occurrenceDate);
            await UpdateAlertAsync(userId, subscription, resolved, transactionCt);
        }, ct);

        return renewal.Id;
    }

    private async Task UpdateAlertAsync(
        Guid userId,
        Subscription subscription,
        IReadOnlySet<DateOnly> resolved,
        CancellationToken ct)
    {
        var next = GetNextOutstanding(subscription, resolved);
        if (!next.HasValue)
        {
            await _alerts.DismissByRelatedEntityAsync(
                userId,
                AlertType.SubscriptionDue,
                subscription.Id,
                ct);
            return;
        }

        var alert = await _alerts.GetByRelatedEntityAsync(
            userId,
            AlertType.SubscriptionDue,
            subscription.Id,
            ct);
        var isNew = alert is null;
        alert ??= new FinancialAlert
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            AlertType = AlertType.SubscriptionDue,
            RelatedEntityId = subscription.Id,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
        };
        alert.Severity = subscription.IsEssential ? AlertSeverity.Info : AlertSeverity.Warning;
        alert.Title = $"{subscription.Name} renews soon";
        alert.Message = $"{subscription.Category} subscription renewal is {subscription.Amount:N0} on {next:dd MMM yyyy}.";
        alert.DueDate = next;
        alert.IsRead = false;
        alert.IsDismissed = false;
        if (isNew)
            await _alerts.AddAsync(alert, ct);
        else
            await _alerts.UpdateAsync(alert, ct);
    }

    private static DateOnly? GetNextOutstanding(
        Subscription subscription,
        IReadOnlySet<DateOnly> resolved)
        => RecurrenceCalculator.GetNextOutstandingOccurrence(
            subscription.NextBillingDate,
            subscription.BillingFrequency,
            resolved,
            PhaseOneFinanceCalculator.EffectiveEveryNMonths(
                subscription.EveryNMonths,
                subscription.BillingFrequency),
            subscription.NextBillingDate.Day,
            SubscriptionLifecycleCalculator.GetLastBillableDate(
                subscription.EndDate,
                subscription.CancellationEffectiveDate));

    private static void EnsureConfirmable(Subscription subscription)
    {
        if (subscription.IsArchived)
            throw new InvalidOperationException("The subscription is archived.");
        if (!subscription.IsActive)
            throw new InvalidOperationException("The subscription is paused or canceled.");
        if (subscription.CancellationEffectiveDate.HasValue)
            throw new InvalidOperationException("Restore the recorded cancellation before recording a renewal.");
    }

    private static SubscriptionRenewalDto Map(SubscriptionRenewal renewal)
        => new(
            renewal.Id,
            renewal.TransactionId,
            renewal.SubscriptionId,
            renewal.OccurrenceDate,
            renewal.Amount,
            renewal.Currency,
            renewal.RecordedAtUtc);
}
