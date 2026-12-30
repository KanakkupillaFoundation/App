using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Innvt.Framework.Avalonia.Controls;
using Innvt.Framework.Avalonia.Presentation;
using Innvt.Framework.Modules.Chat;
using Kanakkupilla.UI.Services;
using Kanakkupilla.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Kanakkupilla.UI.Views;

/// <summary>One K current-view lease over the canonical Chat and visibility renderer.</summary>
public partial class LocalAssistantView : UserControl
{
    private HostOwner? _owner;
    private readonly List<HostOwner> _heldOwners = [];
    private bool _attached;
    private bool _closing;
    private bool _rebindPending;
    private bool _cleanupHeld;

    public LocalAssistantView()
    {
        InitializeComponent();
        HelperHost.ViewTemplate = ResolveTemplate("HelperChatTemplate");
        HelperHost.PropertyChanged += (_, change) =>
        {
            if (change.Property == ExplicitTemplatePresenter.IsPresentationVisibleProperty)
                RefreshOwner(_owner);
            else if (change.Property == ExplicitTemplatePresenter.IsCleanupHeldProperty && HelperHost.IsCleanupHeld)
            {
                _cleanupHeld = true;
                CloseOwner();
            }
        };
        DataContextChanged += (_, _) => { if (_attached) Rebind(); };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        Rebind();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;
        var cleanup = new PresentationCleanup();
        cleanup.Attempt(CloseOwner);
        cleanup.Attempt(() => base.OnDetachedFromVisualTree(e));
        cleanup.ThrowIfFailed();
    }

    private IDataTemplate ResolveTemplate(string key) => (IDataTemplate)Resources[key]!;

    private void Rebind()
    {
        if (_closing) { _rebindPending = true; return; }
        CloseOwner(rebindPending: false);
        _rebindPending = false;
        if (!_attached || DataContext is not LocalAssistantViewModel actor || _cleanupHeld) return;
        var owner = new HostOwner(actor);
        // The object is this acquisition's token; no returning callback may act on a replacement owner.
        if (!_attached || !ReferenceEquals(DataContext, actor) || _owner is not null || _cleanupHeld) return;
        _owner = owner;
        try
        {
            var templates = new ChatPresentationTemplates(Message: ResolveTemplate("HelperMessageTemplate"),
                Status: ResolveTemplate("HelperStatusTemplate"), Composer: ResolveTemplate("HelperComposerTemplate"));
            var text = Text(owner);
            var confirm = Localize(owner, "Helper.Confirm", "Confirm");
            var disclosure = Localize(owner, "Helper.Disclosure", "Rule-based commands and summaries stay on this device.");
            if (!Owns(owner)) { CloseOwner(owner); return; }
            var presentation = new LocalAssistantChatPresentation(actor, templates, text, confirm, disclosure,
                () => Owns(owner) && CurrentView(owner) && actor.CanAct() && Owns(owner) && CurrentView(owner));
            owner.Presentation = presentation;
            if (!Owns(owner)) { CloseOwner(owner); return; }
            owner.Subscriptions.Begin();
            EventHandler hostChanged = (_, _) => HostChanged(owner);
            Action availabilityChanged = () => RefreshOwner(owner);
            Action sensitiveInvalidated = () => { if (Owns(owner) && owner.Ready) RevokeBinding(owner); };
            PropertyChangedEventHandler dashboardChanged = (_, change) =>
            { if (change.PropertyName == nameof(DashboardViewModel.ActiveTab)) RefreshOwner(owner); };
            PropertyChangedEventHandler actorChanged = (_, _) => RefreshOwner(owner);
            PropertyChangedEventHandler rationaleChanged = (_, change) =>
            { if (change.PropertyName == nameof(INativeAccessRationaleState.IsVisible)) RefreshOwner(owner); };
            PropertyChangedEventHandler privacyChanged = (_, change) => PrivacyChanged(owner, change);
            Action<AppLanguage> languageChanged = _ => LanguageChanged(owner);
            if (!Add(owner, () => owner.Roots.Changed += hostChanged, () => owner.Roots.Changed -= hostChanged)) return;
            if (!Add(owner, () => owner.Foreground.AvailabilityChanged += availabilityChanged,
                    () => owner.Foreground.AvailabilityChanged -= availabilityChanged)) return;
            if (!Add(owner, () => owner.Foreground.SensitiveDraftsInvalidated += sensitiveInvalidated,
                    () => owner.Foreground.SensitiveDraftsInvalidated -= sensitiveInvalidated)) return;
            if (!Add(owner, () => actor.Dashboard.PropertyChanged += dashboardChanged,
                    () => actor.Dashboard.PropertyChanged -= dashboardChanged)) return;
            if (!Add(owner, () => actor.PropertyChanged += actorChanged, () => actor.PropertyChanged -= actorChanged)) return;
            if (owner.Rationale is INotifyPropertyChanged rationale &&
                !Add(owner, () => rationale.PropertyChanged += rationaleChanged,
                    () => rationale.PropertyChanged -= rationaleChanged)) return;
            if (owner.Privacy is { } privacy && !Add(owner, () => privacy.PropertyChanged += privacyChanged,
                    () => privacy.PropertyChanged -= privacyChanged)) return;
            if (!Add(owner, () => owner.Localization.LanguageChanged += languageChanged,
                    () => owner.Localization.LanguageChanged -= languageChanged)) return;
            if (!Owns(owner)) { CloseOwner(owner); return; }
            owner.Ready = true;
            HelperHost.Data = presentation;
            if (!Owns(owner)) { CloseOwner(owner); return; }
            HelperHost.IsPresentationAdmitted = true; // This opens a renderer, never a domain action.
            if (!Owns(owner)) { CloseOwner(owner); return; }
            RefreshOwner(owner);
        }
        catch (Exception original)
        {
            var cleanup = new PresentationCleanup(original);
            cleanup.Attempt(() => CloseOwner(owner));
            cleanup.ThrowIfFailed();
            throw;
        }
    }

