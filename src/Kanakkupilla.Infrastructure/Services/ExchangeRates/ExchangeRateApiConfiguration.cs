using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Infrastructure.Services.ExchangeRates;

internal sealed record ExchangeRateApiConfiguration
{
    public int Version { get; init; } = 1;
    public bool Enabled { get; init; }
    public string? ApiKey { get; init; }
    public LiveExchangeRateSnapshotDto? Snapshot { get; init; }
    public LiveExchangeRateKeyValidationState Validation { get; init; }
    public LiveExchangeRateError LastError { get; init; }
    public DateTimeOffset? RetryAfterUtc { get; init; }
    public int ConsecutiveFailures { get; init; }

    public override string ToString()
        => $"{nameof(ExchangeRateApiConfiguration)} (Enabled: {Enabled}, HasApiKey: {ApiKey is not null}, HasCachedRates: {Snapshot is not null})";
}

internal static class ExchangeRateApiConfigurationSerializer
{
    private const int MaximumConfigurationBytes = 16 * 1024;
    internal const int MaximumConsecutiveFailures = 16;

    public static ExchangeRateApiConfiguration Deserialize(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > MaximumConfigurationBytes)
            throw new InvalidDataException("Protected provider configuration exceeds its bound.");
        // A present v1 envelope must describe the whole top-level configuration.
        // Missing, repeated or unrecognized fields cannot be silently classified as defaults.
        using (var representation = JsonDocument.Parse(json))
        {
            if (representation.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Protected provider configuration is invalid.");
            var remainingFields = new HashSet<string>(StringComparer.Ordinal)
            {
                "version", "enabled", "apiKey", "snapshot", "validation", "lastError",
                "retryAfterUtc", "consecutiveFailures",
            };
            foreach (var property in representation.RootElement.EnumerateObject())
                if (!remainingFields.Remove(property.Name))
                    throw new InvalidDataException("Protected provider configuration is invalid.");
            if (remainingFields.Count != 0)
                throw new InvalidDataException("Protected provider configuration is invalid.");
        }
        var configuration = JsonSerializer.Deserialize(json, ExchangeRateConfigurationJsonContext.Default.ExchangeRateApiConfiguration);
        if (configuration is null || configuration.Version != 1 ||
            configuration.ConsecutiveFailures is < 0 or > MaximumConsecutiveFailures ||
            !Enum.IsDefined(configuration.Validation) || !Enum.IsDefined(configuration.LastError) ||
            configuration.LastError == LiveExchangeRateError.ConfigurationLoading ||
            (configuration.ApiKey is not null &&
                (!ExchangeRateApiKeyPolicy.TryNormalize(configuration.ApiKey, out var normalizedKey) ||
                 !string.Equals(configuration.ApiKey, normalizedKey, StringComparison.Ordinal))) ||
            (configuration.ApiKey is null && configuration.Validation != LiveExchangeRateKeyValidationState.NotConfigured) ||
            (configuration.ApiKey is not null && configuration.Validation == LiveExchangeRateKeyValidationState.NotConfigured) ||
            (configuration.Snapshot is not null && !IsCompleteSnapshot(configuration.Snapshot)))
            throw new InvalidDataException("Protected provider configuration is invalid.");
        return configuration;
    }

    public static string Serialize(ExchangeRateApiConfiguration configuration)
    {
        var json = JsonSerializer.Serialize(configuration, ExchangeRateConfigurationJsonContext.Default.ExchangeRateApiConfiguration);
        if (Encoding.UTF8.GetByteCount(json) > MaximumConfigurationBytes)
            throw new InvalidDataException("Protected provider configuration exceeds its bound.");
        return json;
    }

    public static bool IsCompleteSnapshot(LiveExchangeRateSnapshotDto snapshot)
    {
        var currencies = Enum.GetValues<Currency>().Where(value => value != Currency.INR).ToImmutableArray();
        return snapshot.AsOfUtc > DateTimeOffset.UnixEpoch && snapshot.NextUpdateUtc > snapshot.AsOfUtc &&
            snapshot.NextUpdateUtc - snapshot.AsOfUtc <= TimeSpan.FromDays(7) &&
            snapshot.FetchedAtUtc > DateTimeOffset.UnixEpoch && !snapshot.Quotes.IsDefault &&
            snapshot.Quotes.Length == currencies.Length &&
            snapshot.Quotes.All(quote => quote is not null &&
                LiveExchangeRateQuotePolicy.IsSupportedQuote(quote.Currency, quote.RateToInr)) &&
            snapshot.Quotes.Select(quote => quote.Currency).Distinct().Count() == currencies.Length;
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(ExchangeRateApiConfiguration))]
internal partial class ExchangeRateConfigurationJsonContext : JsonSerializerContext;
