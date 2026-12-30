using Kanakkupilla.Domain.Enums;

namespace Kanakkupilla.Domain.Services;

public static class MerchantAliasMatcher
{
    public static string Normalize(string? value) => TextNormalization.NormalizePhrase(value);

    public static MerchantAliasMatch Match(
        string? sourceText,
        TransactionType transactionType,
        IReadOnlyList<MerchantAliasRule> rules)
    {
        var normalizedSource = Normalize(sourceText);
        if (normalizedSource.Length == 0)
        {
            return MerchantAliasMatch.None(
                "No statement description is available for local alias matching.");
        }

        // Older stored keys may have discarded combining marks. Derive the current key
        // from the original alias text without rewriting that historical evidence.
        var matches = rules.Select(rule => rule with { NormalizedAlias = Normalize(rule.AliasText) })
            .Where(rule =>
                rule.TransactionType == transactionType &&
                IsWholePhraseMatch(normalizedSource, rule.NormalizedAlias))
            .OrderByDescending(rule => rule.NormalizedAlias.Length)
            .ThenBy(rule => rule.AliasText, StringComparer.OrdinalIgnoreCase)
            .ThenBy(rule => rule.Id)
            .ToList();
        if (matches.Count == 0)
        {
            return MerchantAliasMatch.None(
                "No active local alias matched this statement description.");
        }

        var mostSpecificLength = matches[0].NormalizedAlias.Length;
        var mostSpecific = matches
            .Where(rule => rule.NormalizedAlias.Length == mostSpecificLength)
            .ToList();
        if (mostSpecific.Count > 1)
        {
            return MerchantAliasMatch.Ambiguous(
                "More than one equally specific local alias matched. Choose the category and labels manually.");
        }

        var match = mostSpecific[0];
        return new MerchantAliasMatch(
            match.Id,
            match.AliasText,
            match.Category,
            match.Labels,
            $"Local alias '{match.AliasText}' matched as a complete phrase in the statement description.",
            false);
    }

    public static bool IsWholePhraseMatch(string normalizedSource, string normalizedAlias)
    {
        if (normalizedSource.Length == 0 || normalizedAlias.Length == 0)
            return false;
        return normalizedSource.Equals(normalizedAlias, StringComparison.Ordinal) ||
               normalizedSource.StartsWith(normalizedAlias + " ", StringComparison.Ordinal) ||
               normalizedSource.EndsWith(" " + normalizedAlias, StringComparison.Ordinal) ||
               normalizedSource.Contains(" " + normalizedAlias + " ", StringComparison.Ordinal);
    }
}

public sealed record MerchantAliasRule(
    Guid Id,
    TransactionType TransactionType,
    string AliasText,
    string NormalizedAlias,
    string Category,
    string Labels);

public sealed record MerchantAliasMatch(
    Guid? AliasId,
    string? AliasText,
    string? Category,
    string Labels,
    string Reason,
    bool IsAmbiguous)
{
    public bool HasSuggestion => AliasId.HasValue && !IsAmbiguous;

    public static MerchantAliasMatch None(string reason)
        => new(null, null, null, string.Empty, reason, false);

    public static MerchantAliasMatch Ambiguous(string reason)
        => new(null, null, null, string.Empty, reason, true);
}