    private bool Add(HostOwner owner, Action add, Action remove)
    {
        if (Owns(owner) && owner.Subscriptions.TryAdd(add, remove) && Owns(owner)) return true;
        CloseOwner(owner); return false;
    }

    private bool Owns(HostOwner owner) => ReferenceEquals(_owner, owner) && _attached
        && !_closing && !owner.Closing && !_cleanupHeld && !owner.Subscriptions.IsCleanupHeld
        && ReferenceEquals(DataContext, owner.Actor) && !HelperHost.IsCleanupHeld;

    private bool CurrentView(HostOwner owner) => Owns(owner) && owner.Ready
        && HelperHost.IsPresentationVisible && TopLevel.GetTopLevel(this) is TopLevel root
        && ReferenceEquals(owner.Roots.Current, root);

    private void RefreshOwner(HostOwner? owner)
    {
        if (owner is null || !Owns(owner) || !owner.Ready || owner.Refreshing || owner.Revoking) return;
        owner.Refreshing = true;
        try
        {
            if (!CurrentView(owner)) { RevokeBinding(owner); return; }
            if (owner.Binding is null)
            {
                var binding = owner.Actor.TryBindHost(this); // Clearing old private state can notify/detach/rebind.
                if (binding is null) { RevokeBinding(owner); return; }
                if (!CurrentView(owner))
                {
                    var cleanup = new PresentationCleanup();
                    cleanup.Attempt(binding.Dispose);
                    if (cleanup.FailureCount != 0)
                    {
                        owner.HeldBindings.Add(binding);
                        Hold(owner, cleanup);
                    }
                    cleanup.ThrowIfFailed();
                    return;
                }
                owner.Binding = binding; // Only the captured acquisition can receive its returned lease.
            }
            if (!owner.Actor.CanAct() || !CurrentView(owner)) { RevokeBinding(owner); return; }
            var presentation = owner.Presentation!;
            var scope = owner.Scope ??= new object();
            presentation.PublishScope(scope);
            if (!CurrentView(owner)) RevokeBinding(owner);
        }
        finally { owner.Refreshing = false; }
    }

    private void RevokeBinding(HostOwner owner)
    {
        if (owner.Revoking) return;
        owner.Revoking = true;
        owner.Scope = null;
        var binding = owner.Binding; owner.Binding = null;
        var presentation = owner.Presentation;
        var cleanup = new PresentationCleanup();
        try
        {
            if (presentation is not null) cleanup.Attempt(() => presentation.PublishScope(null));
            if (binding is not null)
            {
                var failures = cleanup.FailureCount;
                cleanup.Attempt(binding.Dispose);
                if (cleanup.FailureCount != failures) owner.HeldBindings.Add(binding);
            }
            if (cleanup.FailureCount != 0) Hold(owner, cleanup);
        }
        finally { owner.Revoking = false; }
        cleanup.ThrowIfFailed();
    }

    private void CloseOwner() => CloseOwner(_owner, rebindPending: true);

