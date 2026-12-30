using Innvt.Framework.Avalonia.Presentation;
using Kanakkupilla.UI.Recovery;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

public partial class LiveExchangeRateSettingsViewModel
{
    internal sealed record PublicationOwner(PresentationVisitSnapshot Visit, long Request, long Generation, long Transition, bool Active);
    internal sealed record ProviderCopy(bool IsLiveEnabled, bool HasApiKey, bool IsBusy, bool IsConfigurationLoaded, string KeyStatus, string RateStatus, string AsOfText, string FetchedAtText, string NextUpdateText, string ActionStatus, bool PrivacyCleared, long CredentialEditVersion, ObservableCollection<LiveExchangeRateQuoteRow> QuoteRoot, LiveExchangeRateQuoteRow[] QuoteRows);
    private ProviderCopy CaptureProviderCopy() => new(_isLiveEnabled, _hasApiKey, _isBusy, _isConfigurationLoaded, _keyStatus, _rateStatus, _asOfText, _fetchedAtText, _nextUpdateText, _actionStatus, _privacyCleared, _credentialEditVersion, Quotes, Quotes.ToArray());
    private bool SameProviderCopy(ProviderCopy expected)
    {
        var actual = CaptureProviderCopy();
        return actual.QuoteRows.SequenceEqual(expected.QuoteRows) && (actual with { QuoteRows = expected.QuoteRows }) == expected;
    }
    private sealed class PublicationFrame(PublicationOwner owner, ProviderCopy? before = null, ProviderCopy? after = null, string? property = null)
    {
        internal readonly PublicationOwner Owner = owner;
        internal readonly ProviderCopy? Before = before, After = after;
        internal readonly string? Property = property;
        internal bool SetterClaimed;
    }
    private PublicationFrame? _publicationFrame;
    private long _transitionOrdinal;
    private long _credentialEditVersion;
    private void MarkCredentialDraftChanged() => _credentialEditVersion = unchecked(_credentialEditVersion + 1);
    private bool _hasEnteredProviderVisit;
    private PublicationOwner CapturePublicationOwner() => new(_visit.Capture(), _request, Generation, _transitionOrdinal, _recoveryActive);
    private bool SamePublicationOwner(PublicationOwner owner)
    {
        var generation = Generation; // Borrowed getter first; compare the complete tuple after it returns.
        return owner.Visit == _visit.Capture() && owner.Request == _request && owner.Generation == generation &&
            owner.Transition == _transitionOrdinal && owner.Active == _recoveryActive;
    }
    private bool IsCurrentPublicationOwner(PublicationOwner owner)
    {
        var generation = Generation;
        var closing = _work?.IsClosing == true;
        return !closing && owner.Active && owner.Visit == _visit.Capture() && owner.Request == _request &&
            owner.Generation == generation && owner.Transition == _transitionOrdinal && owner.Active == _recoveryActive &&
            _visit.IsCurrent(owner.Visit);
    }
    private void PublishOriginal(PublicationOwner owner, Action publish, ProviderCopy? before = null, ProviderCopy? after = null, string? property = null)
    {
        if (!IsCurrentPublicationOwner(owner)) return;
        var previous = _publicationFrame;
        var frame = new PublicationFrame(owner, before, after, property); _publicationFrame = frame;
        try { publish(); }
        finally
        {
            if (ReferenceEquals(_publicationFrame, frame))
                _publicationFrame = previous is not null && IsCurrentPublicationOwner(previous.Owner) ? previous : null;
        }
    }

