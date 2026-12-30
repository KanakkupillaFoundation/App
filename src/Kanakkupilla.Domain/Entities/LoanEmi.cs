using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// A loan EMI tracked locally for cash-flow planning and payoff guidance.
/// </summary>
public sealed class LoanEmi
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? DebitAccountId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal PrincipalAmount { get; set; }
    public decimal OutstandingAmount { get; set; }
    public decimal EmiAmount { get; set; }
    public decimal AnnualInterestRate { get; set; }
    public int OriginalTenureMonths { get; set; }
    public int RemainingMonths { get; set; }
    public int DueDayOfMonth { get; set; } = 1;
    public Currency Currency { get; set; } = Currency.INR;
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public DateOnly? ClosureDate { get; set; }
    public LoanClosureKind? ClosureKind { get; set; }
    public string? ClosureReason { get; set; }
    public DateTime? ClosedAtUtc { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsArchived { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastModifiedAtUtc { get; set; }

    public User User { get; set; } = null!;
    public Account? DebitAccount { get; set; }
    public ICollection<RecurringOccurrenceSkip> SkippedOccurrences { get; set; } = new List<RecurringOccurrenceSkip>();
    public ICollection<LoanEmiServicingEvent> ServicingEvents { get; set; } = new List<LoanEmiServicingEvent>();
}
