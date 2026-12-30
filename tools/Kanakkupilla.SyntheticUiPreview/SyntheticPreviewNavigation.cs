using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Kanakkupilla.SyntheticUiPreview;

/// <summary>Two-screen allowlist over the real navigation service; not a second navigation engine.</summary>
public sealed class SyntheticPreviewNavigation : INavigationService, INavigationRetirement
{
    private readonly NavigationService _original;
    private readonly TwoScreens _screens = new();
    private bool _retired;
    public event Action<string>? UnsupportedRoute;
    public IReadOnlyList<Exception> LifecycleFailures => _log.Snapshot();
    private readonly PreviewLog _log = new();

    public SyntheticPreviewNavigation(IAppWorkLifetime work)
        => _original = new NavigationService(_screens, _log, work: work);

    internal void SetScreens(TransactionListViewModel list, AddEditTransactionViewModel editor)
    { _screens.List = list; _screens.Editor = editor; }
    public ViewModelBase? CurrentView => _original.CurrentView;
    public bool CanGoBack => !_retired && _original.CanGoBack;
    public bool CanHandleBackRequest => !_retired && _original.CanHandleBackRequest;
    public event Action<ViewModelBase>? CurrentViewChanged
    { add => _original.CurrentViewChanged += value; remove => _original.CurrentViewChanged -= value; }
    public event Action<bool>? BackRequestAvailabilityChanged
    { add => _original.BackRequestAvailabilityChanged += value; remove => _original.BackRequestAvailabilityChanged -= value; }
    public void NavigateTo<T>() where T : ViewModelBase
    { if (Allow(typeof(T))) _original.NavigateTo<T>(); }
    public void NavigateTo<T>(Action<T> configure) where T : ViewModelBase
    {
        // Existing list Edit is a configured route; this preview supports new Expense only.
        if (!_retired) Refuse(typeof(T));
    }
    public void NavigateTo(ViewModelBase view)
    {
        if (_retired) return;
        if (ReferenceEquals(view, _screens.List) || ReferenceEquals(view, _screens.Editor)) _original.NavigateTo(view);
        else Refuse(view.GetType());
    }
    public void NavigateAndClear<T>() where T : ViewModelBase
    { if (Allow(typeof(T))) _original.NavigateAndClear<T>(); }
    public bool TryHandleBackRequest() => !_retired && _original.TryHandleBackRequest();
    public bool TryGoBack() => !_retired && _original.TryGoBack();
    public Task RetireAsync() { _retired = true; return _original.RetireAsync(); }
    private bool Allow(Type type)
    {
        if (_retired) return false;
        if (type == typeof(TransactionListViewModel) || type == typeof(AddEditTransactionViewModel)) return true;
        Refuse(type);
        return false;
    }
    private void Refuse(Type type)
        => UnsupportedRoute?.Invoke($"Outside this MEMORY-ONLY preview: {type.Name}. Only Transactions and manual Expense are supported.");

    private sealed class TwoScreens : IServiceProvider
    {
        public TransactionListViewModel? List { get; set; }
        public AddEditTransactionViewModel? Editor { get; set; }
        public object? GetService(Type type) => type == typeof(TransactionListViewModel) ? List
            : type == typeof(AddEditTransactionViewModel) ? Editor : null;
    }
    private sealed class PreviewLog : ILogger<NavigationService>
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<Exception> _failures = new();
        public IReadOnlyList<Exception> Snapshot() => _failures.ToArray();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        { if (exception is not null) _failures.Enqueue(exception); }
    }
}
