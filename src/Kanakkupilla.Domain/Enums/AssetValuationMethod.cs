namespace Kanakkupilla.Domain.Enums;

/// <summary>How an asset valuation was established.</summary>
public enum AssetValuationMethod
{
    ManualEstimate = 0,
    MarketComparison = 1,
    ProfessionalAppraisal = 2,
    StatementValue = 3,
    PurchasePrice = 4,
    Other = 5,
}
