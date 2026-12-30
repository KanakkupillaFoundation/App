using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Services;
using Kanakkupilla.Infrastructure.Data;
using Kanakkupilla.Infrastructure.Services.Operations;
using Microsoft.EntityFrameworkCore;

namespace Kanakkupilla.Infrastructure.Services;

public sealed class AccountWorkspaceService :
    IAccountWorkspaceService,
    IAccountBalanceAlertService
{
    private const int RecentActivityLimit = 20;

    private readonly KanakkupillaDbContext _db;
    private readonly ICurrentUserProvider _currentUser;
    private readonly TimeProvider _timeProvider;
    private readonly ICategoryPresentationService? _categoryPresentation;
    private readonly IValuationExchangeRateSource? _valuationExchangeRates;
    private readonly DatabaseRequestConnection? _request;

    public AccountWorkspaceService(
        KanakkupillaDbContext db,
        ICurrentUserProvider currentUser,
        TimeProvider timeProvider,
        ICategoryPresentationService? categoryPresentation = null,
        IValuationExchangeRateSource? valuationExchangeRates = null,
        DatabaseRequestConnection? request = null)
    {
        _db = db;
        _currentUser = currentUser;
        _timeProvider = timeProvider;
        _categoryPresentation = categoryPresentation;
        _valuationExchangeRates = valuationExchangeRates;
        _request = request;
    }

    public async Task<AccountWorkspaceDto> GetWorkspaceAsync(
        bool includeArchived = false,
        CancellationToken ct = default)
    {
        var snapshot = await _currentUser.GetSnapshotAsync(ct);
        if (!snapshot.UserId.HasValue)
            return new AccountWorkspaceDto(Currency.INR, 0m, [], 0, 0, []);
        var userId = snapshot.UserId.Value;

        await ReconcileAsync(ct);
        var allAccounts = await _db.Accounts.AsNoTracking()
            .Where(account => account.UserId == userId)
            .OrderBy(account => account.SortOrder)
            .ThenBy(account => account.Name)
            .ToListAsync(ct);
        var visibleAccounts = includeArchived
            ? allAccounts
            : allAccounts.Where(account => !account.IsArchived).ToList();
        var balances = await GetBalancesAsync(allAccounts.Select(account => account.Id), ct);
        var rateSnapshot = await GetRateSnapshotAsync(userId, ct);
        var rateMap = rateSnapshot.RatesToInr;

        var mappedAccounts = visibleAccounts
            .Select(account => MapAccount(
                account,
                balances.GetValueOrDefault(account.Id),
                snapshot.PreferredCurrency,
                rateSnapshot))
            .ToList();
        var groups = mappedAccounts
            .GroupBy(account => account.Group)
            .OrderBy(group => group.Key)
            .Select(group => MapGroup(group.Key, group))
            .ToList();

        var activeAccounts = allAccounts.Where(account => !account.IsArchived).ToList();
        var missingRates = PhaseOneFinanceCalculator.GetMissingExchangeRates(
            snapshot.PreferredCurrency,
            rateMap,
            activeAccounts.Select(account => account.Currency));
        decimal? activeTotal = null;
        if (missingRates.Count == 0)
        {
            activeTotal = activeAccounts.Sum(account =>
                PhaseOneFinanceCalculator.Convert(
                    balances.GetValueOrDefault(account.Id),
                    account.Currency,
                    snapshot.PreferredCurrency,
                    rateMap));
        }

        return new AccountWorkspaceDto(
            snapshot.PreferredCurrency,
            activeTotal,
            missingRates,
            activeAccounts.Count,
            allAccounts.Count - activeAccounts.Count,
            groups,
            rateSnapshot.Provenance);
    }

    public async Task<AccountWorkspaceDetailDto?> GetDetailAsync(
        Guid accountId,
        AccountTrendRange range = AccountTrendRange.NinetyDays,
        CancellationToken ct = default)
    {
        if (!Enum.IsDefined(range))
            throw new ArgumentOutOfRangeException(nameof(range), range, "Unknown trend range.");

        var snapshot = await _currentUser.GetSnapshotAsync(ct);
        if (!snapshot.UserId.HasValue)
            return null;
        var userId = snapshot.UserId.Value;

        await ReconcileAsync(ct);
        var account = await _db.Accounts.AsNoTracking()
            .FirstOrDefaultAsync(
                item => item.Id == accountId && item.UserId == userId,
                ct);
        if (account is null)
            return null;

        var balance = (await GetBalancesAsync([account.Id], ct)).GetValueOrDefault(account.Id);
        var rateSnapshot = await GetRateSnapshotAsync(userId, ct);
        var mappedAccount = MapAccount(
            account,
            balance,
            snapshot.PreferredCurrency,
            rateSnapshot);

        var rawMovements = await _db.LedgerEntries.AsNoTracking()
            .Where(entry => entry.AccountId == accountId)
            .Select(entry => new
            {
                entry.Transaction.TransactionDate,
                entry.Direction,
                entry.Amount,
            })
            .ToListAsync(ct);
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        var datedMovements = rawMovements
            .Select(entry => new AccountBalanceMovement(
                entry.TransactionDate,
                entry.Direction == LedgerDirection.Credit ? entry.Amount : -entry.Amount))
            .ToList();
        var pastOrPresentMovements = datedMovements
            .Where(movement => movement.Date <= today)
            .ToList();
        var earliestDate = pastOrPresentMovements.Count == 0
            ? today
            : pastOrPresentMovements.Min(movement => movement.Date);
        var startDate = AccountWorkspacePolicy.GetTrendStart(range, today, earliestDate);
        var trend = AccountBalanceTrendCalculator.Calculate(
            pastOrPresentMovements,
            startDate,
            today);

        var activity = await GetRecentActivityAsync(account, userId, ct);
        return new AccountWorkspaceDetailDto(
            mappedAccount,
            snapshot.PreferredCurrency,
            range,
            trend.StartDate,
            trend.EndDate,
            trend.OpeningBalance,
            trend.ClosingBalance,
            trend.NetChange,
            trend.LowestBalance,
            trend.HighestBalance,
            datedMovements.Count(movement => movement.Date > today),
            trend.Points
                .Select(point => new AccountBalancePointDto(point.Date, point.Balance))
                .ToList(),
            activity,
            rateSnapshot.Provenance);
    }

    public async Task SaveThresholdsAsync(
        Guid accountId,
        decimal? minimumBalance,
        decimal? maximumBalance,
        CancellationToken ct = default)
    {
        AccountWorkspacePolicy.ValidateThresholds(minimumBalance, maximumBalance);
        var account = await GetOwnedAccountAsync(accountId, ct);
        if (account.IsArchived)
            throw new InvalidOperationException("Restore this account before changing its alert thresholds.");

        account.MinimumBalanceThreshold = minimumBalance;
        account.MaximumBalanceThreshold = maximumBalance;
        account.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        _request?.RevalidateAtEffect();
        await _db.SaveChangesAsync(ct);
        await ReconcileAsync(ct);
    }

    public async Task RestoreArchivedAsync(Guid accountId, CancellationToken ct = default)
    {
        var account = await GetOwnedAccountAsync(accountId, ct);
        if (!account.IsArchived)
            return;

        account.IsArchived = false;
        account.LastModifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        _request?.RevalidateAtEffect();
        await _db.SaveChangesAsync(ct);
        await ReconcileAsync(ct);
    }

    public async Task ReconcileAsync(CancellationToken ct = default)
    {
        var snapshot = await _currentUser.GetSnapshotAsync(ct);
        if (!snapshot.UserId.HasValue)
            return;
        var userId = snapshot.UserId.Value;

        var accounts = await _db.Accounts
            .Where(account => account.UserId == userId)
            .ToListAsync(ct);
        var balances = await GetBalancesAsync(accounts.Select(account => account.Id), ct);
        var existingAlerts = await _db.FinancialAlerts
            .Where(alert => alert.UserId == userId &&
                (alert.AlertType == AlertType.LowBalance ||
                 alert.AlertType == AlertType.HighBalance))
            .ToListAsync(ct);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        foreach (var account in accounts)
        {
            var state = account.IsArchived
                ? AccountBalanceThresholdState.Disabled
                : AccountWorkspacePolicy.EvaluateThresholds(
                    balances.GetValueOrDefault(account.Id),
                    account.MinimumBalanceThreshold,
                    account.MaximumBalanceThreshold);
            ReconcileAlert(
                account,
                AlertType.LowBalance,
                state == AccountBalanceThresholdState.BelowMinimum,
                existingAlerts,
                now);
            ReconcileAlert(
                account,
                AlertType.HighBalance,
                state == AccountBalanceThresholdState.AboveMaximum,
                existingAlerts,
                now);
        }

        var accountIds = accounts.Select(account => account.Id).ToHashSet();
        foreach (var orphan in existingAlerts.Where(alert =>
                     !alert.RelatedEntityId.HasValue ||
                     !accountIds.Contains(alert.RelatedEntityId.Value)))
        {
            ResolveAlert(orphan);
        }

        _request?.RevalidateAtEffect();
        await _db.SaveChangesAsync(ct);
    }

    private async Task<Account> GetOwnedAccountAsync(Guid accountId, CancellationToken ct)
    {
        var userId = await _currentUser.GetUserIdAsync(ct)
            ?? throw new InvalidOperationException("No user profile found. Complete onboarding first.");
        var account = await _db.Accounts.FirstOrDefaultAsync(item => item.Id == accountId, ct)
            ?? throw new KeyNotFoundException($"Account {accountId} not found.");
        if (account.UserId != userId)
            throw new UnauthorizedAccessException("The account does not belong to the current profile.");
        return account;
    }

    private async Task<IReadOnlyList<AccountActivityDto>> GetRecentActivityAsync(
        Account account,
        Guid userId,
        CancellationToken ct)
    {
        var rows = await _db.LedgerEntries.AsNoTracking()
            .Where(entry => entry.AccountId == account.Id)
            .OrderByDescending(entry => entry.Transaction.TransactionDate)
            .ThenByDescending(entry => entry.Transaction.CreatedAtUtc)
            .Take(RecentActivityLimit)
            .Select(entry => new AccountActivityRow(
                entry.Transaction.Id,
                entry.Transaction.TransactionDate,
                entry.Transaction.TransactionType,
                entry.Transaction.Category,
                entry.Transaction.Note,
                entry.Direction,
                entry.Amount,
                entry.Currency,
                entry.Transaction.IsOpeningBalance,
                entry.Transaction.ReversalOfTransactionId.HasValue,
                entry.Transaction.SupersedesTransactionId.HasValue,
                entry.Transaction.CorrectionReason,
                entry.Transaction.AccountId,
                entry.Transaction.TransferToAccountId))
            .ToListAsync(ct);
        if (rows.Count == 0)
            return [];

        var transactionIds = rows.Select(row => row.TransactionId).ToHashSet();
        var links = await _db.Transactions.AsNoTracking()
            .Where(transaction =>
                (transaction.ReversalOfTransactionId.HasValue &&
                 transactionIds.Contains(transaction.ReversalOfTransactionId.Value)) ||
                (transaction.SupersedesTransactionId.HasValue &&
                 transactionIds.Contains(transaction.SupersedesTransactionId.Value)))
            .Select(transaction => new
            {
                transaction.ReversalOfTransactionId,
                transaction.SupersedesTransactionId,
            })
            .ToListAsync(ct);
        var correctedIds = links
            .Where(link => link.SupersedesTransactionId.HasValue)
            .Select(link => link.SupersedesTransactionId!.Value)
            .ToHashSet();
        var reversedIds = links
            .Where(link => link.ReversalOfTransactionId.HasValue)
            .Select(link => link.ReversalOfTransactionId!.Value)
            .ToHashSet();
        var statementReferences = await _db.StatementImportRows.AsNoTracking()
            .Where(row => transactionIds.Contains(row.TransactionId))
            .OrderBy(row => row.RowNumber)
            .Select(row => new { row.TransactionId, row.SourceReference })
            .ToListAsync(ct);
        var referenceByTransaction = statementReferences
            .GroupBy(row => row.TransactionId)
            .ToDictionary(group => group.Key, group => group.First().SourceReference);
        var accountNames = await _db.Accounts.AsNoTracking()
            .Where(item => item.UserId == userId)
            .ToDictionaryAsync(item => item.Id, item => item.Name, ct);
        var categories = await CategoryPresentationSnapshot.LoadAsync(
            _categoryPresentation,
            rows.Select(row => row.TransactionType),
            ct);

        return rows.Select(row =>
        {
            var counterpartId = row.TransactionType == TransactionType.Transfer
                ? row.SourceAccountId == account.Id
                    ? row.DestinationAccountId
                    : row.SourceAccountId
                : null;
            var transferName = counterpartId.HasValue
                ? accountNames.GetValueOrDefault(counterpartId.Value)
                : null;
            var isCorrected = correctedIds.Contains(row.TransactionId);
            var isVoided = !isCorrected && reversedIds.Contains(row.TransactionId);
            referenceByTransaction.TryGetValue(row.TransactionId, out var statementReference);
            return new AccountActivityDto(
                row.TransactionId,
                row.TransactionDate,
                row.TransactionType,
                row.Category,
                categories.Resolve(row.TransactionType, row.Category).DisplayName,
                row.Note,
                row.Direction == LedgerDirection.Credit ? row.Amount : -row.Amount,
                row.Currency,
                row.IsOpeningBalance,
                row.IsReversal,
                row.IsReplacement,
                isCorrected,
                isVoided,
                row.CorrectionReason,
                transferName,
                statementReference is not null,
                statementReference);
        }).ToList();
    }

    private async Task<Dictionary<Guid, decimal>> GetBalancesAsync(
        IEnumerable<Guid> accountIds,
        CancellationToken ct)
    {
        var ids = accountIds.Distinct().ToList();
        if (ids.Count == 0)
            return [];

        return await _db.LedgerEntries.AsNoTracking()
            .Where(entry => ids.Contains(entry.AccountId))
            .GroupBy(entry => entry.AccountId)
            .Select(group => new
            {
                AccountId = group.Key,
                Balance = group.Sum(entry => entry.Direction == LedgerDirection.Credit
                    ? entry.Amount
                    : -entry.Amount),
            })
            .ToDictionaryAsync(item => item.AccountId, item => item.Balance, ct);
    }

    private async Task<ValuationExchangeRateSnapshotDto> GetRateSnapshotAsync(Guid userId, CancellationToken ct)
    {
        if (_valuationExchangeRates is not null)
            return await _valuationExchangeRates.GetSnapshotAsync(userId, ct);

        var rates = await _db.ExchangeRates.AsNoTracking()
            .Where(rate => rate.UserId == userId && rate.IsActive && rate.RateToInr > 0m)
            .ToDictionaryAsync(rate => rate.Currency, rate => rate.RateToInr, ct);
        return new ValuationExchangeRateSnapshotDto(
            rates.ToImmutableDictionary().SetItem(Currency.INR, 1m),
            ValuationExchangeRateProvenanceDto.Manual);
    }

    private static AccountWorkspaceAccountDto MapAccount(
        Account account,
        decimal balance,
        Currency preferredCurrency,
        ValuationExchangeRateSnapshotDto rateSnapshot)
    {
        var rateMap = rateSnapshot.RatesToInr;
        decimal? preferredBalance = null;
        if (PhaseOneFinanceCalculator.TryConvert(
                balance,
                account.Currency,
                preferredCurrency,
                rateMap,
                out var converted))
        {
            preferredBalance = converted;
        }

        return new AccountWorkspaceAccountDto(
            account.Id,
            account.Name,
            account.AccountType,
            account.Currency,
            balance,
            preferredBalance,
            account.IconKey,
            account.IsArchived,
            account.SortOrder,
            AccountWorkspacePolicy.GetGroup(account.AccountType),
            AccountWorkspacePolicy.GetReportRole(account.AccountType),
            account.MinimumBalanceThreshold,
            account.MaximumBalanceThreshold,
            AccountWorkspacePolicy.EvaluateThresholds(
                balance,
                account.MinimumBalanceThreshold,
                account.MaximumBalanceThreshold),
            account.Currency != preferredCurrency ? rateSnapshot.Provenance : null);
    }

    private static AccountWorkspaceGroupDto MapGroup(
        AccountWorkspaceGroup group,
        IEnumerable<AccountWorkspaceAccountDto> accounts)
    {
        var accountRows = accounts
            .OrderBy(account => account.IsArchived)
            .ThenBy(account => account.SortOrder)
            .ThenBy(account => account.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var activeRows = accountRows.Where(account => !account.IsArchived).ToList();
        var missingRates = activeRows
            .Where(account => !account.HasPreferredCurrencyBalance)
            .Select(account => account.Currency)
            .Distinct()
            .OrderBy(currency => currency)
            .ToList();
        decimal? activeTotal = missingRates.Count == 0
            ? activeRows.Sum(account => account.PreferredCurrencyBalance ?? 0m)
            : null;
        return new AccountWorkspaceGroupDto(
            group,
            GetGroupDisplayName(group),
            activeTotal,
            missingRates,
            accountRows);
    }

    private static string GetGroupDisplayName(AccountWorkspaceGroup group) => group switch
    {
        AccountWorkspaceGroup.Everyday => "Cash and bank",
        AccountWorkspaceGroup.Credit => "Credit",
        AccountWorkspaceGroup.Deposits => "Deposits and savings",
        _ => throw new ArgumentOutOfRangeException(nameof(group), group, "Unknown account group."),
    };

    private void ReconcileAlert(
        Account account,
        AlertType alertType,
        bool isActive,
        ICollection<FinancialAlert> existingAlerts,
        DateTime now)
    {
        var matches = existingAlerts
            .Where(alert => alert.AlertType == alertType && alert.RelatedEntityId == account.Id)
            .OrderByDescending(alert => alert.CreatedAtUtc)
            .ToList();
        var alert = matches.FirstOrDefault();
        foreach (var duplicate in matches.Skip(1))
            ResolveAlert(duplicate);

        if (!isActive)
        {
            if (alert is not null)
                ResolveAlert(alert);
            return;
        }

        var title = alertType == AlertType.LowBalance
            ? $"{account.Name} is below its local minimum"
            : $"{account.Name} is above its local maximum";
        var message = alertType == AlertType.LowBalance
            ? "The canonical ledger balance is below the minimum configured for this account."
            : "The canonical ledger balance is above the maximum configured for this account.";
        if (alert is null)
        {
            alert = new FinancialAlert
            {
                Id = CreateThresholdAlertId(account.Id, alertType),
                UserId = account.UserId,
                AlertType = alertType,
                Severity = AlertSeverity.Warning,
                Title = title,
                Message = message,
                RelatedEntityId = account.Id,
                CreatedAtUtc = now,
            };
            _db.FinancialAlerts.Add(alert);
            existingAlerts.Add(alert);
            return;
        }

        var wasResolved = alert.Severity == AlertSeverity.Info;
        alert.Title = title;
        alert.Message = message;
        alert.DueDate = null;
        if (wasResolved)
        {
            alert.Severity = AlertSeverity.Warning;
            alert.IsDismissed = false;
            alert.IsRead = false;
            alert.CreatedAtUtc = now;
        }
    }

    private static void ResolveAlert(FinancialAlert alert)
    {
        alert.Severity = AlertSeverity.Info;
        alert.IsDismissed = true;
        alert.IsRead = false;
    }

    private static Guid CreateThresholdAlertId(Guid accountId, AlertType alertType)
    {
        var purpose = Encoding.UTF8.GetBytes($"kanakkupilla:account-threshold:{alertType}");
        Span<byte> input = stackalloc byte[16 + purpose.Length];
        accountId.TryWriteBytes(input[..16]);
        purpose.CopyTo(input[16..]);
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(input, hash);
        return new Guid(hash[..16]);
    }

    private sealed record AccountActivityRow(
        Guid TransactionId,
        DateOnly TransactionDate,
        TransactionType TransactionType,
        string Category,
        string? Note,
        LedgerDirection Direction,
        decimal Amount,
        Currency Currency,
        bool IsOpeningBalance,
        bool IsReversal,
        bool IsReplacement,
        string? CorrectionReason,
        Guid SourceAccountId,
        Guid? DestinationAccountId);
}
