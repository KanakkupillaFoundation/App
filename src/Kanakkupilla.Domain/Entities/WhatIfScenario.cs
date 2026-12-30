namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// A local what-if projection input set.
/// </summary>
public sealed class WhatIfScenario
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal MonthlyIncomeChange { get; set; }
    public decimal MonthlyExpenseChange { get; set; }
    public decimal OneTimeExpense { get; set; }
    public decimal ExtraEmiPayment { get; set; }
    public decimal ExtraSavings { get; set; }
    public int ProjectionMonths { get; set; } = 12;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastModifiedAtUtc { get; set; }

    public User User { get; set; } = null!;
}
