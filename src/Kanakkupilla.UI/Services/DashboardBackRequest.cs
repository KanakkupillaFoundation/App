using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Avalonia.Presentation;
using Kanakkupilla.UI.ViewModels;
using Kanakkupilla.UI.Views;

namespace Kanakkupilla.UI.Services;

/// <summary>One original Dashboard Back event; no policy, subscription or Task owner.</summary>
internal readonly struct DashboardBackSnapshot(
    MainView root, MainViewModel model, DashboardViewModel source, DashboardView view,
    PresentationCommandScope scope, object change, object rootEpoch, object viewEpoch,
    AdaptiveShell? shell, object layoutGeneration, IHostTopLevelLease lease,
    NavigationService.BackRequestSnapshot domain, DashboardBackCommandInput? commandInput = null,
    DashboardBackRootInput? rootInput = null)
{
    internal MainView Root { get; } = root;
    internal MainViewModel Model { get; } = model;
    internal DashboardViewModel Source { get; } = source;
    internal DashboardView View { get; } = view;
    internal PresentationCommandScope Scope { get; } = scope;
    internal object Change { get; } = change;
    internal object RootEpoch { get; } = rootEpoch;
    internal object ViewEpoch { get; } = viewEpoch;
    internal AdaptiveShell? Shell { get; } = shell;
    internal object LayoutGeneration { get; } = layoutGeneration;
    internal IHostTopLevelLease Lease { get; } = lease;
    internal NavigationService.BackRequestSnapshot Domain { get; } = domain;
    internal DashboardBackCommandInput? CommandInput { get; } = commandInput;
    internal DashboardBackRootInput? RootInput { get; } = rootInput;

    internal DashboardBackSnapshot WithCommandInput(DashboardBackCommandInput input)
        => new(Root, Model, Source, View, Scope, Change, RootEpoch, ViewEpoch, Shell, LayoutGeneration,
            Lease, Domain, input, RootInput);

    internal DashboardBackSnapshot WithRootInput(DashboardBackRootInput input)
        => new(Root, Model, Source, View, Scope, Change, RootEpoch, ViewEpoch, Shell, LayoutGeneration,
            Lease, Domain, CommandInput, input);

    internal bool IsCurrent => Root is not null && Domain.IsCurrent
        && Root.IsOriginalDashboardBack(this, entered: false) && View.IsOriginalDashboardBack(this, entered: false);

    // Own Begin invalidates UI tokens. Original domain targets/local custody must still be unchanged.
    // No fresh global active-host or availability query occurs after shared terminal admission.
    internal bool IsEnteredTarget => Root is not null && Domain.IsOriginalTarget
        && Root.IsOriginalDashboardBack(this, entered: true) && View.IsOriginalDashboardBack(this, entered: true);

    internal void RetainFailure(Exception failure)
    {
        if (Root is null) return;
        Root.RetainDashboardBackFailure(Model, failure);
        View.RetainDashboardBackFailure(Source, failure);
    }
}

/// <summary>The original outer Back button and rationale owners for one command entry.</summary>
/// <remarks>These product input checks run only inside the common request preflight.</remarks>
internal sealed class DashboardBackCommandInput(MainView root, MainViewModel model, Button button,
    IRelayCommand command, INativeAccessRationaleState boundRationale, INativeAccessRationaleState hostRationale)
{
    internal bool IsAllowed()
    {
        if (!root.OwnsDashboardBackCommandInput(model, button, command, boundRationale, hostRationale)) return false;
        var visible = button.IsEffectivelyVisible;
        var enabled = button.IsEffectivelyEnabled;
        var rationaleVisible = boundRationale.IsVisible || hostRationale.IsVisible;
        return visible && enabled && !rationaleVisible
            && root.OwnsDashboardBackCommandInput(model, button, command, boundRationale, hostRationale);
    }
}

/// <summary>The actual root callback input; it supplies no layout or host admission algorithm.</summary>
internal sealed class DashboardBackRootInput(MainView root, INativeAccessRationaleState rationale,
    Func<bool> isCurrentOrigin)
{
    internal bool IsAllowed()
    {
        if (!root.OwnsDashboardRootBackInput(rationale)) return false;
        var current = isCurrentOrigin();
        if (!current || !root.OwnsDashboardRootBackInput(rationale)) return false;
        var visible = rationale.IsVisible;
        return !visible && root.OwnsDashboardRootBackInput(rationale);
    }
}

