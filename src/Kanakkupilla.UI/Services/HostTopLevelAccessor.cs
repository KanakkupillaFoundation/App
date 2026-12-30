using Avalonia.Controls;
using Avalonia.Threading;

namespace Kanakkupilla.UI.Services;

/// <summary>
/// Tracks visual attachment rather than a mobile lifetime's compatibility MainView.
/// A weak root reference and an owner-specific lease avoid retaining an obsolete Activity.
/// All attachment, lookup and notification work is serialized by the UI thread.
/// </summary>
public sealed class HostTopLevelAccessor : IHostTopLevelAccessor
{
    private WeakReference<Control>? _root;
    private object? _owner;

    public TopLevel? Current
    {
        get
        {
            Dispatcher.UIThread.VerifyAccess();
            return _root?.TryGetTarget(out var root) == true
                ? TopLevel.GetTopLevel(root)
                : null;
        }
    }

    public event EventHandler? Changed;

    public IHostTopLevelLease Attach(Control root)
    {
        IHostTopLevelLease? lease = null;
        try { return Attach(root, acquired => lease = acquired); }
        catch (Exception failure)
        {
            if (lease is not null) RetireFailedAttachment(lease, failure);
            throw;
        }
    }

    public IHostTopLevelLease Attach(Control root, Action<IHostTopLevelLease> retainOwnership)
    {
        Dispatcher.UIThread.VerifyAccess();
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(retainOwnership);
        if (TopLevel.GetTopLevel(root) is null)
            throw new InvalidOperationException("The app root is not attached to a host.");

        var owner = new object();
        var lease = new AttachmentLease(this, owner);
        var previousOwner = _owner;
        try
        {
            retainOwnership(lease);
            if (!lease.CanPublish || !ReferenceEquals(_owner, previousOwner))
                throw new InvalidOperationException("The transferred host attachment is no longer publishable.");
        }
        catch (Exception failure)
        {
            RetireFailedAttachment(lease, failure);
            throw;
        }
        _root = new WeakReference<Control>(root);
        _owner = owner;
        // Observer failure occurs after transfer; the original caller still owns
        // the exact lease and can retire it without guessing at host identity.
        Changed?.Invoke(this, EventArgs.Empty);
        return lease;
    }

    private static void RetireFailedAttachment(IHostTopLevelLease lease, Exception failure)
    {
        try { lease.Dispose(); }
        catch (Exception cleanupFailure)
        {
            var combined = new AggregateException("Host attachment and retirement failed.", failure, cleanupFailure);
            combined.Data["FailedHostAttachmentLease"] = lease;
            throw combined;
        }
        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private bool IsCurrent(object owner)
    {
        Dispatcher.UIThread.VerifyAccess();
        return ReferenceEquals(_owner, owner) && Current is not null;
    }

    private void Detach(object owner)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (!ReferenceEquals(_owner, owner)) return;

        _root = null;
        _owner = null;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private sealed class AttachmentLease(HostTopLevelAccessor accessor, object owner) : IHostTopLevelLease
    {
        private HostTopLevelAccessor? _accessor = accessor;
        private bool _disposing;
        private Exception? _disposeFailure;

        public bool CanPublish => _accessor is not null && !_disposing && _disposeFailure is null;

        public bool IsCurrent => _accessor?.IsCurrent(owner) == true;

        public void Dispose()
        {
            if (_disposeFailure is { } failure)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            if (_disposing)
                throw new InvalidOperationException("The original host attachment release is still in progress.");
            if (_accessor is not { } current) return;
            Dispatcher.UIThread.VerifyAccess();
            _disposing = true;
            try
            {
                current.Detach(owner);
                _accessor = null; // Only settled successful release clears custody.
            }
            catch (Exception releaseFailure) { _disposeFailure = releaseFailure; throw; }
            finally { _disposing = false; }
        }
    }
}
