using Kanakkupilla.Application.Services;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kanakkupilla.UI.Tests;

public sealed class NavigationServiceTests
{
    [Fact]
    public void TryGoBack_RestoresPreviousInstanceAndRunsLifecycle()
    {
        var first = new RecordingViewModel();
        var second = new RecordingViewModel();
        var navigation = CreateNavigation(first, second);
        var destinations = new List<ViewModelBase>();
        navigation.CurrentViewChanged += destinations.Add;

        navigation.NavigateTo(first);
        navigation.NavigateTo(second);

        Assert.True(navigation.CanGoBack);
        Assert.True(navigation.TryGoBack());
        Assert.Same(first, navigation.CurrentView);
        Assert.False(navigation.CanGoBack);
        Assert.Equal(2, first.NavigatedToCount);
        Assert.Equal(1, first.NavigatedFromCount);
        Assert.Equal(1, second.NavigatedToCount);
        Assert.Equal(1, second.NavigatedFromCount);
        Assert.Equal([first, second, first], destinations);
    }

    [Fact]
    public void TryGoBack_AtRootDoesNotRemoveOrRepublishRoot()
    {
        var root = new RecordingViewModel();
        var navigation = CreateNavigation(root);
        var eventCount = 0;
        navigation.CurrentViewChanged += _ => eventCount++;
        navigation.NavigateTo(root);

        Assert.False(navigation.TryGoBack());
        Assert.Same(root, navigation.CurrentView);
        Assert.False(navigation.CanGoBack);
        Assert.Equal(1, eventCount);
        Assert.Equal(0, root.NavigatedFromCount);
    }

    [Fact]
    public void NavigateAndClear_RemovesBackHistory()
    {
        var first = new RecordingViewModel();
        var second = new RecordingViewModel();
        var replacement = new ReplacementViewModel();
        var services = new ServiceCollection()
            .AddSingleton(replacement)
            .BuildServiceProvider();
        var navigation = new NavigationService(
            services,
            NullLogger<NavigationService>.Instance);

        navigation.NavigateTo(first);
        navigation.NavigateTo(second);
        navigation.NavigateAndClear<ReplacementViewModel>();

        Assert.Same(replacement, navigation.CurrentView);
        Assert.False(navigation.CanGoBack);
        Assert.False(navigation.TryGoBack());
        Assert.Equal(1, first.NavigatedFromCount);
        Assert.Equal(1, second.NavigatedFromCount);
        Assert.Equal(1, replacement.NavigatedToCount);
    }

