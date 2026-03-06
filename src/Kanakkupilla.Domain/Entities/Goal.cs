using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// A savings goal (e.g., "Emergency Fund ₹1,00,000", "Vacation ₹50,000").
/// Progress is tracked against a target amount and optional deadline.
/// </summary>
public sealed class Goal
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Name { get; set; } = string.Empty;

    /// <summary>Target amount to save (always positive).</summary>
    public decimal TargetAmount { get; set; }

    /// <summary>Amount saved so far (updated when user logs goal contributions).</summary>
    public decimal SavedAmount { get; set; }

    public Currency Currency { get; set; } = Currency.INR;

    /// <summary>Optional target date to reach the goal.</summary>
    public DateOnly? TargetDate { get; set; }

    /// <summary>Optional icon key for UI display.</summary>
    public string? IconKey { get; set; }

    public bool IsCompleted { get; set; }
    public bool IsArchived { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastModifiedAtUtc { get; set; }

    // Navigation properties
    public User User { get; set; } = null!;
}
