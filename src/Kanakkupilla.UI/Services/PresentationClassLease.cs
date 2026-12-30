using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Threading;
using Innvt.Framework.Avalonia.Presentation;
using Innvt.Framework.Core.Presentation;

namespace Kanakkupilla.UI.Services;

/// <summary>
/// Owns presentation classes and a current motion grant on the weak host root.
/// Shared Presenter owns observation, caching and publication; this lease owns UI class admission.
/// </summary>
public sealed class PresentationClassLease : IDisposable
{
    private static readonly ConditionalWeakTable<TopLevel, Ownership> Owners = new();
    private readonly IHostTopLevelAccessor _accessor;
    private readonly PresentationPreferencesPresenter? _presenter;
    private readonly Action<Exception>? _reportFailure;
    private Ownership? _current;
    private object? _binding;
    private int _closed;

    public PresentationClassLease(IHostTopLevelAccessor accessor,
        PresentationPreferencesPresenter? presenter = null, Action<Exception>? reportFailure = null)
    {
        Dispatcher.UIThread.VerifyAccess();
        _accessor = accessor ?? throw new ArgumentNullException(nameof(accessor));
        _presenter = presenter;
        _reportFailure = reportFailure;
        _accessor.Changed += OnRootChanged;
        if (_presenter is not null) _presenter.Changed += OnPreferencesChanged;
        BindCurrentRoot();
    }

