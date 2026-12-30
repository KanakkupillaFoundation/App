namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// A person in the local household plan. Used to group income, accounts, and responsibilities.
/// </summary>
public sealed class HouseholdMember
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IsArchived { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastModifiedAtUtc { get; set; }

    public User User { get; set; } = null!;
}
