using Kanakkupilla.Application.Config;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Domain.Interfaces.Repositories;
using Kanakkupilla.Domain.Services;

namespace Kanakkupilla.Application.Services;

/// <summary>
/// Application service for transaction operations.
/// Orchestrates repository calls, tag management, and DTO mapping.
/// </summary>
public sealed class TransactionService : ITransactionService
{
    private const string UnknownAccountName = "Unknown";
    private const int MaximumCategoryLength = 50;
    private const int MaximumNoteLength = 500;
    private const int MaximumSearchLength = 100;
    private const int MaximumCorrectionReasonLength = 300;
    private const int MaximumSplitCount = 20;
    private const string SplitCategory = "split";

    private readonly ITransactionRepository _transactionRepo;
    private readonly IAccountRepository _accountRepo;
    private readonly ITagRepository _tagRepo;
    private readonly ICurrentUserProvider _currentUser;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;
    private readonly ICategoryPresentationService? _categoryPresentation;

    public TransactionService(
        ITransactionRepository transactionRepo,
        IAccountRepository accountRepo,
        ITagRepository tagRepo,
        ICurrentUserProvider currentUser,
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider,
        ICategoryPresentationService? categoryPresentation = null)
    {
        _transactionRepo = transactionRepo;
        _accountRepo = accountRepo;
        _tagRepo = tagRepo;
        _currentUser = currentUser;
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
        _categoryPresentation = categoryPresentation;
    }

    public async Task<TransactionDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var tx = await _transactionRepo.GetByIdAsync(id, ct);
        if (tx is null) return null;

        var userId = await _currentUser.GetUserIdAsync(ct);
        var account = await _accountRepo.GetByIdAsync(tx.AccountId, ct);
        if (userId is null || account?.UserId != userId.Value)
            return null;

        var transferAccount = tx.TransferToAccountId.HasValue
            ? await _accountRepo.GetByIdAsync(tx.TransferToAccountId.Value, ct)
            : null;
        var tagNames = GetLoadedTagNames(tx);
        var categories = await CategoryPresentationSnapshot.LoadAsync(
            _categoryPresentation,
            [tx.TransactionType],
            ct);

