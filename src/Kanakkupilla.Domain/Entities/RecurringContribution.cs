using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// Immutable evidence that one investment or saving occurrence was recorded in the canonical ledger.
/// </summary>
public sealed class RecurringContribution
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? RecurringInvestmentId { get; set; }
    public Guid? RecurringSavingId { get; set; }
    public Guid TransactionId { get; set; }
    public DateOnly OccurrenceDate { get; set; }
    public decimal Amount { get; set; }
    public Currency Currency { get; set; } = Currency.INR;
    public Guid? GoalId { get; set; }
    public string? GoalName { get; set; }
    public decimal? GoalAmount { get; set; }
    public Currency? GoalCurrency { get; set; }
    public decimal? SourceRateToInr { get; set; }
    public decimal? GoalRateToInr { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public User User { get; set; } = null!;
    public RecurringInvestment? RecurringInvestment { get; set; }
    public RecurringSaving? RecurringSaving { get; set; }
    public Transaction Transaction { get; set; } = null!;
    public Goal? Goal { get; set; }
}
