using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.DTOs;

public sealed record AssetOwnershipInputDto(Guid? HouseholdMemberId, decimal SharePercentage);

public sealed record AssetValuationInputDto(
    decimal Amount,
    Currency Currency,
    DateOnly AsOfDate,
    AssetValuationMethod Method,
    string Source,
    ValuationConfidence Confidence,
    string? Notes = null);

public sealed record CreateAssetDto(
    string Name,
    AssetCategory Category,
    string? Notes,
    IReadOnlyList<AssetOwnershipInputDto> Ownerships,
    AssetValuationInputDto? InitialValuation = null);

public sealed record UpdateAssetDto(
    string Name,
    AssetCategory Category,
    string? Notes,
    IReadOnlyList<AssetOwnershipInputDto> Ownerships);

public sealed record AssetOwnershipDto(
    Guid Id,
    Guid? HouseholdMemberId,
    string OwnerName,
    decimal SharePercentage);

public sealed record AssetValuationDto(
    Guid Id,
    decimal Amount,
    Currency Currency,
    DateOnly AsOfDate,
    AssetValuationMethod Method,
    string Source,
    ValuationConfidence Confidence,
    string? Notes,
    Guid? SupersedesSnapshotId,
    DateTime CreatedAtUtc,
    bool IsSuperseded);

public sealed record AssetSummaryDto(
    Guid Id,
    string Name,
    AssetCategory Category,
    decimal? LatestValue,
    Currency? LatestCurrency,
    DateOnly? ValuedAsOf,
    int ValuationCount,
    bool IsArchived);

public sealed record AssetDetailDto(
    Guid Id,
    string Name,
    AssetCategory Category,
    string? Notes,
    bool IsArchived,
    IReadOnlyList<AssetOwnershipDto> Ownerships,
    IReadOnlyList<AssetValuationDto> Valuations);

public sealed record SaveLiabilityDto(
    string Name,
    LiabilityCategory Category,
    decimal OutstandingAmount,
    Currency Currency,
    decimal AnnualInterestRate,
    Guid? SecuredAssetId = null,
    Guid? LoanEmiId = null,
    string? Notes = null);

public sealed record LiabilitySummaryDto(
    Guid Id,
    string Name,
    LiabilityCategory Category,
    decimal OutstandingAmount,
    Currency Currency,
    decimal AnnualInterestRate,
    Guid? SecuredAssetId,
    string? SecuredAssetName,
    Guid? LoanEmiId,
    string? Notes,
    bool IsArchived);

/// <summary>
/// One auditable contribution to net worth, including the exact local exchange rates used.
/// </summary>
public sealed record NetWorthLineDto(
    string Component,
    Guid SourceId,
    string Name,
    decimal SourceAmount,
    Currency SourceCurrency,
    decimal ConvertedAmount,
    Currency BaseCurrency,
    decimal? SourceRateToInr,
    decimal? BaseRateToInr,
    string Provenance,
    DateOnly? AsOfDate = null,
    ValuationExchangeRateProvenanceDto? ExchangeRateProvenance = null);

public sealed record BalanceSheetSnapshotDto(
    Currency BaseCurrency,
    decimal CashAndAccounts,
    decimal Investments,
    decimal OtherAssets,
    decimal TotalAssets,
    decimal Liabilities,
    decimal NetWorth,
    bool IsComplete,
    IReadOnlyList<Currency> MissingExchangeRates,
    IReadOnlyList<NetWorthLineDto> Lines,
    IReadOnlyList<AssetSummaryDto> Assets,
    IReadOnlyList<LiabilitySummaryDto> ExplicitLiabilities,
    ValuationExchangeRateProvenanceDto? ExchangeRateProvenance = null)
{
    public static BalanceSheetSnapshotDto Empty(Currency currency) =>
        new(currency, 0m, 0m, 0m, 0m, 0m, 0m, true, [], [], [], []);
}
