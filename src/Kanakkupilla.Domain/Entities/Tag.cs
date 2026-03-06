namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// User-defined tag for labeling transactions (e.g., "wedding", "medical", "Diwali").
/// Tags provide flexible cross-category grouping beyond the fixed category system.
/// </summary>
public sealed class Tag
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;

    /// <summary>Optional hex color for UI display (e.g., "#FF5722").</summary>
    public string? ColorHex { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    // Navigation properties
    public ICollection<TransactionTag> TransactionTags { get; set; } = new List<TransactionTag>();
}
