using Kanakkupilla.Application.DTOs;

namespace Kanakkupilla.Application.Interfaces;

/// <summary>One bounded, authenticated metadata-only GET. No financial or inference operation.</summary>
public interface IGatewayCapabilitiesClient
{
    Task<GatewayCapabilitiesResultDto> CheckAsync(
        string baseAddress, string accessToken, CancellationToken ct = default);
}
