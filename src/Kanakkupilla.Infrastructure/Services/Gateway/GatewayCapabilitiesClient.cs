using System.Collections.Immutable;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Services;

namespace Kanakkupilla.Infrastructure.Services.Gateway;

/// <summary>Fixed capability discovery, without cookies, redirects or raw diagnostic publication.</summary>
public sealed class GatewayCapabilitiesClient : IGatewayCapabilitiesClient, IDisposable
{
    private const int MaximumResponseBytes = 32 * 1024;
    private readonly HttpClient _http;
    private readonly TimeProvider _time;

    public GatewayCapabilitiesClient(TimeProvider timeProvider)
        : this(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }, timeProvider) { }

    /// <summary>A test seam for transport; production keeps normal OS TLS validation.</summary>
    public GatewayCapabilitiesClient(HttpMessageHandler handler, TimeProvider timeProvider)
    {
        _http = new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
        _time = timeProvider;
    }

    public async Task<GatewayCapabilitiesResultDto> CheckAsync(
        string baseAddress, string accessToken, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!GatewayConfigurationPolicy.TryNormalizeBaseAddress(baseAddress, out var address)
            || !GatewayConfigurationPolicy.IsValidAccessToken(accessToken))
            return Failure(GatewayConnectionError.InvalidConfiguration);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15), _time);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(new Uri(address), "api/v1/capabilities"));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                cancellation.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Unauthorized || response.StatusCode == HttpStatusCode.Forbidden)
                return Failure(GatewayConnectionError.Unauthorized);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                return Failure(GatewayConnectionError.RateLimited);
            if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
                return Failure(GatewayConnectionError.GatewayUnavailable);
            if ((int)response.StatusCode is >= 300 and < 400)
                return Failure(GatewayConnectionError.NetworkUnavailable);
            if (response.StatusCode != HttpStatusCode.OK)
                return Failure(GatewayConnectionError.InvalidResponse);
            if (!string.Equals(response.Content.Headers.ContentType?.MediaType, "application/json", StringComparison.OrdinalIgnoreCase)
                || response.Content.Headers.ContentLength is > MaximumResponseBytes)
                return Failure(GatewayConnectionError.InvalidResponse);

            await using var stream = await response.Content.ReadAsStreamAsync(cancellation.Token).ConfigureAwait(false);
            using var body = new MemoryStream();
            var buffer = new byte[4096];
            while (true)
            {
                var read = await stream.ReadAsync(buffer, cancellation.Token).ConfigureAwait(false);
                if (read == 0) break;
                if (body.Length + read > MaximumResponseBytes)
                    return Failure(GatewayConnectionError.InvalidResponse);
                body.Write(buffer, 0, read);
            }
            cancellation.Token.ThrowIfCancellationRequested();
            var payload = JsonSerializer.Deserialize(body.ToArray(), GatewayWireJsonContext.Default.GatewayWireResponse);
            if (payload?.ProtocolVersion is null || payload.GatewayStatus != "ready" || payload.Capabilities is null
                || payload.Capabilities.Count > 32)
                return Failure(GatewayConnectionError.InvalidResponse);
            if (payload.ProtocolVersion != 1) return Failure(GatewayConnectionError.UnsupportedProtocol);

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var capabilities = ImmutableArray.CreateBuilder<GatewayCapabilityDto>();
            foreach (var row in payload.Capabilities)
            {
                if (row?.Id is not { Length: >= 1 and <= 64 } id
                    || !id.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '_' or '-')
                    || id.Contains(accessToken, StringComparison.Ordinal) || !seen.Add(id)
                    || !TryState(row.State, out var state) || !TryLocation(row.ExecutionLocation, out var location))
                    return Failure(GatewayConnectionError.InvalidResponse);
                capabilities.Add(new GatewayCapabilityDto(id, state, location));
            }
            cancellation.Token.ThrowIfCancellationRequested();
            return new(capabilities.ToImmutable(), GatewayConnectionError.None);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return Failure(GatewayConnectionError.TimedOut); }
        catch (HttpRequestException) { return Failure(GatewayConnectionError.NetworkUnavailable); }
        catch (IOException) { return Failure(GatewayConnectionError.NetworkUnavailable); }
        catch (JsonException) { return Failure(GatewayConnectionError.InvalidResponse); }
    }

    private static GatewayCapabilitiesResultDto Failure(GatewayConnectionError error) => new([], error);

    private static bool TryState(string? value, out GatewayCapabilityState state)
    {
        state = value switch
        {
            "disabled" => GatewayCapabilityState.Disabled,
            "notConfigured" => GatewayCapabilityState.NotConfigured,
            "notVerified" => GatewayCapabilityState.NotVerified,
            "available" => GatewayCapabilityState.Available,
            "unavailable" => GatewayCapabilityState.Unavailable,
            "unsupported" => GatewayCapabilityState.Unsupported,
            _ => (GatewayCapabilityState)(-1),
        };
        return Enum.IsDefined(state);
    }

    private static bool TryLocation(string? value, out GatewayCapabilityExecutionLocation location)
    {
        location = value switch
        {
            "serverLocal" => GatewayCapabilityExecutionLocation.ServerLocal,
            "remoteProvider" => GatewayCapabilityExecutionLocation.RemoteProvider,
            "notApplicable" => GatewayCapabilityExecutionLocation.NotApplicable,
            _ => (GatewayCapabilityExecutionLocation)(-1),
        };
        return Enum.IsDefined(location);
    }

    public void Dispose() => _http.Dispose();
}

internal sealed class GatewayWireResponse
{
    public int? ProtocolVersion { get; set; }
    public string? GatewayStatus { get; set; }
    public List<GatewayWireCapability?>? Capabilities { get; set; }
}

internal sealed class GatewayWireCapability
{
    public string? Id { get; set; }
    public string? State { get; set; }
    public string? ExecutionLocation { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(GatewayWireResponse))]
internal partial class GatewayWireJsonContext : JsonSerializerContext;
