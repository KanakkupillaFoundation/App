using System.Collections.Immutable;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Application.DTOs;

public enum LiveExchangeRateError
{
    None,
    Disabled,
    NotConfigured,
    InvalidKey,
    InactiveAccount,
    QuotaReached,
    UnsupportedCurrency,
    MalformedRequest,
    NetworkUnavailable,
    TimedOut,
    InvalidResponse,
    SecureStorageUnavailable,
    ConfigurationLoading,
}

public enum LiveExchangeRateKeyValidationState
{
    NotConfigured,
    Pending,
    Validated,
    Rejected,
}

/// <summary>Indicative INR value of one unit of the named currency.</summary>
public sealed record LiveExchangeRateQuoteDto(Currency Currency, decimal RateToInr);

/// <summary>One complete provider response; this never contains credentials.</summary>
public sealed record LiveExchangeRateSnapshotDto(
    DateTimeOffset AsOfUtc,
    DateTimeOffset NextUpdateUtc,
    DateTimeOffset FetchedAtUtc,
    ImmutableArray<LiveExchangeRateQuoteDto> Quotes);

/// <summary>Safe presentation state; cached rates retain their actual provider age.</summary>
public sealed record LiveExchangeRateStatusDto(
    bool Enabled,
    bool HasApiKey,
    DateTimeOffset? LastFetchUtc,
    DateTimeOffset? AsOfUtc,
    DateTimeOffset? NextUpdateUtc,
    bool IsStale,
    ImmutableArray<LiveExchangeRateQuoteDto> Quotes,
    LiveExchangeRateError Error,
    bool IsRefreshing,
    LiveExchangeRateKeyValidationState KeyValidationState,
    DateTimeOffset? RetryAfterUtc,
    bool IsConfigurationLoaded = true)
{
    public bool HasCachedRates => !Quotes.IsDefaultOrEmpty;

    // Enabled cached rates are dated indicative estimates, including when stale.
    // Consumers must disclose IsStale and AsOfUtc; disabling restores manual valuation.
    public bool CanUseForCurrentValuation => IsConfigurationLoaded && Enabled && HasCachedRates;
}

public sealed record ExchangeRateApiResultDto(
    LiveExchangeRateSnapshotDto? Snapshot,
    LiveExchangeRateError Error);
