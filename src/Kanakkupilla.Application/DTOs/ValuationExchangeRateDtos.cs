using System.Collections.Immutable;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.DTOs;

public enum ValuationExchangeRateSourceKind
{
    Manual,
    ExchangeRateApiCache,
}

/// <summary>Provenance of current indicative conversion, independent of recorded money.</summary>
public sealed record ValuationExchangeRateProvenanceDto(
    ValuationExchangeRateSourceKind Source,
    DateTimeOffset? AsOfUtc = null,
    DateTimeOffset? LastFetchUtc = null,
    DateTimeOffset? NextUpdateUtc = null,
    bool IsStale = false)
{
    public static ValuationExchangeRateProvenanceDto Manual { get; } =
        new(ValuationExchangeRateSourceKind.Manual);
}

/// <summary>One immutable local rate set, in INR per currency unit, for an entire operation.</summary>
public sealed record ValuationExchangeRateSnapshotDto(
    ImmutableDictionary<Currency, decimal> RatesToInr,
    ValuationExchangeRateProvenanceDto Provenance);
