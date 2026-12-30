using System.Collections.Immutable;

namespace Kanakkupilla.Application.DTOs;

public enum GatewayConfigurationKnowledge { Unknown, Loaded, ProtectedStorageUnavailable }
public enum GatewayConnectionState { Unknown, Disabled, NotConfigured, ReadyToCheck, Checking, Connected, Failed }
public enum GatewayCapabilityState { Disabled, NotConfigured, NotVerified, Available, Unavailable, Unsupported }
public enum GatewayCapabilityExecutionLocation { ServerLocal, RemoteProvider, NotApplicable, PlatformManagedLocal }
public enum GatewayConnectionError
{
    None, Disabled, NotConfigured, InvalidConfiguration, ConfigurationLoading,
    SecureStorageUnavailable, Unauthorized, GatewayDisabled, GatewayUnavailable, RateLimited,
    NetworkUnavailable, TimedOut, InvalidResponse, UnsupportedProtocol,
}

/// <summary>Metadata only; a listed capability never activates an operation.</summary>
public sealed record GatewayCapabilityDto(
    string Id, GatewayCapabilityState State, GatewayCapabilityExecutionLocation ExecutionLocation);

public sealed record GatewayCapabilitiesResultDto(
    ImmutableArray<GatewayCapabilityDto> Capabilities, GatewayConnectionError Error)
{
    public bool Success => Error == GatewayConnectionError.None;
}

/// <summary>Contains neither the saved address nor the saved access token.</summary>
public sealed record GatewayConnectionStatusDto(
    GatewayConfigurationKnowledge ConfigurationKnowledge,
    GatewayConnectionState ConnectionState,
    bool HasConfiguration,
    bool ConsentEnabled,
    bool HasAccessToken,
    DateTimeOffset? CheckedAtUtc,
    ImmutableArray<GatewayCapabilityDto> Capabilities,
    GatewayConnectionError Error)
{
    public bool IsConfigurationLoaded => ConfigurationKnowledge == GatewayConfigurationKnowledge.Loaded;
}
