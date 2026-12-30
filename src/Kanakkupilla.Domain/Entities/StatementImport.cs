using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// Immutable evidence for one user-confirmed, locally reconciled statement file.
/// </summary>
public sealed class StatementImport
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid AccountId { get; set; }
    public string SourceFileName { get; set; } = string.Empty;
    public string ContentSha256 { get; set; } = string.Empty;
    public string SchemaVersion { get; set; } = string.Empty;
    public Currency Currency { get; set; } = Currency.INR;
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public decimal OpeningBalance { get; set; }
    public decimal ClosingBalance { get; set; }
    public decimal StatementCredits { get; set; }
    public decimal StatementDebits { get; set; }
    public DateTime ImportedAtUtc { get; set; }

    public User User { get; set; } = null!;
    public Account Account { get; set; } = null!;
    public ICollection<StatementImportRow> Rows { get; set; } = new List<StatementImportRow>();
}
