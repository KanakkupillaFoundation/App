using System.Globalization;
using System.Text;

namespace Kanakkupilla.Domain.Services;

/// <summary>Normalizes local search phrases while retaining marks that distinguish written words.</summary>
public static class TextNormalization
{
    public static string NormalizePhrase(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var source = value.Normalize(NormalizationForm.FormKC).ToUpperInvariant();
        var result = new StringBuilder(source.Length);
        var needsSeparator = false;
        foreach (var rune in source.EnumerateRunes())
        {
            if (Rune.IsLetterOrDigit(rune))
            {
                if (needsSeparator && result.Length > 0)
                    result.Append(' ');
                result.Append(rune.ToString());
                needsSeparator = false;
            }
            else if (IsMark(rune) && result.Length > 0 && !needsSeparator)
            {
                result.Append(rune.ToString());
            }
            else
            {
                needsSeparator = result.Length > 0;
            }
        }

        return result.ToString();
    }

    /// <summary>Allows unaccented Latin search without discarding vowel signs in other scripts.</summary>
    public static string FoldLatinAccents(string value)
    {
        var result = new StringBuilder(value.Length);
        var latinBase = false;
        foreach (var rune in value.Normalize(NormalizationForm.FormD).EnumerateRunes())
        {
            if (IsMark(rune))
            {
                if (!latinBase)
                    result.Append(rune.ToString());
                continue;
            }

            latinBase = rune.Value is >= 'A' and <= 'Z' or >= 'a' and <= 'z';
            result.Append(rune.ToString());
        }

        return result.ToString().Normalize(NormalizationForm.FormC);
    }

    private static bool IsMark(Rune rune)
        => Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark
            or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;
}
