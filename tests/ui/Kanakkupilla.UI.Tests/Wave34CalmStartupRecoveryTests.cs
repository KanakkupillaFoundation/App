using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Innvt.Framework.Avalonia.Controls;
using Kanakkupilla.UI.Views;

namespace Kanakkupilla.UI.Tests;

public sealed class Wave34CalmStartupRecoveryTests
{
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DatabaseKeyUnavailable_renders_calm_single_surface_with_logo_and_collapsed_technical_details(
        bool canMigrateLegacyKeychain)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave34CalmStartupRecoveryTests));
        await session.Dispatch(() =>
        {
            var handlers = new StartupDatabaseRecoveryHandlers(
                CanMigrateLegacyKeychain: canMigrateLegacyKeychain,
                MigrateLegacyKeychainAsync: () => Task.FromResult(new StartupRecoveryOutcome(true, "Moved")),
                ArchiveAndResetAsync: () => Task.FromResult(new StartupRecoveryOutcome(true, "Archived")),
                RelaunchApplication: () => { },
                QuitApplication: () => { });

            var view = new LocalStartupRefusalView(
                expectedRefusal: true,
                reason: LocalStartupRefusalReason.DatabaseKeyUnavailable,
                recoveryHandlers: handlers);

            var window = new Window
            {
                Width = 960,
                Height = 760,
                Content = view,
            };
            window.Show();
            try
            {
                Settle(window);

                var recoveryHost = view.GetVisualDescendants().OfType<InnvtStartupRecoveryHost>().Single();
                Assert.NotNull(recoveryHost.LogoContent);
                Assert.False(string.IsNullOrWhiteSpace(recoveryHost.DetailDiagnostics));
                Assert.False(recoveryHost.IsTechnicalDetailsExpanded);

                var surface = FindByName<Control>(recoveryHost, "PART_RecoverySurface");
                var logoHost = FindByName<Control>(recoveryHost, "PART_RecoveryLogoHost");
                Assert.True(surface.MaxWidth <= 581.0);
                Assert.True(logoHost.IsVisible);

                var visibleTitle = FindByName<TextBlock>(recoveryHost, "PART_ErrorTitle");
                var visibleSummary = FindByName<TextBlock>(recoveryHost, "PART_ErrorSummary");
                Assert.True(visibleTitle.IsVisible);
                Assert.True(visibleSummary.IsVisible);
                Assert.False(string.IsNullOrWhiteSpace(visibleTitle.Text));
                Assert.False(string.IsNullOrWhiteSpace(visibleSummary.Text));

                Assert.DoesNotContain("keychain", visibleTitle.Text!, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("sqlcipher", visibleTitle.Text!, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("keychain", visibleSummary.Text!, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("sqlcipher", visibleSummary.Text!, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("vault", visibleSummary.Text!, StringComparison.OrdinalIgnoreCase);

                var toggle = FindByName<ToggleButton>(recoveryHost, "PART_TechnicalDetailsToggle");
                var card = FindByName<Control>(recoveryHost, "PART_TechnicalDetailsCard");
                var body = FindByName<Control>(recoveryHost, "PART_TechnicalDetailsBody");
                var detailsText = FindByName<TextBlock>(recoveryHost, "PART_DetailDiagnostics");

                Assert.True(card.IsVisible);
                Assert.False(body.IsVisible);
                Assert.False(string.IsNullOrWhiteSpace(detailsText.Text));
                Assert.Contains("SQLCipher", detailsText.Text!, StringComparison.OrdinalIgnoreCase);

                toggle.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Settle(window);

                Assert.True(recoveryHost.IsTechnicalDetailsExpanded);
                Assert.True(body.IsVisible);
                Assert.Equal(true, toggle.IsChecked);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task DatabaseKeyUnavailable_archive_confirmation_invokes_reset_callback_and_shows_outcome()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave34CalmStartupRecoveryTests));
        await session.Dispatch(() =>
        {
            var archiveCalls = 0;
            var handlers = new StartupDatabaseRecoveryHandlers(
                CanMigrateLegacyKeychain: false,
                MigrateLegacyKeychainAsync: () => Task.FromResult(new StartupRecoveryOutcome(false, "Unused")),
                ArchiveAndResetAsync: () =>
                {
                    archiveCalls++;
                    return Task.FromResult(new StartupRecoveryOutcome(
                        true,
                        "Archived existing files safely. Onboarding state was reset so you can start fresh."));
                },
                RelaunchApplication: () => { },
                QuitApplication: () => { });

            var view = new LocalStartupRefusalView(
                expectedRefusal: true,
                reason: LocalStartupRefusalReason.DatabaseKeyUnavailable,
                recoveryHandlers: handlers);

            var window = new Window
            {
                Width = 960,
                Height = 760,
                Content = view,
            };
            window.Show();
            try
            {
                Settle(window);

                var recoveryHost = view.GetVisualDescendants().OfType<InnvtStartupRecoveryHost>().Single();
                var archiveButton = FindByName<Button>(recoveryHost, "PART_ArchiveButton");
                archiveButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Settle(window);

                Assert.True(recoveryHost.IsArchiveConfirmationOpen);
                var confirmButton = FindByName<Button>(recoveryHost, "PART_ConfirmArchiveButton");
                confirmButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Settle(window);

                Assert.Equal(1, archiveCalls);
                Assert.Contains("Onboarding state was reset", recoveryHost.StatusMessage ?? string.Empty, StringComparison.Ordinal);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(LocalStartupRefusalReason.DowngradeRequired)]
    [InlineData(LocalStartupRefusalReason.MigrationFailedRestored)]
    public async Task Wave35_migration_recovery_reasons_wire_backup_restore_retry_and_calm_archive_hierarchy(
        LocalStartupRefusalReason reason)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave34CalmStartupRecoveryTests));
        await session.Dispatch(() =>
        {
            var restoreCalls = 0;
            var retryCalls = 0;
            var restoreEventCount = 0;
            var retryEventCount = 0;
            const string backupPreview = "Verified pre-update snapshot from Jan 1, 2027 (app v0.2.2).";

            var handlers = new StartupDatabaseRecoveryHandlers(
                CanMigrateLegacyKeychain: false,
                MigrateLegacyKeychainAsync: () => Task.FromResult(new StartupRecoveryOutcome(true, "Moved")),
                ArchiveAndResetAsync: () => Task.FromResult(new StartupRecoveryOutcome(true, "Archived")),
                RelaunchApplication: () => { },
                QuitApplication: () => { },
                CanRestoreFromBackup: true,
                BackupSummaryPreview: backupPreview,
                RestoreFromBackupAsync: () =>
                {
                    restoreCalls++;
                    return Task.FromResult(new StartupRecoveryOutcome(true, "Restored pre-update snapshot."));
                },
                RetryAsync: () =>
                {
                    retryCalls++;
                    return Task.FromResult(new StartupRecoveryOutcome(true, "Retrying local startup..."));
                });

            var view = new LocalStartupRefusalView(
                expectedRefusal: true,
                reason: reason,
                recoveryHandlers: handlers);

            var window = new Window
            {
                Width = 960,
                Height = 760,
                Content = view,
            };
            window.Show();
            try
            {
                Settle(window);

                var recoveryHost = view.GetVisualDescendants().OfType<InnvtStartupRecoveryHost>().Single();
                recoveryHost.RestoreFromBackupRequested += (_, _) => restoreEventCount++;
                recoveryHost.RetryRequested += (_, _) => retryEventCount++;
                Assert.True(recoveryHost.CanRestoreFromBackup);
                Assert.Equal(backupPreview, recoveryHost.BackupSummaryPreview);

                var visibleTitle = FindByName<TextBlock>(recoveryHost, "PART_ErrorTitle");
                var visibleSummary = FindByName<TextBlock>(recoveryHost, "PART_ErrorSummary");
                Assert.True(visibleTitle.IsVisible);
                Assert.True(visibleSummary.IsVisible);
                Assert.DoesNotContain("sqlcipher", visibleTitle.Text!, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("sqlcipher", visibleSummary.Text!, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("ef core", visibleSummary.Text!, StringComparison.OrdinalIgnoreCase);

                var banner = FindByName<Control>(recoveryHost, "PART_BackupSummaryBanner");
                var bannerText = FindByName<TextBlock>(recoveryHost, "PART_BackupSummaryText");
                Assert.True(banner.IsVisible);
                Assert.Contains(backupPreview, bannerText.Text ?? string.Empty, StringComparison.Ordinal);

                var archiveButton = FindByName<Button>(recoveryHost, "PART_ArchiveButton");
                var restoreButton = FindByName<Button>(recoveryHost, "PART_RestoreBackupButton");
                var retryButton = FindByName<Button>(recoveryHost, "PART_RetryButton");

                Assert.True(restoreButton.IsVisible);
                restoreButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Settle(window);
                Assert.Equal(1, restoreCalls);
                Assert.Equal(1, restoreEventCount);

                if (reason == LocalStartupRefusalReason.DowngradeRequired)
                {
                    Assert.False(retryButton.IsVisible);
                    Assert.False(archiveButton.IsVisible);
                    Assert.Contains("primary", restoreButton.Classes);
                }
                else
                {
                    Assert.True(archiveButton.IsVisible);
                    Assert.Contains("secondary", archiveButton.Classes);
                    Assert.DoesNotContain("primary", archiveButton.Classes);
                    Assert.True(retryButton.IsVisible);
                    Assert.Contains("primary", retryButton.Classes);

                    retryButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    Settle(window);
                    Assert.Equal(1, retryCalls);
                    Assert.Equal(1, retryEventCount);
                }
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static T FindByName<T>(Control root, string name) where T : Control
    {
        foreach (var descendant in root.GetVisualDescendants())
        {
            if (descendant is T match && string.Equals(match.Name, name, StringComparison.Ordinal))
            {
                return match;
            }
        }

        throw new InvalidOperationException($"Unable to find control '{name}' of type {typeof(T).Name}.");
    }

    private static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }
}
