using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// A single financial transaction (expense, income, or transfer).
/// Core entity of the personal finance system.
/// Amount is always stored as a positive value; <see cref="TransactionType"/> determines direction.
/// </summary>
public sealed class Transaction
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }

    /// <summary>Always positive. Direction determined by <see cref="TransactionType"/>.</summary>
    public decimal Amount { get; set; }

    public Currency Currency { get; set; } = Currency.INR;
    public TransactionType TransactionType { get; set; }

    /// <summary>Machine-readable category key (e.g., "food", "rent", "salary").</summary>
    public string Category { get; set; } = string.Empty;

    /// <summary>Optional user-provided description or payee name.</summary>
    public string? Note { get; set; }

    /// <summary>Date the transaction occurred (not necessarily when it was recorded).</summary>
    public DateOnly TransactionDate { get; set; }

    /// <summary>When this record was created in the database.</summary>
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? LastModifiedAtUtc { get; set; }

    /// <summary>
    /// If this is a transfer, the destination account.
    /// Null for income/expense transactions.
    /// </summary>
    public Guid? TransferToAccountId { get; set; }

    /// <summary>
    /// Reference to the recurring rule that generated this transaction, if any.
    /// Null for manually-entered transactions.
    /// </summary>
    public Guid? RecurringTransactionId { get; set; }

    // Navigation properties
    public Account Account { get; set; } = null!;
    public Account? TransferToAccount { get; set; }
    public RecurringTransaction? RecurringTransaction { get; set; }
    public ICollection<TransactionTag> TransactionTags { get; set; } = new List<TransactionTag>();
}
