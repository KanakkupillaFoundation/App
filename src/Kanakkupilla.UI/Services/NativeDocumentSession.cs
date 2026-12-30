using Avalonia.Threading;
using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Services;

public interface INativeDocumentSession
{
    INativeDocumentRequest Begin(CancellationToken ct = default);
    bool TrySuspendForAuthentication();
    bool TryResumeAfterUnlock();
    void Cancel();
}

public interface INativeDocumentRequest : IDisposable
{
    Task WaitForAccessAsync();
}

/// <summary>
/// Owns one Android document request across the system activity. Protected content is replaced
/// by authentication, and the native handle cannot reach its caller until the same owner unlocks.
/// </summary>
public sealed class NativeDocumentSession : INativeDocumentSession, IDisposable
{
    private readonly INavigationService _navigation;
    private readonly IAppLockState _lockState;
    private readonly ILocalDataOperationCoordinator? _localDataOperations;
    private readonly bool _enabled;
    private Request? _active;
    private bool _changingView;
    private bool _disposed;

    public NativeDocumentSession(
        INavigationService navigation,
        IAppLockState lockState,
        ILocalDataOperationCoordinator? localDataOperations = null,
        bool? enabled = null)
    {
        _navigation = navigation;
        _lockState = lockState;
        _localDataOperations = localDataOperations;
        _enabled = enabled ?? OperatingSystem.IsAndroid();
        _navigation.CurrentViewChanged += OnViewChanged;
    }

    public INativeDocumentRequest Begin(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (_disposed) throw new ObjectDisposedException(nameof(NativeDocumentSession));
        if (!_enabled) return new UnprotectedRequest(ct);
        if (_active is not null)
            throw new InvalidOperationException("Another document picker is already active.");
        if (!_lockState.IsUnlocked || _navigation.CurrentView is null or LockViewModel or OnboardingViewModel)
            throw new InvalidOperationException("Unlock the app before choosing a document.");

        var request = new Request(this, _navigation.CurrentView, _localDataOperations?.Generation ?? 0, ct);
        _active = request;
        request.RegisterCancellation(ct);
        return request;
    }

    public bool TrySuspendForAuthentication()
    {
        var request = _active;
        if (_disposed || request is null || request.WasBackgrounded || !HasCurrentOwner(request))
            return false;

        request.WasBackgrounded = true;
        if (!_lockState.IsLockRequired) return true;
        _lockState.Lock();
        if (_navigation is not IAuthenticationNavigation authentication)
            return false;

        _changingView = true;
        try
        {
            request.Suspension = authentication.SuspendForAuthentication();
            return true;
        }
        catch
        {
            Cancel();
            return false;
        }
        finally { _changingView = false; }
    }

    public bool TryResumeAfterUnlock()
    {
        var request = _active;
        if (_disposed || request is null || request.IsCanceled || request.Suspension is null) return false;
        if (!_lockState.IsUnlocked || !HasCurrentGeneration(request))
        {
            Cancel();
            return false;
        }

        _changingView = true;
        try
        {
            if (!request.Suspension.TryResume())
            {
                Cancel();
                return false;
            }
            request.Access.TrySetResult();
            return true;
        }
        finally { _changingView = false; }
    }

    public void Cancel()
    {
        var request = _active;
        if (request is null || request.IsCanceled) return;
        request.IsCanceled = true;
        request.Access.TrySetCanceled();
        request.Suspension?.Dispose();
    }

    private bool HasCurrentGeneration(Request request)
        => _localDataOperations is null || request.Generation == _localDataOperations.Generation;

    private bool HasCurrentOwner(Request request)
        => !_disposed && !request.IsCanceled && HasCurrentGeneration(request)
            && ReferenceEquals(_navigation.CurrentView, request.Owner);

    private void OnViewChanged(ViewModelBase view)
    {
        if (_disposed) return;
        if (!_changingView && _active is { } request
            && !ReferenceEquals(view, request.Owner)
            && !ReferenceEquals(view, request.Suspension?.AuthenticationView))
            Cancel();
    }

    private async Task WaitForAccessAsync(Request request)
    {
        if (ReferenceEquals(_active, request) && request.Suspension is null)
        {
            if (HasCurrentOwner(request) && _lockState.IsUnlocked)
                request.Access.TrySetResult();
            else
                Cancel();
        }
        await request.Access.Task;
        if (!ReferenceEquals(_active, request) || !HasCurrentOwner(request) || !_lockState.IsUnlocked)
            throw new OperationCanceledException("The document request no longer owns this unlocked visit.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _navigation.CurrentViewChanged -= OnViewChanged; }
        finally { Cancel(); }
    }

    private void End(Request request)
    {
        if (ReferenceEquals(_active, request))
        {
            Cancel();
            _active = null;
        }
        request.Cancellation.Dispose();
    }

    private void CancelRequest(Request request)
    {
        if (_disposed) return; // Terminal UI retirement already settled the access barrier.
        if (Avalonia.Application.Current is not null && !Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => CancelRequest(request));
            return;
        }
        if (ReferenceEquals(_active, request)) Cancel();
    }

    private sealed class Request(
        NativeDocumentSession session, ViewModelBase owner, long generation, CancellationToken ct)
        : INativeDocumentRequest
    {
        public ViewModelBase Owner { get; } = owner;
        public long Generation { get; } = generation;
        public bool WasBackgrounded { get; set; }
        public bool IsCanceled { get; set; }
        public IAuthenticationNavigationSuspension? Suspension { get; set; }
        public TaskCompletionSource Access { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationTokenRegistration Cancellation { get; private set; }
        public void RegisterCancellation(CancellationToken token)
            => Cancellation = token.Register(() => session.CancelRequest(this));
        public Task WaitForAccessAsync()
        {
            ct.ThrowIfCancellationRequested();
            return session.WaitForAccessAsync(this);
        }
        public void Dispose() => session.End(this);
    }

    private sealed class UnprotectedRequest(CancellationToken ct) : INativeDocumentRequest
    {
        public Task WaitForAccessAsync()
        {
            ct.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }
        public void Dispose() { }
    }
}
