using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// A planned recurring saving allocation, usually into an emergency or reserve account.
/// </summary>
public sealed class RecurringSaving
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? SourceAccountId { get; set; }
    public Guid? BankAccountId { get; set; }
    public string Name { get; set; } = string.Empty;
    public SavingInstrumentType InstrumentType { get; set; } = SavingInstrumentType.SavingsAccount;
    public Guid? GoalId { get; set; }
    public decimal? ExpectedAnnualReturnPercent { get; set; }
    public decimal Amount { get; set; }
    public Currency Currency { get; set; } = Currency.INR;
    public int EveryNMonths { get; set; } = 1;
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsArchived { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastModifiedAtUtc { get; set; }

    public User User { get; set; } = null!;
    public Account? SourceAccount { get; set; }
    public Account? BankAccount { get; set; }
    public Goal? Goal { get; set; }
    public ICollection<RecurringContribution> Contributions { get; set; } = new List<RecurringContribution>();
    public ICollection<RecurringOccurrenceSkip> SkippedOccurrences { get; set; } = new List<RecurringOccurrenceSkip>();
}