    public string ApiKeyDraft
    {
        get => _apiKeyDraft;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_apiKeyDraft, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _apiKeyDraft;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_apiKeyDraft, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_apiKeyDraft, value);
            if (!Unchanged()) return;
            OnApiKeyDraftChanging(value);
            if (!Unchanged()) return;
            OnApiKeyDraftChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(ApiKeyDraft));
            if (!Unchanged()) return;
            _apiKeyDraft = value; MarkCredentialDraftChanged();
            OnApiKeyDraftChanged(value);
            if (!Published()) return;
            OnApiKeyDraftChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(ApiKeyDraft));
            if (!Published()) return;
        }
    }
    partial void OnApiKeyDraftChanging(string value);
    partial void OnApiKeyDraftChanging(string oldValue, string newValue);
    partial void OnApiKeyDraftChanged(string value);
    partial void OnApiKeyDraftChanged(string oldValue, string newValue);

    public bool IsLiveEnabled
    {
        get => _isLiveEnabled;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_isLiveEnabled, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            var ownsCopy = frame is { SetterClaimed: false } && frame.Property == nameof(IsLiveEnabled);
            if (ownsCopy) frame!.SetterClaimed = true;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _isLiveEnabled;
            bool Unchanged() => Owns() && (!ownsCopy || frame!.Before is null || SameProviderCopy(frame.Before)) && EqualityComparer<bool>.Default.Equals(_isLiveEnabled, before);
            bool Published() => Owns() && (!ownsCopy || frame!.After is null || SameProviderCopy(frame.After)) && EqualityComparer<bool>.Default.Equals(_isLiveEnabled, value);
            if (!Unchanged()) return;
            OnIsLiveEnabledChanging(value);
            if (!Unchanged()) return;
            OnIsLiveEnabledChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(IsLiveEnabled));
            if (!Unchanged()) return;
            _isLiveEnabled = value;
            OnIsLiveEnabledChanged(value);
            if (!Published()) return;
            OnIsLiveEnabledChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(IsLiveEnabled));
            if (!Published()) return;
        }
    }
    partial void OnIsLiveEnabledChanging(bool value);
    partial void OnIsLiveEnabledChanging(bool oldValue, bool newValue);
    partial void OnIsLiveEnabledChanged(bool value);
    partial void OnIsLiveEnabledChanged(bool oldValue, bool newValue);

    public bool HasApiKey
    {
        get => _hasApiKey;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_hasApiKey, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            var ownsCopy = frame is { SetterClaimed: false } && frame.Property == nameof(HasApiKey);
            if (ownsCopy) frame!.SetterClaimed = true;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _hasApiKey;
            bool Unchanged() => Owns() && (!ownsCopy || frame!.Before is null || SameProviderCopy(frame.Before)) && EqualityComparer<bool>.Default.Equals(_hasApiKey, before);
            bool Published() => Owns() && (!ownsCopy || frame!.After is null || SameProviderCopy(frame.After)) && EqualityComparer<bool>.Default.Equals(_hasApiKey, value);
            if (!Unchanged()) return;
            OnHasApiKeyChanging(value);
            if (!Unchanged()) return;
            OnHasApiKeyChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(HasApiKey));
            if (!Unchanged()) return;
            _hasApiKey = value;
            OnHasApiKeyChanged(value);
            if (!Published()) return;
            OnHasApiKeyChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(HasApiKey));
            if (!Published()) return;
        }
    }
    partial void OnHasApiKeyChanging(bool value);
    partial void OnHasApiKeyChanging(bool oldValue, bool newValue);
    partial void OnHasApiKeyChanged(bool value);
    partial void OnHasApiKeyChanged(bool oldValue, bool newValue);

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_isBusy, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            var ownsCopy = frame is { SetterClaimed: false } && frame.Property == nameof(IsBusy);
            if (ownsCopy) frame!.SetterClaimed = true;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _isBusy;
            bool Unchanged() => Owns() && (!ownsCopy || frame!.Before is null || SameProviderCopy(frame.Before)) && EqualityComparer<bool>.Default.Equals(_isBusy, before);
            bool Published() => Owns() && (!ownsCopy || frame!.After is null || SameProviderCopy(frame.After)) && EqualityComparer<bool>.Default.Equals(_isBusy, value);
            if (!Unchanged()) return;
            OnIsBusyChanging(value);
            if (!Unchanged()) return;
            OnIsBusyChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(IsBusy));
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(CanManageConnection));
            if (!Unchanged()) return;
            _isBusy = value;
            OnIsBusyChanged(value);
            if (!Published()) return;
            OnIsBusyChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(IsBusy));
            if (!Published()) return;
            OnPropertyChanged(nameof(CanManageConnection));
            if (!Published()) return;
        }
    }
    partial void OnIsBusyChanging(bool value);
    partial void OnIsBusyChanging(bool oldValue, bool newValue);
    partial void OnIsBusyChanged(bool value);
    partial void OnIsBusyChanged(bool oldValue, bool newValue);

    public bool IsConfigurationLoaded
    {
        get => _isConfigurationLoaded;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_isConfigurationLoaded, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            var ownsCopy = frame is { SetterClaimed: false } && frame.Property == nameof(IsConfigurationLoaded);
            if (ownsCopy) frame!.SetterClaimed = true;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _isConfigurationLoaded;
            bool Unchanged() => Owns() && (!ownsCopy || frame!.Before is null || SameProviderCopy(frame.Before)) && EqualityComparer<bool>.Default.Equals(_isConfigurationLoaded, before);
            bool Published() => Owns() && (!ownsCopy || frame!.After is null || SameProviderCopy(frame.After)) && EqualityComparer<bool>.Default.Equals(_isConfigurationLoaded, value);
            if (!Unchanged()) return;
            OnIsConfigurationLoadedChanging(value);
            if (!Unchanged()) return;
            OnIsConfigurationLoadedChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(IsConfigurationLoaded));
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(CanManageConnection));
            if (!Unchanged()) return;
            _isConfigurationLoaded = value;
            OnIsConfigurationLoadedChanged(value);
            if (!Published()) return;
            OnIsConfigurationLoadedChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(IsConfigurationLoaded));
            if (!Published()) return;
            OnPropertyChanged(nameof(CanManageConnection));
            if (!Published()) return;
        }
    }
    partial void OnIsConfigurationLoadedChanging(bool value);
    partial void OnIsConfigurationLoadedChanging(bool oldValue, bool newValue);
    partial void OnIsConfigurationLoadedChanged(bool value);
    partial void OnIsConfigurationLoadedChanged(bool oldValue, bool newValue);

    public string KeyStatus
    {
        get => _keyStatus;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_keyStatus, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            var ownsCopy = frame is { SetterClaimed: false } && frame.Property == nameof(KeyStatus);
            if (ownsCopy) frame!.SetterClaimed = true;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _keyStatus;
            bool Unchanged() => Owns() && (!ownsCopy || frame!.Before is null || SameProviderCopy(frame.Before)) && EqualityComparer<string>.Default.Equals(_keyStatus, before);
            bool Published() => Owns() && (!ownsCopy || frame!.After is null || SameProviderCopy(frame.After)) && EqualityComparer<string>.Default.Equals(_keyStatus, value);
            if (!Unchanged()) return;
            OnKeyStatusChanging(value);
            if (!Unchanged()) return;
            OnKeyStatusChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(KeyStatus));
            if (!Unchanged()) return;
            _keyStatus = value;
            OnKeyStatusChanged(value);
            if (!Published()) return;
            OnKeyStatusChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(KeyStatus));
            if (!Published()) return;
        }
    }
    partial void OnKeyStatusChanging(string value);
    partial void OnKeyStatusChanging(string oldValue, string newValue);
    partial void OnKeyStatusChanged(string value);
    partial void OnKeyStatusChanged(string oldValue, string newValue);

    public string RateStatus
    {
        get => _rateStatus;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_rateStatus, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            var ownsCopy = frame is { SetterClaimed: false } && frame.Property == nameof(RateStatus);
            if (ownsCopy) frame!.SetterClaimed = true;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _rateStatus;
            bool Unchanged() => Owns() && (!ownsCopy || frame!.Before is null || SameProviderCopy(frame.Before)) && EqualityComparer<string>.Default.Equals(_rateStatus, before);
            bool Published() => Owns() && (!ownsCopy || frame!.After is null || SameProviderCopy(frame.After)) && EqualityComparer<string>.Default.Equals(_rateStatus, value);
            if (!Unchanged()) return;
            OnRateStatusChanging(value);
            if (!Unchanged()) return;
            OnRateStatusChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(RateStatus));
            if (!Unchanged()) return;
            _rateStatus = value;
            OnRateStatusChanged(value);
            if (!Published()) return;
            OnRateStatusChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(RateStatus));
            if (!Published()) return;
        }
    }
    partial void OnRateStatusChanging(string value);
    partial void OnRateStatusChanging(string oldValue, string newValue);
    partial void OnRateStatusChanged(string value);
    partial void OnRateStatusChanged(string oldValue, string newValue);

    public string AsOfText
    {
        get => _asOfText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_asOfText, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            var ownsCopy = frame is { SetterClaimed: false } && frame.Property == nameof(AsOfText);
            if (ownsCopy) frame!.SetterClaimed = true;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _asOfText;
            bool Unchanged() => Owns() && (!ownsCopy || frame!.Before is null || SameProviderCopy(frame.Before)) && EqualityComparer<string>.Default.Equals(_asOfText, before);
            bool Published() => Owns() && (!ownsCopy || frame!.After is null || SameProviderCopy(frame.After)) && EqualityComparer<string>.Default.Equals(_asOfText, value);
            if (!Unchanged()) return;
            OnAsOfTextChanging(value);
            if (!Unchanged()) return;
            OnAsOfTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(AsOfText));
            if (!Unchanged()) return;
            _asOfText = value;
            OnAsOfTextChanged(value);
            if (!Published()) return;
            OnAsOfTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(AsOfText));
            if (!Published()) return;
        }
    }
    partial void OnAsOfTextChanging(string value);
    partial void OnAsOfTextChanging(string oldValue, string newValue);
    partial void OnAsOfTextChanged(string value);
    partial void OnAsOfTextChanged(string oldValue, string newValue);

    public string FetchedAtText
    {
        get => _fetchedAtText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_fetchedAtText, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            var ownsCopy = frame is { SetterClaimed: false } && frame.Property == nameof(FetchedAtText);
            if (ownsCopy) frame!.SetterClaimed = true;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _fetchedAtText;
            bool Unchanged() => Owns() && (!ownsCopy || frame!.Before is null || SameProviderCopy(frame.Before)) && EqualityComparer<string>.Default.Equals(_fetchedAtText, before);
            bool Published() => Owns() && (!ownsCopy || frame!.After is null || SameProviderCopy(frame.After)) && EqualityComparer<string>.Default.Equals(_fetchedAtText, value);
            if (!Unchanged()) return;
            OnFetchedAtTextChanging(value);
            if (!Unchanged()) return;
            OnFetchedAtTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(FetchedAtText));
            if (!Unchanged()) return;
            _fetchedAtText = value;
            OnFetchedAtTextChanged(value);
            if (!Published()) return;
            OnFetchedAtTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(FetchedAtText));
            if (!Published()) return;
        }
    }
    partial void OnFetchedAtTextChanging(string value);
    partial void OnFetchedAtTextChanging(string oldValue, string newValue);
    partial void OnFetchedAtTextChanged(string value);
    partial void OnFetchedAtTextChanged(string oldValue, string newValue);

    public string NextUpdateText
    {
        get => _nextUpdateText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_nextUpdateText, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            var ownsCopy = frame is { SetterClaimed: false } && frame.Property == nameof(NextUpdateText);
            if (ownsCopy) frame!.SetterClaimed = true;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _nextUpdateText;
            bool Unchanged() => Owns() && (!ownsCopy || frame!.Before is null || SameProviderCopy(frame.Before)) && EqualityComparer<string>.Default.Equals(_nextUpdateText, before);
            bool Published() => Owns() && (!ownsCopy || frame!.After is null || SameProviderCopy(frame.After)) && EqualityComparer<string>.Default.Equals(_nextUpdateText, value);
            if (!Unchanged()) return;
            OnNextUpdateTextChanging(value);
            if (!Unchanged()) return;
            OnNextUpdateTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(NextUpdateText));
            if (!Unchanged()) return;
            _nextUpdateText = value;
            OnNextUpdateTextChanged(value);
            if (!Published()) return;
            OnNextUpdateTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(NextUpdateText));
            if (!Published()) return;
        }
    }
    partial void OnNextUpdateTextChanging(string value);
    partial void OnNextUpdateTextChanging(string oldValue, string newValue);
    partial void OnNextUpdateTextChanged(string value);
    partial void OnNextUpdateTextChanged(string oldValue, string newValue);

    public string ActionStatus
    {
        get => _actionStatus;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_actionStatus, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            var ownsCopy = frame is { SetterClaimed: false } && frame.Property == nameof(ActionStatus);
            if (ownsCopy) frame!.SetterClaimed = true;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _actionStatus;
            bool Unchanged() => Owns() && (!ownsCopy || frame!.Before is null || SameProviderCopy(frame.Before)) && EqualityComparer<string>.Default.Equals(_actionStatus, before);
            bool Published() => Owns() && (!ownsCopy || frame!.After is null || SameProviderCopy(frame.After)) && EqualityComparer<string>.Default.Equals(_actionStatus, value);
            if (!Unchanged()) return;
            OnActionStatusChanging(value);
            if (!Unchanged()) return;
            OnActionStatusChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(ActionStatus));
            if (!Unchanged()) return;
            _actionStatus = value;
            OnActionStatusChanged(value);
            if (!Published()) return;
            OnActionStatusChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(ActionStatus));
            if (!Published()) return;
        }
    }
    partial void OnActionStatusChanging(string value);
    partial void OnActionStatusChanging(string oldValue, string newValue);
    partial void OnActionStatusChanged(string value);
    partial void OnActionStatusChanged(string oldValue, string newValue);

    private Action<PresentationCleanup> CaptureOriginalRetirement(long ordinal, bool includeSubscriptions)
    {
        var adapter = _draftRecovery; var session = _rawRecovery;
        _draftRecovery = null; _rawRecovery = null; _currentOriginalAction = null;
        var status = includeSubscriptions ? _statusHandler : null;
        var sensitive = includeSubscriptions ? _sensitiveHandler : null;
        if (includeSubscriptions) { _statusHandler = _sensitiveHandler = null; }
        return cleanup =>
        {
            RetireDraftCommands(adapter, session, ordinal, cleanup);
            if (status is not null) cleanup.Attempt(() => _session.StatusChanged -= status);
            if (sensitive is not null) cleanup.Attempt(() => _session.SensitiveDraftsInvalidated -= sensitive);
        };
    }
    private void DetachOriginalPublication(long ordinal, PresentationCleanup cleanup)
        => CaptureOriginalRetirement(ordinal, includeSubscriptions: false)(cleanup);
    private void AttachOriginalSubscriptions(PresentationVisitSnapshot visit, long ordinal)
    {
        Action status = () => { if (_recoveryActive && _visit.IsCurrent(visit)) OnRatesChanged(); };
        Action sensitive = () => { if (_recoveryActive && _visit.IsCurrent(visit)) ClearSensitiveDraft(); };
        _statusHandler = status; _sensitiveHandler = sensitive;
        _session.StatusChanged += status;
        if (ordinal != _transitionOrdinal) { _session.StatusChanged -= status; return; }
        _session.SensitiveDraftsInvalidated += sensitive;
        if (ordinal != _transitionOrdinal) _session.SensitiveDraftsInvalidated -= sensitive;
    }
    private void NotifyRetiredPresentation(long ordinal)
    {
        string[] names = [nameof(ApiKeyDraft), nameof(Quotes), nameof(IsConfigurationLoaded), nameof(IsLiveEnabled), nameof(HasApiKey), nameof(IsBusy), nameof(CanManageConnection), nameof(KeyStatus), nameof(RateStatus), nameof(AsOfText), nameof(FetchedAtText), nameof(NextUpdateText), nameof(ActionStatus)];
        foreach (var name in names)
        {
            if (ordinal != _transitionOrdinal) return;
            OnPropertyChanged(name);
        }
    }

    private void NotifyPrivateDraftClear(PublicationOwner owner, bool keyChanged)
    {
        if (!keyChanged || !SamePublicationOwner(owner)) return;
        OnPropertyChanging(nameof(ApiKeyDraft));
        if (!SamePublicationOwner(owner) || !string.IsNullOrEmpty(_apiKeyDraft)) return;
        OnPropertyChanged(nameof(ApiKeyDraft));
    }
    private string TextForOwner(PublicationOwner owner, string key, string fallback)
    {
        if (!IsCurrentPublicationOwner(owner)) return fallback;
        var result = Text(key, fallback);
        return IsCurrentPublicationOwner(owner) ? result : fallback;
    }
    private void PublishActionStatus(PublicationOwner owner, ProviderCopy before, string value)
    {
        if (!IsCurrentPublicationOwner(owner) || !SameProviderCopy(before)) return;
        PublishOriginal(owner, () => ActionStatus = value, before, before with { ActionStatus = value }, nameof(ActionStatus));
    }
    private bool PublishBusy(PublicationOwner owner, bool value)
    {
        var before = CaptureProviderCopy(); var after = before with { IsBusy = value };
        PublishOriginal(owner, () => IsBusy = value, before, after, nameof(IsBusy));
        return IsCurrentPublicationOwner(owner) && SameProviderCopy(after);
    }
    private bool ApplyCached(PublicationOwner owner)
    {
        var before = CaptureProviderCopy();
        if (!IsCurrentPublicationOwner(owner)) return false;
        var status = _rates.GetCachedStatus();
        return Apply(status, owner, before);
    }

}