    [Fact]
    public void TryHandleBackRequest_GivesActiveScreenPriorityOverStackPop()
    {
        var root = new RecordingViewModel();
        var handler = new BackHandlingViewModel(shouldHandle: true);
        var navigation = CreateNavigation(root, handler);
        navigation.NavigateTo(root);
        navigation.NavigateTo(handler);

        Assert.True(navigation.TryHandleBackRequest());
        Assert.Same(handler, navigation.CurrentView);
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public void TryHandleBackRequest_PopsWhenActiveScreenCannotHandle()
    {
        var root = new RecordingViewModel();
        var handler = new BackHandlingViewModel(shouldHandle: false);
        var navigation = CreateNavigation(root, handler);
        navigation.NavigateTo(root);
        navigation.NavigateTo(handler);

        Assert.True(navigation.TryHandleBackRequest());
        Assert.Same(root, navigation.CurrentView);
        Assert.Equal(0, handler.RequestCount);
    }

    [Fact]
    public void CanHandleBackRequest_TracksStackAndActiveScreenState()
    {
        var root = new BackHandlingViewModel(shouldHandle: false);
        var detail = new RecordingViewModel();
        var navigation = CreateNavigation(root, detail);

        navigation.NavigateTo(root);

        Assert.False(navigation.CanHandleBackRequest);

        root.SetShouldHandle(true);

        Assert.True(navigation.CanHandleBackRequest);

        root.SetShouldHandle(false);
        navigation.NavigateTo(detail);

        Assert.True(navigation.CanHandleBackRequest);

        Assert.True(navigation.TryGoBack());
        Assert.False(navigation.CanHandleBackRequest);
    }

    [Fact]
    public void BackRequestAvailabilityChanged_PublishesInternalAndStackTransitions()
    {
        var root = new BackHandlingViewModel(shouldHandle: false);
        var detail = new RecordingViewModel();
        var navigation = CreateNavigation(root, detail);
        var states = new List<bool>();
        navigation.BackRequestAvailabilityChanged += states.Add;

        navigation.NavigateTo(root);
        root.SetShouldHandle(true);
        root.SetShouldHandle(false);
        navigation.NavigateTo(detail);
        navigation.TryGoBack();

        Assert.Equal([false, true, false, true, false], states);
    }

    [Fact]
    public void TryHandleBackRequest_UnwindsNestedRouteOneDestinationAtATime()
    {
        var root = new RecordingViewModel();
        var list = new RecordingViewModel();
        var detail = new RecordingViewModel();
        var editor = new RecordingViewModel();
        var navigation = CreateNavigation(root, list, detail, editor);

        navigation.NavigateTo(root);
        navigation.NavigateTo(list);
        navigation.NavigateTo(detail);
        navigation.NavigateTo(editor);

        Assert.True(navigation.TryHandleBackRequest());
        Assert.Same(detail, navigation.CurrentView);
        Assert.True(navigation.TryHandleBackRequest());
        Assert.Same(list, navigation.CurrentView);
        Assert.True(navigation.TryHandleBackRequest());
        Assert.Same(root, navigation.CurrentView);
        Assert.False(navigation.TryHandleBackRequest());
        Assert.Same(root, navigation.CurrentView);
    }

    [Theory]
    [InlineData("instance")]
    [InlineData("generic")]
    [InlineData("configured")]
    [InlineData("clear")]
    public void ProtectedNavigationWhileLocked_PreservesTheCurrentAuthenticationVisit(string operation)
    {
        using var fixture = new LockedNavigationFixture();
        fixture.LockState.Lock();
        fixture.Navigation.NavigateAndClear<LockViewModel>();
        var lockView = Assert.IsType<RecordingLockViewModel>(fixture.Navigation.CurrentView);
        var protectedView = new ProtectedViewModel();
        var configurations = 0;

        switch (operation)
        {
            case "instance": fixture.Navigation.NavigateTo(protectedView); break;
            case "generic": fixture.Navigation.NavigateTo<ProtectedViewModel>(); break;
            case "configured": fixture.Navigation.NavigateTo<ProtectedViewModel>(_ => configurations++); break;
            case "clear": fixture.Navigation.NavigateAndClear<ProtectedViewModel>(); break;
        }

        Assert.Same(lockView, fixture.Navigation.CurrentView);
        Assert.Equal(1, lockView.NavigatedToCount);
        Assert.Equal(0, protectedView.NavigatedToCount);
        Assert.Equal(0, fixture.ProtectedResolutions);
        Assert.Equal(0, configurations);
        Assert.False(fixture.Navigation.CanGoBack);
    }

    [Fact]
    public void DepartedEditorBackFallback_CannotReplaceLockWithProtectedRoot()
    {
        using var fixture = new LockedNavigationFixture();
        fixture.LockState.Lock();
        fixture.Navigation.NavigateAndClear<LockViewModel>();
        var lockView = fixture.Navigation.CurrentView;

        fixture.Navigation.GoBackOrNavigateAndClear<ProtectedViewModel>();

        Assert.Same(lockView, fixture.Navigation.CurrentView);
        Assert.Equal(0, fixture.ProtectedResolutions);
        Assert.False(fixture.Navigation.CanGoBack);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BackAfterLock_ClearsProtectedHistoryBeforeInvokingAnyScreenHandler(bool useHandler)
    {
        using var fixture = new LockedNavigationFixture();
        var root = new RecordingViewModel();
        var handler = new BackHandlingViewModel(shouldHandle: true);
        fixture.Navigation.NavigateTo(root);
        fixture.Navigation.NavigateTo(handler);
        fixture.LockState.Lock();

        var handled = useHandler ? fixture.Navigation.TryHandleBackRequest() : fixture.Navigation.TryGoBack();

        Assert.True(handled);
        Assert.IsType<RecordingLockViewModel>(fixture.Navigation.CurrentView);
        Assert.Equal(0, handler.RequestCount);
        Assert.False(fixture.Navigation.CanGoBack);
        Assert.False(fixture.Navigation.TryHandleBackRequest());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DepartureFailure_CannotPreventLockRouting(bool asynchronously)
    {
        using var fixture = new LockedNavigationFixture();
        fixture.Navigation.NavigateTo(new FailingDepartureViewModel(asynchronously));
        fixture.LockState.Lock();

        fixture.Navigation.NavigateAndClear<LockViewModel>();

        Assert.IsType<RecordingLockViewModel>(fixture.Navigation.CurrentView);
        Assert.False(fixture.Navigation.CanGoBack);
    }

    [Fact]
    public void RawHandlerFalse_StillFallsBackToTheOriginalUnshownStack()
    {
        var root = new RecordingViewModel();
        var handler = new CallbackBackHandlingViewModel(() => false);
        var navigation = CreateNavigation(root, handler);
        navigation.NavigateTo(root);
        navigation.NavigateTo(handler);
        Assert.True(navigation.TryHandleBackRequest());
        Assert.Equal(1, handler.Calls);
        Assert.Same(root, navigation.CurrentView);
        Assert.False(navigation.CanGoBack);
    }

    [Fact]
    public void RawHandlerTrue_PreservesItsOwnOriginalNavigation()
    {
        var root = new RecordingViewModel();
        var replacement = new RecordingViewModel();
        NavigationService? navigation = null;
        var handler = new CallbackBackHandlingViewModel(() => { navigation!.NavigateTo(replacement); return true; });
        navigation = CreateNavigation(root, handler, replacement);
        navigation.NavigateTo(root);
        navigation.NavigateTo(handler);
        Assert.True(navigation.TryHandleBackRequest());
        Assert.Equal(1, handler.Calls);
        Assert.Same(replacement, navigation.CurrentView);
    }

    private sealed class CallbackBackHandlingViewModel(Func<bool> handle) : RecordingViewModel, IBackNavigationHandler
    {
        public int Calls { get; private set; }
        public bool CanHandleBackRequest => true;
        public bool HandleBackRequested() { Calls++; return handle(); }
        public event Action? BackNavigationStateChanged { add { } remove { } }
    }

    private sealed class LockedNavigationFixture : IDisposable
    {
        private readonly ServiceProvider _provider;
        public AppLockState LockState { get; } = new(TimeProvider.System);
        public NavigationService Navigation { get; }
        public int ProtectedResolutions { get; private set; }

        public LockedNavigationFixture()
        {
            LockState.Configure(true);
            LockState.Unlock();
            var services = new ServiceCollection();
            services.AddSingleton<LockViewModel>(_ => new RecordingLockViewModel(LockState,
                Navigation ?? throw new InvalidOperationException("Navigation must be initialized before resolving the lock view.")));
            services.AddSingleton(_ =>
            {
                ProtectedResolutions++;
                return new ProtectedViewModel();
            });
            _provider = services.BuildServiceProvider();
            Navigation = new NavigationService(_provider, NullLogger<NavigationService>.Instance, LockState);
        }

        public void Dispose() => _provider.Dispose();
    }

    private sealed class RecordingLockViewModel(IAppLockState lockState, INavigationService navigation)
        : LockViewModel(new UnusedSetupService(), new UnavailableBiometricUnlockService(), lockState,
            navigation, new NullAppReadinessReporter())
    {
        public int NavigatedToCount { get; private set; }
        public override Task OnNavigatedToAsync()
        {
            NavigatedToCount++;
            return Task.CompletedTask;
        }
    }

    private sealed class UnusedSetupService : SetupServiceStub;
    private sealed class ProtectedViewModel : RecordingViewModel;

    private sealed class FailingDepartureViewModel(bool asynchronously) : ViewModelBase
    {
        public override Task OnNavigatedFromAsync()
            => asynchronously
                ? Task.FromException(new InvalidOperationException("Injected asynchronous departure failure."))
                : throw new InvalidOperationException("Injected synchronous departure failure.");
    }

    private static NavigationService CreateNavigation(params RecordingViewModel[] viewModels)
    {
        var services = new ServiceCollection();
        foreach (var viewModel in viewModels)
            services.AddSingleton(viewModel);

        return new NavigationService(
            services.BuildServiceProvider(),
            NullLogger<NavigationService>.Instance);
    }

    private class RecordingViewModel : ViewModelBase
    {
        public int NavigatedToCount { get; private set; }
        public int NavigatedFromCount { get; private set; }

        public override Task OnNavigatedToAsync()
        {
            NavigatedToCount++;
            return Task.CompletedTask;
        }

        public override Task OnNavigatedFromAsync()
        {
            NavigatedFromCount++;
            return Task.CompletedTask;
        }
    }

    private sealed class ReplacementViewModel : RecordingViewModel;

    private sealed class BackHandlingViewModel(bool shouldHandle)
        : RecordingViewModel, IBackNavigationHandler
    {
        private bool _shouldHandle = shouldHandle;

        public int RequestCount { get; private set; }
        public bool CanHandleBackRequest => _shouldHandle;

        public event Action? BackNavigationStateChanged;

        public bool HandleBackRequested()
        {
            RequestCount++;
            return _shouldHandle;
        }

        public void SetShouldHandle(bool value)
        {
            if (_shouldHandle == value)
                return;

            _shouldHandle = value;
            BackNavigationStateChanged?.Invoke();
        }
    }
}
