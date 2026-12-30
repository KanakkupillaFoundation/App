namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// Immutable evidence that one expected occurrence was intentionally skipped.
/// </summary>
public sealed class RecurringOccurrenceSkip
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public DateOnly OccurrenceDate { get; set; }
    public string Reason { get; set; } = "Skipped by user";
    public DateTime SkippedAtUtc { get; set; } = DateTime.UtcNow;
    public Guid? LoanEmiId { get; set; }
    public Guid? SubscriptionId { get; set; }
    public Guid? RecurringExpenseId { get; set; }
    public Guid? RecurringInvestmentId { get; set; }
    public Guid? RecurringSavingId { get; set; }

    public User User { get; set; } = null!;
    public LoanEmi? LoanEmi { get; set; }
    public Subscription? Subscription { get; set; }
    public RecurringExpense? RecurringExpense { get; set; }
    public RecurringInvestment? RecurringInvestment { get; set; }
    public RecurringSaving? RecurringSaving { get; set; }
}
