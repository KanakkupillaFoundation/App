using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Runtime.ExceptionServices;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class SettingsRestoreLifetimeTests
{
    [Fact]
    public async Task RestoredEnabledPin_ReplacesDisabledRuntimePolicyAndRequiresVerification()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new RestoreFixture();
            fixture.LockState.Configure(false);
            await fixture.SelectAsync();

            await fixture.ViewModel.RestoreLatestBackupCommand.ExecuteAsync(null);

            Assert.Equal(1, fixture.ImportCalls);
            Assert.True(fixture.LockState.IsLockRequired);
            Assert.False(fixture.LockState.IsUnlocked);
            Assert.Equal(typeof(OnboardingViewModel), fixture.ClearedTo);
            Assert.False(fixture.ViewModel.IsRestorePending);
            Assert.Empty(fixture.ViewModel.RestoreRecoveryPassword);
            Assert.True(fixture.File.IsDisposed);
            Assert.Contains("Restored", fixture.ViewModel.BackupStatus);
            Assert.Equal(1, fixture.LifecycleInvalidations);
            Assert.Equal(1, fixture.PreviewInvalidations);
        });
    }

    [Fact]
    public async Task CommittedRestoreAfterDeparture_AppliesGlobalSecurityWithoutPublishingStaleSettings()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new RestoreFixture();
            fixture.LockState.Configure(false);
            fixture.ImportCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await fixture.SelectAsync();
            var restore = fixture.ViewModel.RestoreLatestBackupCommand.ExecuteAsync(null);
            await fixture.ViewModel.OnNavigatedFromAsync();
            var statusAfterDeparture = fixture.ViewModel.BackupStatus;

            fixture.ImportCompletion.SetResult(fixture.Metadata);
            await restore;

            Assert.True(fixture.LockState.IsLockRequired);
            Assert.False(fixture.LockState.IsUnlocked);
            Assert.Equal(typeof(OnboardingViewModel), fixture.ClearedTo);
            Assert.Equal(statusAfterDeparture, fixture.ViewModel.BackupStatus);
            Assert.False(fixture.ViewModel.IsRestorePending);
            Assert.Empty(fixture.ViewModel.RestoreRecoveryPassword);
        });
    }

    [Fact]
    public async Task BackupPickerReturningAfterDeparture_DisposesFileWithoutCreatingPendingRestore()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new RestoreFixture();
            fixture.PickerCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var choose = fixture.ViewModel.RestoreLatestBackupCommand.ExecuteAsync(null);
            await fixture.ViewModel.OnNavigatedFromAsync();
            var statusAfterDeparture = fixture.ViewModel.BackupStatus;

            fixture.PickerCompletion.SetResult(fixture.File);
            await choose;

            Assert.True(fixture.File.IsDisposed);
            Assert.False(fixture.ViewModel.IsRestorePending);
            Assert.Equal(statusAfterDeparture, fixture.ViewModel.BackupStatus);
            Assert.Equal(0, fixture.MetadataCalls);
            Assert.Equal(0, fixture.ImportCalls);
        });
    }

    [Fact]
    public async Task MetadataReturningAfterCancel_CannotReopenConfirmation()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new RestoreFixture();
            fixture.MetadataCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var choose = fixture.ViewModel.RestoreLatestBackupCommand.ExecuteAsync(null);
            fixture.ViewModel.CancelRestoreCommand.Execute(null);
            var canceledStatus = fixture.ViewModel.BackupStatus;

            fixture.MetadataCompletion.SetResult(fixture.Metadata);
            await choose;

            Assert.False(fixture.ViewModel.IsRestorePending);
            Assert.True(fixture.File.IsDisposed);
            Assert.Equal(canceledStatus, fixture.ViewModel.BackupStatus);
            Assert.Equal(0, fixture.ImportCalls);
        });
    }

    [Fact]
    public async Task CommittedRestore_DefersPolicyDecisionToFreshOnboardingEvenIfOldPolicyReadWouldFail()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new RestoreFixture { PolicyReadFailure = new IOException("local settings unavailable") };
            fixture.LockState.Configure(false);
            await fixture.SelectAsync();

            await fixture.ViewModel.RestoreLatestBackupCommand.ExecuteAsync(null);

            Assert.Equal(1, fixture.ImportCalls);
            Assert.True(fixture.LockState.IsLockRequired);
            Assert.False(fixture.LockState.IsUnlocked);
            Assert.Equal(typeof(OnboardingViewModel), fixture.ClearedTo);
            Assert.Contains("Restored", fixture.ViewModel.BackupStatus);
            Assert.DoesNotContain("Restore failed", fixture.ViewModel.BackupStatus);
            Assert.False(fixture.ViewModel.IsRestorePending);
            Assert.Empty(fixture.ViewModel.RestoreRecoveryPassword);
        });
    }

    [Fact]
    public async Task ProviderCleanupFailureBeforeErase_PreservesActiveProfilePolicyAndRejectsErasureClaim()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new RestoreFixture
            {
                DeleteFailure = new BackupException(BackupFailureReason.ProviderSettingsCleanupFailed,
                    "Protected provider settings could not be removed; local financial data was not erased."),
            };
            fixture.LockState.Configure(true);
            fixture.LockState.Unlock();
            fixture.ViewModel.IsPinEnabled = true;
            fixture.ViewModel.IsBiometricEnabled = true;
            fixture.ViewModel.SetupStatusText = "Local setup complete";
            await fixture.ViewModel.DeleteLocalDataCommand.ExecuteAsync(null);

            await fixture.ViewModel.DeleteLocalDataCommand.ExecuteAsync(null);

            Assert.Equal(1, fixture.DeleteCalls);
            Assert.Equal(0, fixture.LifecycleInvalidations);
            Assert.True(fixture.LockState.IsLockRequired);
            Assert.True(fixture.LockState.IsUnlocked);
            Assert.True(fixture.ViewModel.IsPinEnabled);
            Assert.True(fixture.ViewModel.IsBiometricEnabled);
            Assert.Equal("Local setup complete", fixture.ViewModel.SetupStatusText);
            Assert.False(fixture.ViewModel.IsDeleteLocalDataPending);
            Assert.DoesNotContain("were erased", fixture.ViewModel.BackupStatus);
            Assert.Contains("not erased", fixture.ViewModel.BackupStatus);
            Assert.Null(fixture.ClearedTo);
        });
    }

    [Fact]
    public async Task EraseDatabaseFailureAfterProviderCleanup_ReconcilesVisibleChildAcrossGenerationWithoutHttp()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var rates = new RecordingLiveRateService();
            var session = new RecordingLiveRateSession();
            var fixture = new RestoreFixture(rates, session)
            {
                DeletePrephase = () => rates.ClearLocalConfigurationAsync(),
                DeleteFailure = new IOException("The database erase did not commit."),
            };
            fixture.LockState.Configure(false);
            // This focused fixture starts on the existing Settings visit; enter its real child without
            // loading unrelated appearance services that this restore-lifetime fixture does not supply.
            var child = Assert.IsType<LiveExchangeRateSettingsViewModel>(fixture.ViewModel.LiveExchangeRates);
            await child.OnNavigatedToAsync();
            Assert.True(child.IsLiveEnabled);
            Assert.True(child.HasApiKey);
            Assert.Equal(5, child.Quotes.Count);
            var initialReads = rates.StatusCalls;
            child.ApiKeyDraft = "discard-this-test-key";

            await fixture.ViewModel.DeleteLocalDataCommand.ExecuteAsync(null);
            await fixture.ViewModel.DeleteLocalDataCommand.ExecuteAsync(null);

            Assert.Equal(1, fixture.DeleteCalls);
            Assert.Equal(1, fixture.LifecycleInvalidations);
            Assert.Equal(initialReads + 1, rates.StatusCalls);
            Assert.Equal(1, session.ConfigurationChanges);
            Assert.Equal(0, rates.RefreshCalls);
            Assert.Equal(0, session.RefreshCalls);
            Assert.False(child.IsLiveEnabled);
            Assert.False(child.HasApiKey);
            Assert.Empty(child.Quotes);
            Assert.Empty(child.ApiKeyDraft);
            Assert.Contains("No provider key", child.KeyStatus);
            Assert.Contains("manual rates", child.RateStatus);
            Assert.False(fixture.ViewModel.IsDeleteLocalDataPending);
            Assert.Contains("did not commit", fixture.ViewModel.BackupStatus);
            Assert.Contains("may already have been removed", fixture.ViewModel.BackupStatus);
            Assert.DoesNotContain("were erased", fixture.ViewModel.BackupStatus);
            Assert.True(fixture.LockState.IsUnlocked);
            Assert.Null(fixture.ClearedTo);
            await child.OnNavigatedFromAsync();
        });
    }

    [Fact]
    public async Task EraseCleanupFailure_ReportsCommittedErasureAndOffersCleanupRetry()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new RestoreFixture
            {
                DeleteFailure = new BackupException(BackupFailureReason.LocalCleanupFailed, "recovery copies remain"),
            };
            fixture.LockState.Configure(true);
            fixture.ViewModel.IsPinEnabled = true;
            fixture.ViewModel.IsBiometricEnabled = true;
            fixture.ViewModel.PinText = "2649";
            fixture.ViewModel.BackupRecoveryPassword = "secret";
            fixture.ViewModel.BackupRecoveryPasswordConfirmation = "secret";
            await fixture.ViewModel.DeleteLocalDataCommand.ExecuteAsync(null);
            Assert.Contains("External backup and export files are preserved", fixture.ViewModel.BackupStatus);

            await fixture.ViewModel.DeleteLocalDataCommand.ExecuteAsync(null);

            Assert.Equal(1, fixture.DeleteCalls);
            Assert.True(fixture.LockState.IsLockRequired);
            Assert.False(fixture.LockState.IsUnlocked);
            Assert.False(fixture.ViewModel.IsPinEnabled);
            Assert.False(fixture.ViewModel.IsBiometricEnabled);
            Assert.Empty(fixture.ViewModel.PinText);
            Assert.Empty(fixture.ViewModel.BackupRecoveryPassword);
            Assert.Empty(fixture.ViewModel.BackupRecoveryPasswordConfirmation);
            Assert.True(fixture.ViewModel.IsDeleteLocalDataPending);
            Assert.Contains("were erased", fixture.ViewModel.BackupStatus);
            Assert.Contains("retry cleanup", fixture.ViewModel.BackupStatus);
            Assert.Null(fixture.ClearedTo);

            fixture.DeleteFailure = null;
            await fixture.ViewModel.DeleteLocalDataCommand.ExecuteAsync(null);

            Assert.Equal(2, fixture.DeleteCalls);
            Assert.False(fixture.ViewModel.IsDeleteLocalDataPending);
            Assert.Equal(typeof(OnboardingViewModel), fixture.ClearedTo);
        });
    }

    [Fact]
    public async Task EraseCleanupFailureAfterDeparture_KeepsProtectionAndStartsFreshPolicyReadWithoutStalePublication()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new RestoreFixture
            {
                DeleteCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously),
            };
            fixture.LockState.Configure(true);
            await fixture.ViewModel.DeleteLocalDataCommand.ExecuteAsync(null);
            var erase = fixture.ViewModel.DeleteLocalDataCommand.ExecuteAsync(null);
            await fixture.DeleteStarted.Task;
            await fixture.ViewModel.OnNavigatedFromAsync();
            var statusAfterDeparture = fixture.ViewModel.BackupStatus;

            fixture.DeleteCompletion.SetException(new BackupException(BackupFailureReason.LocalCleanupFailed, "recovery copies remain"));
            await erase;

            Assert.True(fixture.LockState.IsLockRequired);
            Assert.False(fixture.LockState.IsUnlocked);
            Assert.Equal(statusAfterDeparture, fixture.ViewModel.BackupStatus);
            Assert.False(fixture.ViewModel.IsDeleteLocalDataPending);
            Assert.Equal(typeof(OnboardingViewModel), fixture.ClearedTo);
        });
    }

    [Theory]
    [InlineData("read", "cancel")]
    [InlineData("metadata", "cancel")]
    [InlineData("dispose", "cancel")]
    [InlineData("metadata", "departure")]
    [InlineData("metadata", "reset")]
    public async Task MetadataInvalidation_DetachesSelectionButRetainsItsEnteredInput(string phase, string action)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new RestoreFixture();
            var stream = new RecordingReadStream(fixture.Retain);
            fixture.File.NextStream = stream;
            if (phase == "read") fixture.File.ReadCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            if (phase == "metadata") fixture.MetadataCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            if (phase == "dispose") stream.DisposeCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);

            await ObserveRestoreAsync(fixture, async () =>
            {
                var choose = fixture.Retain(fixture.ViewModel.RestoreLatestBackupCommand.ExecuteAsync(null));
                await (phase == "read" ? fixture.File.ReadStarted.Task
                    : phase == "metadata" ? fixture.MetadataStarted.Task : stream.DisposeStarted.Task)
                    .WaitAsync(TimeSpan.FromSeconds(10));
                Assert.False(fixture.ViewModel.IsRestoreInProgress);
                Assert.True(fixture.ViewModel.CancelRestoreCommand.CanExecute(null));

                await fixture.InvalidateAsync(action);
                var detachedStatus = fixture.ViewModel.BackupStatus;
                Assert.False(fixture.ViewModel.IsRestorePending);
                Assert.Empty(fixture.ViewModel.RestoreRecoveryPassword);
                Assert.Equal(0, fixture.File.DisposeCalls);

                fixture.ReleaseAll();
                await choose;
                Assert.Equal(detachedStatus, fixture.ViewModel.BackupStatus);
                Assert.False(fixture.ViewModel.IsRestorePending);
                Assert.Equal(0, fixture.ImportCalls);
                Assert.Equal(1, stream.DisposeCalls);
                Assert.Equal(1, fixture.File.DisposeCalls);
                Assert.False(fixture.File.RetiredBeforeInputSettled);
            });
        });
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("departure")]
    [InlineData("reset")]
    public async Task ConfirmedRead_RetainsFileAndBusyStateThroughInvalidation(string action)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new RestoreFixture();
            await ObserveRestoreAsync(fixture, async () =>
            {
                await fixture.SelectAsync();
                fixture.File.ReadCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
                fixture.File.ReadStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
                var restore = fixture.Retain(fixture.ViewModel.RestoreLatestBackupCommand.ExecuteAsync(null));
                await fixture.File.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.True(fixture.ViewModel.IsRestoreInProgress);
                Assert.False(fixture.ViewModel.CancelRestoreCommand.CanExecute(null));
                await fixture.InvalidateAsync(action);
                Assert.True(fixture.ViewModel.IsRestoreInProgress);
                Assert.Equal(0, fixture.File.DisposeCalls);
                Assert.DoesNotContain("Restore canceled", fixture.ViewModel.BackupStatus);

                fixture.ReleaseAll();
                await restore;
                Assert.False(fixture.ViewModel.IsRestoreInProgress);
                Assert.True(fixture.ViewModel.CancelRestoreCommand.CanExecute(null));
                Assert.Equal(action == "cancel" ? 1 : 0, fixture.ImportCalls);
                Assert.Equal(1, fixture.File.DisposeCalls);
                Assert.False(fixture.File.RetiredBeforeInputSettled);
                Assert.All(fixture.File.Streams, stream => Assert.Equal(1, stream.DisposeCalls));
            });
        });
    }

    [Theory]
    [InlineData("cancel", false)]
    [InlineData("departure", false)]
    [InlineData("reset", false)]
    [InlineData("cancel", true)]
    [InlineData("departure", true)]
    [InlineData("reset", true)]
    public async Task EnteredImport_RejectsFalseCancelAndRetiresOnlyAfterItsOriginalTask(string action, bool fail)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new RestoreFixture { ImportCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously) };
            var failure = new IOException("original import failure");

            await ObserveRestoreAsync(fixture, async () =>
            {
                await fixture.SelectAsync();
                var restore = fixture.Retain(fixture.ViewModel.RestoreLatestBackupCommand.ExecuteAsync(null));
                await fixture.ImportStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
                var originalImport = Assert.Single(fixture.ImportTasks);
                Assert.False(originalImport.IsCompleted);
                await fixture.InvalidateAsync(action);
                var statusAfterAction = fixture.ViewModel.BackupStatus;
                Assert.True(fixture.ViewModel.IsRestoreInProgress);
                Assert.False(fixture.ViewModel.CancelRestoreCommand.CanExecute(null));
                Assert.Equal(0, fixture.File.DisposeCalls);
                Assert.DoesNotContain("Restore canceled", statusAfterAction);

                if (fail) fixture.ImportCompletion.SetException(failure);
                else fixture.ImportCompletion.SetResult(fixture.Metadata);
                await restore;
                if (fail) await fixture.ObserveFailureAsync(originalImport, failure);
                Assert.False(fixture.ViewModel.IsRestoreInProgress);
                Assert.False(fixture.File.RetiredBeforeInputSettled);
                if (fail && action == "cancel")
                {
                    Assert.True(fixture.ViewModel.IsRestorePending);
                    Assert.Equal(0, fixture.File.DisposeCalls);
                    Assert.Contains("original import failure", fixture.ViewModel.BackupStatus);
                    Assert.Equal("recovery-password", fixture.ViewModel.RestoreRecoveryPassword);
                }
                else
                {
                    Assert.Equal(1, fixture.File.DisposeCalls);
                    Assert.False(fixture.ViewModel.IsRestorePending);
                    Assert.Empty(fixture.ViewModel.RestoreRecoveryPassword);
                }
                if (!fail)
                {
                    Assert.True(fixture.LockState.IsLockRequired);
                    Assert.False(fixture.LockState.IsUnlocked);
                    Assert.Equal(typeof(OnboardingViewModel), fixture.ClearedTo);
                }
                else Assert.Null(fixture.ClearedTo);
                if (action != "cancel") Assert.Equal(statusAfterAction, fixture.ViewModel.BackupStatus);
            });
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StreamRetirement_RemainsBusyAndOwnsFileAfterImportSettlement(bool fail)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new RestoreFixture();
            var failure = new IOException("original import failure");
            await ObserveRestoreAsync(fixture, async () =>
            {
                await fixture.SelectAsync();
                var stream = new RecordingReadStream(fixture.Retain)
                {
                    DisposeCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously),
                };
                fixture.File.NextStream = stream;
                if (fail) fixture.ImportFailure = failure;
                var restore = fixture.Retain(fixture.ViewModel.RestoreLatestBackupCommand.ExecuteAsync(null));
                await stream.DisposeStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.True(fixture.ViewModel.IsRestoreInProgress);
                Assert.Equal(0, fixture.File.DisposeCalls);
                await fixture.InvalidateAsync("departure");
                Assert.True(fixture.ViewModel.IsRestoreInProgress);
                Assert.Equal(0, fixture.File.DisposeCalls);
                fixture.ReleaseAll();
                await restore;
                if (fail) await fixture.ObserveFailureAsync(Assert.Single(fixture.ImportTasks), failure);
                Assert.False(fixture.ViewModel.IsRestoreInProgress);
                Assert.Equal(1, stream.DisposeCalls);
                Assert.Equal(1, fixture.File.DisposeCalls);
                Assert.False(fixture.File.RetiredBeforeInputSettled);
                Assert.Equal(fail ? null : typeof(OnboardingViewModel), fixture.ClearedTo);
            });
        });
    }

    [Fact]
    public async Task CurrentFailedImport_RetriesSameSelectionThenRetiresFileExactlyOnce()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var failure = new IOException("retryable import failure");
            var fixture = new RestoreFixture { ImportFailure = failure };

            await ObserveRestoreAsync(fixture, async () =>
            {
                await fixture.SelectAsync();
                await fixture.Retain(fixture.ViewModel.RestoreLatestBackupCommand.ExecuteAsync(null));
                await fixture.ObserveFailureAsync(Assert.Single(fixture.ImportTasks), failure);
                Assert.True(fixture.ViewModel.IsRestorePending);
                Assert.Equal(0, fixture.File.DisposeCalls);
                Assert.False(fixture.ViewModel.IsRestoreInProgress);
                fixture.ImportFailure = null;
                await fixture.Retain(fixture.ViewModel.RestoreLatestBackupCommand.ExecuteAsync(null));
                Assert.Equal(1, fixture.PickerCalls);
                Assert.Equal(2, fixture.ImportCalls);
                Assert.Equal(3, fixture.File.Streams.Count);
                Assert.All(fixture.File.Streams, stream => Assert.Equal(1, stream.DisposeCalls));
                Assert.Equal(1, fixture.File.DisposeCalls);
                Assert.False(fixture.File.RetiredBeforeInputSettled);
                Assert.Empty(fixture.ViewModel.RestoreRecoveryPassword);
                Assert.Equal(typeof(OnboardingViewModel), fixture.ClearedTo);
            });
        });
    }

    [Fact]
    public async Task FailedImport_PreservesPrimaryBeforeStreamAndFileRetirementFailures()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var primary = new IOException("original import failure");
            var streamFailure = new IOException("stream retirement failure");
            var fixture = new RestoreFixture { ImportFailure = primary };
            await ObserveRestoreAsync(fixture, async () =>
            {
                await fixture.SelectAsync();
                var stream = new RecordingReadStream(fixture.Retain) { DisposeFailure = streamFailure };
                fixture.File.NextStream = stream;
                fixture.File.DisposeFailure = new IOException("file retirement failure");
                await fixture.Retain(fixture.ViewModel.RestoreLatestBackupCommand.ExecuteAsync(null));
                await fixture.ObserveFailureAsync(Assert.Single(fixture.ImportTasks), primary);
                await fixture.ObserveFailureAsync(Assert.IsAssignableFrom<Task>(stream.DisposeTask), streamFailure);
                var status = fixture.ViewModel.BackupStatus;
                Assert.Contains("original import failure", status);
                Assert.Contains("stream retirement failure", status);
                Assert.Contains("file retirement failure", status);
                Assert.True(status.IndexOf("original import failure", StringComparison.Ordinal)
                    < status.IndexOf("stream retirement failure", StringComparison.Ordinal));
                Assert.True(status.IndexOf("stream retirement failure", StringComparison.Ordinal)
                    < status.IndexOf("file retirement failure", StringComparison.Ordinal));
                Assert.Equal(1, fixture.File.DisposeCalls);
                Assert.False(fixture.ViewModel.IsRestoreInProgress);
                Assert.False(fixture.ViewModel.IsRestorePending);
                Assert.Empty(fixture.ViewModel.RestoreRecoveryPassword);
                Assert.Null(fixture.ClearedTo);
            });
        });
    }

    [Fact]
    public async Task CommittedRestore_WithRetirementFailureKeepsCommittedSecurityAndFreshOnboarding()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new RestoreFixture();
            var failure = new IOException("stream retirement failure after commit");

            await ObserveRestoreAsync(fixture, async () =>
            {
                await fixture.SelectAsync();
                var stream = new RecordingReadStream(fixture.Retain) { DisposeFailure = failure };
                fixture.File.NextStream = stream;
                await fixture.Retain(fixture.ViewModel.RestoreLatestBackupCommand.ExecuteAsync(null));
                await fixture.ObserveFailureAsync(Assert.IsAssignableFrom<Task>(stream.DisposeTask), failure);
                Assert.True(fixture.LockState.IsLockRequired);
                Assert.False(fixture.LockState.IsUnlocked);
                Assert.Contains("Backup restored", fixture.ViewModel.BackupStatus);
                Assert.DoesNotContain("Restore failed", fixture.ViewModel.BackupStatus);
                Assert.Equal(typeof(OnboardingViewModel), fixture.ClearedTo);
                Assert.Equal(1, fixture.File.DisposeCalls);
                Assert.False(fixture.ViewModel.IsRestoreInProgress);
                Assert.Empty(fixture.ViewModel.RestoreRecoveryPassword);
            });
        });
    }

    [Fact]
    public async Task SelectingBackupForRestore_PublishesCredentialRetentionAndBackupPinDisclosure()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new RestoreFixture();
            try
            {
                await fixture.SelectAsync();

                Assert.True(fixture.ViewModel.IsRestorePending);
                Assert.Equal("Confirm restore", fixture.ViewModel.RestoreLatestBackupLabel);
                Assert.Contains(
                    "Live exchange-rate updates and optional services are disabled before backup validation and may remain disabled if validation fails; device-owned connection credentials are retained.",
                    fixture.ViewModel.BackupStatus,
                    StringComparison.Ordinal);
                Assert.Contains(
                    "If PIN lock was enabled in the backup, its saved PIN and security settings will be restored. The recovery password authenticates the backup, not that PIN.",
                    fixture.ViewModel.BackupStatus,
                    StringComparison.Ordinal);
                Assert.Contains(
                    "These details are authenticated when you enter the recovery password.",
                    fixture.ViewModel.BackupStatus,
                    StringComparison.Ordinal);
            }
            finally
            {
                fixture.ViewModel.CancelRestoreCommand.Execute(null);
            }
        });
    }

    [Fact]
    public async Task RejectedRestore_PreservesDeviceOwnedConnectionCredentialsAndExistingPinSecuritySettings()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var rates = new RecordingLiveRateService
            {
                Status = LiveRateTestData.Status(enabled: true, hasKey: true),
            };
            await rates.ReplaceApiKeyAsync("device-fx-credential-key");
            var rateSession = new RecordingLiveRateSession();
            var gateway = new RecordingGatewayConnectionService();
            var gatewayLifetime = new GatewayConnectionLifetime(gateway, new LiveRateNavigation());
            gatewayLifetime.Initialize();

            var rejectionFailure = new BackupException(
                BackupFailureReason.AuthenticationFailed,
                "The recovery password is incorrect or the backup header was altered.");

            var fixture = new RestoreFixture(rates, rateSession, gateway, gatewayLifetime)
            {
                ExpectedRecoveryPassword = "wrong-recovery-password",
                ImportPrephase = async () =>
                {
                    await rates.SetEnabledAsync(false);
                    await gateway.DisableAsync();
                },
                ImportFailure = rejectionFailure,
            };

            fixture.LockState.Configure(true);
            fixture.LockState.Unlock();
            fixture.ViewModel.IsPinEnabled = true;
            fixture.ViewModel.IsBiometricEnabled = true;
            fixture.ViewModel.SecurityStatus = "PIN lock saved. Use Lock now to test unlock.";

            var liveRatesChild = Assert.IsType<LiveExchangeRateSettingsViewModel>(fixture.ViewModel.LiveExchangeRates);
            var gatewayChild = Assert.IsType<GatewayConnectionSettingsViewModel>(fixture.ViewModel.GatewayConnection);

            try
            {
                await liveRatesChild.OnNavigatedToAsync();
                await gatewayChild.OnNavigatedToAsync();
                Assert.True(liveRatesChild.HasApiKey);
                Assert.True(liveRatesChild.IsLiveEnabled);
                Assert.True(gatewayChild.HasConfiguration);
                Assert.True(gatewayChild.HasAccessToken);
                Assert.True(gatewayChild.IsConnectionEnabled);

                await fixture.SelectAsync("wrong-recovery-password");
                await fixture.Retain(fixture.ViewModel.RestoreLatestBackupCommand.ExecuteAsync(null));
                await fixture.ObserveFailureAsync(Assert.Single(fixture.ImportTasks), rejectionFailure);

                Assert.Equal(1, fixture.ImportCalls);
                Assert.Null(fixture.ClearedTo);
                Assert.True(fixture.ViewModel.IsRestorePending);
                Assert.False(fixture.ViewModel.IsRestoreInProgress);
                Assert.Contains("Restore failed:", fixture.ViewModel.BackupStatus, StringComparison.Ordinal);
                Assert.Contains(rejectionFailure.Message, fixture.ViewModel.BackupStatus, StringComparison.Ordinal);

                // Device-owned FX and Gateway credentials stay retained while consent is safely disabled.
                Assert.True(liveRatesChild.HasApiKey);
                Assert.False(liveRatesChild.IsLiveEnabled);
                Assert.Equal("device-fx-credential-key", rates.SavedTestKey);
                Assert.Equal(0, rates.RemoveCalls);

                Assert.True(gatewayChild.HasConfiguration);
                Assert.True(gatewayChild.HasAccessToken);
                Assert.False(gatewayChild.IsConnectionEnabled);
                Assert.Equal(0, gateway.ForgetCalls);

                // Existing PIN lock policy and UI security settings remain intact.
                Assert.True(fixture.LockState.IsLockRequired);
                Assert.True(fixture.LockState.IsUnlocked);
                Assert.True(fixture.ViewModel.IsPinEnabled);
                Assert.True(fixture.ViewModel.IsBiometricEnabled);
                Assert.Equal("PIN lock saved. Use Lock now to test unlock.", fixture.ViewModel.SecurityStatus);
            }
            finally
            {
                await liveRatesChild.OnNavigatedFromAsync();
                await gatewayChild.OnNavigatedFromAsync();
                gatewayLifetime.Dispose();
                fixture.ViewModel.CancelRestoreCommand.Execute(null);
            }
        });
    }

    private static async Task ObserveRestoreAsync(RestoreFixture fixture, Func<Task> observe)
    {
        Exception? observation = null;
        try { await observe(); }
        catch (Exception failure) { observation = failure; }
        var failures = new List<Exception>();
        if (observation is not null) failures.Add(observation);
        try { fixture.ReleaseAll(); }
        catch (Exception failure) { failures.Add(failure); }
        var joined = new HashSet<Task>(ReferenceEqualityComparer.Instance);
        while (fixture.OriginalTasks.Any(task => !joined.Contains(task)))
        {
            foreach (var original in fixture.OriginalTasks)
            {
                if (!joined.Add(original)) continue;
                try { await original; }
                catch (Exception failure)
                {
                    if (observation is null && fixture.ObservedFailures.TryGetValue(original, out var expected)
                        && ReferenceEquals(failure, expected)) continue;
                    failures.Add(failure);
                }
            }
        }
        try { fixture.ViewModel.CancelRestoreCommand.Execute(null); }
        catch (Exception failure) { failures.Add(failure); }
        if (failures.Count == 1) ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures.Count > 1) throw new AggregateException(failures);
    }

    private sealed class RestoreFixture
    {
        public BackupMetadata Metadata { get; } = new(1, DateTimeOffset.UnixEpoch, "1.0", "1", 128);
        public RecordingFile File { get; } = new();
        public AppLockState LockState { get; } = new(TimeProvider.System);
        public SettingsViewModel ViewModel { get; }
        public TaskCompletionSource<IUserFile?>? PickerCompletion { get; set; }
        public TaskCompletionSource<BackupMetadata>? MetadataCompletion { get; set; }
        public TaskCompletionSource<BackupMetadata>? ImportCompletion { get; set; }
        public TaskCompletionSource MetadataStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ImportStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ConcurrentQueue<Task<BackupMetadata>> ImportTasks { get; } = new();
        public ConcurrentQueue<Task> OriginalTasks { get; } = new();
        public Dictionary<Task, Exception> ObservedFailures { get; } = new(ReferenceEqualityComparer.Instance);
        public Exception? ImportFailure { get; set; }
        public Func<Task>? ImportPrephase { get; set; }
        public string ExpectedRecoveryPassword { get; set; } = "recovery-password";
        public int PickerCalls { get; private set; }
        public Exception? PolicyReadFailure { get; set; }
        public Exception? DeleteFailure { get; set; }
        public Func<Task>? DeletePrephase { get; set; }
        public TaskCompletionSource? DeleteCompletion { get; set; }
        public TaskCompletionSource DeleteStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int DeleteCalls { get; private set; }
        public int ImportCalls { get; private set; }
        public int MetadataCalls { get; private set; }
        public int LifecycleInvalidations { get; private set; }
        public int PreviewInvalidations { get; private set; }
        public Type? ClearedTo { get; private set; }

        public RestoreFixture(
            ILiveExchangeRateService? rates = null,
            ILiveExchangeRateSession? rateSession = null,
            IOptionalGatewayConnectionService? gatewayConnection = null,
            IGatewayConnectionLifetime? gatewayLifetime = null)
        {
            File.RetainTask = Retain;
            var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, _) =>
            {
                Assert.Equal(nameof(IPhaseOneSetupService.GetSecuritySettingsAsync), method.Name);
                return PolicyReadFailure is null
                    ? Task.FromResult(new SecuritySettingsDto(true, false, true))
                    : Task.FromException<SecuritySettingsDto>(PolicyReadFailure);
            });
            var backup = RecordingServiceProxy.Create<IBackupService>((method, args) =>
            {
                if (method.Name == nameof(IBackupService.DeleteLocalDataAsync))
                {
                    DeleteCalls++;
                    DeleteStarted.TrySetResult();
                    return CompleteDeleteAsync();
                }
                if (method.Name == nameof(IBackupService.ReadMetadataAsync))
                {
                    MetadataCalls++;
                    var original = MetadataCompletion?.Task ?? Task.FromResult(Metadata);
                    Retain(original);
                    MetadataStarted.TrySetResult();
                    return original;
                }
                Assert.Equal(nameof(IBackupService.ImportAsync), method.Name);
                Assert.Equal(ExpectedRecoveryPassword, args![1]);
                ImportCalls++;
                var originalImport = CompleteImportAsync();
                ImportTasks.Enqueue(originalImport);
                Retain(originalImport);
                ImportStarted.TrySetResult();
                return originalImport;
            });
            var files = RecordingServiceProxy.Create<IUserFileService>((method, _) =>
            {
                Assert.Equal(nameof(IUserFileService.OpenFileAsync), method.Name);
                PickerCalls++;
                return Retain(PickerCompletion?.Task ?? Task.FromResult<IUserFile?>(File));
            });
            var navigation = RecordingServiceProxy.Create<INavigationService>((method, _) =>
            {
                Assert.Equal(nameof(INavigationService.NavigateAndClear), method.Name);
                ClearedTo = method.GetGenericArguments()[0];
                return null;
            });
            var lifecycle = RecordingServiceProxy.Create<ILocalDataOperationCoordinator>((method, _) =>
            {
                if (method.Name == "get_Generation") return (long)LifecycleInvalidations;
                Assert.Equal(nameof(ILocalDataOperationCoordinator.InvalidateLifecycle), method.Name);
                LifecycleInvalidations++;
                return null;
            });
            var previews = RecordingServiceProxy.Create<IStatementImportPreviewLifetime>((method, _) =>
            {
                Assert.Equal(nameof(IStatementImportPreviewLifetime.Invalidate), method.Name);
                PreviewInvalidations++;
                return null;
            });
            ViewModel = new SettingsViewModel(null!, setup, backup, null!, files, null!, null!,
                null!, null!, null!, navigation, TimeProvider.System, LockState,
                previewLifetime: previews, localDataOperations: lifecycle,
                liveExchangeRates: rates, liveExchangeRateSession: rateSession,
                gatewayConnection: gatewayConnection, gatewayLifetime: gatewayLifetime);
        }

        public async Task SelectAsync(string recoveryPassword = "recovery-password")
        {
            await Retain(ViewModel.RestoreLatestBackupCommand.ExecuteAsync(null));
            Assert.True(ViewModel.IsRestorePending);
            ViewModel.RestoreRecoveryPassword = recoveryPassword;
        }

        private async Task<BackupMetadata> CompleteImportAsync()
        {
            var metadata = ImportCompletion is null ? Metadata : await ImportCompletion.Task;
            if (ImportPrephase is not null) await ImportPrephase();
            if (ImportFailure is not null) throw ImportFailure;
            LifecycleInvalidations++; // The actual durable facade operation owns invalidation.
            return metadata;
        }

        public Task Retain(Task original)
        {
            OriginalTasks.Enqueue(original);
            return original;
        }

        private Task<T> Retain<T>(Task<T> original)
        {
            Retain((Task)original);
            return original;
        }

        public async Task ObserveFailureAsync(Task original, Exception expected)
        {
            var actual = await Assert.ThrowsAnyAsync<Exception>(() => original);
            Assert.Same(expected, actual);
            ObservedFailures.Add(original, actual);
        }

        public async Task InvalidateAsync(string action)
        {
            if (action == "cancel") ViewModel.CancelRestoreCommand.Execute(null);
            else if (action == "departure") await Retain(ViewModel.OnNavigatedFromAsync());
            else if (action == "reset") await Retain(ViewModel.ResetPreferencesCommand.ExecuteAsync(null));
            else throw new ArgumentOutOfRangeException(nameof(action));
        }

        public void ReleaseAll()
        {
            File.ReadCompletion?.TrySetResult();
            MetadataCompletion?.TrySetResult(Metadata);
            ImportCompletion?.TrySetResult(Metadata);
            foreach (var stream in File.Streams) stream.DisposeCompletion?.TrySetResult();
        }

        private async Task CompleteDeleteAsync()
        {
            try
            {
                if (DeleteCompletion is not null) await DeleteCompletion.Task;
                if (DeletePrephase is not null)
                {
                    await DeletePrephase();
                    LifecycleInvalidations++; // A committed provider prephase may precede a failed DB erase.
                }
                if (DeleteFailure is not null) throw DeleteFailure;
                LifecycleInvalidations++;
            }
            catch (BackupException ex) when (ex.Reason == BackupFailureReason.LocalCleanupFailed)
            {
                LifecycleInvalidations++;
                throw;
            }
        }
    }

    private sealed class RecordingFile : IUserFile
    {
        public string Name => "selected.kpbackup";
        public bool IsDisposed { get; private set; }
        public int DisposeCalls { get; private set; }
        public bool RetiredBeforeInputSettled { get; private set; }
        public Exception? DisposeFailure { get; set; }
        public Func<Task, Task>? RetainTask { get; set; }
        public TaskCompletionSource? ReadCompletion { get; set; }
        public TaskCompletionSource ReadStarted { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public RecordingReadStream? NextStream { get; set; }
        public ConcurrentQueue<RecordingReadStream> Streams { get; } = new();
        private readonly ConcurrentQueue<Task<Stream>> _readTasks = new();
        public Task<Stream> OpenReadAsync(CancellationToken ct = default)
        {
            var stream = NextStream ?? new RecordingReadStream(task => RetainTask?.Invoke(task) ?? task);
            NextStream = null;
            Streams.Enqueue(stream);
            var original = CompleteReadAsync(stream);
            _readTasks.Enqueue(original);
            RetainTask?.Invoke(original);
            ReadStarted.TrySetResult();
            return original;
        }
        private async Task<Stream> CompleteReadAsync(RecordingReadStream stream)
        {
            if (ReadCompletion is not null) await ReadCompletion.Task;
            return stream;
        }
        public Task<Stream> OpenWriteAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task DeleteAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public void Dispose()
        {
            DisposeCalls++;
            RetiredBeforeInputSettled |= _readTasks.Any(task => !task.IsCompleted)
                || Streams.Any(stream => stream.DisposeTask is null || !stream.DisposeTask.IsCompleted);
            if (DisposeFailure is not null) throw DisposeFailure;
            IsDisposed = true;
        }
    }

    private sealed class RecordingReadStream(Func<Task, Task> retain) : MemoryStream([1, 2, 3])
    {
        public int DisposeCalls { get; private set; }
        public TaskCompletionSource? DisposeCompletion { get; set; }
        public TaskCompletionSource DisposeStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Exception? DisposeFailure { get; set; }
        public Task? DisposeTask { get; private set; }

        public override ValueTask DisposeAsync()
        {
            DisposeCalls++;
            var original = CompleteDisposeAsync();
            DisposeTask = original;
            retain(original);
            DisposeStarted.TrySetResult();
            return new ValueTask(original);
        }

        private async Task CompleteDisposeAsync()
        {
            if (DisposeCompletion is not null) await DisposeCompletion.Task;
            if (DisposeFailure is not null) throw DisposeFailure;
            await base.DisposeAsync();
        }
    }

    private sealed class RecordingGatewayConnectionService : IOptionalGatewayConnectionService
    {
        public GatewayConnectionStatusDto Status { get; private set; } = new(
            GatewayConfigurationKnowledge.Loaded,
            GatewayConnectionState.ReadyToCheck,
            HasConfiguration: true,
            ConsentEnabled: true,
            HasAccessToken: true,
            CheckedAtUtc: null,
            Capabilities: ImmutableArray<GatewayCapabilityDto>.Empty,
            Error: GatewayConnectionError.None);

        public int ForgetCalls { get; private set; }

        public event EventHandler? StateChanged;

        public GatewayConnectionStatusDto GetCachedStatus() => Status;

        public Task<GatewayConnectionStatusDto> LoadConfigurationAsync(CancellationToken ct = default)
            => Task.FromResult(Status);

        public Task<GatewayConnectionStatusDto> SaveConfigurationAsync(
            string baseAddress,
            string accessToken,
            bool consentEnabled,
            CancellationToken ct = default)
        {
            Status = Status with
            {
                HasConfiguration = true,
                HasAccessToken = true,
                ConsentEnabled = consentEnabled,
                ConnectionState = consentEnabled ? GatewayConnectionState.ReadyToCheck : GatewayConnectionState.Disabled,
            };
            StateChanged?.Invoke(this, EventArgs.Empty);
            return Task.FromResult(Status);
        }

        public Task<GatewayConnectionStatusDto> CheckCapabilitiesAsync(CancellationToken ct = default)
            => Task.FromResult(Status);

        public Task<GatewayConnectionStatusDto> DisableAsync(CancellationToken ct = default)
        {
            Status = Status with
            {
                ConsentEnabled = false,
                ConnectionState = GatewayConnectionState.Disabled,
            };
            StateChanged?.Invoke(this, EventArgs.Empty);
            return Task.FromResult(Status);
        }

        public Task<GatewayConnectionStatusDto> ForgetAsync(CancellationToken ct = default)
        {
            ForgetCalls++;
            Status = new GatewayConnectionStatusDto(
                GatewayConfigurationKnowledge.Loaded,
                GatewayConnectionState.NotConfigured,
                HasConfiguration: false,
                ConsentEnabled: false,
                HasAccessToken: false,
                CheckedAtUtc: null,
                Capabilities: ImmutableArray<GatewayCapabilityDto>.Empty,
                Error: GatewayConnectionError.None);
            StateChanged?.Invoke(this, EventArgs.Empty);
            return Task.FromResult(Status);
        }

        public void CancelPendingCheck() { }
    }
}
