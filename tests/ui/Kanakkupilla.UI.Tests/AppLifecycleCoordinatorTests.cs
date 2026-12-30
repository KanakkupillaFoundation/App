using Kanakkupilla.UI.Services;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class AppLifecycleCoordinatorTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LifecycleLock_RetainsFreshStartupPolicyOrRetryScreen(bool background)
    {
        var invalidations = 0;
        var operations = RecordingServiceProxy.Create<ILocalDataOperationCoordinator>((method, _) =>
        {
            Assert.Equal(nameof(ILocalDataOperationCoordinator.InvalidateLifecycle), method.Name);
            invalidations++;
            return null;
        });
        var lockState = new AppLockState(new MutableTimeProvider());
        lockState.Configure(true);
        if (background) lockState.Unlock();
        var startup = (OnboardingViewModel)System.Runtime.CompilerServices.RuntimeHelpers
            .GetUninitializedObject(typeof(OnboardingViewModel));
        var navigation = new RecordingNavigationService { CurrentView = startup };
        var coordinator = new AppLifecycleCoordinator(lockState, navigation, localDataOperations: operations);

        if (background) coordinator.OnBackgrounded();
        else coordinator.OnForegrounded();

        Assert.Same(startup, navigation.CurrentView);
        Assert.Equal(0, navigation.ClearCount);
        Assert.False(lockState.IsUnlocked);
        Assert.Equal(background ? 1 : 0, invalidations);
    }

    [Fact]
    public void BackgroundWithoutPinLock_InvalidatesUnconfirmedStatementEvidence()
    {
        var invalidations = 0;
        var previews = RecordingServiceProxy.Create<IStatementImportPreviewLifetime>((method, _) =>
        {
            Assert.Equal(nameof(IStatementImportPreviewLifetime.Invalidate), method.Name);
            invalidations++;
            return null;
        });
        var lifecycleInvalidations = 0;
        var operations = RecordingServiceProxy.Create<Kanakkupilla.Application.Interfaces.ILocalDataOperationCoordinator>((method, _) =>
        {
            Assert.Equal(nameof(Kanakkupilla.Application.Interfaces.ILocalDataOperationCoordinator.InvalidateLifecycle), method.Name);
            lifecycleInvalidations++;
            return null;
        });
        var coordinator = new AppLifecycleCoordinator(new AppLockState(new MutableTimeProvider()),
            new RecordingNavigationService(), previewLifetime: previews, localDataOperations: operations);

        coordinator.OnBackgrounded();

        Assert.Equal(1, invalidations);
        Assert.Equal(1, lifecycleInvalidations);
    }

    [Fact]
    public void ForegroundingExistingLockScreen_DoesNotInvalidateItsNativeAuthenticationRequest()
    {
        var invalidations = 0;
        var operations = RecordingServiceProxy.Create<ILocalDataOperationCoordinator>((method, _) =>
        {
            Assert.Equal(nameof(ILocalDataOperationCoordinator.InvalidateLifecycle), method.Name);
            invalidations++;
            return null;
        });
        var lockState = new AppLockState(new MutableTimeProvider());
        lockState.Configure(true);
        var navigation = new RecordingNavigationService
        {
            CurrentView = new LockViewModel(null!, null!, lockState, null!, null!),
        };
        var coordinator = new AppLifecycleCoordinator(lockState, navigation, localDataOperations: operations);

        coordinator.OnForegrounded();

        Assert.Equal(0, invalidations);
        Assert.Equal(0, navigation.ClearCount);
        Assert.False(lockState.IsUnlocked);
    }

    [Fact]
    public void OnBackgrounded_LocksAndReplacesSensitiveNavigationStack()
    {
        var time = new MutableTimeProvider();
        var lockState = new AppLockState(time);
        lockState.Configure(true);
        lockState.Unlock();
        var navigation = new RecordingNavigationService();
        var coordinator = new AppLifecycleCoordinator(lockState, navigation);

        coordinator.OnBackgrounded();

        Assert.False(lockState.IsUnlocked);
        Assert.Equal(typeof(LockViewModel), navigation.ClearedTo);
        Assert.Equal(1, navigation.ClearCount);
    }

    [Fact]
    public void OnUserActivity_AfterTimeoutConsumesInteractionAndShowsLock()
    {
        var time = new MutableTimeProvider();
        var lockState = new AppLockState(time);
        lockState.Configure(true);
        lockState.Unlock();
        var navigation = new RecordingNavigationService();
        var coordinator = new AppLifecycleCoordinator(lockState, navigation);
        time.Advance(TimeSpan.FromMinutes(5));

        var consumed = coordinator.OnUserActivity();

        Assert.True(consumed);
        Assert.False(lockState.IsUnlocked);
        Assert.Equal(typeof(LockViewModel), navigation.ClearedTo);
    }

    [Fact]
    public void OnBackgrounded_DoesNothingWhenPinLockIsDisabled()
    {
        var lockState = new AppLockState(new MutableTimeProvider());
        lockState.Configure(false);
        var navigation = new RecordingNavigationService();
        var coordinator = new AppLifecycleCoordinator(lockState, navigation);

        coordinator.OnBackgrounded();

        Assert.True(lockState.IsUnlocked);
        Assert.Null(navigation.ClearedTo);
    }

    [Fact]
    public async Task OnBackgrounded_CancelsNativeAccessExplanationEvenWithoutPinLock()
    {
        var lockState = new AppLockState(new MutableTimeProvider());
        lockState.Configure(false);
        var navigation = new RecordingNavigationService();
        var rationale = new NativeAccessRationaleState(new FallbackLocalizationService());
        var pending = rationale.RequestAsync(NativeAccessPurpose.StatementImport);
        var coordinator = new AppLifecycleCoordinator(lockState, navigation, rationale);

        coordinator.OnBackgrounded();

        Assert.False(await pending);
        Assert.False(rationale.IsVisible);
        Assert.Null(navigation.ClearedTo);
    }

    private sealed class MutableTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow = new(2026, 7, 17, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan duration) => _utcNow += duration;
    }

    private sealed class RecordingNavigationService : INavigationService
    {
        public ViewModelBase? CurrentView { get; init; }
        public bool CanGoBack => false;
        public bool CanHandleBackRequest => false;
        public Type? ClearedTo { get; private set; }
        public int ClearCount { get; private set; }

        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase
        {
        }

        public void NavigateTo<TViewModel>(Action<TViewModel> configure) where TViewModel : ViewModelBase
        {
        }

        public void NavigateTo(ViewModelBase viewModel)
        {
        }

        public bool TryHandleBackRequest() => false;
        public bool TryGoBack() => false;

        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase
        {
            ClearedTo = typeof(TViewModel);
            ClearCount++;
        }

        public event Action<ViewModelBase>? CurrentViewChanged
        {
            add { }
            remove { }
        }

        public event Action<bool>? BackRequestAvailabilityChanged
        {
            add { }
            remove { }
        }
    }

    private sealed class FallbackLocalizationService : ILocalizationService
    {
        public AppLanguage CurrentLanguage => AppLanguage.English;
        public event Action<AppLanguage>? LanguageChanged { add { } remove { } }
        public string GetString(string key, string englishFallback) => englishFallback;
        public void SetLanguage(AppLanguage language) { }
    }
}
