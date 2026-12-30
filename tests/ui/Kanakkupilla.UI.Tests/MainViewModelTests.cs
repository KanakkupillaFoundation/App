using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Tests;

public sealed class MainViewModelTests
{
    [Fact]
    public void Stack_navigation_exposes_shell_back_and_handles_request()
    {
        var navigation = new RecordingNavigationService();
        var viewModel = new MainViewModel(navigation);
        var detail = new RecordingViewModel();

        navigation.Publish(detail, canGoBack: true);

        Assert.Same(detail, viewModel.CurrentPage);
        Assert.True(viewModel.CanGoBack);
        Assert.True(viewModel.GoBackCommand.CanExecute(null));

        viewModel.GoBackCommand.Execute(null);

        Assert.Equal(1, navigation.BackRequestCount);
    }

    [Fact]
    public void Internal_back_handler_does_not_duplicate_stack_back_affordance()
    {
        var navigation = new RecordingNavigationService();
        var viewModel = new MainViewModel(navigation);

        navigation.PublishBackAvailability(canHandleBackRequest: true, canGoBack: false);

        Assert.False(viewModel.CanGoBack);
        Assert.False(viewModel.GoBackCommand.CanExecute(null));
    }

    [Fact]
    public async Task Navigating_from_root_unsubscribes_shell_events()
    {
        var navigation = new RecordingNavigationService();
        var viewModel = new MainViewModel(navigation);

        await viewModel.OnNavigatedFromAsync();
        navigation.Publish(new RecordingViewModel(), canGoBack: true);

        Assert.Null(viewModel.CurrentPage);
        Assert.False(viewModel.CanGoBack);
    }

    [Theory]
    [InlineData("replacement")]
    [InlineData("retirement")]
    public void OwnedCurrentPageSetter_DoesNotCommitAfterReentrantReplacement(string change)
    {
        var navigation = new RecordingNavigationService();
        var model = new MainViewModel(navigation);
        var original = new RecordingViewModel();
        var replacement = new RecordingViewModel();
        var entered = false;
        void Before(object? sender, System.ComponentModel.PropertyChangingEventArgs e)
        {
            if (e.PropertyName != nameof(MainViewModel.CurrentPage) || entered) return;
            entered = true;
            if (change == "replacement") model.CurrentPage = replacement;
            else model.Retire();
        }
        model.PropertyChanging += Before;
        try { model.CurrentPage = original; }
        finally { model.PropertyChanging -= Before; }
        Assert.True(entered);
        if (change == "replacement") Assert.Same(replacement, model.CurrentPage);
        else Assert.Null(model.CurrentPage);
    }

    [Fact]
    public void OwnedCurrentPagePublication_PreservesNormalBackAndProgrammaticAuthority()
    {
        var navigation = new RecordingNavigationService();
        var model = new MainViewModel(navigation);
        var first = new RecordingViewModel();
        var second = new RecordingViewModel();
        navigation.Publish(first, canGoBack: false);
        Assert.Same(first, model.CurrentPage);
        navigation.Publish(second, canGoBack: true);
        Assert.Same(second, model.CurrentPage);
        model.GoBackCommand.Execute(null);
        Assert.Equal(1, navigation.BackRequestCount);
        Assert.True(model.CanGoBack);
        model.Retire();
        navigation.Publish(first, canGoBack: true);
        Assert.Null(model.CurrentPage);
    }

    [Fact]
    public void GoBackCommand_KeepsPublicInterfaceStableIdentityAndActualAvailabilityNotifications()
    {
        var navigation = new RecordingNavigationService();
        var model = new MainViewModel(navigation);
        CommunityToolkit.Mvvm.Input.IRelayCommand command = model.GoBackCommand;
        Assert.Equal(typeof(CommunityToolkit.Mvvm.Input.IRelayCommand),
            typeof(MainViewModel).GetProperty(nameof(MainViewModel.GoBackCommand))!.PropertyType);
        Assert.Same(command, model.GoBackCommand);
        var changes = 0;
        command.CanExecuteChanged += (_, _) => changes++;
        navigation.Publish(new RecordingViewModel(), canGoBack: true);
        Assert.Equal(1, changes); Assert.True(command.CanExecute(null));
        command.Execute(null);
        Assert.Equal(1, navigation.BackRequestCount);
        navigation.PublishBackAvailability(canHandleBackRequest: false, canGoBack: false);
        Assert.Equal(2, changes); Assert.False(command.CanExecute(null));
        model.Retire();
        command.Execute(null); // A retired model cannot reacquire ordinary UI authority.
        Assert.Equal(1, navigation.BackRequestCount);
        Assert.Same(command, model.GoBackCommand);
    }

    private sealed class RecordingNavigationService : INavigationService
    {
        public ViewModelBase? CurrentView { get; private set; }
        public bool CanGoBack { get; private set; }
        public bool CanHandleBackRequest { get; private set; }
        public int BackRequestCount { get; private set; }

        public event Action<ViewModelBase>? CurrentViewChanged;
        public event Action<bool>? BackRequestAvailabilityChanged;

        public void Publish(ViewModelBase viewModel, bool canGoBack)
        {
            CurrentView = viewModel;
            CanGoBack = canGoBack;
            CanHandleBackRequest = canGoBack;
            CurrentViewChanged?.Invoke(viewModel);
            BackRequestAvailabilityChanged?.Invoke(CanHandleBackRequest);
        }

        public void PublishBackAvailability(bool canHandleBackRequest, bool canGoBack)
        {
            CanHandleBackRequest = canHandleBackRequest;
            CanGoBack = canGoBack;
            BackRequestAvailabilityChanged?.Invoke(canHandleBackRequest);
        }

        public bool TryHandleBackRequest()
        {
            BackRequestCount++;
            return true;
        }

        public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase
            => throw new NotSupportedException();

        public void NavigateTo<TViewModel>(Action<TViewModel> configure) where TViewModel : ViewModelBase
            => throw new NotSupportedException();

        public void NavigateTo(ViewModelBase viewModel) => throw new NotSupportedException();

        public bool TryGoBack() => throw new NotSupportedException();

        public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase
            => throw new NotSupportedException();
    }

    private sealed class RecordingViewModel : ViewModelBase;
}