        return MapToDto(
            tx,
            account.Name,
            tagNames,
            transferAccount?.Name,
            categories);
    }

    public async Task<IReadOnlyList<TransactionDto>> GetByDateRangeAsync(
        DateOnly from, DateOnly to,
        Guid? accountId = null,
        TransactionType? type = null,
        string? category = null,
        string? searchText = null,
        CancellationToken ct = default)
    {
        if (from > to)
            throw new ArgumentException("The start date cannot be after the end date.", nameof(from));
        if (type.HasValue && !Enum.IsDefined(type.Value))
            throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown transaction type.");

        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null) return [];

        if (accountId.HasValue)
        {
            var account = await _accountRepo.GetByIdAsync(accountId.Value, ct);
            if (account?.UserId != userId.Value)
                throw new UnauthorizedAccessException("The transaction filter account does not belong to the current profile.");
        }

        var normalizedCategory = ValidateOptionalText(
            category,
            MaximumCategoryLength,
            nameof(category));
        var normalizedSearch = ValidateOptionalText(
            searchText,
            MaximumSearchLength,
            nameof(searchText));

        var transactions = await _transactionRepo.GetByDateRangeAsync(
            userId.Value,
            from,
            to,
            accountId,
            type,
            normalizedCategory,
            normalizedSearch,
            ct);

        // Pre-load all user accounts in a single query to avoid N+1
        var userAccounts = await _accountRepo.GetByUserIdAsync(userId.Value, ct);
        var accountNames = userAccounts.ToDictionary(a => a.Id, a => a.Name);
        var categories = await CategoryPresentationSnapshot.LoadAsync(
            _categoryPresentation,
            transactions.Select(transaction => transaction.TransactionType),
            ct);
        var result = new List<TransactionDto>(transactions.Count);

        foreach (var tx in transactions)
        {
            var accountName = accountNames.GetValueOrDefault(tx.AccountId, UnknownAccountName);
            var tagNames = GetLoadedTagNames(tx);
            var transferAccountName = tx.TransferToAccountId.HasValue
                ? accountNames.GetValueOrDefault(tx.TransferToAccountId.Value, UnknownAccountName)
                : null;
            result.Add(MapToDto(tx, accountName, tagNames, transferAccountName, categories));
        }

        return result;
    }

    public async Task<Guid> AddAsync(
        Guid accountId, decimal amount, TransactionType type,
        string category, DateOnly date,
        string? note = null,
        Guid? transferToAccountId = null,
        IEnumerable<string>? tagNames = null,
        IReadOnlyList<TransactionSplitInput>? splits = null,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        var normalizedSplits = NormalizeSplits(amount, type, splits);
        var normalizedCategory = normalizedSplits.Count == 0
            ? ValidateText(category, MaximumCategoryLength, nameof(category))
            : SplitCategory;
        var normalizedNote = ValidateOptionalText(note, MaximumNoteLength, nameof(note));
        var normalizedTags = NormalizeTags(tagNames);
        if (type == TransactionType.Investment)
            throw new InvalidOperationException("Record investment transactions from a recurring contribution plan.");
        var sourceAccount = await ValidateLedgerAccountsAsync(
            accountId,
            type,
            transferToAccountId,
            ct);

        var tx = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            Amount = amount,
            Currency = sourceAccount.Currency,
            TransactionType = type,
            Category = normalizedCategory,
            TransactionDate = date,
            Note = normalizedNote,
            TransferToAccountId = transferToAccountId,
        };
        ReplaceLedgerEntries(tx);
        AddSplitRows(tx, normalizedSplits);

        await _unitOfWork.ExecuteAsync(async transactionCt =>
        {
            foreach (var tagName in normalizedTags)
            {
                var tag = await GetOrCreateTagAsync(tagName, transactionCt);
                tx.TransactionTags.Add(new TransactionTag
                {
                    TransactionId = tx.Id,
                    TagId = tag.Id,
                });
            }

            await _transactionRepo.AddAsync(tx, transactionCt);
        }, ct);

        return tx.Id;
    }

    public async Task CorrectAsync(
        Guid id, Guid accountId, decimal amount, TransactionType type,
        string category, DateOnly date, string correctionReason,
        string? note = null,
        Guid? transferToAccountId = null,
        IEnumerable<string>? tagNames = null,
        IReadOnlyList<TransactionSplitInput>? splits = null,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        var normalizedSplits = NormalizeSplits(amount, type, splits);
        var normalizedCategory = normalizedSplits.Count == 0
            ? ValidateText(category, MaximumCategoryLength, nameof(category))
            : SplitCategory;
        var normalizedNote = ValidateOptionalText(note, MaximumNoteLength, nameof(note));
        var normalizedTags = tagNames is null ? [] : NormalizeTags(tagNames);
        var normalizedReason = ValidateText(
            correctionReason,
            MaximumCorrectionReasonLength,
            nameof(correctionReason));
        if (type == TransactionType.Investment)
            throw new InvalidOperationException("Record investment transactions from a recurring contribution plan.");
        var original = await _transactionRepo.GetForUpdateAsync(id, ct)
            ?? throw new KeyNotFoundException($"Transaction {id} not found.");
        EnsureCorrectable(original, "corrected");

        await ValidateLedgerAccountsAsync(
            original.AccountId,
            original.TransactionType,
            original.TransferToAccountId,
            ct,
            allowArchived: true);
        var sourceAccount = await ValidateLedgerAccountsAsync(
            accountId,
            type,
            transferToAccountId,
            ct);
        var recordedAtUtc = GetCorrectionTimestamp(original);
        var reversal = CreateReversal(original, normalizedReason, recordedAtUtc);
        var replacement = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            Amount = amount,
            Currency = sourceAccount.Currency,
            TransactionType = type,
            Category = normalizedCategory,
            TransactionDate = date,
            Note = normalizedNote,
            TransferToAccountId = transferToAccountId,
            SupersedesTransactionId = original.Id,
            CorrectionReason = normalizedReason,
            CorrectionRecordedAtUtc = recordedAtUtc,
            CreatedAtUtc = recordedAtUtc,
        };
        ReplaceLedgerEntries(replacement);
        AddSplitRows(replacement, normalizedSplits);

        await _unitOfWork.ExecuteAsync(async transactionCt =>
        {
            CopyTagLinks(original, reversal);
            foreach (var tagName in normalizedTags)
            {
                var tag = await GetOrCreateTagAsync(tagName, transactionCt);
                replacement.TransactionTags.Add(new TransactionTag
                {
                    TransactionId = replacement.Id,
                    TagId = tag.Id,
                });
            }

            await _transactionRepo.AddAsync(reversal, transactionCt);
            await _transactionRepo.AddAsync(replacement, transactionCt);
        }, ct);
    }

    public async Task VoidAsync(Guid id, string reason, CancellationToken ct = default)
    {
        var normalizedReason = ValidateText(
            reason,
            MaximumCorrectionReasonLength,
            nameof(reason));
        var original = await _transactionRepo.GetForUpdateAsync(id, ct);
        if (original is null)
            return;
        EnsureCorrectable(original, "voided");

        await ValidateLedgerAccountsAsync(
            original.AccountId,
            original.TransactionType,
            original.TransferToAccountId,
            ct,
            allowArchived: true);
        var reversal = CreateReversal(
            original,
            normalizedReason,
            GetCorrectionTimestamp(original));

        await _unitOfWork.ExecuteAsync(async transactionCt =>
        {
            CopyTagLinks(original, reversal);
            await _transactionRepo.AddAsync(reversal, transactionCt);
        }, ct);
    }

    public async Task<IReadOnlyList<CategorySummaryDto>> GetSpendingBreakdownAsync(
        DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var userId = await _currentUser.GetUserIdAsync(ct);
        if (userId is null) return [];

        var currency = await _currentUser.GetPreferredCurrencyAsync(ct);

        var categoryTotals = await _transactionRepo.GetSpendingByCategoryAsync(
            userId.Value, from, to, ct);

        var grandTotal = categoryTotals.Sum(c => c.Total);
        if (grandTotal == 0m) return [];
        var categories = await CategoryPresentationSnapshot.LoadAsync(
            _categoryPresentation,
            [TransactionType.Expense],
            ct);

        return categoryTotals
            .OrderByDescending(c => c.Total)
            .Select(c =>
            {
                var presentation = categories.Resolve(TransactionType.Expense, c.Category);
                return new CategorySummaryDto(
                    c.Category,
                    presentation.DisplayName,
                    c.Total,
                    currency,
                    grandTotal > 0 ? (double)(c.Total / grandTotal) : 0,
                    presentation.ColorStart,
                    presentation.ColorEnd);
            })
            .ToList();
    }

    private static IReadOnlyList<string> GetLoadedTagNames(Transaction transaction)
        => transaction.TransactionTags
            .Where(transactionTag => transactionTag.Tag is not null)
            .Select(transactionTag => transactionTag.Tag.Name)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static IReadOnlyList<TransactionSplitDto> GetLoadedSplits(
        Transaction transaction,
        CategoryPresentationSnapshot categories)
        => transaction.Splits
            .OrderBy(split => split.SortOrder)
            .Select(split => new TransactionSplitDto(
                split.Id,
                split.Category,
                categories.Resolve(transaction.TransactionType, split.Category).DisplayName,
                split.Amount,
                split.SortOrder))
            .ToList();

    private async Task<Tag> GetOrCreateTagAsync(string name, CancellationToken ct)
    {
        var tag = await _tagRepo.GetByNameAsync(name, ct);
        if (tag is not null) return tag;

        tag = new Tag
        {
            Id = Guid.NewGuid(),
            Name = name,
        };
        await _tagRepo.AddAsync(tag, ct);
        return tag;
    }

    private async Task<Account> ValidateLedgerAccountsAsync(
        Guid sourceAccountId,
        TransactionType type,
        Guid? destinationAccountId,
        CancellationToken ct,
        bool allowArchived = false)
    {
        if (sourceAccountId == Guid.Empty)
            throw new ArgumentException("A source account is required.", nameof(sourceAccountId));
        if (!Enum.IsDefined(type))
            throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown transaction type.");

        var userId = await _currentUser.GetUserIdAsync(ct)
            ?? throw new InvalidOperationException("No user profile found. Complete onboarding first.");
        var sourceAccount = await _accountRepo.GetByIdAsync(sourceAccountId, ct)
            ?? throw new KeyNotFoundException($"Account {sourceAccountId} not found.");

        EnsureOwnedAccount(sourceAccount, userId, "source", allowArchived);

        if (type != TransactionType.Transfer)
        {
            if (destinationAccountId.HasValue)
                throw new ArgumentException(
                    "Only transfers may specify a destination account.",
                    nameof(destinationAccountId));
            return sourceAccount;
        }

        if (!destinationAccountId.HasValue)
            throw new ArgumentException(
                "A transfer requires a destination account.",
                nameof(destinationAccountId));
        if (destinationAccountId.Value == sourceAccountId)
            throw new ArgumentException(
                "Transfer source and destination accounts must differ.",
                nameof(destinationAccountId));

        var destinationAccount = await _accountRepo.GetByIdAsync(destinationAccountId.Value, ct)
            ?? throw new KeyNotFoundException($"Account {destinationAccountId.Value} not found.");
        EnsureOwnedAccount(destinationAccount, userId, "destination", allowArchived);

        if (destinationAccount.Currency != sourceAccount.Currency)
            throw new InvalidOperationException(
                "Transfers between accounts with different currencies require an explicit FX workflow.");

        return sourceAccount;
    }

    private static void EnsureOwnedAccount(
        Account account,
        Guid userId,
        string role,
        bool allowArchived)
    {
        if (account.UserId != userId)
            throw new UnauthorizedAccessException(
                $"The {role} account does not belong to the current profile.");
        if (account.IsArchived && !allowArchived)
            throw new InvalidOperationException($"The {role} account is archived.");
    }

    private static void EnsureCorrectable(Transaction transaction, string action)
    {
        if (transaction.ReversalOfTransactionId.HasValue)
            throw new InvalidOperationException("A reversal is immutable and cannot be changed.");
        if (transaction.ReversalTransaction is not null)
            throw new InvalidOperationException("This transaction already has correction evidence.");
        if (transaction.RecurringTransactionId.HasValue)
        {
            throw new InvalidOperationException(
                $"Confirmed cash-flow entries cannot be {action} here. Undo the latest occurrence from Cash Flow Automation.");
        }
        if (transaction.RecurringContribution is not null)
        {
            throw new InvalidOperationException(
                $"Recorded contributions are immutable ledger evidence and cannot be {action}.");
        }
        if (transaction.SubscriptionRenewal is not null)
        {
            throw new InvalidOperationException(
                $"Recorded subscription renewals are immutable ledger evidence and cannot be {action}.");
        }
        if (transaction.LoanEmiServicingEvent is not null)
        {
            throw new InvalidOperationException(
                $"Recorded loan payments are immutable ledger evidence and cannot be {action}.");
        }
        if (transaction.IsOpeningBalance)
        {
            throw new InvalidOperationException(
                $"Opening-balance transactions cannot be {action} separately from their account.");
        }
    }

    private DateTime GetCorrectionTimestamp(Transaction original)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        return now > original.CreatedAtUtc ? now : original.CreatedAtUtc.AddTicks(1);
    }

    private static Transaction CreateReversal(
        Transaction original,
        string correctionReason,
        DateTime recordedAtUtc)
    {
        var reversal = new Transaction
        {
            Id = Guid.NewGuid(),
            AccountId = original.AccountId,
            Amount = original.Amount,
            Currency = original.Currency,
            TransactionType = original.TransactionType,
            Category = original.Category,
            Note = original.Note,
            TransactionDate = original.TransactionDate,
            TransferToAccountId = original.TransferToAccountId,
            ReversalOfTransactionId = original.Id,
            CorrectionReason = correctionReason,
            CorrectionRecordedAtUtc = recordedAtUtc,
            CreatedAtUtc = recordedAtUtc,
        };
        foreach (var entry in LedgerEntryFactory.CreateReversal(original, reversal))
            reversal.LedgerEntries.Add(entry);
        foreach (var split in original.Splits.OrderBy(split => split.SortOrder))
        {
            reversal.Splits.Add(new TransactionSplit
            {
                Id = Guid.NewGuid(),
                TransactionId = reversal.Id,
                Category = split.Category,
                Amount = split.Amount,
                SortOrder = split.SortOrder,
                CreatedAtUtc = recordedAtUtc,
            });
        }
        return reversal;
    }

    private static void CopyTagLinks(Transaction source, Transaction destination)
    {
        foreach (var transactionTag in source.TransactionTags)
        {
            destination.TransactionTags.Add(new TransactionTag
            {
                TransactionId = destination.Id,
                TagId = transactionTag.TagId,
            });
        }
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

    private static IReadOnlyList<TransactionSplitInput> NormalizeSplits(
        decimal transactionAmount,
        TransactionType type,
        IReadOnlyList<TransactionSplitInput>? splits)
    {
        if (splits is null || splits.Count == 0)
            return [];
        if (type != TransactionType.Expense)
            throw new InvalidOperationException("Only expense transactions can use category splits.");
        if (splits.Count is < 2 or > MaximumSplitCount)
        {
            throw new ArgumentException(
                $"A split transaction requires between 2 and {MaximumSplitCount} allocations.",
                nameof(splits));
        }
        if (decimal.Round(transactionAmount, 2) != transactionAmount)
            throw new ArgumentException("A split transaction amount cannot exceed two decimal places.", nameof(transactionAmount));

        var normalized = new List<TransactionSplitInput>(splits.Count);
        var categories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var split in splits)
        {
            if (split.Amount <= 0m)
                throw new ArgumentException("Every split allocation must be greater than zero.", nameof(splits));
            if (decimal.Round(split.Amount, 2) != split.Amount)
                throw new ArgumentException("Split allocation amounts cannot exceed two decimal places.", nameof(splits));

            var category = ValidateText(split.Category, MaximumCategoryLength, nameof(splits));
            if (category.Equals(SplitCategory, StringComparison.OrdinalIgnoreCase) ||
                category.Equals("transfer", StringComparison.OrdinalIgnoreCase) ||
                category.Equals(OpeningBalanceTransactionFactory.Category, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Choose an ordinary expense category for every split allocation.", nameof(splits));
            }
            if (!categories.Add(category))
                throw new ArgumentException("Each split allocation must use a different category.", nameof(splits));

            normalized.Add(new TransactionSplitInput(category, split.Amount));
        }

        if (normalized.Sum(split => split.Amount) != transactionAmount)
            throw new ArgumentException("Split allocations must add up exactly to the transaction amount.", nameof(splits));

        return normalized;
    }

    private static void AddSplitRows(
        Transaction transaction,
        IReadOnlyList<TransactionSplitInput> splits)
    {
        for (var index = 0; index < splits.Count; index++)
        {
            transaction.Splits.Add(new TransactionSplit
            {
                Id = Guid.NewGuid(),
                TransactionId = transaction.Id,
                Category = splits[index].Category,
                Amount = splits[index].Amount,
                SortOrder = index,
                CreatedAtUtc = transaction.CreatedAtUtc,
            });
        }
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

    private static IReadOnlyList<string> NormalizeTags(IEnumerable<string>? tagNames)
    {
        if (tagNames is null)
            return [];

        var normalized = new List<string>();
        var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tagName in tagNames)
        {
            var value = CanonicalLabelPolicy.Normalize(tagName, nameof(tagNames));
            if (unique.Add(value))
                normalized.Add(value);
        }

        return normalized;
    }

    private static TransactionDto MapToDto(
        Transaction tx,
        string accountName,
        IReadOnlyList<string> tagNames,
        string? transferAccountName,
        CategoryPresentationSnapshot categories)
    {
        var presentation = categories.Resolve(tx.TransactionType, tx.Category);
        var statementRow = tx.StatementImportRows
            .OrderByDescending(row => row.CreatedAtUtc)
            .ThenByDescending(row => row.RowNumber)
            .FirstOrDefault();
        var reviewSourceRow = tx.StatementReviewDecisions
            .OrderByDescending(decision => decision.RecordedAtUtc)
            .ThenByDescending(decision => decision.Id)
            .Select(decision => decision.StatementImportRow)
            .FirstOrDefault();
        var statementReference = statementRow?.SourceReference ?? reviewSourceRow?.SourceReference;
        return new TransactionDto(
            tx.Id,
            tx.AccountId,
            accountName,
            tx.Amount,
            tx.Currency,
            tx.TransactionType,
            tx.Category,
            presentation.DisplayName,
            tx.Note,
            tx.TransactionDate,
            tagNames,
            tx.RecurringTransactionId.HasValue,
            tx.TransferToAccountId,
            transferAccountName,
            tx.IsOpeningBalance,
            tx.RecurringContribution is not null,
            tx.SubscriptionRenewal is not null,
            tx.LoanEmiServicingEvent is not null,
            tx.ReversalOfTransactionId.HasValue,
            tx.SupersedesTransactionId.HasValue,
            tx.ReversalTransaction is not null && tx.ReplacementTransaction is not null,
            tx.ReversalTransaction is not null && tx.ReplacementTransaction is null,
            tx.CorrectionReason ?? tx.ReversalTransaction?.CorrectionReason,
            tx.CorrectionRecordedAtUtc ?? tx.ReversalTransaction?.CorrectionRecordedAtUtc,
            GetLoadedSplits(tx, categories),
            statementReference is not null,
            statementReference);
    }

    private static void ReplaceLedgerEntries(Transaction transaction)
    {
        transaction.LedgerEntries.Clear();
        foreach (var entry in LedgerEntryFactory.Create(transaction))
            transaction.LedgerEntries.Add(entry);
    }
}
