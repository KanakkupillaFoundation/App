using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// A household liability tracked independently from payment schedules. It may link to
/// an EMI for its live outstanding balance and to the asset that secures the debt.
/// </summary>
public sealed class Liability
{
    private Liability() { }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public Guid? SecuredAssetId { get; private set; }
    public Guid? LoanEmiId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public LiabilityCategory Category { get; private set; }
    public decimal OutstandingAmount { get; private set; }
    public Currency Currency { get; private set; }
    public decimal AnnualInterestRate { get; private set; }
    public string? Notes { get; private set; }
    public bool IsArchived { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? LastModifiedAtUtc { get; private set; }

    public User User { get; private set; } = null!;
    public Asset? SecuredAsset { get; private set; }
    public LoanEmi? LoanEmi { get; private set; }

    public static Liability Create(
        Guid userId,
        string name,
        LiabilityCategory category,
        decimal outstandingAmount,
        Currency currency,
        decimal annualInterestRate,
        Guid? securedAssetId,
        Guid? loanEmiId,
        string? notes,
        DateTime createdAtUtc)
    {
        if (userId == Guid.Empty) throw new ArgumentException("A user is required.", nameof(userId));

        var liability = new Liability
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            CreatedAtUtc = EnsureUtc(createdAtUtc),
        };
        liability.Apply(name, category, outstandingAmount, currency, annualInterestRate, securedAssetId, loanEmiId, notes);
        return liability;
    }

    public void UpdateDetails(
        string name,
        LiabilityCategory category,
        decimal outstandingAmount,
        Currency currency,
        decimal annualInterestRate,
        Guid? securedAssetId,
        Guid? loanEmiId,
        string? notes,
        DateTime modifiedAtUtc)
    {
        Apply(name, category, outstandingAmount, currency, annualInterestRate, securedAssetId, loanEmiId, notes);
        LastModifiedAtUtc = EnsureUtc(modifiedAtUtc);
    }

    public void Archive(DateTime modifiedAtUtc)
    {
        IsArchived = true;
        LastModifiedAtUtc = EnsureUtc(modifiedAtUtc);
    }

    private void Apply(
        string name,
        LiabilityCategory category,
        decimal outstandingAmount,
        Currency currency,
        decimal annualInterestRate,
        Guid? securedAssetId,
        Guid? loanEmiId,
        string? notes)
    {
        if (!Enum.IsDefined(category)) throw new ArgumentOutOfRangeException(nameof(category));
        if (!Enum.IsDefined(currency)) throw new ArgumentOutOfRangeException(nameof(currency));
        if (outstandingAmount < 0m)
            throw new ArgumentOutOfRangeException(nameof(outstandingAmount), "Outstanding amount cannot be negative.");
        if (annualInterestRate < 0m || annualInterestRate > 100m)
            throw new ArgumentOutOfRangeException(nameof(annualInterestRate), "Interest rate must be between 0 and 100.");
        if (securedAssetId == Guid.Empty)
            throw new ArgumentException("A secured asset identifier cannot be empty.", nameof(securedAssetId));
        if (loanEmiId == Guid.Empty)
            throw new ArgumentException("A loan EMI identifier cannot be empty.", nameof(loanEmiId));

        Name = NormalizeRequired(name, 100, nameof(name));
        Category = category;
        OutstandingAmount = decimal.Round(outstandingAmount, 2, MidpointRounding.AwayFromZero);
        Currency = currency;
        AnnualInterestRate = decimal.Round(annualInterestRate, 4, MidpointRounding.AwayFromZero);
        SecuredAssetId = securedAssetId;
        LoanEmiId = loanEmiId;
        Notes = NormalizeOptional(notes, 500, nameof(notes));
    }

    private static string NormalizeRequired(string value, int maximumLength, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);
        var normalized = value.Trim();
        if (normalized.Length > maximumLength)
            throw new ArgumentException($"Value cannot exceed {maximumLength} characters.", parameterName);
        return normalized;
    }

    private static string? NormalizeOptional(string? value, int maximumLength, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalized = value.Trim();
        if (normalized.Length > maximumLength)
            throw new ArgumentException($"Value cannot exceed {maximumLength} characters.", parameterName);
        return normalized;
    }

    private static DateTime EnsureUtc(DateTime value)
        => value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime();
}
