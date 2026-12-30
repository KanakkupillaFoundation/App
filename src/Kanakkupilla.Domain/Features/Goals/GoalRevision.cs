using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>Immutable snapshot of one goal-definition change.</summary>
public sealed class GoalRevision
{
    public Guid Id { get; set; }
    public Guid GoalId { get; set; }
    public Guid UserId { get; set; }
    public int Sequence { get; set; }
    public GoalRevisionKind RevisionKind { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal TargetAmount { get; set; }
    public decimal ManualSavedAmount { get; set; }
    public Currency Currency { get; set; } = Currency.INR;
    public DateOnly StartDate { get; set; }
    public DateOnly? TargetDate { get; set; }
    public string? IconKey { get; set; }
    public bool IsArchived { get; set; }
    public DateOnly EffectiveFromDate { get; set; }
    public DateTime RecordedAtUtc { get; set; }

    public Goal Goal { get; set; } = null!;
}
