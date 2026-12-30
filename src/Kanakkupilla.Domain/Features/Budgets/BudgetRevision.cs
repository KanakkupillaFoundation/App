using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// Immutable snapshot of one budget definition change.
/// </summary>
public sealed class BudgetRevision
{
    public Guid Id { get; set; }
    public Guid BudgetId { get; set; }
    public Guid UserId { get; set; }
    public int Sequence { get; set; }
    public BudgetRevisionKind RevisionKind { get; set; }
    public string Category { get; set; } = string.Empty;
    public decimal LimitAmount { get; set; }
    public Currency Currency { get; set; } = Currency.INR;
    public Frequency Frequency { get; set; } = Frequency.Monthly;
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public bool IsActive { get; set; }
    public DateOnly EffectiveFromDate { get; set; }
    public DateTime RecordedAtUtc { get; set; }

    public Budget Budget { get; set; } = null!;
}
