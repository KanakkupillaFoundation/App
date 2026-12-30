using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces.Platform;

namespace Kanakkupilla.Application.Services;

/// <summary>No current platform adapter has qualified a managed local model.</summary>
public sealed class UnsupportedPlatformLocalModelCapabilities : IPlatformLocalModelCapabilities
{
    public GatewayCapabilityDto GetCapability() => new(
        "platform.local-model", GatewayCapabilityState.Unsupported,
        GatewayCapabilityExecutionLocation.PlatformManagedLocal);
}
