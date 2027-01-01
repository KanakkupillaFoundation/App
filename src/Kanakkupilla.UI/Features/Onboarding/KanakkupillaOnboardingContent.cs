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
    public const string Headline = "Your personal accountant, privately on device.";
    public const string Subtitle =
        "Local-first & encrypted on your device by default — optional Innvt One sync when you choose.";
    public const string TermsSummary =
        "Encrypted on your device by default · Optional Innvt One sync only if enabled · Informational ledger only.";

    public const string FullTermsAndPrivacyText =
        "1. Private Local-First Storage\n" +
        "Your accounts, transactions, budgets, loans, and financial statements remain inside an encrypted SQLCipher database on your device by default. Optional Innvt One encrypted cloud sync and server features activate only when you choose them.\n\n" +
        "2. Encrypted Backups Under Your Control\n" +
        "Backups use KNKPBAK2 hybrid post-quantum encryption (Argon2id + ML-KEM-1024 + AES-256-GCM + ML-DSA-87 signatures). You choose where encrypted backup files live (this device only, iCloud Drive, Google Drive, OneDrive, or a custom folder). Keep your backup recovery password safe; we cannot recover a forgotten password.\n\n" +
        "3. Informational Bookkeeping Only\n" +
        "Budgets, cashflow summaries, EMIs, and educational financial insights help organize your personal or family records. Kanakkupilla does not provide SEBI-registered investment, tax, or legal advice.\n\n" +
        "4. Privacy & Published Legal Terms\n" +
        "Kanakkupilla does not sell your ledger or run behavioral advertising trackers. Review the full published Privacy Policy anytime at https://kanakkupilla.in/privacy.";

    public static IReadOnlyList<OnboardingStoryCardItem> StoryItems { get; } =
    [
        new(
            "shield",
            "Private Local Vault",
            "Your ledger stays encrypted on your device by default, with optional cloud sync only when you choose it."),
        new(
            "wallet",
            "Budgets & Bills Together",
            "Manage accounts, EMIs, recurring bills, and savings goals in one calm workspace."),
        new(
            "verified-user-filled",
            "Your Backup, Your Drive",
            "Save post-quantum KNKPBAK2 encrypted backups locally or to your own cloud drive."),
    ];

    public const string LegalTermsUrl = "https://kanakkupilla.in/privacy";

    public static IReadOnlyList<KanakkupillaTermsHighlight> TermsHighlightItems { get; } =
    [
        new(
            "lock-filled",
            "Local-first & encrypted on device",
            "Your ledger, budgets, loans, and documents stay encrypted in SQLCipher on your device by default."),
        new(
            "devices",
            "Optional Innvt One sync",
            "Encrypted cloud sync and server features remain off unless you explicitly enable and sign in to them."),
        new(
            "save",
            "Encrypted backups you control",
            "Choose Local Only, iCloud Drive, Google Drive, OneDrive, or your own folder with post-quantum protection."),
        new(
            "verified-user-filled",
            "Zero behavioral ad tracking",
            "Your financial records are never sold or used for advertising profiles; review full legal terms anytime."),
    ];

#if !INNVT_FRAMEWORK_OPENSOURCE
    public static IReadOnlyList<InnvtTermsHighlight> ToFrameworkTermsHighlights()
        => TermsHighlightItems
            .Select(static h => new InnvtTermsHighlight(h.IconGlyph, h.Title, h.Summary))
            .ToArray();
#endif

    public const string WhatsNewHeadline = "Calm start, private drive backups & faster daily flow.";

    public static IReadOnlyList<OnboardingWhatsNewHighlightItem> WhatsNewHighlights { get; } =
    [
        new(
            "shield",
            "WhatsApp-Style Backup Choice",
            "Back up encrypted KNKPBAK2 vaults to this device, iCloud Drive, Google Drive, OneDrive, or any custom folder."),
        new(
            "sparkles",
            "Flash-Free Startup Gate",
            "Returning sessions open directly into your PIN lock or Wealth Overview without welcome flashes."),
        new(
            "devices",
            "Review Terms & Updates Anytime",
            "Re-open What's New, read Terms & Privacy, or switch backup cadence anytime in Settings."),
    ];

    public const string WhatsNewTechnicalNotes =
        "Framework Wave 33 startup gate & backup location resolver · persistent FirstRun onboarding · " +
        "once-per-version What's New overlay · KNKPBAK2 sidecar manifest metadata · " +
        "Innvt One Cloud Sync staged behind Framework gateway (Coming Soon).";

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
