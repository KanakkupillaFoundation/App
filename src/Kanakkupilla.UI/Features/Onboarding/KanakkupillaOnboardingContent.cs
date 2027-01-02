using Kanakkupilla.Application.Interfaces;
#if INNVT_FRAMEWORK_OPENSOURCE
using Innvt.Framework.Contracts.Onboarding;
#else
using Innvt.Framework.Abstractions.Onboarding;
#endif

namespace Kanakkupilla.UI.Features.Onboarding;

public sealed record OnboardingStoryCardItem(string IconId, string Title, string Subtitle);

public sealed record OnboardingWhatsNewHighlightItem(string IconId, string Headline, string UserBenefit);

public sealed record KanakkupillaTermsHighlight(string IconGlyph, string Title, string Summary);

/// <summary>
/// Central product-authentic copy for Kanakkupilla Wave 33 onboarding, Terms &amp; Privacy,
/// and version-gated "What's New" announcements across all supported platforms.
/// </summary>
public static class KanakkupillaOnboardingContent
{
    public const string Headline = "Private personal finance, on your device.";
    public const string Subtitle = "Encrypted locally by default. Optional sync later.";
    public const string TermsSummary = "Private by default · No ads or tracking.";

    public const string FullTermsAndPrivacyText =
        "1. Private Local Storage\n" +
        "Accounts, budgets, bills, and records remain encrypted on your device by default. Optional Innvt One cloud sync stays off unless you enable it.\n\n" +
        "2. Backups Under Your Control\n" +
        "Encrypted backups save locally, to iCloud Drive, Google Drive, OneDrive, or a chosen folder. Keep your recovery password safe; forgotten passwords cannot be recovered.\n\n" +
        "3. Informational Records Only\n" +
        "Kanakkupilla organizes personal finances and does not provide registered investment, tax, or legal advice.\n\n" +
        "4. Privacy Policy\n" +
        "Your records are never sold or used for ad tracking. Full terms: https://kanakkupilla.in/privacy.";

    public static IReadOnlyList<OnboardingStoryCardItem> StoryItems { get; } =
    [
        new("shield", "Private on Device", "Financial records stay encrypted with you."),
        new("wallet", "Budgets & Bills", "Track accounts, bills, and savings calmly."),
        new("verified-user-filled", "Encrypted Backups", "Save backups locally or on your drive."),
    ];

    public const string LegalTermsUrl = "https://kanakkupilla.in/privacy";

    public static IReadOnlyList<KanakkupillaTermsHighlight> TermsHighlightItems { get; } =
    [
        new("lock-filled", "Encrypted on Device", "Records stay protected locally by default."),
        new("devices", "Optional Sync", "Cloud sync stays off unless enabled."),
        new("save", "Your Backup Choice", "Store encrypted copies locally or on drive."),
        new("verified-user-filled", "Zero Ad Tracking", "Your data is never sold or tracked."),
    ];

#if !INNVT_FRAMEWORK_OPENSOURCE
    public static IReadOnlyList<InnvtTermsHighlight> ToFrameworkTermsHighlights()
        => TermsHighlightItems
            .Select(static h => new InnvtTermsHighlight(h.IconGlyph, h.Title, h.Summary))
            .ToArray();
#endif

    public const string WhatsNewHeadline = "Calmer onboarding, clearer recovery, effortless backups.";

    public static IReadOnlyList<OnboardingWhatsNewHighlightItem> WhatsNewHighlights { get; } =
    [
        new("shield", "Visual Onboarding", "Animated rings and simpler backup choices."),
        new("sparkles", "Instant Quiet Launch", "Opens directly to lock or overview."),
        new("devices", "Clearer Recovery", "Plain guidance and one-click backup restore."),
    ];

    public const string WhatsNewTechnicalNotes =
        "Wave 39 visual welcome halos, 44px icon medallions, concise backup cadence choices, and non-secret startup diagnostic codes.";

#if INNVT_FRAMEWORK_OPENSOURCE
    public static IReadOnlyList<InnvtContractStoryItem> ToContractStoryItems()
        => StoryItems.Select(item => new InnvtContractStoryItem(item.Title, item.Subtitle, item.IconId)).ToArray();

    public static InnvtContractWhatsNewRelease ToContractWhatsNewRelease(string appVersion)
        => new(
            appVersion,
            WhatsNewHeadline,
            WhatsNewHighlights.Select(h => new InnvtContractWhatsNewHighlight(h.Headline, h.UserBenefit, h.IconId)).ToArray(),
            WhatsNewTechnicalNotes);
#else
    public static IReadOnlyList<InnvtOnboardingStoryItem> ToFrameworkStoryItems()
        => StoryItems.Select(item => new InnvtOnboardingStoryItem(item.IconId, item.Title, item.Subtitle)).ToArray();

    public static InnvtWhatsNewRelease ToFrameworkWhatsNewRelease(string appVersion)
        => new(
            appVersion,
            WhatsNewHeadline,
            WhatsNewHighlights.Select(h => new InnvtWhatsNewHighlight(h.IconId, h.Headline, h.UserBenefit)).ToArray(),
            WhatsNewTechnicalNotes);
#endif
}
