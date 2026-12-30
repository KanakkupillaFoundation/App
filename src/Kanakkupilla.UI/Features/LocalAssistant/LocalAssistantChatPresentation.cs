using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using Avalonia.Controls.Templates;
using CommunityToolkit.Mvvm.ComponentModel;
using Innvt.Framework.AI.Abstractions;
using Innvt.Framework.Avalonia.Presentation;
using Innvt.Framework.Modules.Chat;
using Kanakkupilla.UI.ViewModels;

namespace Kanakkupilla.UI.Services;

/// <summary>
/// K-owned metadata for the explicit Local Command Helper route. The actual host
/// supplies current root/visit/session admission and guards asynchronous completion.
/// No provider, discovery, transport, model or protected-store operation lives here.
/// </summary>
public sealed class LocalAssistantChatPresentation : ObservableObject, IChatPresentation, IDisposable
{
    private readonly PresentationSubscriptions _subscriptions = new();
    private readonly Dictionary<LocalCommandMessage, LocalAssistantChatMessage> _rows = new(ReferenceEqualityComparer.Instance);
    private readonly Func<bool> _mayAct;
    private readonly GuardedCommand _send;
    private readonly GuardedCommand _confirm;
    private IReadOnlyList<IChatMessagePresentation> _messages = [];
    private ChatText _text;
    private string _confirmLabel;
    private string _disclosure;
    private object? _scope;
    private long _nextMessage;
    private bool _disposed;
    private bool _ready;

    public LocalAssistantChatPresentation(LocalAssistantViewModel owner, ChatPresentationTemplates templates,
        ChatText text, string confirmLabel, string disclosure, Func<bool> mayAct)
    {
        Owner = owner;
        Templates = templates;
        _text = text;
        _confirmLabel = confirmLabel;
        _disclosure = disclosure;
        _mayAct = mayAct;
        _send = new(owner.SendCommand, () => CanSend, MayAct);
        _confirm = new(owner.ConfirmCommand, () => IsAdmitted && owner.HasPendingConfirmation && !IsBusy, MayAct);
        RebuildRows();
        // All cached projection/command fields are ready before external event accessors.
        _subscriptions.Begin();
        try
        {
            if (!_subscriptions.TryAdd(() => owner.PropertyChanged += OwnerChanged,
                    () => owner.PropertyChanged -= OwnerChanged)) { Dispose(); return; }
            if (!_subscriptions.TryAdd(() => owner.Messages.CollectionChanged += MessagesChanged,
                    () => owner.Messages.CollectionChanged -= MessagesChanged)) { Dispose(); return; }
            if (!_subscriptions.TryAdd(() => owner.SendCommand.CanExecuteChanged += CommandChanged,
                    () => owner.SendCommand.CanExecuteChanged -= CommandChanged)) { Dispose(); return; }
            if (!_subscriptions.TryAdd(() => owner.ConfirmCommand.CanExecuteChanged += CommandChanged,
                () => owner.ConfirmCommand.CanExecuteChanged -= CommandChanged)) { Dispose(); return; }
            _ready = true;
        }
        catch (Exception original)
        {
            var cleanup = new PresentationCleanup(original);
            cleanup.Attempt(Dispose);
            cleanup.ThrowIfFailed();
            throw;
        }
    }

    public LocalAssistantViewModel Owner { get; }
    public ChatText Text => _text;
    public IReadOnlyList<IChatConversationPresentation> Conversations => Array.Empty<IChatConversationPresentation>();
    public IReadOnlyList<IChatMessagePresentation> Messages => _messages;
    public IChatConversationPresentation? SelectedConversation => null;
    public string DraftText
    {
        get => _disposed || _scope is null ? string.Empty : Owner.InputText;
        set { if (MayAct() && value.Length <= MaximumDraftCharacters) Owner.InputText = value; }
    }
    public int MaximumDraftCharacters => ChatPresentationLimits.DraftCharacters;
    public bool IsAdmitted => _ready && !_disposed && _scope is not null;
    public object? PresentationScope => _scope;
    public bool IsAvailable => IsAdmitted; // Availability of the existing local helper only.
    public bool IsBusy => Owner.SendCommand.IsRunning || Owner.ConfirmCommand.IsRunning;
    public bool CanSend => IsAdmitted && !IsBusy && !string.IsNullOrWhiteSpace(Owner.InputText)
        && Owner.InputText.Length <= MaximumDraftCharacters;
    public bool CanCancel => false;
    public bool CanSelectConversation => false;
    public ICommand? OpenHistoryCommand => null;
    // HostTemplates preserve sensitive display. Raw status/diagnostics do not enter plain fallback snapshots.
    public string StatusText => string.Empty;
    public string ErrorText => string.Empty;
    public string AdmissionText => string.Empty;
    public string DisclosureText => _disclosure;
    public string ConfirmLabel => _confirmLabel;
    public ICommand SendCommand => _send;
    public ICommand? CancelCommand => null;
    public ICommand? SelectConversationCommand => null;
    public ICommand GuardedConfirmCommand => _confirm;
    public ChatTextRenderingMode TextRenderingMode => ChatTextRenderingMode.HostTemplates;
    public ChatPresentationTemplates Templates { get; }
    public ProviderCapabilitySnapshot? ObservedProviderCapabilities => null;

