using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Innvt.Framework.Abstractions.Lifecycle;
using Innvt.Framework.Abstractions.Security;
using Innvt.Framework.Avalonia.Controls;
using Kanakkupilla.Application.Services;
using Kanakkupilla.UI.Controls;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.Views;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class StartupRefusalAndDesktopCloseTests
{
    public static AppBuilder BuildAvaloniaApp() => DatePickerAccessibilityTests.BuildAvaloniaApp();

    [Fact]
    public async Task DatabaseKeyUnavailable_view_supports_explicit_migration_and_two_step_archive_confirmation()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(StartupRefusalAndDesktopCloseTests));
        await session.Dispatch(async () =>
        {
            var migrateCalls = 0;
            var archiveCalls = 0;
            var relaunchCalls = 0;
            var quitCalls = 0;
            var migrateShouldSucceed = false;

            var handlers = new StartupDatabaseRecoveryHandlers(
                CanMigrateLegacyKeychain: true,
                MigrateLegacyKeychainAsync: () =>
                {
                    migrateCalls++;
                    return Task.FromResult(migrateShouldSucceed
                        ? new StartupRecoveryOutcome(true, "Migrated successfully.")
                        : new StartupRecoveryOutcome(false, "User declined legacy Keychain."));
                },
                ArchiveAndResetAsync: () =>
                {
                    archiveCalls++;
                    return Task.FromResult(new StartupRecoveryOutcome(true, "Archived safely."));
                },
                RelaunchApplication: () => relaunchCalls++,
                QuitApplication: () => quitCalls++);

            var view = new LocalStartupRefusalView(
                expectedRefusal: true,
                reason: LocalStartupRefusalReason.DatabaseKeyUnavailable,
                recoveryHandlers: handlers);

            var window = new Window { Width = 720, Height = 560, Content = view };
            try
            {
                window.Show();
                window.UpdateLayout();

                var host = Assert.IsType<InnvtStartupRecoveryHost>(
                    view.GetLogicalDescendants().OfType<InnvtStartupRecoveryHost>().Single());
                var retryButton = Assert.IsType<Button>(
                    host.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "PART_RetryButton"));
                var migrateButton = Assert.IsType<Button>(
                    host.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "PART_MigrateLegacyButton"));
                var archiveButton = Assert.IsType<Button>(
                    host.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "PART_ArchiveButton"));
                var confirmBanner = Assert.IsType<Border>(
                    host.GetLogicalDescendants().OfType<Border>().Single(b => b.Name == "PART_ArchiveConfirmBanner"));
                var confirmButton = Assert.IsType<Button>(
                    host.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "PART_ConfirmArchiveButton"));
                var cancelButton = Assert.IsType<Button>(
                    host.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "PART_CancelArchiveButton"));
                var quitButton = Assert.IsType<Button>(
                    host.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "PART_QuitButton"));
                var statusToast = Assert.IsType<AlertToast>(
                    host.GetLogicalDescendants().OfType<AlertToast>().Single(c => c.Name == "PART_StatusToast"));

                Assert.False(retryButton.IsVisible);
                Assert.True(migrateButton.IsVisible);
                Assert.True(archiveButton.IsVisible);
                Assert.True(quitButton.IsVisible);
                Assert.False(confirmBanner.IsVisible);

                // SolidSurfaceAdaptation drives InnvtStartupRecoveryHost.IsSolid cleanly.
                SolidSurfaceAdaptation.SetIsSolidEffective(host, true);
                Assert.True(host.IsSolid);
                SolidSurfaceAdaptation.SetIsSolidEffective(host, false);
                Assert.False(host.IsSolid);

                // Failed migration surfaces message and never relaunches.
                migrateButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await view.ActiveRecoveryTask!;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(1, migrateCalls);
                Assert.Equal(0, relaunchCalls);
                Assert.True(statusToast.IsVisible);
                Assert.Contains("declined", host.StatusMessage, StringComparison.Ordinal);

                // Successful migration triggers clean relaunch.
                migrateShouldSucceed = true;
                migrateButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await view.ActiveRecoveryTask!;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(2, migrateCalls);
                Assert.Equal(1, relaunchCalls);

                // Two-step confirmation prevents accidental archival before explicit confirmation.
                archiveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(confirmBanner.IsVisible);
                Assert.Equal(0, archiveCalls);

                cancelButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(confirmBanner.IsVisible);
                Assert.Equal(0, archiveCalls);

                archiveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(confirmBanner.IsVisible);
                confirmButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await view.ActiveRecoveryTask!;
                Dispatcher.UIThread.RunJobs();
                Assert.False(confirmBanner.IsVisible);
                Assert.Equal(1, archiveCalls);
                Assert.Equal(2, relaunchCalls);

                // Quit request invokes desktop quit callback cleanly.
                quitButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(1, quitCalls);

                // Switching back to a non-key-recovery refusal clears all interactive buttons from the logical tree.
                view.SetExpectedRefusal(expectedRefusal: true, reason: LocalStartupRefusalReason.ProtectedProfile);
                Assert.True(view.FindControl<Border>("StartupRefusalHeroCard")!.IsVisible);
                Assert.DoesNotContain(view.GetLogicalDescendants(), control => control is Button or TextBox);
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task DatabaseKeyUnavailable_omits_legacy_migration_button_when_host_disables_keychain_migration()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(StartupRefusalAndDesktopCloseTests));
        await session.Dispatch(() =>
        {
            var handlers = new StartupDatabaseRecoveryHandlers(
                CanMigrateLegacyKeychain: false,
                MigrateLegacyKeychainAsync: () => Task.FromResult(new StartupRecoveryOutcome(false, "Unsupported")),
                ArchiveAndResetAsync: () => Task.FromResult(new StartupRecoveryOutcome(true, "Archived")));

            var view = new LocalStartupRefusalView(
                expectedRefusal: true,
                reason: LocalStartupRefusalReason.DatabaseKeyUnavailable,
                recoveryHandlers: handlers);

            var host = Assert.IsType<InnvtStartupRecoveryHost>(
                view.GetLogicalDescendants().OfType<InnvtStartupRecoveryHost>().Single());
            var migrateButton = Assert.IsType<Button>(
                host.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "PART_MigrateLegacyButton"));
            var archiveButton = Assert.IsType<Button>(
                host.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == "PART_ArchiveButton"));
            Assert.False(host.CanMigrateLegacyKey);
            Assert.False(migrateButton.IsVisible);
            Assert.True(archiveButton.IsVisible);
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Desktop_startup_failure_with_borrowed_lease_unblocks_close_and_shuts_down_quickly(
        bool clearBorrowedLeaseBeforeClose)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(StartupRefusalAndDesktopCloseTests));
        await session.Dispatch(async () =>
        {
            var app = new App();
            var owner = new FakeDesktopLoopOwner();
            var lease = new DummyProfileLease();

            SetField(app, "_originalDesktopLoopOwner", owner);
            SetField(app, "_profileLease", lease);
            SetField(app, "_profileLeaseBorrowed", true);
            SetField(app, "_startupFailure", new DatabaseKeyRecoveryRequiredException("Key unavailable in 0600 vault."));
            SetField(app, "_startupExpectedRefusal", true);

            var refusalReason = (LocalStartupRefusalReason)InvokePrivate(app, "GetStartupRefusalReason")!;
            Assert.Equal(LocalStartupRefusalReason.DatabaseKeyUnavailable, refusalReason);

            var shutdownCalls = 0;
            app.DesktopShutdownInvoker = _ => shutdownCalls++;
            app.ApplicationLifetime = RecordingServiceProxy.Create<IClassicDesktopStyleApplicationLifetime>(
                (method, _) =>
                {
                    if (method.Name == "TryShutdown")
                    {
                        shutdownCalls++;
                        return true;
                    }
                    throw new InvalidOperationException($"Unexpected desktop lifetime call: {method.Name}");
                });

            var secureController = new RecordingSecureStorageController();
            InvokePrivate(app, "BindDesktopSecureStorage", secureController);

            try
            {
                if (clearBorrowedLeaseBeforeClose)
                {
                    app.ClearBorrowedProfileLeaseAfterHostRelease();
                    Assert.Null(GetField(app, "_profileLease"));
                }

                var stopwatch = Stopwatch.StartNew();
                InvokePrivate(app, "BeginDesktopClose");
                Assert.True(app.HasDesktopShutdownDrainInitiated);
                Assert.Equal(1, secureController.NotifyShuttingDownCalls);
                var closeTask = Assert.IsAssignableFrom<Task>(GetField(app, "_desktopClose"));
                await closeTask;
                Dispatcher.UIThread.RunJobs();
                stopwatch.Stop();

                Assert.True(
                    stopwatch.Elapsed < TimeSpan.FromMilliseconds(200),
                    $"Expected non-blocking startup refusal close under 200ms; took {stopwatch.ElapsedMilliseconds}ms.");
                Assert.True((bool)InvokePrivate(app, "CanReturnOriginalManagedDesktopLoop")!);
                Assert.True((bool)GetField(app, "_allowDesktopClose")!);
                Assert.Equal(1, shutdownCalls);
                Assert.False(lease.Disposed); // Host loop retains borrowed lease custody for Desktop disposal.
                Assert.Same(closeTask, GetField(app, "_desktopClose"));
                Assert.NotNull(owner.ChildrenTask);
                Assert.True(owner.ChildrenTask!.IsCompleted);

                app.RequireOriginalClosedDesktopChildren(owner, owner.ChildrenTask);
            }
            finally
            {
                InvokePrivate(app, "BindDesktopSecureStorage", [null]);
                app.DesktopShutdownInvoker = null;
                app.ApplicationLifetime = null;
                App.DatabaseRecoveryHandlers = null;
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Repeated_shutdown_request_during_pending_drain_unblocks_close_immediately()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(StartupRefusalAndDesktopCloseTests));
        await session.Dispatch(() =>
        {
            var app = new App();
            var shutdownCalls = 0;
            app.DesktopShutdownInvoker = _ => shutdownCalls++;
            app.ApplicationLifetime = RecordingServiceProxy.Create<IClassicDesktopStyleApplicationLifetime>(
                (method, _) => method.Name == "TryShutdown"
                    ? true
                    : throw new InvalidOperationException($"Unexpected call: {method.Name}"));

            try
            {
                SetField(app, "_desktopCloseClaimed", true);
                var shutdownArgs = new ShutdownRequestedEventArgs();
                InvokePrivate(app, "OnShutdownRequested", null, shutdownArgs);
                Assert.True(shutdownArgs.Cancel);
                Dispatcher.UIThread.RunJobs();

                Assert.True((bool)GetField(app, "_allowDesktopClose")!);
                Assert.Equal(1, shutdownCalls);
            }
            finally
            {
                app.DesktopShutdownInvoker = null;
                app.ApplicationLifetime = null;
            }
        }, CancellationToken.None);
    }

    private static object? GetField(object target, string name)
        => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target);

    private static void SetField(object target, string name, object? value)
        => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    private static object? InvokePrivate(object target, string name, params object?[] arguments)
    {
        try
        {
            return target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(target, arguments);
        }
        catch (TargetInvocationException failure) when (failure.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure.InnerException).Throw();
            throw;
        }
    }

    private sealed class DummyProfileLease : IProcessProfileLease
    {
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    private sealed class FakeDesktopLoopOwner : IOriginalDesktopLoopOwner
    {
        public Task? ChildrenTask { get; private set; }

        public void ReceiveOriginalApplication(App sameApplication, IClassicDesktopStyleApplicationLifetime actualLifetime)
        {
        }

        public void ReceiveOriginalChildrenDrain(App sameApplication, Task exactChildrenFullTask)
            => ChildrenTask = exactChildrenFullTask;

        public void RequireOriginalLoopReturned(App sameApplication, Task exactChildrenFullTask)
        {
        }
    }

    private sealed class RecordingSecureStorageController : IInnvtSecureStorageController
    {
        public int NotifyShuttingDownCalls { get; private set; }
        public InnvtSecureStorageCustodyMode CustodyMode => default;
        public MasterKeyCustodyStatus LastCustodyStatus => MasterKeyCustodyStatus.Success;
        public bool HasUserDeniedKeychain => false;
        public bool IsShuttingDown => NotifyShuttingDownCalls > 0;
        public void NotifyShuttingDown() => NotifyShuttingDownCalls++;
        public void ResetDenyLatchForExplicitRetry() { }
        public Task<string?> GetAsync(string key) => Task.FromResult<string?>(null);
        public Task SetAsync(string key, string value) => Task.CompletedTask;
        public Task<bool> RemoveAsync(string key) => Task.FromResult(false);
        public Task<IReadOnlyList<string>> ListKeysAsync()
            => Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
        public void Dispose() { }
    }
}
