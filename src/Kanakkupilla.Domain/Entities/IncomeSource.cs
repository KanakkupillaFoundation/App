using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// A predictable local income stream such as salary, rent, pension, or freelance income.
/// </summary>
public sealed class IncomeSource
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? OwnerId { get; set; }
    public Guid? CreditAccountId { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>The net cash amount credited to the linked account.</summary>
    public decimal Amount { get; set; }
    /// <summary>The user-recorded gross income before tax and other deductions, when known.</summary>
    public decimal? GrossAmount { get; set; }
    /// <summary>The user-recorded tax withheld at source, when known.</summary>
    public decimal? TaxWithheldAmount { get; set; }
    public Currency Currency { get; set; } = Currency.INR;
    public Frequency Frequency { get; set; } = Frequency.Monthly;
    public int EveryNMonths { get; set; } = 1;
    public int? ExpectedDayOfMonth { get; set; }
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastModifiedAtUtc { get; set; }

    public User User { get; set; } = null!;
    public HouseholdMember? Owner { get; set; }
    public Account? CreditAccount { get; set; }
}
