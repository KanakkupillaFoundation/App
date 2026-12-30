using Kanakkupilla.Application.DTOs;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

[Collection("Live region visual tree")]
public sealed class SettingsContinuationLifetimeTests
{
    [Fact]
    public async Task InitialPrivacyReadIgnoringCancellation_CannotRevealAmountsAfterTheNewerUserChoice()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture { HiddenRead = new(TaskCreationOptions.RunContinuationsAsynchronously) };
            var viewModel = fixture.Create();
            var load = viewModel.OnNavigatedToAsync();
            await viewModel.ToggleAmountVisibilityCommand.ExecuteAsync(null);
            Assert.True(fixture.Privacy.AreAmountsHidden);

            fixture.HiddenRead.SetResult(false);
            await load;

            Assert.True(viewModel.AreAmountsHidden);
            Assert.True(fixture.Privacy.AreAmountsHidden);
            Assert.True(fixture.StoredHidden);
        });
    }

    [Fact]
    public async Task InitialSecurityRead_CannotOverwriteTheNewerCommittedPinDisplay()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture { SecurityRead = new(TaskCreationOptions.RunContinuationsAsynchronously) };
            var viewModel = fixture.Create();
            var load = viewModel.OnNavigatedToAsync();
            viewModel.PinText = "2468";
            await viewModel.SavePinLockCommand.ExecuteAsync(null);
            fixture.SecurityRead.SetResult(new(false, false, false));
            await load;

            Assert.True(viewModel.IsPinEnabled);
            Assert.True(fixture.Lock.IsLockRequired);
            Assert.True(fixture.Lock.IsUnlocked);
            Assert.Contains("saved", viewModel.SecurityStatus);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task JsonPickerReturningAfterLostOwnership_DisposesDestinationWithoutOpeningOrExporting(bool leaveVisit)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture { Picker = new(TaskCreationOptions.RunContinuationsAsynchronously) };
            var viewModel = fixture.Create();
            await viewModel.ExportPersonalDataCommand.ExecuteAsync(null);
            var export = viewModel.ExportPersonalDataCommand.ExecuteAsync(null);
            if (leaveVisit) await viewModel.OnNavigatedFromAsync();
            else fixture.Generation++;
            var status = viewModel.BackupStatus;
            fixture.Picker.SetResult(fixture.File);
            await export;

            Assert.Equal(0, fixture.JsonExports);
            Assert.Equal(0, fixture.File.OpenWrites);
            Assert.Equal(0, fixture.File.DeleteCalls);
            Assert.True(fixture.File.IsDisposed);
            Assert.Equal(status, viewModel.BackupStatus);
        });
    }

    [Fact]
    public async Task BackupPicker_CapturesRecoveryPasswordWithoutClearingANewerDraft()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture { Picker = new(TaskCreationOptions.RunContinuationsAsynchronously) };
            var viewModel = fixture.Create();
            viewModel.BackupRecoveryPassword = "original-recovery-password";
            viewModel.BackupRecoveryPasswordConfirmation = viewModel.BackupRecoveryPassword;
            var export = viewModel.CreateBackupCommand.ExecuteAsync(null);
            viewModel.BackupRecoveryPassword = "new-recovery-password";
            viewModel.BackupRecoveryPasswordConfirmation = viewModel.BackupRecoveryPassword;
            fixture.Picker.SetResult(fixture.File);
            await export;

            Assert.Equal("original-recovery-password", fixture.ExportedPassword);
            Assert.Equal("new-recovery-password", viewModel.BackupRecoveryPassword);
            Assert.Equal("new-recovery-password", viewModel.BackupRecoveryPasswordConfirmation);
            Assert.True(fixture.File.IsDisposed);
            Assert.Equal(0, fixture.File.DeleteCalls);
        });
    }

    [Fact]
    public async Task FailedJsonAfterOpeningOutput_DeletesPartialDocumentAndDisposesOwnership()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture { ExportFailure = new IOException("storage disconnected") };
            var viewModel = fixture.Create();
            await viewModel.ExportPersonalDataCommand.ExecuteAsync(null);
            await viewModel.ExportPersonalDataCommand.ExecuteAsync(null);

            Assert.Equal(1, fixture.JsonExports);
            Assert.Equal(1, fixture.File.OpenWrites);
            Assert.Equal(1, fixture.File.DeleteCalls);
            Assert.True(fixture.File.IsDisposed);
            Assert.Contains("failed", viewModel.BackupStatus);
        });
    }

    [Fact]
    public async Task NotificationCompletionAfterDeparture_DoesNotPublishIntoTheFormerSettingsVisit()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture { Enable = new(TaskCreationOptions.RunContinuationsAsynchronously) };
            var viewModel = fixture.Create();
            viewModel.IsNotificationsSupported = true;
            var enable = viewModel.ToggleNotificationsCommand.ExecuteAsync(null);
            await viewModel.OnNavigatedFromAsync();
            var status = viewModel.NotificationStatus;
            fixture.Enable.SetResult(new(LocalNotificationAuthorizationStatus.Authorized, true, 4));
            await enable;

            Assert.False(viewModel.IsNotificationsEnabled);
            Assert.Equal(status, viewModel.NotificationStatus);
        });
    }

    [Fact]
    public async Task ResetInvalidatedDuringNativeDisable_DoesNotResetReplacementPreferencesAndReleasesItsGate()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture { Disable = new(TaskCreationOptions.RunContinuationsAsynchronously) };
            var viewModel = fixture.Create();
            await viewModel.ResetPreferencesCommand.ExecuteAsync(null);
            var reset = viewModel.ResetPreferencesCommand.ExecuteAsync(null);
            fixture.Generation++;
            var status = viewModel.SettingsStatus;
            fixture.Disable.SetResult();
            await reset;

            Assert.Equal(0, fixture.PreferenceResets);
            Assert.Equal(status, viewModel.SettingsStatus);
            await viewModel.ResetPreferencesCommand.ExecuteAsync(null);
            Assert.Equal(1, fixture.PreferenceResets);
            Assert.False(viewModel.IsResetPreferencesPending);
        });
    }

    [Fact]
    public async Task ApplyingPersistedLanguage_CallbackDepartureCannotPublishSavedStatusIntoRetiredVisit()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture();
            var viewModel = fixture.Create();
            viewModel.SelectedLanguage = viewModel.LanguageChoices.Single(choice => choice.Code == "ta");
            fixture.LanguageApplied = () => _ = viewModel.OnNavigatedFromAsync();

            await viewModel.ApplyLanguageCommand.ExecuteAsync(null);

            Assert.Equal("ta", fixture.StoredLanguage);
            Assert.Empty(viewModel.SettingsStatus);
            Assert.Equal(1, fixture.LanguageApplyCalls);
        });
    }

    [Fact]
    public async Task InitialLanguageCallbackDeparture_StopsLaterAppearanceReadsAndPublication()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture();
            var viewModel = fixture.Create();
            fixture.LanguageApplied = () => _ = viewModel.OnNavigatedFromAsync();

            await viewModel.OnNavigatedToAsync();

            Assert.Equal(1, fixture.LanguageApplyCalls);
            Assert.Equal(0, fixture.ScaleReads);
            Assert.Empty(viewModel.PinText);
            Assert.Empty(viewModel.SettingsStatus);
        });
    }

    [Fact]
    public async Task InitialLanguageSelectionNotificationDeparture_DoesNotApplyTheStaleSelection()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture { SavedLanguage = "ta" };
            var viewModel = fixture.Create();
            viewModel.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(viewModel.SelectedLanguage)) _ = viewModel.OnNavigatedFromAsync();
            };

            await viewModel.OnNavigatedToAsync();

            Assert.Equal(0, fixture.LanguageApplyCalls);
            Assert.Equal(0, fixture.ScaleReads);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NestedSelectedInputDuringThemeNotification_StopsOldReadChainWithoutANewRequest(bool afterCommit)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture { SavedTheme = ThemePreference.Dark };
            var viewModel = fixture.Create();
            System.ComponentModel.PropertyChangingEventHandler changing = (_, args) =>
            {
                if (!afterCommit && args.PropertyName == nameof(viewModel.ThemeText))
                    viewModel.SelectedLanguage = viewModel.LanguageChoices.Single(choice => choice.Code == "ta");
            };
            System.ComponentModel.PropertyChangedEventHandler changed = (_, args) =>
            {
                if (afterCommit && args.PropertyName == nameof(viewModel.ThemeText))
                    viewModel.SelectedLanguage = viewModel.LanguageChoices.Single(choice => choice.Code == "ta");
            };
            viewModel.PropertyChanging += changing;
            viewModel.PropertyChanged += changed;
            Task? load = null;
            Exception? observation = null;
            try
            {
                load = viewModel.OnNavigatedToAsync();
                await load;
                Assert.Equal("ta", viewModel.SelectedLanguage?.Code);
                Assert.Equal(afterCommit ? "Dark" : "Light", viewModel.ThemeText);
                Assert.Equal(0, fixture.LanguageReads);
                Assert.Equal(0, fixture.ScaleReads);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                viewModel.PropertyChanging -= changing;
                viewModel.PropertyChanged -= changed;
                await OriginalUiTaskSettlement.JoinAsync(observation, [load]);
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrivacyNotificationDeparture_StopsOldBackingAndSharedPublication(bool afterCommit)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture();
            var viewModel = fixture.Create();
            Task? departure = null;
            System.ComponentModel.PropertyChangingEventHandler changing = (_, args) =>
            {
                if (!afterCommit && args.PropertyName == nameof(viewModel.AreAmountsHidden))
                    departure = viewModel.OnNavigatedFromAsync();
            };
            System.ComponentModel.PropertyChangedEventHandler changed = (_, args) =>
            {
                if (afterCommit && args.PropertyName == nameof(viewModel.AreAmountsHidden))
                    departure = viewModel.OnNavigatedFromAsync();
            };
            viewModel.PropertyChanging += changing;
            viewModel.PropertyChanged += changed;
            Task? toggle = null;
            Exception? observation = null;
            try
            {
                toggle = viewModel.ToggleAmountVisibilityCommand.ExecuteAsync(null);
                await toggle;
                Assert.NotNull(departure);
                await departure;
                Assert.True(fixture.StoredHidden); // This fixture's real setter Task returned normally.
                Assert.Equal(afterCommit, viewModel.AreAmountsHidden);
                Assert.False(fixture.Privacy.AreAmountsHidden);
                Assert.Equal("Financial amounts are visible in the app.", viewModel.PrivacyPresentationStatus);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                viewModel.PropertyChanging -= changing;
                viewModel.PropertyChanged -= changed;
                await OriginalUiTaskSettlement.JoinAsync(observation, [toggle, departure]);
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LanguageNotificationStartingANewPreferenceRequest_StopsTheFormerLoad(bool afterCommit)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture { SavedLanguage = "ta" };
            var viewModel = fixture.Create();
            Task? newer = null;
            System.ComponentModel.PropertyChangingEventHandler changing = (_, args) =>
            {
                if (!afterCommit && args.PropertyName == nameof(viewModel.SelectedLanguage))
                    newer = viewModel.ToggleAmountVisibilityCommand.ExecuteAsync(null);
            };
            System.ComponentModel.PropertyChangedEventHandler changed = (_, args) =>
            {
                if (afterCommit && args.PropertyName == nameof(viewModel.SelectedLanguage))
                    newer = viewModel.ToggleAmountVisibilityCommand.ExecuteAsync(null);
            };
            viewModel.PropertyChanging += changing;
            viewModel.PropertyChanged += changed;
            Task? load = null;
            Exception? observation = null;
            try
            {
                load = viewModel.OnNavigatedToAsync();
                await load;
                Assert.NotNull(newer);
                await newer;
                Assert.True(fixture.StoredHidden);
                Assert.True(fixture.Privacy.AreAmountsHidden);
                Assert.True(viewModel.AreAmountsHidden);
                Assert.Equal(afterCommit ? "ta" : null, viewModel.SelectedLanguage?.Code);
                Assert.Equal(0, fixture.LanguageApplyCalls);
                Assert.Equal(0, fixture.ScaleReads);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                viewModel.PropertyChanging -= changing;
                viewModel.PropertyChanged -= changed;
                await OriginalUiTaskSettlement.JoinAsync(observation, [load, newer]);
            }
        });
    }

    [Fact]
    public async Task ReturnedThemeSetter_PreservesPresentationFailureAndAllowsNextExplicitOperation()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture();
            var viewModel = fixture.Create();
            var callbackFailure = new InvalidOperationException("theme observer failed");
            fixture.ThemeApplied = () => throw callbackFailure;
            Task? toggle = null;
            Task? next = null;
            Exception? observation = null;
            var verified = new HashSet<Task>();
            try
            {
                toggle = viewModel.ToggleThemeCommand.ExecuteAsync(null);
                Assert.Same(callbackFailure, await Assert.ThrowsAsync<InvalidOperationException>(() => toggle));
                verified.Add(toggle);
                Assert.Equal(1, fixture.ThemeWrites);
                Assert.Equal(ThemePreference.Dark, fixture.StoredTheme);
                Assert.Contains("operation returned", viewModel.SettingsStatus);
                Assert.DoesNotContain("update failed", viewModel.SettingsStatus);
                fixture.ThemeApplied = null;
                next = viewModel.ToggleThemeCommand.ExecuteAsync(null);
                await next;
                Assert.Equal(2, fixture.ThemeWrites);
                Assert.Equal("Light", viewModel.ThemeText);
                Assert.Contains("Theme saved", viewModel.SettingsStatus);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                fixture.ThemeApplied = null;
                await OriginalUiTaskSettlement.JoinAsync(observation, [toggle, next], verified);
            }
        });
    }

    [Fact]
    public async Task FontSetterReturnThenReadbackFailure_DoesNotApplyOrRelabelThePriorStage()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture { ScaleReadbackFailure = new IOException("readback unavailable") };
            var viewModel = fixture.Create();
            viewModel.FontScale = 1.2;
            await viewModel.ApplyFontScaleCommand.ExecuteAsync(null);
            Assert.Equal(1, fixture.ScaleWrites);
            Assert.Equal(1.2, fixture.StoredScale);
            Assert.Equal(0, fixture.FontApplies);
            Assert.Contains("setter returned", viewModel.SettingsStatus);
            Assert.DoesNotContain("update failed", viewModel.SettingsStatus);

            fixture.ScaleReadbackFailure = null;
            viewModel.FontScale = 1.3;
            await viewModel.ApplyFontScaleCommand.ExecuteAsync(null);
            Assert.Equal(2, fixture.ScaleWrites);
            Assert.Equal(1, fixture.FontApplies);
            Assert.Equal(1.3, viewModel.FontScale);
        });
    }

    [Fact]
    public async Task FontSetterCallbackDeparture_DoesNotStartAStaleReadback()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture();
            var viewModel = fixture.Create();
            Task? departure = null;
            fixture.ScaleWritten = () => departure = viewModel.OnNavigatedFromAsync();
            Task? update = null;
            Exception? observation = null;
            try
            {
                update = viewModel.ApplyFontScaleCommand.ExecuteAsync(null);
                await update;
                Assert.NotNull(departure);
                await departure;
                Assert.Equal(1, fixture.ScaleWrites);
                Assert.Equal(0, fixture.ScaleReads);
                Assert.Equal(0, fixture.FontApplies);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                fixture.ScaleWritten = null;
                await OriginalUiTaskSettlement.JoinAsync(observation, [update, departure]);
            }
        });
    }

    [Fact]
    public async Task PersistenceFailureThenThrowingStatusObserver_RetainsOrderedFailuresAndNextOperationWorks()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var primary = new IOException("declared setter failed");
            var secondary = new InvalidOperationException("status observer failed");
            var fixture = new Fixture { ThemeWriteFailure = primary };
            var viewModel = fixture.Create();
            System.ComponentModel.PropertyChangingEventHandler changing = (_, args) =>
            {
                if (args.PropertyName == nameof(viewModel.SettingsStatus)) throw secondary;
            };
            viewModel.PropertyChanging += changing;
            Task? failed = null;
            Task? next = null;
            Exception? observation = null;
            var verified = new HashSet<Task>();
            try
            {
                failed = viewModel.ToggleThemeCommand.ExecuteAsync(null);
                var aggregate = await Assert.ThrowsAsync<AggregateException>(() => failed);
                Assert.Collection(aggregate.InnerExceptions,
                    error => Assert.Same(primary, error), error => Assert.Same(secondary, error));
                verified.Add(failed);
                viewModel.PropertyChanging -= changing;
                fixture.ThemeWriteFailure = null;
                next = viewModel.ToggleThemeCommand.ExecuteAsync(null);
                await next;
                Assert.Equal(2, fixture.ThemeWrites);
                Assert.Contains("Theme saved", viewModel.SettingsStatus);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                viewModel.PropertyChanging -= changing;
                await OriginalUiTaskSettlement.JoinAsync(observation, [failed, next], verified);
            }
        });
    }

    [Fact]
    public async Task ResetTaskReturnThenReloadFailure_IsNotAnAutomaticResetRetryOrWriteFailure()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture();
            var viewModel = fixture.Create();
            await viewModel.ResetPreferencesCommand.ExecuteAsync(null);
            var reloadFailure = new InvalidOperationException("reset reload observer failed");
            fixture.ThemeApplied = () => throw reloadFailure;
            Task? reset = null;
            Exception? observation = null;
            var verified = new HashSet<Task>();
            try
            {
                reset = viewModel.ResetPreferencesCommand.ExecuteAsync(null);
                Assert.Same(reloadFailure, await Assert.ThrowsAsync<InvalidOperationException>(() => reset));
                verified.Add(reset);
                Assert.Equal(1, fixture.PreferenceResets); // Fixture Reset returns without mutating a backend.
                Assert.False(viewModel.IsResetPreferencesPending);
                Assert.DoesNotContain("could not be completed", viewModel.SettingsStatus);
                fixture.ThemeApplied = null;
                await viewModel.ToggleThemeCommand.ExecuteAsync(null);
                Assert.Equal(1, fixture.PreferenceResets);
                Assert.Contains("Theme saved", viewModel.SettingsStatus);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                fixture.ThemeApplied = null;
                await OriginalUiTaskSettlement.JoinAsync(observation, [reset], verified);
            }
        });
    }

    [Fact]
    public async Task ThrowingTwoWayInputObserver_DoesNotCommitAndANewExplicitInputCanRecover()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture();
            var viewModel = fixture.Create();
            var failure = new InvalidOperationException("text-size input observer failed");
            System.ComponentModel.PropertyChangingEventHandler changing = (_, args) =>
            {
                if (args.PropertyName == nameof(viewModel.FontScale)) throw failure;
            };
            viewModel.PropertyChanging += changing;
            try
            {
                Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => viewModel.FontScale = 1.2));
                Assert.Equal(1d, viewModel.FontScale);
            }
            finally { viewModel.PropertyChanging -= changing; }
            var events = new List<string>();
            System.ComponentModel.PropertyChangingEventHandler captureChanging = (_, args) => events.Add("Changing:" + args.PropertyName);
            System.ComponentModel.PropertyChangedEventHandler captureChanged = (_, args) => events.Add("Changed:" + args.PropertyName);
            viewModel.PropertyChanging += captureChanging;
            viewModel.PropertyChanged += captureChanged;
            try
            {
                viewModel.FontScale = 1.3;
                Assert.Equal(new[] { "Changing:FontScale", "Changed:FontScale", "Changed:FontScaleText" }, events);
            }
            finally
            {
                viewModel.PropertyChanging -= captureChanging;
                viewModel.PropertyChanged -= captureChanged;
            }
            await viewModel.ApplyFontScaleCommand.ExecuteAsync(null);
            Assert.Equal(1.3, viewModel.FontScale);
            Assert.Equal(1, fixture.ScaleWrites);
        });
    }

    [Fact]
    public async Task DepartureNotificationFailure_StillClearsSecretsAndRetainsItsOriginalFailure()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture();
            var viewModel = fixture.Create();
            await viewModel.ResetPreferencesCommand.ExecuteAsync(null);
            viewModel.PinText = "2468";
            var failure = new InvalidOperationException("departure notification failed");
            System.ComponentModel.PropertyChangedEventHandler changed = (_, args) =>
            {
                if (args.PropertyName != nameof(viewModel.IsResetPreferencesPending)) return;
                viewModel.SelectedLanguage = viewModel.LanguageChoices.Single(choice => choice.Code == "ta");
                throw failure;
            };
            viewModel.PropertyChanged += changed;
            Task? departure = null;
            Exception? observation = null;
            var verified = new HashSet<Task>();
            try
            {
                departure = viewModel.OnNavigatedFromAsync();
                Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => departure));
                verified.Add(departure);
                Assert.Empty(viewModel.PinText);
                Assert.NotEqual("ta", viewModel.SelectedLanguage?.Code);
                viewModel.PropertyChanged -= changed;
                await viewModel.OnNavigatedToAsync();
                Assert.NotNull(viewModel.SelectedLanguage);
                Assert.Equal("en", viewModel.SelectedLanguage?.Code);
            }
            catch (Exception error) { observation = error; }
            finally
            {
                viewModel.PropertyChanged -= changed;
                await OriginalUiTaskSettlement.JoinAsync(observation, [departure], verified);
            }
        });
    }

    [Fact]
    public async Task ClosedResetArm_PublicJsonCommandCancelsItWithoutResettingPreferences()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture();
            var viewModel = fixture.Create();
            var notice = new InvalidOperationException("reset arm observer failed");
            System.ComponentModel.PropertyChangingEventHandler changing = (_, args) =>
            {
                if (args.PropertyName == nameof(viewModel.SettingsStatus)) throw notice;
            };
            viewModel.PropertyChanging += changing;
            Task? arm = null;
            Task? export = null;
            Task? nextArm = null;
            Exception? observation = null;
            var verified = new HashSet<Task>();
            try
            {
                arm = viewModel.ResetPreferencesCommand.ExecuteAsync(null);
                Assert.Same(notice, await Assert.ThrowsAsync<InvalidOperationException>(() => arm));
                verified.Add(arm);
                Assert.True(viewModel.IsResetPreferencesPending);
                viewModel.PropertyChanging -= changing;
                export = viewModel.ExportPersonalDataCommand.ExecuteAsync(null);
                await export;
                Assert.False(viewModel.IsResetPreferencesPending);
                Assert.True(viewModel.IsExportPersonalDataPending);
                Assert.Equal(0, fixture.PreferenceResets);
                nextArm = viewModel.ResetPreferencesCommand.ExecuteAsync(null);
                await nextArm;
                Assert.True(viewModel.IsResetPreferencesPending);
                Assert.False(viewModel.IsExportPersonalDataPending);
                Assert.Equal(0, fixture.PreferenceResets);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                viewModel.PropertyChanging -= changing;
                await OriginalUiTaskSettlement.JoinAsync(observation, [arm, export, nextArm], verified);
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationObserverStartsNewerReset_OldJsonCommandCannotClearOrAdvance(bool afterCommit)
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture();
            var viewModel = fixture.Create();
            viewModel.IsRestorePending = true;
            var entered = false;
            Task? newer = null;
            void StartNewer()
            {
                if (entered) return;
                entered = true;
                newer = viewModel.ResetPreferencesCommand.ExecuteAsync(null);
            }
            System.ComponentModel.PropertyChangingEventHandler changing = (_, args) =>
            {
                if (!afterCommit && args.PropertyName == nameof(viewModel.IsRestorePending)) StartNewer();
            };
            System.ComponentModel.PropertyChangedEventHandler changed = (_, args) =>
            {
                if (afterCommit && args.PropertyName == nameof(viewModel.IsRestorePending)) StartNewer();
            };
            viewModel.PropertyChanging += changing;
            viewModel.PropertyChanged += changed;
            Task? export = null;
            Exception? observation = null;
            try
            {
                export = viewModel.ExportPersonalDataCommand.ExecuteAsync(null);
                await export;
                Assert.NotNull(newer);
                await newer;
                Assert.True(viewModel.IsResetPreferencesPending);
                Assert.False(viewModel.IsExportPersonalDataPending);
                Assert.Contains("Tap Confirm reset", viewModel.SettingsStatus);
                Assert.Equal(0, fixture.PreferenceResets);
                Assert.Equal(0, fixture.JsonExports);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                viewModel.PropertyChanging -= changing;
                viewModel.PropertyChanged -= changed;
                await OriginalUiTaskSettlement.JoinAsync(observation, [export, newer]);
            }
        });
    }

    [Fact]
    public async Task ClosedCurrentNullLanguageCommand_CanPublishItsExplicitFeedback()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture();
            var viewModel = fixture.Create();
            var notice = new InvalidOperationException("status observer failed");
            System.ComponentModel.PropertyChangingEventHandler changing = (_, args) =>
            {
                if (args.PropertyName == nameof(viewModel.SettingsStatus)) throw notice;
            };
            viewModel.PropertyChanging += changing;
            try { Assert.Same(notice, Assert.Throws<InvalidOperationException>(() => viewModel.SettingsStatus = "current feedback")); }
            finally { viewModel.PropertyChanging -= changing; }
            await viewModel.ApplyLanguageCommand.ExecuteAsync(null);
            Assert.Equal("Choose a language first.", viewModel.SettingsStatus);
            Assert.Null(fixture.StoredLanguage);
            Assert.Equal(0, fixture.LanguageApplyCalls);
        });
    }

    [Fact]
    public async Task BackupCancellationPublicationFailure_ReleasesGateAndPreservesRawFailure()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture();
            var viewModel = fixture.Create();
            await viewModel.ResetPreferencesCommand.ExecuteAsync(null);
            var notice = new InvalidOperationException("cancel status observer failed");
            System.ComponentModel.PropertyChangingEventHandler changing = (_, args) =>
            {
                if (args.PropertyName == nameof(viewModel.SettingsStatus)) throw notice;
            };
            viewModel.PropertyChanging += changing;
            Task? failed = null;
            Task? retry = null;
            Exception? observation = null;
            var verified = new HashSet<Task>();
            try
            {
                failed = viewModel.CreateBackupCommand.ExecuteAsync(null);
                Assert.Same(notice, await Assert.ThrowsAsync<InvalidOperationException>(() => failed));
                verified.Add(failed);
                Assert.False(viewModel.IsResetPreferencesPending);
                Assert.DoesNotContain("Backup failed", viewModel.BackupStatus);
                viewModel.PropertyChanging -= changing;
                retry = viewModel.CreateBackupCommand.ExecuteAsync(null);
                await retry;
                Assert.Contains("at least 12 characters", viewModel.BackupStatus);
                Assert.Equal(0, fixture.File.OpenWrites);
                Assert.Equal(0, fixture.PreferenceResets);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                viewModel.PropertyChanging -= changing;
                await OriginalUiTaskSettlement.JoinAsync(observation, [failed, retry], verified);
            }
        });
    }

    [Fact]
    public async Task EnterCancellationChangesGeneration_RefusesOldInvocationBeforeActualChildEntry()
    {
        await OriginalUiTaskSettlement.OnSettingsUiAsync(async () =>
        {
            var fixture = new Fixture { WithGateway = true };
            var viewModel = fixture.Create();
            await viewModel.OnNavigatedToAsync();
            var child = Assert.IsType<GatewayConnectionSettingsViewModel>(viewModel.GatewayConnection);
            Assert.True(fixture.GatewaySubscriptions > 0);
            await child.OnNavigatedFromAsync();
            fixture.GatewaySubscriptions = 0;
            using var cancellation = fixture.LastThemeReadToken.Register(() => fixture.Generation++);
            Task? reentry = null;
            Task? departure = null;
            Exception? observation = null;
            try
            {
                reentry = viewModel.OnNavigatedToAsync();
                await reentry;
                Assert.Equal(1L, fixture.Generation);
                Assert.Equal(0, fixture.GatewaySubscriptions);
                Assert.Equal(1, fixture.ThemeReads);
            }
            catch (Exception failure) { observation = failure; }
            finally
            {
                try { departure = viewModel.OnNavigatedFromAsync(); }
                catch (Exception failure) { observation = observation is null ? failure : new AggregateException(observation, failure); }
                await OriginalUiTaskSettlement.JoinAsync(observation, [reentry, departure]);
            }
        });
    }

    private sealed class Fixture
    {
        public long Generation { get; set; }
        public bool WithGateway { get; init; }
        public int GatewaySubscriptions { get; set; }
        public int ThemeReads { get; private set; }
        public CancellationToken LastThemeReadToken { get; private set; }

        private Task<ThemePreference> ReadTheme(CancellationToken ct)
        {
            ThemeReads++;
            LastThemeReadToken = ct;
            return Task.FromResult(SavedTheme);
        }
        public TaskCompletionSource<bool>? HiddenRead { get; init; }
        public TaskCompletionSource<SecuritySettingsDto>? SecurityRead { get; init; }
        public TaskCompletionSource<IUserFile?>? Picker { get; init; }
        public TaskCompletionSource<LocalNotificationRefreshResult>? Enable { get; init; }
        public TaskCompletionSource? Disable { get; init; }
        public Exception? ExportFailure { get; init; }
        public PrivacyPresentationState Privacy { get; } = new();
        public AppLockState Lock { get; } = new(TimeProvider.System);
        public RecordingFile File { get; } = new();
        public bool StoredHidden { get; private set; }
        public string? ExportedPassword { get; private set; }
        public int JsonExports { get; private set; }
        public int PreferenceResets { get; private set; }
        public string SavedLanguage { get; init; } = "en";
        public ThemePreference SavedTheme { get; init; } = ThemePreference.Light;
        public string? StoredLanguage { get; private set; }
        public ThemePreference? StoredTheme { get; private set; }
        public int ThemeWrites { get; private set; }
        public Exception? ThemeWriteFailure { get; set; }
        public Action? ThemeApplied { get; set; }
        public int LanguageReads { get; private set; }
        public int ScaleReads { get; private set; }
        public int ScaleWrites { get; private set; }
        public double StoredScale { get; private set; } = 1d;
        public Exception? ScaleReadbackFailure { get; set; }
        public Action? ScaleWritten { get; set; }
        public int FontApplies { get; private set; }
        public int LanguageApplyCalls { get; private set; }
        public Action? LanguageApplied { get; set; }

        private Task StoreTheme(ThemePreference preference)
        {
            ThemeWrites++;
            if (ThemeWriteFailure is not null) return Task.FromException(ThemeWriteFailure);
            StoredTheme = preference;
            return Task.CompletedTask;
        }

        private Task<string> ReadLanguage()
        {
            LanguageReads++;
            return Task.FromResult(SavedLanguage);
        }

        private Task StoreLanguage(string code)
        {
            StoredLanguage = code;
            return Task.CompletedTask;
        }

        public SettingsViewModel Create()
        {
            var theme = AppTheme.Light;
            var themeService = RecordingServiceProxy.Create<IThemeService>((method, args) =>
            {
                if (method.Name == "get_CurrentTheme") return theme;
                Assert.Equal(nameof(IThemeService.SetTheme), method.Name);
                theme = (AppTheme)args![0]!;
                ThemeApplied?.Invoke();
                return null;
            });
            var setup = RecordingServiceProxy.Create<IPhaseOneSetupService>((method, args) => method.Name switch
            {
                nameof(IPhaseOneSetupService.GetThemePreferenceAsync) => ReadTheme((CancellationToken)args![0]!),
                nameof(IPhaseOneSetupService.SetThemePreferenceAsync) => StoreTheme((ThemePreference)args![0]!),
                nameof(IPhaseOneSetupService.GetPreferredLanguageAsync) => ReadLanguage(),
                nameof(IPhaseOneSetupService.SetPreferredLanguageAsync) => StoreLanguage((string)args![0]!),
                nameof(IPhaseOneSetupService.GetStatusAsync) => Task.FromResult(new PhaseOneSetupStatusDto(true, true, 0, 0, 0, 0, 0, 0)),
                nameof(IPhaseOneSetupService.GetSecuritySettingsAsync) => SecurityRead?.Task ?? Task.FromResult(new SecuritySettingsDto(false, false, false)),
                nameof(IPhaseOneSetupService.SetPinLockAsync) => Task.CompletedTask,
                _ => throw new NotSupportedException(method.Name),
            });
            var scales = RecordingServiceProxy.Create<IFontScalePreferenceService>((method, args) =>
            {
                if (method.Name == nameof(IFontScalePreferenceService.SetScaleAsync))
                {
                    ScaleWrites++;
                    StoredScale = (double)args![0]!;
                    ScaleWritten?.Invoke();
                    return Task.CompletedTask;
                }
                Assert.Equal(nameof(IFontScalePreferenceService.GetScaleAsync), method.Name);
                ScaleReads++;
                return ScaleReadbackFailure is null
                    ? Task.FromResult(StoredScale) : Task.FromException<double>(ScaleReadbackFailure);
            });
            var fonts = RecordingServiceProxy.Create<IFontScaleService>((_, _) => { FontApplies++; return null; });
            var localization = RecordingServiceProxy.Create<ILocalizationService>((method, _) =>
            {
                if (method.Name == nameof(ILocalizationService.SetLanguage))
                {
                    LanguageApplyCalls++;
                    LanguageApplied?.Invoke();
                }
                return null;
            });
            var privacy = RecordingServiceProxy.Create<IPrivacyPresentationPreferenceService>((method, args) =>
            {
                if (method.Name == nameof(IPrivacyPresentationPreferenceService.GetAmountsHiddenAsync))
                    return HiddenRead?.Task ?? Task.FromResult(StoredHidden);
                StoredHidden = (bool)args![0]!;
                return Task.CompletedTask;
            });
            var backup = RecordingServiceProxy.Create<IBackupService>((method, args) =>
            {
                if (method.Name == nameof(IBackupService.GetDatabaseSizeAsync)) return Task.FromResult(64L);
                Assert.Equal(nameof(IBackupService.ExportAsync), method.Name);
                ExportedPassword = (string)args![1]!;
                return Task.FromResult(new BackupMetadata(1, DateTimeOffset.UnixEpoch, "1", "1", 64));
            });
            var exports = RecordingServiceProxy.Create<IPersonalDataExportService>((_, _) =>
            {
                JsonExports++;
                return ExportFailure is null
                    ? Task.FromResult(new PersonalDataExportMetadata(1, DateTimeOffset.UnixEpoch, "1", 2))
                    : Task.FromException<PersonalDataExportMetadata>(ExportFailure);
            });
            var files = RecordingServiceProxy.Create<IUserFileService>((_, _) => Picker?.Task ?? Task.FromResult<IUserFile?>(File));
            var lifecycle = RecordingServiceProxy.Create<ILocalDataOperationCoordinator>((_, _) => Generation);
            var biometrics = RecordingServiceProxy.Create<IBiometricUnlockService>((_, _) => false);
            var notifications = RecordingServiceProxy.Create<ILocalNotificationCoordinator>((method, _) => method.Name switch
            {
                nameof(ILocalNotificationCoordinator.EnableAsync) => Enable?.Task ?? Task.FromResult(new LocalNotificationRefreshResult(LocalNotificationAuthorizationStatus.Authorized, true, 0)),
                nameof(ILocalNotificationCoordinator.DisableAsync) => Disable?.Task ?? Task.CompletedTask,
                _ => Task.FromResult(new LocalNotificationRefreshResult(LocalNotificationAuthorizationStatus.Unsupported, false, 0)),
            });
            var reset = RecordingServiceProxy.Create<IUserPreferenceResetService>((_, _) =>
            {
                PreferenceResets++;
                return Task.CompletedTask;
            });
            var gateway = WithGateway ? RecordingServiceProxy.Create<IOptionalGatewayConnectionService>((method, _) =>
            {
                if (method.Name is "add_StateChanged" or "remove_StateChanged"
                    or nameof(IOptionalGatewayConnectionService.CancelPendingCheck)) return null;
                throw new NotSupportedException(method.Name);
            }) : null;
            var gatewayLifetime = WithGateway ? RecordingServiceProxy.Create<IGatewayConnectionLifetime>((method, _) =>
            {
                if (method.Name == "get_IsForeground") return false;
                if (method.Name is "add_SensitiveDraftsInvalidated" or "add_AvailabilityChanged")
                    GatewaySubscriptions++;
                return null;
            }) : null;
            return new(themeService, setup, backup, exports, files, biometrics, localization, scales,
                fonts, reset, null!, TimeProvider.System, Lock, notifications, privacy, Privacy,
                localDataOperations: lifecycle, gatewayConnection: gateway, gatewayLifetime: gatewayLifetime);
        }
    }

    private sealed class RecordingFile : IUserFile
    {
        public string Name => "selected-output";
        public int OpenWrites { get; private set; }
        public int DeleteCalls { get; private set; }
        public bool IsDisposed { get; private set; }
        public Task<Stream> OpenReadAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Stream> OpenWriteAsync(CancellationToken ct = default)
        {
            OpenWrites++;
            return Task.FromResult<Stream>(new MemoryStream());
        }
        public Task DeleteAsync(CancellationToken ct = default) { DeleteCalls++; return Task.CompletedTask; }
        public void Dispose() => IsDisposed = true;
    }
}
