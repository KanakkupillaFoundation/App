using Kanakkupilla.Application.DTOs;

namespace Kanakkupilla.Application.Interfaces.Platform;

/// <summary>Device-local capability metadata only; it provides no inference or model download.</summary>
public interface IPlatformLocalModelCapabilities
{
    GatewayCapabilityDto GetCapability();
}
