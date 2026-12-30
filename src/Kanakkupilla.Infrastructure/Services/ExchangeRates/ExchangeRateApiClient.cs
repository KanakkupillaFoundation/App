using System.Collections.Immutable;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;
using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Infrastructure.Services.ExchangeRates;

/// <summary>Direct, bounded provider access without URI logging or redirects.</summary>
public sealed class ExchangeRateApiClient : IExchangeRateApiClient, IDisposable
{
    private const int MaximumResponseBytes = 64 * 1024;
    private readonly HttpClient _http;
    private readonly TimeProvider _time;

    public ExchangeRateApiClient(TimeProvider timeProvider)
        : this(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }, timeProvider)
    {
    }

    /// <summary>Allows a test handler without changing the fixed production endpoint.</summary>
    public ExchangeRateApiClient(HttpMessageHandler handler, TimeProvider timeProvider)
    {
        _http = new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
        _time = timeProvider;
    }

    public async Task<ExchangeRateApiResultDto> FetchLatestAsync(string apiKey, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!ExchangeRateApiKeyPolicy.TryNormalize(apiKey, out var key))
            return Failure(LiveExchangeRateError.InvalidKey);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var endpoint = new Uri("https://v6.exchangerate-api.com/v6/" + Uri.EscapeDataString(key) + "/latest/INR");
            using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                return Failure(LiveExchangeRateError.QuotaReached);
            if ((int)response.StatusCode is >= 300 and < 400)
                return Failure(LiveExchangeRateError.NetworkUnavailable);
            if (response.Content.Headers.ContentLength is > MaximumResponseBytes)
                return Failure(LiveExchangeRateError.InvalidResponse);

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var body = new MemoryStream();
            var buffer = new byte[4096];
            while (true)
            {
                var read = await stream.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
                if (read == 0) break;
                if (body.Length + read > MaximumResponseBytes)
                    return Failure(LiveExchangeRateError.InvalidResponse);
                body.Write(buffer, 0, read);
            }

            ExchangeRateApiResponse? payload;
            try
            {
                payload = JsonSerializer.Deserialize(body.ToArray(), ExchangeRateApiJsonContext.Default.ExchangeRateApiResponse);
            }
            catch (JsonException) when (!response.IsSuccessStatusCode)
            {
                return Failure(LiveExchangeRateError.NetworkUnavailable);
            }
            if (payload?.Result == "error")
                return Failure(MapError(payload.ErrorType));
            if (!response.IsSuccessStatusCode)
                return Failure(LiveExchangeRateError.NetworkUnavailable);
            if (payload is null || payload.Result != "success" || payload.BaseCode != "INR" ||
                payload.ConversionRates is null || payload.ConversionRates.Count > 512 ||
                !payload.ConversionRates.TryGetValue("INR", out var baseRate) || baseRate != 1m ||
                payload.LastUpdateUnix is null || payload.NextUpdateUnix is null)
                return Failure(LiveExchangeRateError.InvalidResponse);

            var now = _time.GetUtcNow();
            var asOf = DateTimeOffset.FromUnixTimeSeconds(payload.LastUpdateUnix.Value);
            var nextUpdate = DateTimeOffset.FromUnixTimeSeconds(payload.NextUpdateUnix.Value);
            if (asOf <= DateTimeOffset.UnixEpoch || asOf > now.AddMinutes(5) || nextUpdate <= now ||
                nextUpdate <= asOf || nextUpdate - asOf > TimeSpan.FromDays(7))
                return Failure(LiveExchangeRateError.InvalidResponse);

            var quotes = ImmutableArray.CreateBuilder<LiveExchangeRateQuoteDto>();
            foreach (var currency in Enum.GetValues<Currency>().Where(value => value != Currency.INR))
            {
                if (!payload.ConversionRates.TryGetValue(currency.ToString(), out var unitsPerInr) || unitsPerInr <= 0m)
                    return Failure(LiveExchangeRateError.InvalidResponse);
                // Keep decimal reciprocal precision for current valuations. The manual
                // ledger-rate editor applies its own storage precision when a user saves.
                var rateToInr = 1m / unitsPerInr;
                if (!LiveExchangeRateQuotePolicy.IsSupportedQuote(currency, rateToInr))
                    return Failure(LiveExchangeRateError.InvalidResponse);
                quotes.Add(new LiveExchangeRateQuoteDto(currency, rateToInr));
            }

            return new ExchangeRateApiResultDto(new LiveExchangeRateSnapshotDto(
                asOf, nextUpdate, now, quotes.ToImmutable()), LiveExchangeRateError.None);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return Failure(LiveExchangeRateError.TimedOut); }
        catch (HttpRequestException) { return Failure(LiveExchangeRateError.NetworkUnavailable); }
        catch (IOException) { return Failure(LiveExchangeRateError.NetworkUnavailable); }
        catch (JsonException) { return Failure(LiveExchangeRateError.InvalidResponse); }
        catch (ArgumentOutOfRangeException) { return Failure(LiveExchangeRateError.InvalidResponse); }
        catch (OverflowException) { return Failure(LiveExchangeRateError.InvalidResponse); }
    }

    private static ExchangeRateApiResultDto Failure(LiveExchangeRateError error) => new(null, error);

    private static LiveExchangeRateError MapError(string? error) => error switch
    {
        "invalid-key" => LiveExchangeRateError.InvalidKey,
        "inactive-account" => LiveExchangeRateError.InactiveAccount,
        "quota-reached" => LiveExchangeRateError.QuotaReached,
        "unsupported-code" or "unknown-code" => LiveExchangeRateError.UnsupportedCurrency,
        "malformed-request" => LiveExchangeRateError.MalformedRequest,
        _ => LiveExchangeRateError.InvalidResponse,
    };

    public void Dispose() => _http.Dispose();
}

internal sealed class ExchangeRateApiResponse
{
    [JsonPropertyName("result")] public string? Result { get; set; }
    [JsonPropertyName("error-type")] public string? ErrorType { get; set; }
    [JsonPropertyName("base_code")] public string? BaseCode { get; set; }
    [JsonPropertyName("time_last_update_unix")] public long? LastUpdateUnix { get; set; }
    [JsonPropertyName("time_next_update_unix")] public long? NextUpdateUnix { get; set; }
    [JsonPropertyName("conversion_rates")] public Dictionary<string, decimal>? ConversionRates { get; set; }
}

[JsonSerializable(typeof(ExchangeRateApiResponse))]
internal partial class ExchangeRateApiJsonContext : JsonSerializerContext;
