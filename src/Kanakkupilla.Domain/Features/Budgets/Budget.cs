using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// A spending limit for a specific expense category over an anchored period.
/// </summary>
public sealed class Budget
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }

    /// <summary>Machine-readable category key (e.g., "food", "transport").</summary>
    public string Category { get; set; } = string.Empty;

    /// <summary>Budget limit amount (always positive, in user's preferred currency).</summary>
    public decimal LimitAmount { get; set; }

    public Currency Currency { get; set; } = Currency.INR;
    public Frequency Frequency { get; set; } = Frequency.Monthly;

    /// <summary>Start date of the budget period.</summary>
    public DateOnly StartDate { get; set; }

    /// <summary>
    /// Optional end date. Null means the budget repeats indefinitely
    /// according to <see cref="Frequency"/>.
    /// </summary>
    public DateOnly? EndDate { get; set; }

    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastModifiedAtUtc { get; set; }

    // Navigation properties
    public User User { get; set; } = null!;
    public ICollection<BudgetRevision> Revisions { get; set; } = new List<BudgetRevision>();
}
