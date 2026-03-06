using Kanakkupilla.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kanakkupilla.UI.Services;

public sealed class NavigationService : INavigationService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<NavigationService> _logger;
    private readonly Stack<ViewModelBase> _navigationStack = new();

    public NavigationService(IServiceProvider serviceProvider, ILogger<NavigationService> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    public ViewModelBase? CurrentView => _navigationStack.TryPeek(out var vm) ? vm : null;

    public void NavigateTo<TViewModel>() where TViewModel : ViewModelBase
    {
        var vm = _serviceProvider.GetRequiredService<TViewModel>();
        NavigateTo(vm);
    }

    public void NavigateTo(ViewModelBase viewModel)
    {
        _navigationStack.Push(viewModel);

        try { CurrentViewChanged?.Invoke(viewModel); }
        catch (Exception ex) { _logger.LogError(ex, "CurrentViewChanged subscriber threw during NavigateTo"); }

        _ = SafeLifecycleAsync(viewModel.OnNavigatedToAsync());
    }

    public void NavigateAndClear<TViewModel>() where TViewModel : ViewModelBase
    {
        // Notify all ViewModels on the stack that they are being navigated away from
        while (_navigationStack.Count > 0)
        {
            var old = _navigationStack.Pop();
            _ = SafeLifecycleAsync(old.OnNavigatedFromAsync());
        }

        var vm = _serviceProvider.GetRequiredService<TViewModel>();
        _navigationStack.Push(vm);

        try { CurrentViewChanged?.Invoke(vm); }
        catch (Exception ex) { _logger.LogError(ex, "CurrentViewChanged subscriber threw during NavigateAndClear"); }

        _ = SafeLifecycleAsync(vm.OnNavigatedToAsync());
    }

    public event Action<ViewModelBase>? CurrentViewChanged;

    /// <summary>
    /// Wraps lifecycle callbacks so exceptions are logged instead of becoming
    /// unobserved task exceptions (which can crash the app on some .NET configs).
    /// </summary>
    private async Task SafeLifecycleAsync(Task lifecycleTask)
    {
        try
        {
            await lifecycleTask;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Navigation lifecycle error");
        }
    }
}
