using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>Immutable before/after evidence for one local loan-servicing action.</summary>
public sealed class LoanEmiServicingEvent
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid LoanEmiId { get; set; }
    public Guid? TransactionId { get; set; }
    public LoanEmiEventType EventType { get; set; }
    public DateOnly EffectiveDate { get; set; }
    public decimal? PaymentAmount { get; set; }
    public decimal? PrincipalComponent { get; set; }
    public decimal? InterestComponent { get; set; }
    public LoanPrepaymentStrategy? PrepaymentStrategy { get; set; }
    public LoanRateChangeStrategy? RateChangeStrategy { get; set; }
    public decimal PreviousOutstandingAmount { get; set; }
    public decimal NewOutstandingAmount { get; set; }
    public decimal PreviousAnnualInterestRate { get; set; }
    public decimal NewAnnualInterestRate { get; set; }
    public decimal PreviousEmiAmount { get; set; }
    public decimal NewEmiAmount { get; set; }
    public int PreviousRemainingMonths { get; set; }
    public int NewRemainingMonths { get; set; }
    public bool PreviousIsActive { get; set; }
    public bool NewIsActive { get; set; }
    public string Note { get; set; } = string.Empty;
    public DateTime RecordedAtUtc { get; set; } = DateTime.UtcNow;

    public User User { get; set; } = null!;
    public LoanEmi LoanEmi { get; set; } = null!;
    public Transaction? Transaction { get; set; }
}
