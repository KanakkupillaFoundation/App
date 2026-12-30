namespace Kanakkupilla.Domain.Entities;

/// <summary>
/// A member's beneficial share of an asset. A null member represents the primary profile.
/// Shares describe ownership but never multiply household net-worth totals.
/// </summary>
public sealed class AssetOwnership
{
    private AssetOwnership() { }

    public Guid Id { get; private set; }
    public Guid AssetId { get; private set; }
    public Guid? HouseholdMemberId { get; private set; }
    public decimal SharePercentage { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    public Asset Asset { get; private set; } = null!;
    public HouseholdMember? HouseholdMember { get; private set; }

    public static AssetOwnership Create(
        Guid assetId,
        Guid? householdMemberId,
        decimal sharePercentage,
        DateTime createdAtUtc)
    {
        if (assetId == Guid.Empty) throw new ArgumentException("An asset is required.", nameof(assetId));
        if (householdMemberId == Guid.Empty)
            throw new ArgumentException("A household member identifier cannot be empty.", nameof(householdMemberId));
        ValidateSharePercentage(sharePercentage);

        return new AssetOwnership
        {
            Id = Guid.NewGuid(),
            AssetId = assetId,
            HouseholdMemberId = householdMemberId,
            SharePercentage = sharePercentage,
            CreatedAtUtc = createdAtUtc.Kind == DateTimeKind.Utc ? createdAtUtc : createdAtUtc.ToUniversalTime(),
        };
    }

    public static void ValidateSharePercentage(decimal sharePercentage)
    {
        if (sharePercentage <= 0m || sharePercentage > 100m)
            throw new ArgumentOutOfRangeException(nameof(sharePercentage), "Ownership must be greater than 0 and at most 100 percent.");
        if (decimal.Round(sharePercentage, 4, MidpointRounding.AwayFromZero) != sharePercentage)
            throw new ArgumentOutOfRangeException(nameof(sharePercentage), "Ownership cannot have more than four decimal places.");
    }
}
