using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.Application.Interfaces.Platform;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class SettingsLockPolicyTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void LockNow_UsesCommittedPolicyEvenWhenTheDraftCheckboxDiffers(
        bool savedPinEnabled,
        bool draftPinEnabled)
    {
        var lockState = new AppLockState(TimeProvider.System);
        lockState.Configure(savedPinEnabled);
        lockState.Unlock();
        Assert.True(lockState.IsUnlocked);

        long generation = 1;
        var lifecycleInvalidations = 0;
        var operations = RecordingServiceProxy.Create<ILocalDataOperationCoordinator>((method, _) =>
        {
            if (method.Name == "get_Generation") return generation;
            Assert.Equal(nameof(ILocalDataOperationCoordinator.InvalidateLifecycle), method.Name);
            lifecycleInvalidations++;
            generation++;
            return null;
        });
        var previewInvalidations = 0;
        var previews = RecordingServiceProxy.Create<IStatementImportPreviewLifetime>((method, args) =>
        {
            Assert.Equal(nameof(IStatementImportPreviewLifetime.Invalidate), method.Name);
            Assert.Null(args![0]);
            previewInvalidations++;
            return null;
        });
        var destinations = new List<Type>();
        var navigation = RecordingServiceProxy.Create<INavigationService>((method, args) =>
        {
            Assert.Equal(nameof(INavigationService.NavigateTo), method.Name);
            Assert.Empty(args!);
            Assert.False(lockState.IsUnlocked);
            destinations.Add(Assert.Single(method.GetGenericArguments()));
            return null;
        });
        var viewModel = new SettingsViewModel(
            Unexpected<IThemeService>(),
            Unexpected<IPhaseOneSetupService>(),
            Unexpected<IBackupService>(),
            Unexpected<IPersonalDataExportService>(),
            Unexpected<IUserFileService>(),
            Unexpected<IBiometricUnlockService>(),
            Unexpected<ILocalizationService>(),
            Unexpected<IFontScalePreferenceService>(),
            Unexpected<IFontScaleService>(),
            Unexpected<IUserPreferenceResetService>(),
            navigation,
            TimeProvider.System,
            lockState,
            previewLifetime: previews,
            localDataOperations: operations)
        {
            IsPinEnabled = draftPinEnabled,
        };
        var previousStatus = viewModel.SecurityStatus;

        viewModel.LockNowCommand.Execute(null);

        Assert.Equal(savedPinEnabled, lockState.IsLockRequired);
        Assert.Equal(draftPinEnabled, viewModel.IsPinEnabled);
        Assert.Equal(!savedPinEnabled, lockState.IsUnlocked);
        Assert.Equal(savedPinEnabled ? 1 : 0, lifecycleInvalidations);
        Assert.Equal(savedPinEnabled ? 2L : 1L, generation);
        Assert.Equal(savedPinEnabled ? 1 : 0, previewInvalidations);
        if (savedPinEnabled)
        {
            Assert.Equal(typeof(LockViewModel), Assert.Single(destinations));
            Assert.Equal(previousStatus, viewModel.SecurityStatus);
        }
        else
        {
            Assert.Empty(destinations);
            Assert.Equal("Enable PIN lock before locking the app.", viewModel.SecurityStatus);
        }
    }

    private static T Unexpected<T>() where T : class
        => RecordingServiceProxy.Create<T>((method, _) =>
            throw new InvalidOperationException($"Unexpected dependency call: {typeof(T).Name}.{method.Name}"));
}
