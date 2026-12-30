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

    /// <summary>
    /// True only for the immutable transaction generated from an account's declared opening balance.
    /// Opening balances are balance-sheet provenance, not reportable income or spending.
    /// </summary>
    public bool IsOpeningBalance { get; set; }

    /// <summary>
    /// Set only on an immutable counter-entry that exactly reverses this referenced transaction.
    /// </summary>
    public Guid? ReversalOfTransactionId { get; set; }

    /// <summary>
    /// Set only on an immutable replacement entry created by correcting this referenced transaction.
    /// </summary>
    public Guid? SupersedesTransactionId { get; set; }

    /// <summary>User-provided reason preserved on appended correction evidence.</summary>
    public string? CorrectionReason { get; set; }

    /// <summary>UTC instant shared by the reversal and optional replacement.</summary>
    public DateTime? CorrectionRecordedAtUtc { get; set; }

    // Navigation properties
    public Account Account { get; set; } = null!;
    public Account? TransferToAccount { get; set; }
    public RecurringTransaction? RecurringTransaction { get; set; }
    public RecurringContribution? RecurringContribution { get; set; }
    public SubscriptionRenewal? SubscriptionRenewal { get; set; }
    public LoanEmiServicingEvent? LoanEmiServicingEvent { get; set; }
    public Transaction? ReversalOfTransaction { get; set; }
    public Transaction? ReversalTransaction { get; set; }
    public Transaction? SupersededTransaction { get; set; }
    public Transaction? ReplacementTransaction { get; set; }
    public ICollection<TransactionTag> TransactionTags { get; set; } = new List<TransactionTag>();
    public ICollection<TransactionSplit> Splits { get; set; } = new List<TransactionSplit>();
    public ICollection<LedgerEntry> LedgerEntries { get; set; } = new List<LedgerEntry>();
    public ICollection<StatementImportRow> StatementImportRows { get; set; } = new List<StatementImportRow>();
    public ICollection<StatementReviewDecision> StatementReviewDecisions { get; set; } =
        new List<StatementReviewDecision>();
}
