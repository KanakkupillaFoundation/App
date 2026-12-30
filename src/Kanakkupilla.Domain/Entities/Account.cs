using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// A financial account (bank a/c, wallet, cash, credit card, FD, etc.).
/// Balance is derived from canonical ledger postings. <see cref="InitialBalance"/> preserves the
/// declared setup value that must match the immutable opening-balance transaction.
/// Stores local financial metadata without online-banking credentials.
/// </summary>
public sealed class Account
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? OwnerId { get; set; }
    public string Name { get; set; } = string.Empty;
    public AccountType AccountType { get; set; }
    public Currency Currency { get; set; } = Currency.INR;

    /// <summary>
    /// Declared starting balance retained as account metadata. The canonical balance movement is
    /// represented by one opening-balance transaction and its ledger posting.
    /// </summary>
    public decimal InitialBalance { get; set; }

    /// <summary>Optional icon key for UI theming (resolved by the generated host category map and shared icons).</summary>
    public string? IconKey { get; set; }

    /// <summary>
    /// Optional local alert boundaries in the account currency. These values never replace or
    /// adjust the canonical ledger balance.
    /// </summary>
    public decimal? MinimumBalanceThreshold { get; set; }
    public decimal? MaximumBalanceThreshold { get; set; }

    public bool IsArchived { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastModifiedAtUtc { get; set; }

    /// <summary>Display order for the accounts list (lower = higher).</summary>
    public int SortOrder { get; set; }

    // Navigation properties
    public User User { get; set; } = null!;
    public HouseholdMember? Owner { get; set; }
    public ICollection<Transaction> Transactions { get; set; } = new List<Transaction>();
    public ICollection<LedgerEntry> LedgerEntries { get; set; } = new List<LedgerEntry>();
    public ICollection<StatementImport> StatementImports { get; set; } = new List<StatementImport>();
    public ICollection<StatementImportRow> StatementImportRows { get; set; } = new List<StatementImportRow>();
}
