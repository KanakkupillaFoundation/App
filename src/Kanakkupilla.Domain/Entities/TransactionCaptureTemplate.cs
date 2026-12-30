using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// User-named local shortcut for primary transaction fields. Applying a template only fills the
/// capture form; explicit review and confirmation are still required to write financial evidence.
/// </summary>
public sealed class TransactionCaptureTemplate
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public TransactionType TransactionType { get; set; }
    public Guid AccountId { get; set; }
    public string Category { get; set; } = string.Empty;
    public Guid? TransferToAccountId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastModifiedAtUtc { get; set; }

    public User User { get; set; } = null!;
    public Account Account { get; set; } = null!;
    public Account? TransferToAccount { get; set; }
}