    private void CloseOwner(HostOwner? owner = null, bool rebindPending = false)
    {
        if (owner is null) owner = _owner;
        if (owner is null || owner.Closing) return;
        owner.Closing = true; owner.Ready = false;
        var current = ReferenceEquals(_owner, owner);
        if (current) { _owner = null; _closing = true; } // Close admission before any external callback.
        var cleanup = new PresentationCleanup();
        try
        {
            cleanup.Attempt(() => RevokeBinding(owner));
            if (current) cleanup.Attempt(() => HelperHost.IsPresentationAdmitted = false);
            if (current) cleanup.Attempt(() => HelperHost.Data = null);
            owner.Subscriptions.Clear(cleanup);
            if (owner.Presentation is { } presentation) cleanup.Attempt(presentation.Dispose);
            if (cleanup.FailureCount != 0 || owner.Subscriptions.IsCleanupHeld) Hold(owner, cleanup);
        }
        finally
        {
            owner.Closing = false;
            if (current) _closing = false;
        }
        cleanup.ThrowIfFailed();
        if (current && rebindPending && _rebindPending && _attached && !_cleanupHeld) Rebind();
    }

    private void Hold(HostOwner owner, PresentationCleanup cleanup)
    {
        _cleanupHeld = true; _rebindPending = false;
        if (!_heldOwners.Contains(owner)) _heldOwners.Add(owner); // Retain exact failed custody; no automatic retry.
        if (_owner is { } current && !ReferenceEquals(current, owner))
            cleanup.Attempt(() => CloseOwner(current));
    }

    private void HostChanged(HostOwner owner)
    {
        if (!Owns(owner) || !owner.Ready) return;
        RevokeBinding(owner);
        if (Owns(owner)) RefreshOwner(owner);
    }

    private void PrivacyChanged(HostOwner owner, PropertyChangedEventArgs change)
    {
        if (!Owns(owner) || !owner.Ready || change.PropertyName != nameof(IPrivacyPresentationState.AreAmountsHidden)) return;
        owner.Scope = null;
        owner.Presentation?.PublishScope(null);
        if (Owns(owner)) RefreshOwner(owner); // Actual inherited masking policy, never raw fallback.
    }

    private void LanguageChanged(HostOwner owner)
    {
        if (!Owns(owner) || !owner.Ready) return;
        var text = Text(owner);
        var confirm = Localize(owner, "Helper.Confirm", "Confirm");
        var disclosure = Localize(owner, "Helper.Disclosure", "Rule-based commands and summaries stay on this device.");
        if (Owns(owner)) owner.Presentation?.PublishText(text, confirm, disclosure);
    }

    private static string Localize(HostOwner owner, string key, string fallback)
        => owner.Localization.GetString(key, fallback);
    private static ChatText Text(HostOwner owner) => new(Localize(owner, "Helper.Title", "Local Command Helper"),
        Localize(owner, "Helper.Conversations", "Conversations"), Localize(owner, "Helper.Messages", "Messages"),
        Localize(owner, "Helper.DraftLabel", "Local command"), Localize(owner, "Helper.DraftPlaceholder", "Type a local command"),
        Localize(owner, "Helper.Send", "Send"), string.Empty, string.Empty, string.Empty,
        Localize(owner, "Helper.InvalidPresentation", "Local helper presentation is unavailable."));

    private sealed class HostOwner
    {
        public HostOwner(LocalAssistantViewModel actor)
        {
            Actor = actor;
            var services = actor.HostServices;
            Roots = services.GetRequiredService<IHostTopLevelAccessor>();
            Foreground = services.GetRequiredService<IGatewayConnectionLifetime>();
            Rationale = services.GetRequiredService<INativeAccessRationaleState>();
            Privacy = services.GetService<IPrivacyPresentationState>();
            Localization = services.GetRequiredService<ILocalizationService>();
        }
        public LocalAssistantViewModel Actor { get; }
        public IHostTopLevelAccessor Roots { get; }
        public IGatewayConnectionLifetime Foreground { get; }
        public INativeAccessRationaleState Rationale { get; }
        public IPrivacyPresentationState? Privacy { get; }
        public ILocalizationService Localization { get; }
        public PresentationSubscriptions Subscriptions { get; } = new();
        public LocalAssistantChatPresentation? Presentation { get; set; }
        public IDisposable? Binding { get; set; }
        public List<IDisposable> HeldBindings { get; } = [];
        public object? Scope { get; set; }
        public bool Ready { get; set; }
        public bool Refreshing { get; set; }
        public bool Revoking { get; set; }
        public bool Closing { get; set; }
    }
}
