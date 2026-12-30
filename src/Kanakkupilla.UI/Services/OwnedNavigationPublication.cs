using Avalonia.Threading;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Views;

namespace Kanakkupilla.UI.Services;

internal interface IOwnedNavigationView
{
    void BeginOwnedNavigation(object source, object epoch);
    void PublishOwnedNavigation(object epoch, Action publishSource);
    void CompleteOwnedNavigation(object epoch);
    void CloseOwnedNavigation();
    void RetainOwnedNavigationFailure(Exception failure);
    bool HasOwnedNavigationDebt { get; }
}

/// <summary>Correspondence between the actual app model and its registered root or Dashboard views.</summary>
/// <remarks>No host/layout/command admission policy lives here; the shared scope owns that policy.</remarks>
internal sealed class OwnedNavigationPublication
{
    private readonly object _source;
    private readonly List<IOwnedNavigationView> _views = [];
    private object? _epoch;
    private bool _complete;
    private bool _retired;
    private Exception? _firstFailure;
    private readonly List<Exception> _laterFailures = [];

    internal OwnedNavigationPublication(MainViewModel source) => _source = source;
    internal OwnedNavigationPublication(DashboardViewModel source) => _source = source;

    internal bool IsPending(object epoch) => !_retired && ReferenceEquals(_epoch, epoch);
    internal bool IsCurrent(object epoch) => _complete && IsPending(epoch);

    internal void Add(IOwnedNavigationView view)
    {
        if (_retired) throw new InvalidOperationException("The original navigation model is retired.");
        if (!_views.Contains(view)) _views.Add(view); // Retain before any source setter or observer.
    }

    internal object Begin()
    {
        // All old registered views refuse before allocation, callback or an individual scope cleanup.
        _complete = false;
        _epoch = null;
        if (_views.Count != 0) Dispatcher.UIThread.VerifyAccess();
        var epoch = new object();
        if (_retired) return epoch;
        _epoch = epoch;
        foreach (var view in _views.ToArray())
        {
            if (!IsPending(epoch)) break;
            try { view.BeginOwnedNavigation(_source, epoch); }
            catch (Exception failure) { view.RetainOwnedNavigationFailure(failure); }
        }
        return epoch;
    }

    internal void Publish(object epoch, Action publishSource)
    {
        var views = _views.ToArray();
        PublishAt(0);
        void PublishAt(int index)
        {
            if (!IsPending(epoch)) return;
            if (index == views.Length) { publishSource(); return; }
            views[index].PublishOwnedNavigation(epoch, () => PublishAt(index + 1));
        }
    }

    internal void Complete(object epoch)
    {
        if (!IsPending(epoch)) return;
        _complete = true;
        foreach (var view in _views.ToArray())
        {
            if (!IsCurrent(epoch)) break;
            try { view.CompleteOwnedNavigation(epoch); }
            catch (Exception failure) { view.RetainOwnedNavigationFailure(failure); }
        }
    }

    internal void Refresh()
    {
        var epoch = Begin();
        Publish(epoch, static () => { });
        Complete(epoch);
    }

    internal void Invalidate()
    {
        _complete = false;
        _epoch = null;
        try
        {
            if (_views.Count != 0) Dispatcher.UIThread.VerifyAccess();
            foreach (var view in _views.ToArray())
            {
                try { view.CloseOwnedNavigation(); }
                catch (Exception failure) { view.RetainOwnedNavigationFailure(failure); }
            }
        }
        catch (Exception failure) { RetainFailure(failure); }
    }

    internal void Remove(IOwnedNavigationView view)
    {
        _complete = false;
        _epoch = null;
        Dispatcher.UIThread.VerifyAccess();
        try { view.CloseOwnedNavigation(); }
        catch (Exception failure) { view.RetainOwnedNavigationFailure(failure); }
        // Failed original setters/removers stay retained; detachment is not physical cleanup success.
        if (!view.HasOwnedNavigationDebt) _views.Remove(view);
        if (!_retired) Refresh();
    }

    internal bool TryCaptureDashboardBack(MainView root, MainViewModel model,
        NavigationService.BackRequestSnapshot domain, out DashboardBackSnapshot capture)
    {
        capture = default;
        var matched = false;
        // Only this actual model's registered views, never global visual traversal or first-match authority.
        foreach (var candidate in _views)
        {
            if (candidate is not DashboardView view || !view.TryCaptureDashboardBack(root, model, domain, out var actual))
                continue;
            if (matched) { capture = default; return false; }
            matched = true;
            capture = actual;
        }
        return matched;
    }

    internal bool TryCaptureDashboardCommandBack(MainViewModel model, DashboardViewModel page,
        NavigationService navigation, NavigationService.BackRequestSnapshot domain, out DashboardBackSnapshot capture)
    {
        capture = default;
        if (!ReferenceEquals(_source, model)) return false;
        MainView? original = null;
        // Count retained registrations, including held old roots; never select by global host or first success.
        foreach (var entry in _views)
        {
            if (entry is not MainView root) continue;
            if (original is not null) return false;
            original = root;
        }
        if (original is null) return false;
        capture = original.CaptureDashboardBack(model, page, navigation, domain, commandInput: true);
        return capture.Root is not null;
    }

    internal bool TryCaptureDashboardRootBack(MainViewModel model, DashboardViewModel page,
        NavigationService navigation, NavigationService.BackRequestSnapshot domain,
        Func<bool> isCurrentOrigin, out DashboardBackSnapshot capture)
    {
        capture = default;
        if (_retired || !_complete || !ReferenceEquals(_source, model)) return false;
        MainView? original = null;
        foreach (var entry in _views)
        {
            if (entry is not MainView root) continue;
            if (original is not null) return false; // Count held registrations too, before eligibility.
            original = root;
        }
        if (original is null) return false;
        capture = original.CaptureDashboardRootBack(model, page, navigation, domain, isCurrentOrigin);
        return capture.Root is not null;
    }

    internal bool TryCaptureDashboardActivation(DashboardViewModel source, out DashboardActivationSnapshot capture)
    {
        capture = default;
        if (_retired || !_complete || !ReferenceEquals(_source, source)) return false;
        DashboardView? original = null;
        // Count all retained registrations, including failed old cleanup; never choose the first eligible view.
        foreach (var entry in _views)
        {
            if (entry is not DashboardView view) continue;
            if (original is not null) return false;
            original = view;
        }
        return original is not null && original.TryCaptureDashboardActivation(source, out capture);
    }

    internal void RetainFailure(Exception failure)
    {
        if (_firstFailure is null) { _firstFailure = failure; return; }
        if (!ReferenceEquals(_firstFailure, failure) && !_laterFailures.Any(error => ReferenceEquals(error, failure)))
            _laterFailures.Add(failure);
    }

    internal void ThrowRetainedFailures()
    {
        if (_firstFailure is not { } first) return;
        if (_laterFailures.Count == 0)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
        throw new AggregateException("Owned navigation publication failed.", new[] { first }.Concat(_laterFailures));
    }

    internal void Retire()
    {
        _retired = true;
        Invalidate();
    }
}