    /// <summary>Called on the host's UI/native thread, after its privacy and lock guards.</summary>
    public void SetActive(bool active)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (Volatile.Read(ref _closed) != 0) return;
        try { _presenter?.SetActive(active); }
        catch (Exception failure) { Report(failure); }
        finally
        {
            // SetActive updates cached activity before a native Refresh can fail.
            ApplyCurrent();
        }
    }

    public void Dispose()
    {
        // Already admitted work may finish; every later UI mutation checks closed admission.
        if (Interlocked.Exchange(ref _closed, 1) != 0) return;
        _accessor.Changed -= OnRootChanged;
        if (_presenter is not null) _presenter.Changed -= OnPreferencesChanged;
        if (Dispatcher.UIThread.CheckAccess()) ReleaseCurrent();
        else Dispatcher.UIThread.Post(ReleaseCurrent);
    }

    private void OnRootChanged(object? sender, EventArgs args) => BindCurrentRoot();
    private void OnPreferencesChanged(object? sender, EventArgs args) => ApplyCurrent();

    private void BindCurrentRoot()
    {
        Dispatcher.UIThread.VerifyAccess();
        if (Volatile.Read(ref _closed) != 0) return;
        var binding = _binding = new object();
        ReleaseCurrent();
        if (Volatile.Read(ref _closed) != 0 || !ReferenceEquals(_binding, binding)) return;
        if (_accessor.Current is not { } target) return;

        // A same-root successor inherits the original baseline, not its predecessor's classes.
        Owners.TryGetValue(target, out var previous);
        var ownership = new Ownership(target,
            previous?.ReduceMotionBaseline ?? target.Classes.Contains("reduce-motion"),
            previous?.HighContrastBaseline ?? target.Classes.Contains("high-contrast"),
            previous?.SolidSurfaceBaseline ?? target.Classes.Contains("solid-surface"));
        Owners.Remove(target);
        Owners.Add(target, ownership);
        _current = ownership;
        if (target is Window window)
        {
            ownership.Activated = (_, _) => OnWindowActivity(ownership, true);
            ownership.Deactivated = (_, _) => OnWindowActivity(ownership, false);
            ownership.Closed = (_, _) => OnWindowClosed(ownership);
            window.Activated += ownership.Activated;
            window.Deactivated += ownership.Deactivated;
            window.Closed += ownership.Closed;
            SetActive(window.IsActive);
        }
        else ApplyCurrent();
    }

    private void OnWindowActivity(Ownership ownership, bool active)
    {
        if (CanApply(ownership, null, checkSnapshot: false)) SetActive(active);
    }

    private void OnWindowClosed(Ownership ownership)
    {
        if (ReferenceEquals(_current, ownership)) ReleaseCurrent();
    }

    private void ApplyCurrent()
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_current is not { } ownership || Volatile.Read(ref _closed) != 0) return;
        var snapshot = _presenter?.Snapshot;
        var flags = snapshot?.Presentation ?? new PresentationPreferenceFlags(true, false);
        // The host facade initializes synchronously. Missing projection is loading/unknown;
        // this is readiness of host preferences, never a Home or Agenda data-loading flag.
        var policy = PresentationEffectPolicy.Resolve(new PresentationEffectInputs(
            IsLoading: snapshot?.IsObservationCurrent != true,
            RequestReducedMotion: false,
            RequestSolidSurface: false,
            SystemReducedMotion: flags.SystemReduceMotion,
            SystemReducedTransparency: snapshot?.Preferences.ReducedTransparency == true,
            HighContrast: flags.HighContrast,
            IsActive: snapshot?.IsActive == true));

        // Deny first. Each publication can reenter and retire this owner or snapshot.
        var cleared = ApplyClass(ownership, snapshot, "innvt-motion-enabled", false);
        var reduced = ApplyClass(ownership, snapshot, "reduce-motion", policy.ReduceMotion);
        var contrast = ApplyClass(ownership, snapshot, "high-contrast", flags.HighContrast);
        var solid = ApplyClass(ownership, snapshot, "solid-surface", policy.SolidSurface);
        // Grant last, only after all current publications succeed. A throwing collection
        // observer may fail after adding the class; revoke only this still-current grant.
        if (cleared && reduced && contrast && solid && !policy.ReduceMotion &&
            !ApplyClass(ownership, snapshot, "innvt-motion-enabled", true))
            ApplyClass(ownership, snapshot, "innvt-motion-enabled", false);
    }

    private bool ApplyClass(Ownership ownership,
        SystemPresentationPreferencesState<PresentationPreferenceFlags>? snapshot, string name, bool enabled)
    {
        if (!CanApply(ownership, snapshot, checkSnapshot: true)) return false;
        if (!ownership.Target.TryGetTarget(out var target)) return false;
        try
        {
            SetClass(target, name, enabled);
            return CanApply(ownership, snapshot, checkSnapshot: true);
        }
        catch (Exception failure) { Report(failure); return false; }
    }

    private bool CanApply(Ownership ownership,
        SystemPresentationPreferencesState<PresentationPreferenceFlags>? snapshot, bool checkSnapshot)
        => Volatile.Read(ref _closed) == 0 && ReferenceEquals(_current, ownership) &&
           Owns(ownership, out var target) && ReferenceEquals(_accessor.Current, target) &&
           (!checkSnapshot || ReferenceEquals(_presenter?.Snapshot, snapshot));

    private void ReleaseCurrent()
    {
        Dispatcher.UIThread.VerifyAccess();
        var ownership = _current;
        _current = null;
        if (ownership is null || !ownership.Target.TryGetTarget(out var target)) return;
        if (target is Window window)
        {
            window.Activated -= ownership.Activated;
            window.Deactivated -= ownership.Deactivated;
            window.Closed -= ownership.Closed;
        }
        // Permission is not a cosmetic baseline: never resurrect a retired owner's grant.
        RestoreClass(ownership, "innvt-motion-enabled", false);
        RestoreClass(ownership, "reduce-motion", ownership.ReduceMotionBaseline);
        RestoreClass(ownership, "high-contrast", ownership.HighContrastBaseline);
        RestoreClass(ownership, "solid-surface", ownership.SolidSurfaceBaseline);
        if (Owns(ownership, out _)) Owners.Remove(target);
    }

    private void RestoreClass(Ownership ownership, string name, bool baseline)
    {
        if (!Owns(ownership, out var target)) return;
        try { SetClass(target, name, baseline); }
        catch (Exception failure) { Report(failure); }
    }

    private static bool Owns(Ownership ownership,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out TopLevel? target)
        => ownership.Target.TryGetTarget(out target) &&
           Owners.TryGetValue(target, out var current) && ReferenceEquals(current, ownership);

    private static void SetClass(TopLevel target, string name, bool enabled)
    {
        if (enabled && !target.Classes.Contains(name)) target.Classes.Add(name);
        else if (!enabled && target.Classes.Contains(name)) target.Classes.Remove(name);
    }

    private void Report(Exception failure)
    {
        try
        {
            if (_reportFailure is not null) _reportFailure(failure);
            else System.Diagnostics.Trace.TraceError("Optional presentation preferences: {0}", failure);
        }
        catch (Exception reportingFailure)
        {
            System.Diagnostics.Trace.TraceError("Presentation failure: {0}; diagnostic failure: {1}",
                failure, reportingFailure);
        }
    }

    private sealed class Ownership(TopLevel target, bool reduceMotionBaseline, bool highContrastBaseline, bool solidSurfaceBaseline)
    {
        public WeakReference<TopLevel> Target { get; } = new(target);
        public bool ReduceMotionBaseline { get; } = reduceMotionBaseline;
        public bool HighContrastBaseline { get; } = highContrastBaseline;
        public bool SolidSurfaceBaseline { get; } = solidSurfaceBaseline;
        public EventHandler? Activated { get; set; }
        public EventHandler? Deactivated { get; set; }
        public EventHandler? Closed { get; set; }
    }
}