    /// <summary>Called only by the current K view owner after its actual admission check.</summary>
    public void PublishScope(object? scope)
    {
        if (_disposed || !_ready) return;
        if (!ReferenceEquals(_scope, scope))
        {
            _scope = scope; // Null closes the shared view; an opaque scope never grants command permission.
            PublishState();
        }
    }

    /// <summary>Replace cached host-localized labels on the UI thread; no lookup is done by getters.</summary>
    public void PublishText(ChatText text, string confirmLabel, string disclosure)
    {
        if (_disposed) return;
        _text = text; _confirmLabel = confirmLabel; _disclosure = disclosure;
        PublishState();
    }

    private bool MayAct() => _ready && !_disposed && _scope is not null && _mayAct();
    private void OwnerChanged(object? sender, PropertyChangedEventArgs change)
    { if (!_disposed && ReferenceEquals(sender, Owner)) PublishState(); }
    private void MessagesChanged(object? sender, NotifyCollectionChangedEventArgs change)
    {
        if (_disposed || !ReferenceEquals(sender, Owner.Messages)) return;
        RebuildRows();
        OnPropertyChanged(nameof(Messages));
    }
    private void CommandChanged(object? sender, EventArgs change)
    { if (!_disposed) PublishState(); }

    private void RebuildRows()
    {
        // The three static usage tips remain visible. This is a volatile host presentation window,
        // not a copied full-history store or generic row/control reconciliation algorithm.
        var window = Owner.Messages.Take(3).Concat(Owner.Messages.Skip(3)
            .TakeLast(ChatPresentationLimits.Messages - 3)).ToArray();
        var retained = new HashSet<LocalCommandMessage>(window, ReferenceEqualityComparer.Instance);
        foreach (var old in _rows.Keys.Where(row => !retained.Contains(row)).ToArray()) _rows.Remove(old);
        _messages = window.Select(row =>
        {
            if (!_rows.TryGetValue(row, out var projected))
            {
                projected = new(row, (++_nextMessage).ToString(CultureInfo.InvariantCulture));
                _rows.Add(row, projected);
            }
            return (IChatMessagePresentation)projected;
        }).ToArray();
    }

    private void PublishState()
    {
        var cleanup = new PresentationCleanup();
        cleanup.Attempt(() => OnPropertyChanged(string.Empty));
        cleanup.Attempt(_send.Notify); cleanup.Attempt(_confirm.Notify);
        cleanup.ThrowIfFailed();
    }

    public void Dispose()
    {
        var cleanup = new PresentationCleanup();
        if (!_disposed)
        {
            _disposed = true; _ready = false; _scope = null;
            _messages = []; _rows.Clear();
            cleanup.Attempt(PublishState);
        }
        // Canonical helper retains unresolved remover custody for an explicit later Dispose retry.
        _subscriptions.Clear(cleanup);
        cleanup.ThrowIfFailed();
    }

    private sealed class GuardedCommand(ICommand inner, Func<bool> mayOffer, Func<bool> mayAct) : ICommand
    {
        // Cached advisory state only; actual Execute and the actor recheck current authority.
        public bool CanExecute(object? parameter) => parameter is null && mayOffer()
            && inner.CanExecute(null) && mayOffer();
        public void Execute(object? parameter)
        {
            // Direct Execute and a stale CanExecute result use the same host-owned boundary.
            if (parameter is null && mayOffer() && mayAct() && inner.CanExecute(null)
                && mayOffer() && mayAct()) inner.Execute(null);
        }
        public event EventHandler? CanExecuteChanged;
        public void Notify() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>Exact host message reference; only its opaque local identity is read by HostTemplates capture.</summary>
public sealed class LocalAssistantChatMessage(LocalCommandMessage source, string id) : IChatMessagePresentation
{
    public LocalCommandMessage Source { get; } = source;
    public string Id { get; } = id;
    public string SpeakerLabel => string.Empty;
    public string Text => Source.Text;
    public string DetailText => string.Empty;
    public ChatMessageRole Role => ChatMessageRole.Notice;
}
