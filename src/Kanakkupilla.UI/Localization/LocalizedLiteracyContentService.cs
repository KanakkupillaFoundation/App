using Kanakkupilla.Application.Interfaces;

namespace Kanakkupilla.UI.Services;

/// <summary>
/// Resolves the reviewed financial-literacy surface through the same runtime
/// resource dictionaries as the rest of the shared Avalonia UI.
/// </summary>
public sealed class LocalizedLiteracyContentService : ILiteracyContentService
{
    private static readonly IReadOnlyDictionary<string, (string ResourceKey, string EnglishFallback)> Content =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["emi"] = (
                "Literacy.Emi",
                "Before adding debt, compare the payment with income and essential expenses. "
                + "The app does not decide affordability for you."),
            ["subscriptions"] = (
                "Literacy.Subscriptions",
                "Review recurring costs over both a month and a year. "
                + "Check service terms and your needs before cancelling."),
            ["projection"] = (
                "Literacy.Projection",
                "Projections apply your saved amounts and assumptions. "
                + "They are estimates, not promises or investment advice."),
            ["setup"] = (
                "Literacy.Setup",
                "Choose your base currency and how to begin. No account or internet connection is required."),
        };

    private const string GenericResourceKey = "Literacy.Generic";
    private const string GenericEnglishFallback =
        "This is general financial education, not a recommendation. "
        + "Check your circumstances and current official guidance.";

    private readonly ILocalizationService _localization;

    public LocalizedLiteracyContentService(ILocalizationService localization)
    {
        _localization = localization;
    }

    public string GetInlineGuidance(string key)
    {
        if (Content.TryGetValue(key, out var content))
            return _localization.GetString(content.ResourceKey, content.EnglishFallback);

        return _localization.GetString(GenericResourceKey, GenericEnglishFallback);
    }
}
