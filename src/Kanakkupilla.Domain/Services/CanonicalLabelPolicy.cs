namespace Kanakkupilla.Domain.Services;

/// <summary>One label must remain unambiguous in the canonical pipe-delimited snapshot.</summary>
public static class CanonicalLabelPolicy
{
    public const int MaximumLength = 50;

    public static bool IsValid(string? value)
        => value is { Length: > 0 and <= MaximumLength } &&
           value == value.Trim() && !value.Contains('|') && !value.Any(char.IsControl);

    public static string Normalize(string? value, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);
        // Validate controls before trimming so a leading tab cannot disappear silently.
        if (value.Any(char.IsControl))
            throw new ArgumentException("Labels cannot contain control characters.", parameterName);
        var normalized = value.Trim();
        if (!IsValid(normalized))
            throw new ArgumentException($"Labels require 1–{MaximumLength} characters and cannot contain '|'.", parameterName);
        return normalized;
    }
}
