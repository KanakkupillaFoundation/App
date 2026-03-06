namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// Many-to-many join entity between <see cref="Transaction"/> and <see cref="Tag"/>.
/// EF Core requires an explicit join entity for AOT/trimmer safety
/// (skip navigations use reflection internally).
/// </summary>
public sealed class TransactionTag
{
    public Guid TransactionId { get; set; }
    public Guid TagId { get; set; }

    // Navigation properties
    public Transaction Transaction { get; set; } = null!;
    public Tag Tag { get; set; } = null!;
}
