using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// A recurring household expense such as rent, utilities, school fees, or insurance.
/// </summary>
public sealed class RecurringExpense
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? AccountId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = "household";
    public decimal Amount { get; set; }
    public Currency Currency { get; set; } = Currency.INR;
    public Frequency Frequency { get; set; } = Frequency.Monthly;
    public int EveryNMonths { get; set; } = 1;
    public int? DueDayOfMonth { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsArchived { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastModifiedAtUtc { get; set; }

    public User User { get; set; } = null!;
    public Account? Account { get; set; }
    public ICollection<RecurringOccurrenceSkip> SkippedOccurrences { get; set; } = new List<RecurringOccurrenceSkip>();
}
