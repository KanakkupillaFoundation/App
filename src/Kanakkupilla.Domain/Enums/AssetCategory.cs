namespace Kanakkupilla.Domain.Enums;

/// <summary>
/// Household asset classes used for balance-sheet grouping and reporting.
/// Cash accounts remain first-class accounts and are not duplicated as assets.
/// </summary>
public enum AssetCategory
{
    RealEstate = 0,
    Vehicle = 1,
    GoldAndJewellery = 2,
    Investment = 3,
    Retirement = 4,
    Business = 5,
    Collectible = 6,
    Other = 7,
}
