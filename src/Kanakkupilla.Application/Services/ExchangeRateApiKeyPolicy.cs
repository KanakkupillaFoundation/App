namespace Kanakkupilla.Application.Services;

/// <summary>Shared local input rules for the replaceable ExchangeRate-API credential.</summary>
public static class ExchangeRateApiKeyPolicy
{
    public const int MinimumLength = 16;
    public const int MaximumLength = 128;

    public static bool TryNormalize(string? candidate, out string key)
    {
        key = candidate?.Trim() ?? string.Empty;
        return key.Length is >= MinimumLength and <= MaximumLength &&
            key.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');
    }
}
