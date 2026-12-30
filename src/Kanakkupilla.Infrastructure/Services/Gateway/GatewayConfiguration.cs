using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kanakkupilla.Application.Services;

namespace Kanakkupilla.Infrastructure.Services.Gateway;

internal sealed record GatewayConfiguration
{
    [JsonRequired] public int Version { get; init; } = 1;
    [JsonRequired] public string? BaseAddress { get; init; }
    [JsonRequired] public string? AccessToken { get; init; }
    [JsonRequired] public bool ConsentEnabled { get; init; }

    public override string ToString() => $"GatewayConfiguration(Version={Version}, HasAddress={BaseAddress is not null}, HasAccessToken={AccessToken is not null}, ConsentEnabled={ConsentEnabled})";
}

internal static class GatewayConfigurationSerializer
{
    private const int MaximumBytes = 16 * 1024;

    public static GatewayConfiguration Deserialize(string value)
    {
        if (Encoding.UTF8.GetByteCount(value) > MaximumBytes) throw new JsonException("Invalid protected gateway configuration.");
        var configuration = JsonSerializer.Deserialize(value, GatewayConfigurationJsonContext.Default.GatewayConfiguration);
        if (!IsValid(configuration)) throw new JsonException("Invalid protected gateway configuration.");
        return configuration!;
    }

    public static string Serialize(GatewayConfiguration configuration)
    {
        if (!IsValid(configuration)) throw new JsonException("Invalid protected gateway configuration.");
        var value = JsonSerializer.Serialize(configuration, GatewayConfigurationJsonContext.Default.GatewayConfiguration);
        if (Encoding.UTF8.GetByteCount(value) > MaximumBytes) throw new JsonException("Invalid protected gateway configuration.");
        return value;
    }

    private static bool IsValid(GatewayConfiguration? configuration)
    {
        if (configuration is null || configuration.Version != 1) return false;
        if (configuration.BaseAddress is null)
            return configuration.AccessToken is null && !configuration.ConsentEnabled;
        return GatewayConfigurationPolicy.TryNormalizeBaseAddress(configuration.BaseAddress, out var normalized)
            && normalized == configuration.BaseAddress
            && (configuration.AccessToken is null || GatewayConfigurationPolicy.IsValidAccessToken(configuration.AccessToken))
            && (!configuration.ConsentEnabled || configuration.AccessToken is not null);
    }
}

[JsonSourceGenerationOptions(UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false)]
[JsonSerializable(typeof(GatewayConfiguration))]
internal partial class GatewayConfigurationJsonContext : JsonSerializerContext;
