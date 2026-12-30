namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// Local audit entry for privacy-sensitive setup, settings, and data operations.
/// </summary>
public sealed class AuditLogEntry
{
    public Guid Id { get; set; }
    public Guid? UserId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public Guid? EntityId { get; set; }
    public string Summary { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public User? User { get; set; }
}
