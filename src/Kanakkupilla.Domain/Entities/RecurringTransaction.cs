using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// A reusable schedule template for recurring ledger activity.
/// The production cash-flow workflow presents due occurrences as suggestions and records a
/// <see cref="Transaction"/> only after explicit confirmation.
/// </summary>
public sealed class RecurringTransaction
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }

    /// <summary>Template amount for generated transactions.</summary>
    public decimal Amount { get; set; }

    public Currency Currency { get; set; } = Currency.INR;
    public TransactionType TransactionType { get; set; }
    public string Category { get; set; } = string.Empty;
    public string? Note { get; set; }
    public Frequency Frequency { get; set; }

    /// <summary>First occurrence date.</summary>
    public DateOnly StartDate { get; set; }

    /// <summary>Optional end date. Null means indefinite recurrence.</summary>
    public DateOnly? EndDate { get; set; }

    /// <summary>Date of the last recorded occurrence used by the scheduling cursor.</summary>
    public DateOnly? LastGeneratedDate { get; set; }

    /// <summary>
    /// Day of month for monthly/quarterly/yearly recurrence (1–28).
    /// Capped at 28 to avoid month-length edge cases.
    /// </summary>
    public int? DayOfMonth { get; set; }

    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastModifiedAtUtc { get; set; }

    // Navigation properties
    public Account Account { get; set; } = null!;
    public ICollection<Transaction> GeneratedTransactions { get; set; } = new List<Transaction>();
}
