namespace Kanakkupilla.Application.Services;

/// <summary>Pure v1 configuration policy, with no native or transport access.</summary>
public static class GatewayConfigurationPolicy
{
    public static bool TryNormalizeBaseAddress(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrEmpty(value) || value.Length > 2048 || value.Any(char.IsWhiteSpace)
            || value.Any(char.IsControl) || !Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || !uri.IsWellFormedOriginalString() || uri.Scheme != Uri.UriSchemeHttps
            || string.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length != 0
            || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            return false;
        var address = uri.AbsoluteUri;
        if (!address.EndsWith('/')) address += "/";
        if (address.Length > 2048) return false;
        normalized = address;
        return true;
    }

    public static bool IsValidAccessToken(string? value)
        => value is { Length: >= 32 and <= 256 } && value.All(character => character is >= '!' and <= '~');
}
