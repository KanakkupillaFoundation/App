using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Infrastructure.Services.Gateway;

namespace Kanakkupilla.Infrastructure.Tests.Services;

public sealed class GatewayCapabilitiesClientTests
{
    private const string Success = "{\"protocolVersion\":1,\"gatewayStatus\":\"ready\",\"capabilities\":[]}";

    [Fact]
    public async Task ExplicitRequestPreservesBasePrefixAuthenticatesAndHasNoFinancialBody()
    {
        var handler = new Handler((request, _) =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal(GatewayFixture.Address + "api/v1/capabilities", request.RequestUri!.AbsoluteUri);
            Assert.Null(request.Content);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal(GatewayFixture.Token, request.Headers.Authorization?.Parameter);
            Assert.Equal("application/json", Assert.Single(request.Headers.Accept).MediaType);
            Assert.False(request.Headers.Contains("Cookie"));
            Assert.Equal(2, request.Headers.Count());
            return Task.FromResult(Response(Success));
        });
        using var client = new GatewayCapabilitiesClient(handler, new GatewayTestTimeProvider());

        var result = await client.CheckAsync(GatewayFixture.Address.TrimEnd('/'), GatewayFixture.Token);

        Assert.True(result.Success);
        Assert.Empty(result.Capabilities);
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData("http://example.invalid")]
    [InlineData("https://user@example.invalid")]
    [InlineData("https://example.invalid?secret=value")]
    [InlineData("https://example.invalid/#fragment")]
    [InlineData("https://example.invalid/with space")]
    public async Task InvalidAddressMakesNoRequest(string address)
    {
        var handler = new Handler((_, _) => throw new InvalidOperationException("No request permitted."));
        using var client = new GatewayCapabilitiesClient(handler, new GatewayTestTimeProvider());
        var result = await client.CheckAsync(address, GatewayFixture.Token);
        Assert.Equal(GatewayConnectionError.InvalidConfiguration, result.Error);
        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData("{}", GatewayConnectionError.InvalidResponse)]
    [InlineData("null", GatewayConnectionError.InvalidResponse)]
    [InlineData("{\"protocolVersion\":1,\"gatewayStatus\":\"ready\"}", GatewayConnectionError.InvalidResponse)]
    [InlineData("{\"protocolVersion\":2,\"gatewayStatus\":\"ready\",\"capabilities\":[]}", GatewayConnectionError.UnsupportedProtocol)]
    [InlineData("{\"protocolVersion\":1,\"gatewayStatus\":\"disabled\",\"capabilities\":[]}", GatewayConnectionError.InvalidResponse)]
    [InlineData("{\"protocolVersion\":1,\"gatewayStatus\":\"ready\",\"capabilities\":[null]}", GatewayConnectionError.InvalidResponse)]
    [InlineData("{\"protocolVersion\":1,\"gatewayStatus\":\"ready\",\"capabilities\":[],\"actionUrl\":\"https://other.invalid\"}", GatewayConnectionError.InvalidResponse)]
    public async Task InvalidSuccessCannotEstablishAcceptance(string body, GatewayConnectionError error)
    {
        using var client = Client(body);
        var result = await client.CheckAsync(GatewayFixture.Address, GatewayFixture.Token);
        Assert.Equal(error, result.Error);
        Assert.Empty(result.Capabilities);
    }

    [Theory]
    [InlineData("UPPERCASE", "available", "serverLocal")]
    [InlineData("valid.id", "inventedState", "serverLocal")]
    [InlineData("valid.id", "available", "platformManagedLocal")]
    [InlineData("valid.id", "available", "inventedLocation")]
    [InlineData("", "available", "serverLocal")]
    public async Task InvalidCapabilityMetadataRejectsEntireResponse(string id, string state, string location)
    {
        using var client = Client(Payload(new[] { new { id, state, executionLocation = location } }));
        var result = await client.CheckAsync(GatewayFixture.Address, GatewayFixture.Token);
        Assert.Equal(GatewayConnectionError.InvalidResponse, result.Error);
        Assert.Empty(result.Capabilities);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DuplicateIdsOrTooManyRowsRejectEntireResponse(bool duplicate)
    {
        var rows = Enumerable.Range(0, duplicate ? 2 : 33).Select(index => new
        {
            id = duplicate ? "one.id" : "capability." + index,
            state = "notVerified",
            executionLocation = "remoteProvider",
        }).ToArray();
        using var client = Client(Payload(rows));
        var result = await client.CheckAsync(GatewayFixture.Address, GatewayFixture.Token);
        Assert.Equal(GatewayConnectionError.InvalidResponse, result.Error);
    }

    [Fact]
    public async Task UnknownValidIdIsMetadataOnlyAndDoesNotProduceExtraRequest()
    {
        var handler = new Handler((_, _) => Task.FromResult(Response(Payload(
            new[] { new { id = "future.non-ai-feature", state = "available", executionLocation = "remoteProvider" } }))));
        using var client = new GatewayCapabilitiesClient(handler, new GatewayTestTimeProvider());
        var result = await client.CheckAsync(GatewayFixture.Address, GatewayFixture.Token);
        var row = Assert.Single(result.Capabilities);
        Assert.Equal("future.non-ai-feature", row.Id);
        Assert.Equal(GatewayCapabilityExecutionLocation.RemoteProvider, row.ExecutionLocation);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task CredentialEchoInCapabilityIdIsRejectedRatherThanProjected()
    {
        using var client = Client(Payload(new[] { new
        {
            id = GatewayFixture.Token, state = "available", executionLocation = "serverLocal",
        } }));
        var result = await client.CheckAsync(GatewayFixture.Address, GatewayFixture.Token);
        Assert.Equal(GatewayConnectionError.InvalidResponse, result.Error);
        Assert.Empty(result.Capabilities);
        Assert.DoesNotContain(GatewayFixture.Token, result.ToString());
    }

    [Theory]
    [InlineData(0)] // unknown length
    [InlineData(1)] // dishonest small length
    [InlineData(2)] // advertised oversized length
    public async Task ResponseSizeIsEnforcedDuringStreaming(int lengthKind)
    {
        var content = new BodyContent(new byte[32 * 1024 + 1], lengthKind);
        var handler = new Handler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content }));
        using var client = new GatewayCapabilitiesClient(handler, new GatewayTestTimeProvider());
        var result = await client.CheckAsync(GatewayFixture.Address, GatewayFixture.Token);
        Assert.Equal(GatewayConnectionError.InvalidResponse, result.Error);
        Assert.Empty(result.Capabilities);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, GatewayConnectionError.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests, GatewayConnectionError.RateLimited)]
    [InlineData(HttpStatusCode.ServiceUnavailable, GatewayConnectionError.GatewayUnavailable)]
    [InlineData(HttpStatusCode.Redirect, GatewayConnectionError.NetworkUnavailable)]
    public async Task ErrorsNeverExposeBodiesAddressesOrCredentials(HttpStatusCode code, GatewayConnectionError expected)
    {
        var handler = new Handler((_, _) => Task.FromResult(Response(GatewayFixture.Address + GatewayFixture.Token, code)));
        using var client = new GatewayCapabilitiesClient(handler, new GatewayTestTimeProvider());
        var result = await client.CheckAsync(GatewayFixture.Address, GatewayFixture.Token);
        Assert.Equal(expected, result.Error);
        Assert.DoesNotContain(GatewayFixture.Address, result.ToString());
        Assert.DoesNotContain(GatewayFixture.Token, result.ToString());
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task FullDeadlineIncludesSlowBodyRead()
    {
        var time = new GatewayTestTimeProvider();
        var entered = GatewayFixture.Signal();
        var content = new SlowContent(entered);
        using var client = new GatewayCapabilitiesClient(new Handler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content })), time);
        var request = client.CheckAsync(GatewayFixture.Address, GatewayFixture.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        time.Advance(TimeSpan.FromSeconds(15));
        var result = await request.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(GatewayConnectionError.TimedOut, result.Error);
    }

    [Fact]
    public async Task CallerCancellationPropagatesAndTlsFailureRemainsTyped()
    {
        var entered = GatewayFixture.Signal();
        using var cancellation = new CancellationTokenSource();
        using var client = new GatewayCapabilitiesClient(new Handler(async (_, ct) =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("Cancelled transport cannot return.");
        }), new GatewayTestTimeProvider());
        var request = client.CheckAsync(GatewayFixture.Address, GatewayFixture.Token, cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);

        using var failed = new GatewayCapabilitiesClient(new Handler((_, _) =>
            Task.FromException<HttpResponseMessage>(new HttpRequestException(GatewayFixture.Address + GatewayFixture.Token))),
            new GatewayTestTimeProvider());
        var result = await failed.CheckAsync(GatewayFixture.Address, GatewayFixture.Token);
        Assert.Equal(GatewayConnectionError.NetworkUnavailable, result.Error);
        Assert.DoesNotContain(GatewayFixture.Token, result.ToString());
    }

    private static GatewayCapabilitiesClient Client(string body)
        => new(new Handler((_, _) => Task.FromResult(Response(body))), new GatewayTestTimeProvider());
    private static string Payload<T>(IEnumerable<T> rows)
        => JsonSerializer.Serialize(new { protocolVersion = 1, gatewayStatus = "ready", capabilities = rows });
    private static HttpResponseMessage Response(string body, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return send(request, cancellationToken);
        }
    }

    private sealed class BodyContent : HttpContent
    {
        private readonly byte[] _bytes;
        private readonly int _lengthKind;
        public BodyContent(byte[] bytes, int lengthKind)
        {
            _bytes = bytes;
            _lengthKind = lengthKind;
            Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
            => stream.WriteAsync(_bytes).AsTask();
        protected override bool TryComputeLength(out long length)
        {
            length = _lengthKind == 1 ? 1 : _bytes.Length;
            return _lengthKind != 0;
        }
    }

    private sealed class SlowContent : HttpContent
    {
        private readonly TaskCompletionSource _entered;
        public SlowContent(TaskCompletionSource entered)
        {
            _entered = entered;
            Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
            => throw new NotSupportedException();
        protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult<Stream>(new SlowStream(_entered));
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
    }

    private sealed class SlowStream(TaskCompletionSource entered) : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }
    }
}
