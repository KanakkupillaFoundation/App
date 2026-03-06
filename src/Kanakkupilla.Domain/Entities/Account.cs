using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// A financial account (bank a/c, wallet, cash, credit card, FD, etc.).
/// Balance is derived from transactions — <see cref="InitialBalance"/> is the seed value.
/// No bank credentials or sensitive data stored (DPDPA 2023 compliant).
/// </summary>
public sealed class Account
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Name { get; set; } = string.Empty;
    public AccountType AccountType { get; set; }
    public Currency Currency { get; set; } = Currency.INR;

    /// <summary>
    /// Starting balance when the account is first added.
    /// All subsequent balance changes come from <see cref="Transaction"/> records.
    /// </summary>
    public decimal InitialBalance { get; set; }

    /// <summary>Optional icon key for UI theming (maps to CategoryIcons.axaml).</summary>
    public string? IconKey { get; set; }

    public bool IsArchived { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastModifiedAtUtc { get; set; }

    /// <summary>Display order for the accounts list (lower = higher).</summary>
    public int SortOrder { get; set; }

    // Navigation properties
    public User User { get; set; } = null!;
    public ICollection<Transaction> Transactions { get; set; } = new List<Transaction>();
}
