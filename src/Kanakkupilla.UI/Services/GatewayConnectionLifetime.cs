using Kanakkupilla.Application.Interfaces;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Services;

public interface IGatewayConnectionLifetime
{
    bool IsForeground { get; }
    event Action? SensitiveDraftsInvalidated;
    event Action? AvailabilityChanged;
    void Initialize();
    void OnBackgrounded();
    void OnForegrounded();
}

/// <summary>Invalidates optional connection work without loading settings or scheduling traffic.</summary>
public sealed class GatewayConnectionLifetime(
    IOptionalGatewayConnectionService connection,
    INavigationService navigation) : IGatewayConnectionLifetime, IDisposable
{
    private bool _initialized;
    private bool _disposed;
    public bool IsForeground { get; private set; } = true;
    public event Action? SensitiveDraftsInvalidated;
    public event Action? AvailabilityChanged;

    public void Initialize()
    {
        if (_initialized || _disposed) return;
        _initialized = true;
        navigation.CurrentViewChanged += OnNavigationChanged;
        if (_disposed) navigation.CurrentViewChanged -= OnNavigationChanged;
    }

    public void OnBackgrounded()
    {
        if (_disposed) return;
        IsForeground = false;
        Invalidate();
        Notify(AvailabilityChanged);
    }

    // Foreground/unlock never loads protected settings or starts a connection check.
    public void OnForegrounded()
    {
        if (_disposed) return;
        IsForeground = true;
        Notify(AvailabilityChanged);
    }

    private void OnNavigationChanged(ViewModelBase view)
    {
        if (!_disposed) Invalidate();
    }

    private void Invalidate()
    {
        try { connection.CancelPendingCheck(); }
        catch (Exception) { /* Optional work must not prevent the lock/background barrier. */ }
        Notify(SensitiveDraftsInvalidated);
    }

    private static void Notify(Action? notification)
    {
        if (notification is null) return;
        foreach (var observer in notification.GetInvocationList().Cast<Action>())
        {
            try { observer(); }
            catch (Exception) { /* One optional view cannot suppress other draft cleanup. */ }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        IsForeground = false;
        try { if (_initialized) navigation.CurrentViewChanged -= OnNavigationChanged; }
        finally
        {
            Invalidate();
            SensitiveDraftsInvalidated = null;
            AvailabilityChanged = null;
        }
    }
}
