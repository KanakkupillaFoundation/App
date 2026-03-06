using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// Single-user profile for the personal finance app.
/// Stores display name, preferred currency, and creation timestamp.
/// No authentication — this is an offline-first, single-user app.
/// DPDPA 2023: No PII beyond display name (user-controlled, stored locally only).
/// </summary>
public sealed class User
{
    public Guid Id { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public Currency PreferredCurrency { get; set; } = Currency.INR;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastModifiedAtUtc { get; set; }

    // Navigation properties
    public ICollection<Account> Accounts { get; set; } = new List<Account>();
    public ICollection<Budget> Budgets { get; set; } = new List<Budget>();
    public ICollection<Goal> Goals { get; set; } = new List<Goal>();
}
