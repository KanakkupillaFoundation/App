using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// A planned recurring investment such as SIP, RD, NPS, bond contribution, or broker transfer.
/// </summary>
public sealed class RecurringInvestment
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? DebitAccountId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string AssetClass { get; set; } = "investment";
    public InvestmentInstrumentType InstrumentType { get; set; } = InvestmentInstrumentType.Other;
    public string InstrumentName { get; set; } = string.Empty;
    public Guid? AssetId { get; set; }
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
    public Account? DebitAccount { get; set; }
    public Asset? Asset { get; set; }
    public Goal? Goal { get; set; }
    public ICollection<RecurringContribution> Contributions { get; set; } = new List<RecurringContribution>();
    public ICollection<RecurringOccurrenceSkip> SkippedOccurrences { get; set; } = new List<RecurringOccurrenceSkip>();
}
