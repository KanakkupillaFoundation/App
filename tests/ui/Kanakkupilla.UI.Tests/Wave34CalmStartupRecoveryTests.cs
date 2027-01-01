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
    public async Task DatabaseKeyUnavailable_omits_archive_controls_and_wires_restore_and_quit_cleanly()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave34CalmStartupRecoveryTests));
        await session.Dispatch(() =>
        {
            var restoreCalls = 0;
            var quitCalls = 0;
            var handlers = new StartupDatabaseRecoveryHandlers(
                CanMigrateLegacyKeychain: false,
                MigrateLegacyKeychainAsync: () => Task.FromResult(new StartupRecoveryOutcome(false, "Unused")),
                RelaunchApplication: () => { },
                QuitApplication: () => quitCalls++,
                CanRestoreFromBackup: true,
                BackupSummaryPreview: "Encrypted backup from Jan 1, 2027.",
                RestoreFromBackupAsync: () =>
                {
                    restoreCalls++;
                    return Task.FromResult(new StartupRecoveryOutcome(
                        true,
                        "Encrypted backup ready to import cleanly."));
                });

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
                Assert.DoesNotContain(
                    recoveryHost.GetVisualDescendants().OfType<Control>(),
                    c => c.Name is "PART_ArchiveButton" or "PART_ArchiveConfirmBanner" or "PART_ConfirmArchiveButton" or "PART_CancelArchiveButton");
                Assert.DoesNotContain(
                    recoveryHost.GetVisualDescendants().OfType<Button>(),
                    b => string.Equals(b.Content?.ToString(), "Archive & Start Fresh", StringComparison.Ordinal));

                var restoreButton = FindByName<Button>(recoveryHost, "PART_RestoreBackupButton");
                var quitButton = FindByName<Button>(recoveryHost, "PART_QuitButton");
                restoreButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Settle(window);

                Assert.Equal(1, restoreCalls);
                Assert.Contains("ready to import cleanly", recoveryHost.StatusMessage ?? string.Empty, StringComparison.Ordinal);

                quitButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(1, quitCalls);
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
    public async Task Wave36_migration_recovery_reasons_wire_backup_restore_and_retry_without_archive_controls(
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
                Assert.DoesNotContain(
                    recoveryHost.GetVisualDescendants().OfType<Control>(),
                    c => c.Name is "PART_ArchiveButton" or "PART_ArchiveConfirmBanner" or "PART_ConfirmArchiveButton" or "PART_CancelArchiveButton");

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

                var restoreButton = FindByName<Button>(recoveryHost, "PART_RestoreBackupButton");
                var retryButton = FindByName<Button>(recoveryHost, "PART_RetryButton");
                var quitButton = FindByName<Button>(recoveryHost, "PART_QuitButton");

                Assert.True(restoreButton.IsVisible);
                Assert.True(quitButton.IsVisible);
                restoreButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Settle(window);
                Assert.Equal(1, restoreCalls);
                Assert.Equal(1, restoreEventCount);

                if (reason == LocalStartupRefusalReason.DowngradeRequired)
                {
                    Assert.False(retryButton.IsVisible);
                    Assert.Contains("primary", restoreButton.Classes);
                }
                else
                {
                    Assert.True(retryButton.IsVisible);
                    Assert.Contains("primary", retryButton.Classes);
                    Assert.Contains("secondary", restoreButton.Classes);
                    Assert.Contains("secondary", quitButton.Classes);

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

    [Theory]
    [InlineData(LocalStartupRefusalReason.DatabaseKeyUnavailable)]
    [InlineData(LocalStartupRefusalReason.DowngradeRequired)]
    public async Task Wave37_startup_recovery_escapes_outer_scrollviewer_has_drag_strip_and_suppresses_fluent_blue(
        LocalStartupRefusalReason reason)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Wave34CalmStartupRecoveryTests));
        await session.Dispatch(() =>
        {
            var handlers = new StartupDatabaseRecoveryHandlers(
                CanMigrateLegacyKeychain: false,
                MigrateLegacyKeychainAsync: () => Task.FromResult(new StartupRecoveryOutcome(false, "Unused")),
                RelaunchApplication: () => { },
                QuitApplication: () => { },
                CanRestoreFromBackup: false,
                BackupSummaryPreview: null,
                RestoreFromBackupAsync: null,
                RetryAsync: reason == LocalStartupRefusalReason.DowngradeRequired
                    ? null
                    : () => Task.FromResult(new StartupRecoveryOutcome(true, "Retried")));

            var view = new LocalStartupRefusalView(
                expectedRefusal: true,
                reason: reason,
                recoveryHandlers: handlers);

            var window = new Window { Width = 960, Height = 760, Content = view };
            window.Show();
            try
            {
                Settle(window);

                var outerScroller = view.FindControl<ScrollViewer>("StartupRecoveryScrollViewer");
                Assert.NotNull(outerScroller);
                Assert.False(outerScroller.IsVisible);

                var recoveryHost = view.GetVisualDescendants().OfType<InnvtStartupRecoveryHost>().Single();
                Assert.DoesNotContain(
                    recoveryHost.GetVisualAncestors(),
                    ancestor => ancestor is ScrollViewer);

                var dragStrip = FindByName<Border>(recoveryHost, "PART_WindowDragStrip");
                Assert.True(dragStrip.IsVisible);
                Assert.True(dragStrip.IsHitTestVisible);
                Assert.True(dragStrip.Height >= 44d);
                if (OperatingSystem.IsMacOS())
                    Assert.True(dragStrip.Margin.Left >= 78d);

                var techToggle = FindByName<ToggleButton>(recoveryHost, "PART_TechnicalDetailsToggle");
                techToggle.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Settle(window);

                var toggleBorder = FindByName<Border>(recoveryHost, "PART_DisclosureToggleBorder");
                if (toggleBorder.Background is Avalonia.Media.ISolidColorBrush solid)
                {
                    var c = solid.Color;
                    Assert.False(c.A > 180 && c.R < 50 && c.B > 170);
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
