using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// Local editable currency conversion rate into INR.
/// </summary>
public sealed class ExchangeRate
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Currency Currency { get; set; } = Currency.INR;
    public decimal RateToInr { get; set; } = 1m;
    public string Notes { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public User User { get; set; } = null!;
}