/// <summary>Stable original delegates and one received decision for the captured Dashboard Back event.</summary>
/// <remarks>The shared scope owns layout/currentness admission; original domain code owns entry and effects.</remarks>
internal sealed class DashboardBackRequest
{
    private readonly DashboardBackSnapshot _original;
    private readonly Func<bool> _handler;
    private readonly Func<bool> _handlerQuery;
    private readonly Func<bool> _stack;
    private readonly Func<bool> _stackQuery;
    private readonly Func<object, Func<bool>?> _readHandler;
    private readonly Func<object, Func<bool>?> _readHandlerQuery;
    private readonly Func<object, Func<bool>?> _readStack;
    private readonly Func<object, Func<bool>?> _readStackQuery;
    private HandlerDecision? _handlerDecision;
    private enum HandlerDecision { HostRefused, Unavailable, Available }

    internal DashboardBackRequest(in DashboardBackSnapshot original)
    {
        _original = original;
        // Construct each identity once, from the original snapshot, before any shared getter/query callout.
        _handler = InvokeHandler;
        _handlerQuery = QueryHandler;
        _stack = InvokeStack;
        _stackQuery = QueryStack;
        _readHandler = source => Matches(source) ? _handler : null;
        _readHandlerQuery = source => Matches(source) ? _handlerQuery : null;
        _readStack = source => Matches(source) ? _stack : null;
        _readStackQuery = source => Matches(source) ? _stackQuery : null;
    }

    internal bool TryInvoke(out bool originalResult)
    {
        originalResult = false;
        var receivedFalse = false;
        if (_original.Domain.Handler is not null)
        {
            var admitted = InvokeWithPreflightGuard(_readHandler, _readHandlerQuery, out originalResult);
            if (admitted)
            {
                if (originalResult) return true; // Its own legitimate navigation must not rewrite true.
                receivedFalse = true;
            }
            else if (_handlerDecision != HandlerDecision.Unavailable || !_original.IsCurrent) return false;
        }
        if (!_original.IsCurrent) return receivedFalse;
        // SAME change AND original layout/source/domain axes: never rebase a false handler onto B.
        if (InvokeWithPreflightGuard(_readStack, _readStackQuery, out var stackResult))
        {
            originalResult = stackResult;
            return true;
        }
        originalResult = false;
        return receivedFalse; // A refused query alone is not a raw handler result.
    }

    private bool InvokeWithPreflightGuard(Func<object, Func<bool>?> readHandler,
        Func<object, Func<bool>?> readQuery, out bool originalResult)
    {
        var failed = false;
        _original.Root.EnterBackPreflight();
        _original.View.EnterBackPreflight();
        try
        {
            Control region = _original.Shell is not null ? _original.Shell : _original.View;
            return _original.Scope.TryInvokeBoolean(_original.Change, region,
                PresentationCommandRole.Primary, readHandler, readQuery, out originalResult);
        }
        catch { failed = true; throw; }
        finally
        {
            _original.View.ExitBackPreflight(failed);
            _original.Root.ExitBackPreflight(failed);
        }
    }

    private bool Matches(object source) => ReferenceEquals(source, _original.Source) && _original.IsCurrent;

    private bool QueryHandler()
    {
        if (!OriginalInputAllowed())
        {
            _handlerDecision = HandlerDecision.HostRefused;
            return false;
        }
        var available = _original.Domain.Handler!.CanHandleBackRequest;
        // The borrowed availability getter may transfer the active host. Still inside shared preflight.
        if (!OriginalInputAllowed())
        {
            _handlerDecision = HandlerDecision.HostRefused;
            return false;
        }
        // Received once from the genuine query and bound to this immutable original event snapshot.
        _handlerDecision = available ? HandlerDecision.Available : HandlerDecision.Unavailable;
        return available;
    }

    private bool QueryStack() => OriginalInputAllowed() && _original.Domain.Owner.CanGoBack;

    private bool OriginalInputAllowed()
    {
        if (!_original.Lease.IsCurrent || !_original.IsCurrent) return false;
        if (_original.RootInput is { } rootInput
            && (!rootInput.IsAllowed() || !_original.Lease.IsCurrent || !_original.IsCurrent)) return false;
        if (_original.CommandInput is not { } input) return true; // Preserve the original keyboard checks.
        return input.IsAllowed() && _original.Lease.IsCurrent && _original.IsCurrent;
    }

    private bool InvokeHandler() => _original.Domain.Owner.InvokeOriginalBackHandler(_original.Domain);
    private bool InvokeStack() => _original.Domain.Owner.InvokeOriginalBackStack(_original);
}
