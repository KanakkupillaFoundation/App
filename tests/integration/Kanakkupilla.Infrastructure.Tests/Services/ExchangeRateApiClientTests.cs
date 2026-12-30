using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Infrastructure.Services.ExchangeRates;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class ExchangeRateApiClientTests
{
    private const string TestKey = "test-provider-key";
    private static readonly DateTimeOffset Now = new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task StandardRequest_UsesOneFixedHttpsInrEndpointAndFullDecimalReciprocals()
    {
        var handler = new StubHandler((request, _) =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("https://v6.exchangerate-api.com/v6/test-provider-key/latest/INR", request.RequestUri!.AbsoluteUri);
            Assert.Null(request.Content);
            Assert.Null(request.Headers.Authorization);
            return Task.FromResult(JsonResponse(Payload()));
        });
        using var client = new ExchangeRateApiClient(handler, new FixedTimeProvider());

        var result = await client.FetchLatestAsync("  " + TestKey + "  ");

        Assert.Equal(1, handler.Calls);
        Assert.Equal(LiveExchangeRateError.None, result.Error);
        var snapshot = Assert.IsType<LiveExchangeRateSnapshotDto>(result.Snapshot);
        Assert.Equal(Now.AddHours(-2), snapshot.AsOfUtc);
        Assert.Equal(Now.AddHours(22), snapshot.NextUpdateUtc);
        Assert.Equal(Now, snapshot.FetchedAtUtc);
        Assert.Equal(5, snapshot.Quotes.Length);
        Assert.DoesNotContain(snapshot.Quotes, quote => quote.Currency == Currency.INR);
        var rates = Rates();
        Assert.All(snapshot.Quotes, quote => Assert.Equal(1m / rates[quote.Currency.ToString()], quote.RateToInr));
        Assert.True(snapshot.Quotes.Single(quote => quote.Currency == Currency.USD).RateToInr !=
            decimal.Round(snapshot.Quotes.Single(quote => quote.Currency == Currency.USD).RateToInr, 6));
    }

    [Theory]
    [InlineData("invalid-key", LiveExchangeRateError.InvalidKey)]
    [InlineData("inactive-account", LiveExchangeRateError.InactiveAccount)]
    [InlineData("quota-reached", LiveExchangeRateError.QuotaReached)]
    [InlineData("unsupported-code", LiveExchangeRateError.UnsupportedCurrency)]
    [InlineData("unknown-code", LiveExchangeRateError.UnsupportedCurrency)]
    [InlineData("malformed-request", LiveExchangeRateError.MalformedRequest)]
    [InlineData("unrecognized-provider-error", LiveExchangeRateError.InvalidResponse)]
    public async Task ProviderErrors_ReturnOnlySafeTypedFailures(string providerError, LiveExchangeRateError expected)
    {
        var payload = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["result"] = "error",
            ["error-type"] = providerError,
            ["debug"] = TestKey,
        });
        using var client = new ExchangeRateApiClient(
            new StubHandler((_, _) => Task.FromResult(JsonResponse(payload, HttpStatusCode.Forbidden))), new FixedTimeProvider());

        var result = await client.FetchLatestAsync(TestKey);

        Assert.Null(result.Snapshot);
        Assert.Equal(expected, result.Error);
        Assert.DoesNotContain(TestKey, result.ToString());
        Assert.DoesNotContain("https://", result.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("key with spaces")]
    [InlineData("key\nvalue")]
    [InlineData("key/path")]
    [InlineData("key?query")]
    [InlineData("key#fragment")]
    [InlineData("kéy")]
    public async Task InvalidKeys_NeverReachTheHandler(string key)
    {
        var handler = new StubHandler((_, _) => throw new InvalidOperationException("No request is expected."));
        using var client = new ExchangeRateApiClient(handler, new FixedTimeProvider());

        var result = await client.FetchLatestAsync(key);

        Assert.Equal(LiveExchangeRateError.InvalidKey, result.Error);
        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public async Task MissingOrUnsafeQuote_RejectsTheEntireTable(int kind)
    {
        var rates = Rates();
        if (kind == 0) rates.Remove("SGD");
        if (kind == -1) rates["USD"] = -1m;
        if (kind == 1) rates["USD"] = 0m;
        if (kind == 2) rates["USD"] = 0.00000000000001m;
        if (kind == 3) rates["USD"] = decimal.MaxValue;
        if (kind == 4) rates["USD"] = 10_000_000m;
        if (kind == 5) rates["USD"] = 0.0000001m;
        using var client = new ExchangeRateApiClient(
            new StubHandler((_, _) => Task.FromResult(JsonResponse(Payload(rates: rates)))), new FixedTimeProvider());

        var result = await client.FetchLatestAsync(TestKey);

        Assert.Null(result.Snapshot);
        Assert.Equal(LiveExchangeRateError.InvalidResponse, result.Error);
    }

    [Theory]
    [InlineData("wrong-base")]
    [InlineData("missing-inr")]
    [InlineData("wrong-inr")]
    [InlineData("expired")]
    [InlineData("future-asof")]
    [InlineData("reversed-times")]
    [InlineData("too-long-update-window")]
    [InlineData("out-of-range-unix")]
    [InlineData("too-many-currencies")]
    public async Task UnusableProviderMetadata_RejectsTheTable(string kind)
    {
        var rates = Rates();
        var asOf = Now.AddHours(-2).ToUnixTimeSeconds();
        var next = Now.AddHours(22).ToUnixTimeSeconds();
        if (kind == "missing-inr") rates.Remove("INR");
        if (kind == "wrong-inr") rates["INR"] = 2m;
        if (kind == "expired") next = Now.ToUnixTimeSeconds();
        if (kind == "future-asof") asOf = Now.AddMinutes(6).ToUnixTimeSeconds();
        if (kind == "reversed-times") asOf = next;
        if (kind == "too-long-update-window") next = Now.AddDays(8).ToUnixTimeSeconds();
        if (kind == "out-of-range-unix") asOf = long.MaxValue;
        if (kind == "too-many-currencies")
            for (var index = 0; index < 513; index++) rates["unsupported" + index] = 1m;
        using var client = new ExchangeRateApiClient(
            new StubHandler((_, _) => Task.FromResult(JsonResponse(Payload(
                kind == "wrong-base" ? "USD" : "INR", rates, asOf, next)))), new FixedTimeProvider());

        var result = await client.FetchLatestAsync(TestKey);

        Assert.Null(result.Snapshot);
        Assert.Equal(LiveExchangeRateError.InvalidResponse, result.Error);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OversizedBody_IsRejectedWithOrWithoutContentLength(bool advertisedLength)
    {
        var content = new BoundedTestContent(new byte[64 * 1024 + 1], advertisedLength);
        using var client = new ExchangeRateApiClient(
            new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content })),
            new FixedTimeProvider());

        var result = await client.FetchLatestAsync(TestKey);

        Assert.Equal(LiveExchangeRateError.InvalidResponse, result.Error);
        Assert.Null(result.Snapshot);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, LiveExchangeRateError.QuotaReached)]
    [InlineData(HttpStatusCode.Redirect, LiveExchangeRateError.NetworkUnavailable)]
    [InlineData(HttpStatusCode.ServiceUnavailable, LiveExchangeRateError.NetworkUnavailable)]
    [InlineData(HttpStatusCode.OK, LiveExchangeRateError.InvalidResponse)]
    public async Task NonJsonFailures_StillPreserveQuotaAndTransportMeaning(HttpStatusCode status, LiveExchangeRateError expected)
    {
        var handler = new StubHandler((_, _) => Task.FromResult(JsonResponse("<html>" + TestKey + "</html>", status)));
        using var client = new ExchangeRateApiClient(handler, new FixedTimeProvider());

        var result = await client.FetchLatestAsync(TestKey);

        Assert.Equal(expected, result.Error);
        Assert.Null(result.Snapshot);
        Assert.Equal(1, handler.Calls);
        Assert.DoesNotContain(TestKey, result.ToString());
    }

    [Theory]
    [InlineData("transport", LiveExchangeRateError.NetworkUnavailable)]
    [InlineData("io", LiveExchangeRateError.NetworkUnavailable)]
    [InlineData("timeout", LiveExchangeRateError.TimedOut)]
    public async Task TransportExceptions_DoNotReturnCredentialBearingMessages(string kind, LiveExchangeRateError expected)
    {
        var handler = new StubHandler((_, _) => Task.FromException<HttpResponseMessage>(kind switch
        {
            "transport" => new HttpRequestException("https://example.invalid/" + TestKey),
            "io" => new IOException(TestKey),
            _ => new OperationCanceledException(TestKey),
        }));
        using var client = new ExchangeRateApiClient(handler, new FixedTimeProvider());

        var result = await client.FetchLatestAsync(TestKey);

        Assert.Equal(expected, result.Error);
        Assert.DoesNotContain(TestKey, result.ToString());
    }

    [Fact]
    public async Task CallerCancellation_PropagatesAndDoesNotBecomeATimeout()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new StubHandler(async (_, ct) =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("An explicitly cancelled request cannot complete.");
        });
        using var client = new ExchangeRateApiClient(handler, new FixedTimeProvider());
        using var cancellation = new CancellationTokenSource();
        var request = client.FetchLatestAsync(TestKey, cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        Assert.Equal(1, handler.Calls);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.FetchLatestAsync(TestKey, cancellation.Token));
        Assert.Equal(1, handler.Calls);
    }

    private static Dictionary<string, decimal> Rates() => new()
    {
        ["INR"] = 1m,
        ["USD"] = 0.0123456789m,
        ["EUR"] = 0.0105m,
        ["GBP"] = 0.009m,
        ["AED"] = 0.043m,
        ["SGD"] = 0.015m,
    };

    private static string Payload(string baseCode = "INR", Dictionary<string, decimal>? rates = null,
        long? asOf = null, long? next = null) => JsonSerializer.Serialize(new
        {
            result = "success",
            base_code = baseCode,
            time_last_update_unix = asOf ?? Now.AddHours(-2).ToUnixTimeSeconds(),
            time_next_update_unix = next ?? Now.AddHours(22).ToUnixTimeSeconds(),
            conversion_rates = rates ?? Rates(),
        });

    private static HttpResponseMessage JsonResponse(string payload, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(payload, Encoding.UTF8, "application/json") };

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return send(request, cancellationToken);
        }
    }

    private sealed class BoundedTestContent(byte[] bytes, bool advertisedLength) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
            => stream.WriteAsync(bytes).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = bytes.Length;
            return advertisedLength;
        }
    }
}
