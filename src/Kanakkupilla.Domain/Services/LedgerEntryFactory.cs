using Kanakkupilla.Domain.Entities;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Services;

/// <summary>
/// Creates the canonical account postings for a transaction aggregate.
/// </summary>
public static class LedgerEntryFactory
{
    public static IReadOnlyList<LedgerEntry> Create(Transaction transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(transaction.Amount);

        return transaction.TransactionType switch
        {
            TransactionType.Income =>
            [
                CreateEntry(transaction, transaction.AccountId, LedgerDirection.Credit),
            ],
            TransactionType.Expense =>
            [
                CreateEntry(transaction, transaction.AccountId, LedgerDirection.Debit),
            ],
            TransactionType.Investment =>
            [
                CreateEntry(transaction, transaction.AccountId, LedgerDirection.Debit),
            ],
            TransactionType.Transfer when transaction.TransferToAccountId.HasValue &&
                                          transaction.TransferToAccountId != transaction.AccountId =>
            [
                CreateEntry(transaction, transaction.AccountId, LedgerDirection.Debit),
                CreateEntry(
                    transaction,
                    transaction.TransferToAccountId.Value,
                    LedgerDirection.Credit),
            ],
            TransactionType.Transfer => throw new ArgumentException(
                "A transfer requires a distinct destination account.",
                nameof(transaction)),
            _ => throw new ArgumentOutOfRangeException(
                nameof(transaction),
                transaction.TransactionType,
                "Unknown transaction type."),
        };
    }

    /// <summary>
    /// Creates an exact counter-posting while retaining the original transaction's type and
    /// category for audit and reporting provenance.
    /// </summary>
    public static IReadOnlyList<LedgerEntry> CreateReversal(
        Transaction original,
        Transaction reversal)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(reversal);
        if (reversal.ReversalOfTransactionId != original.Id ||
            reversal.Amount != original.Amount ||
            reversal.Currency != original.Currency ||
            reversal.TransactionType != original.TransactionType ||
            reversal.AccountId != original.AccountId ||
            reversal.TransferToAccountId != original.TransferToAccountId)
        {
            throw new ArgumentException(
                "A reversal must preserve the original transaction's financial snapshot.",
                nameof(reversal));
        }

        return original.TransactionType switch
        {
            TransactionType.Income =>
            [
                CreateEntry(reversal, reversal.AccountId, LedgerDirection.Debit),
            ],
            TransactionType.Expense or TransactionType.Investment =>
            [
                CreateEntry(reversal, reversal.AccountId, LedgerDirection.Credit),
            ],
            TransactionType.Transfer when reversal.TransferToAccountId.HasValue &&
                                          reversal.TransferToAccountId != reversal.AccountId =>
            [
                CreateEntry(reversal, reversal.AccountId, LedgerDirection.Credit),
                CreateEntry(
                    reversal,
                    reversal.TransferToAccountId.Value,
                    LedgerDirection.Debit),
            ],
            TransactionType.Transfer => throw new ArgumentException(
                "A transfer reversal requires a distinct destination account.",
                nameof(reversal)),
            _ => throw new ArgumentOutOfRangeException(
                nameof(original),
                original.TransactionType,
                "Unknown transaction type."),
        };
    }

    private static LedgerEntry CreateEntry(
        Transaction transaction,
        Guid accountId,
        LedgerDirection direction)
        => new()
        {
            Id = Guid.NewGuid(),
            TransactionId = transaction.Id,
            AccountId = accountId,
            Direction = direction,
            Amount = transaction.Amount,
            Currency = transaction.Currency,
            CreatedAtUtc = transaction.CreatedAtUtc,
        };
}
