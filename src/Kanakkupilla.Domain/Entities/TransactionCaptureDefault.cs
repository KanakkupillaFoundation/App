using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// Local presentation preference for the last confirmed account and category of one transaction
/// type. It is never financial evidence and cannot create a ledger entry by itself.
/// </summary>
public sealed class TransactionCaptureDefault
{
    public Guid UserId { get; set; }
    public TransactionType TransactionType { get; set; }
    public Guid AccountId { get; set; }
    public string Category { get; set; } = string.Empty;
    public Guid? TransferToAccountId { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public User User { get; set; } = null!;
    public Account Account { get; set; } = null!;
    public Account? TransferToAccount { get; set; }
}
