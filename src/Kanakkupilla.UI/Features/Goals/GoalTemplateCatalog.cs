using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

public static class GoalTemplateCatalog
{
    public static IReadOnlyList<GoalTemplateOption> Create(
        ILocalizationService? localization = null)
        =>
        [
            Create(
                "emergency-fund",
                "Goal.Template.EmergencyFund",
                "Emergency fund",
                "IconEmergencyFund",
                localization),
            Create(
                "home",
                "Goal.Template.Home",
                "Home",
                "IconRealEstate",
                localization),
            Create(
                "education",
                "Goal.Template.Education",
                "Education",
                "IconEducation",
                localization),
            Create(
                "healthcare",
                "Goal.Template.Healthcare",
                "Healthcare",
                "IconHealth",
                localization),
            Create(
                "travel",
                "Goal.Template.Travel",
                "Travel",
                "IconTravel",
                localization),
        ];

    private static GoalTemplateOption Create(
        string key,
        string resourceKey,
        string englishFallback,
        string iconKey,
        ILocalizationService? localization)
        => new(
            key,
            localization?.GetString(resourceKey, englishFallback) ?? englishFallback,
            iconKey);
}
