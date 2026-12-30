using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// A deterministic local alert generated from stored financial data.
/// </summary>
public sealed class FinancialAlert
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public AlertType AlertType { get; set; }
    public AlertSeverity Severity { get; set; } = AlertSeverity.Info;
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public DateOnly? DueDate { get; set; }
    public Guid? RelatedEntityId { get; set; }
    public bool IsRead { get; set; }
    public bool IsDismissed { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public User User { get; set; } = null!;
}
