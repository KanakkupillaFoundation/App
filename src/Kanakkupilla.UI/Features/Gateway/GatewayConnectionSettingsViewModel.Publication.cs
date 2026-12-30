using Innvt.Framework.Avalonia.Presentation;
using Kanakkupilla.UI.Recovery;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Kanakkupilla.Domain.Enums;
using Kanakkupilla.Application.DTOs;
using Kanakkupilla.UI.Services;

namespace Kanakkupilla.UI.ViewModels;

public partial class GatewayConnectionSettingsViewModel
{
    internal sealed record PublicationOwner(PresentationVisitSnapshot Visit, long Request, long Generation, long Transition, bool Active);
    internal sealed record ProviderCopy(bool ConsentDraft, bool IsBusy, bool IsConfigurationLoaded, bool HasConfiguration, bool IsConnectionEnabled, bool HasAccessToken, string ConnectionStatus, string TokenStatus, string CheckedAtText, string CapabilityStatus, string ActionStatus, bool RecipientPrivacyCleared, bool CredentialPrivacyCleared, long CredentialEditVersion);
    private ProviderCopy CaptureProviderCopy() => new(_consentDraft, _isBusy, _isConfigurationLoaded, _hasConfiguration, _isConnectionEnabled, _hasAccessToken, _connectionStatus, _tokenStatus, _checkedAtText, _capabilityStatus, _actionStatus, _recipientPrivacyCleared, _credentialPrivacyCleared, _credentialEditVersion);
    private bool SameProviderCopy(ProviderCopy expected) => CaptureProviderCopy() == expected;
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
    private PublicationOwner CapturePublicationOwner() => new(_visit.Capture(), _request, _generation, _transitionOrdinal, _recoveryActive);
    private bool SamePublicationOwner(PublicationOwner owner) => owner.Visit == _visit.Capture() && owner.Request == _request && owner.Generation == _generation && owner.Transition == _transitionOrdinal && owner.Active == _recoveryActive;
    private bool IsCurrentPublicationOwner(PublicationOwner owner)
    {
        var closing = _work?.IsClosing == true;
        return !closing && owner.Active && SamePublicationOwner(owner) && _visit.IsCurrent(owner.Visit);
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

    public string ServiceAddressDraft
    {
        get => _serviceAddressDraft;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_serviceAddressDraft, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _serviceAddressDraft;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_serviceAddressDraft, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_serviceAddressDraft, value);
            if (!Unchanged()) return;
            OnServiceAddressDraftChanging(value);
            if (!Unchanged()) return;
            OnServiceAddressDraftChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(ServiceAddressDraft));
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(CanCheck));
            if (!Unchanged()) return;
            _serviceAddressDraft = value; MarkCredentialDraftChanged();
            OnServiceAddressDraftChanged(value);
            if (!Published()) return;
            OnServiceAddressDraftChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(ServiceAddressDraft));
            if (!Published()) return;
            OnPropertyChanged(nameof(CanCheck));
            if (!Published()) return;
        }
    }
    partial void OnServiceAddressDraftChanging(string value);
    partial void OnServiceAddressDraftChanging(string oldValue, string newValue);
    partial void OnServiceAddressDraftChanged(string value);
    partial void OnServiceAddressDraftChanged(string oldValue, string newValue);

    public string AccessTokenDraft
    {
        get => _accessTokenDraft;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_accessTokenDraft, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _accessTokenDraft;
            bool Unchanged() => Owns() && EqualityComparer<string>.Default.Equals(_accessTokenDraft, before);
            bool Published() => Owns() && EqualityComparer<string>.Default.Equals(_accessTokenDraft, value);
            if (!Unchanged()) return;
            OnAccessTokenDraftChanging(value);
            if (!Unchanged()) return;
            OnAccessTokenDraftChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(AccessTokenDraft));
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(CanCheck));
            if (!Unchanged()) return;
            _accessTokenDraft = value; MarkCredentialDraftChanged();
            OnAccessTokenDraftChanged(value);
            if (!Published()) return;
            OnAccessTokenDraftChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(AccessTokenDraft));
            if (!Published()) return;
            OnPropertyChanged(nameof(CanCheck));
            if (!Published()) return;
        }
    }
    partial void OnAccessTokenDraftChanging(string value);
    partial void OnAccessTokenDraftChanging(string oldValue, string newValue);
    partial void OnAccessTokenDraftChanged(string value);
    partial void OnAccessTokenDraftChanged(string oldValue, string newValue);

    public bool ConsentDraft
    {
        get => _consentDraft;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_consentDraft, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            var ownsCopy = frame is { SetterClaimed: false } && frame.Property == nameof(ConsentDraft);
            if (ownsCopy) frame!.SetterClaimed = true;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _consentDraft;
            bool Unchanged() => Owns() && (!ownsCopy || frame!.Before is null || SameProviderCopy(frame.Before)) && EqualityComparer<bool>.Default.Equals(_consentDraft, before);
            bool Published() => Owns() && (!ownsCopy || frame!.After is null || SameProviderCopy(frame.After)) && EqualityComparer<bool>.Default.Equals(_consentDraft, value);
            if (!Unchanged()) return;
            OnConsentDraftChanging(value);
            if (!Unchanged()) return;
            OnConsentDraftChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(ConsentDraft));
            if (!Unchanged()) return;
            _consentDraft = value;
            OnConsentDraftChanged(value);
            if (!Published()) return;
            OnConsentDraftChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(ConsentDraft));
            if (!Published()) return;
        }
    }
    partial void OnConsentDraftChanging(bool value);
    partial void OnConsentDraftChanging(bool oldValue, bool newValue);
    partial void OnConsentDraftChanged(bool value);
    partial void OnConsentDraftChanged(bool oldValue, bool newValue);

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
            OnPropertyChanging(nameof(CanLoad));
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(CanSave));
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(CanCheck));
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(CanDisable));
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(CanForget));
            if (!Unchanged()) return;
            _isBusy = value;
            OnIsBusyChanged(value);
            if (!Published()) return;
            OnIsBusyChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(IsBusy));
            if (!Published()) return;
            OnPropertyChanged(nameof(CanLoad));
            if (!Published()) return;
            OnPropertyChanged(nameof(CanSave));
            if (!Published()) return;
            OnPropertyChanged(nameof(CanCheck));
            if (!Published()) return;
            OnPropertyChanged(nameof(CanDisable));
            if (!Published()) return;
            OnPropertyChanged(nameof(CanForget));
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
            OnPropertyChanging(nameof(CanSave));
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(CanCheck));
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(CanDisable));
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(CanForget));
            if (!Unchanged()) return;
            _isConfigurationLoaded = value;
            OnIsConfigurationLoadedChanged(value);
            if (!Published()) return;
            OnIsConfigurationLoadedChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(IsConfigurationLoaded));
            if (!Published()) return;
            OnPropertyChanged(nameof(CanSave));
            if (!Published()) return;
            OnPropertyChanged(nameof(CanCheck));
            if (!Published()) return;
            OnPropertyChanged(nameof(CanDisable));
            if (!Published()) return;
            OnPropertyChanged(nameof(CanForget));
            if (!Published()) return;
        }
    }
    partial void OnIsConfigurationLoadedChanging(bool value);
    partial void OnIsConfigurationLoadedChanging(bool oldValue, bool newValue);
    partial void OnIsConfigurationLoadedChanged(bool value);
    partial void OnIsConfigurationLoadedChanged(bool oldValue, bool newValue);

    public bool HasConfiguration
    {
        get => _hasConfiguration;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_hasConfiguration, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            var ownsCopy = frame is { SetterClaimed: false } && frame.Property == nameof(HasConfiguration);
            if (ownsCopy) frame!.SetterClaimed = true;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _hasConfiguration;
            bool Unchanged() => Owns() && (!ownsCopy || frame!.Before is null || SameProviderCopy(frame.Before)) && EqualityComparer<bool>.Default.Equals(_hasConfiguration, before);
            bool Published() => Owns() && (!ownsCopy || frame!.After is null || SameProviderCopy(frame.After)) && EqualityComparer<bool>.Default.Equals(_hasConfiguration, value);
            if (!Unchanged()) return;
            OnHasConfigurationChanging(value);
            if (!Unchanged()) return;
            OnHasConfigurationChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(HasConfiguration));
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(CanCheck));
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(CanDisable));
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(CanForget));
            if (!Unchanged()) return;
            _hasConfiguration = value;
            OnHasConfigurationChanged(value);
            if (!Published()) return;
            OnHasConfigurationChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(HasConfiguration));
            if (!Published()) return;
            OnPropertyChanged(nameof(CanCheck));
            if (!Published()) return;
            OnPropertyChanged(nameof(CanDisable));
            if (!Published()) return;
            OnPropertyChanged(nameof(CanForget));
            if (!Published()) return;
        }
    }
    partial void OnHasConfigurationChanging(bool value);
    partial void OnHasConfigurationChanging(bool oldValue, bool newValue);
    partial void OnHasConfigurationChanged(bool value);
    partial void OnHasConfigurationChanged(bool oldValue, bool newValue);

    public bool IsConnectionEnabled
    {
        get => _isConnectionEnabled;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_isConnectionEnabled, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            var ownsCopy = frame is { SetterClaimed: false } && frame.Property == nameof(IsConnectionEnabled);
            if (ownsCopy) frame!.SetterClaimed = true;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _isConnectionEnabled;
            bool Unchanged() => Owns() && (!ownsCopy || frame!.Before is null || SameProviderCopy(frame.Before)) && EqualityComparer<bool>.Default.Equals(_isConnectionEnabled, before);
            bool Published() => Owns() && (!ownsCopy || frame!.After is null || SameProviderCopy(frame.After)) && EqualityComparer<bool>.Default.Equals(_isConnectionEnabled, value);
            if (!Unchanged()) return;
            OnIsConnectionEnabledChanging(value);
            if (!Unchanged()) return;
            OnIsConnectionEnabledChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(IsConnectionEnabled));
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(CanCheck));
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(CanDisable));
            if (!Unchanged()) return;
            _isConnectionEnabled = value;
            OnIsConnectionEnabledChanged(value);
            if (!Published()) return;
            OnIsConnectionEnabledChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(IsConnectionEnabled));
            if (!Published()) return;
            OnPropertyChanged(nameof(CanCheck));
            if (!Published()) return;
            OnPropertyChanged(nameof(CanDisable));
            if (!Published()) return;
        }
    }
    partial void OnIsConnectionEnabledChanging(bool value);
    partial void OnIsConnectionEnabledChanging(bool oldValue, bool newValue);
    partial void OnIsConnectionEnabledChanged(bool value);
    partial void OnIsConnectionEnabledChanged(bool oldValue, bool newValue);

    public bool HasAccessToken
    {
        get => _hasAccessToken;
        set
        {
            if (EqualityComparer<bool>.Default.Equals(_hasAccessToken, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            var ownsCopy = frame is { SetterClaimed: false } && frame.Property == nameof(HasAccessToken);
            if (ownsCopy) frame!.SetterClaimed = true;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _hasAccessToken;
            bool Unchanged() => Owns() && (!ownsCopy || frame!.Before is null || SameProviderCopy(frame.Before)) && EqualityComparer<bool>.Default.Equals(_hasAccessToken, before);
            bool Published() => Owns() && (!ownsCopy || frame!.After is null || SameProviderCopy(frame.After)) && EqualityComparer<bool>.Default.Equals(_hasAccessToken, value);
            if (!Unchanged()) return;
            OnHasAccessTokenChanging(value);
            if (!Unchanged()) return;
            OnHasAccessTokenChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(HasAccessToken));
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(CanCheck));
            if (!Unchanged()) return;
            _hasAccessToken = value;
            OnHasAccessTokenChanged(value);
            if (!Published()) return;
            OnHasAccessTokenChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(HasAccessToken));
            if (!Published()) return;
            OnPropertyChanged(nameof(CanCheck));
            if (!Published()) return;
        }
    }
    partial void OnHasAccessTokenChanging(bool value);
    partial void OnHasAccessTokenChanging(bool oldValue, bool newValue);
    partial void OnHasAccessTokenChanged(bool value);
    partial void OnHasAccessTokenChanged(bool oldValue, bool newValue);

    public string ConnectionStatus
    {
        get => _connectionStatus;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_connectionStatus, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            var ownsCopy = frame is { SetterClaimed: false } && frame.Property == nameof(ConnectionStatus);
            if (ownsCopy) frame!.SetterClaimed = true;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _connectionStatus;
            bool Unchanged() => Owns() && (!ownsCopy || frame!.Before is null || SameProviderCopy(frame.Before)) && EqualityComparer<string>.Default.Equals(_connectionStatus, before);
            bool Published() => Owns() && (!ownsCopy || frame!.After is null || SameProviderCopy(frame.After)) && EqualityComparer<string>.Default.Equals(_connectionStatus, value);
            if (!Unchanged()) return;
            OnConnectionStatusChanging(value);
            if (!Unchanged()) return;
            OnConnectionStatusChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(ConnectionStatus));
            if (!Unchanged()) return;
            _connectionStatus = value;
            OnConnectionStatusChanged(value);
            if (!Published()) return;
            OnConnectionStatusChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(ConnectionStatus));
            if (!Published()) return;
        }
    }
    partial void OnConnectionStatusChanging(string value);
    partial void OnConnectionStatusChanging(string oldValue, string newValue);
    partial void OnConnectionStatusChanged(string value);
    partial void OnConnectionStatusChanged(string oldValue, string newValue);

    public string TokenStatus
    {
        get => _tokenStatus;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_tokenStatus, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            var ownsCopy = frame is { SetterClaimed: false } && frame.Property == nameof(TokenStatus);
            if (ownsCopy) frame!.SetterClaimed = true;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _tokenStatus;
            bool Unchanged() => Owns() && (!ownsCopy || frame!.Before is null || SameProviderCopy(frame.Before)) && EqualityComparer<string>.Default.Equals(_tokenStatus, before);
            bool Published() => Owns() && (!ownsCopy || frame!.After is null || SameProviderCopy(frame.After)) && EqualityComparer<string>.Default.Equals(_tokenStatus, value);
            if (!Unchanged()) return;
            OnTokenStatusChanging(value);
            if (!Unchanged()) return;
            OnTokenStatusChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(TokenStatus));
            if (!Unchanged()) return;
            _tokenStatus = value;
            OnTokenStatusChanged(value);
            if (!Published()) return;
            OnTokenStatusChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(TokenStatus));
            if (!Published()) return;
        }
    }
    partial void OnTokenStatusChanging(string value);
    partial void OnTokenStatusChanging(string oldValue, string newValue);
    partial void OnTokenStatusChanged(string value);
    partial void OnTokenStatusChanged(string oldValue, string newValue);

    public string CheckedAtText
    {
        get => _checkedAtText;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_checkedAtText, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            var ownsCopy = frame is { SetterClaimed: false } && frame.Property == nameof(CheckedAtText);
            if (ownsCopy) frame!.SetterClaimed = true;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _checkedAtText;
            bool Unchanged() => Owns() && (!ownsCopy || frame!.Before is null || SameProviderCopy(frame.Before)) && EqualityComparer<string>.Default.Equals(_checkedAtText, before);
            bool Published() => Owns() && (!ownsCopy || frame!.After is null || SameProviderCopy(frame.After)) && EqualityComparer<string>.Default.Equals(_checkedAtText, value);
            if (!Unchanged()) return;
            OnCheckedAtTextChanging(value);
            if (!Unchanged()) return;
            OnCheckedAtTextChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(CheckedAtText));
            if (!Unchanged()) return;
            _checkedAtText = value;
            OnCheckedAtTextChanged(value);
            if (!Published()) return;
            OnCheckedAtTextChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(CheckedAtText));
            if (!Published()) return;
        }
    }
    partial void OnCheckedAtTextChanging(string value);
    partial void OnCheckedAtTextChanging(string oldValue, string newValue);
    partial void OnCheckedAtTextChanged(string value);
    partial void OnCheckedAtTextChanged(string oldValue, string newValue);

    public string CapabilityStatus
    {
        get => _capabilityStatus;
        set
        {
            if (EqualityComparer<string>.Default.Equals(_capabilityStatus, value)) return;
            var owner = CapturePublicationOwner(); var frame = _publicationFrame;
            var ownsCopy = frame is { SetterClaimed: false } && frame.Property == nameof(CapabilityStatus);
            if (ownsCopy) frame!.SetterClaimed = true;
            bool Owns() => ReferenceEquals(frame, _publicationFrame) && SamePublicationOwner(owner) && (frame is null || IsCurrentPublicationOwner(frame.Owner));
            var before = _capabilityStatus;
            bool Unchanged() => Owns() && (!ownsCopy || frame!.Before is null || SameProviderCopy(frame.Before)) && EqualityComparer<string>.Default.Equals(_capabilityStatus, before);
            bool Published() => Owns() && (!ownsCopy || frame!.After is null || SameProviderCopy(frame.After)) && EqualityComparer<string>.Default.Equals(_capabilityStatus, value);
            if (!Unchanged()) return;
            OnCapabilityStatusChanging(value);
            if (!Unchanged()) return;
            OnCapabilityStatusChanging(before, value);
            if (!Unchanged()) return;
            OnPropertyChanging(nameof(CapabilityStatus));
            if (!Unchanged()) return;
            _capabilityStatus = value;
            OnCapabilityStatusChanged(value);
            if (!Published()) return;
            OnCapabilityStatusChanged(before, value);
            if (!Published()) return;
            OnPropertyChanged(nameof(CapabilityStatus));
            if (!Published()) return;
        }
    }
    partial void OnCapabilityStatusChanging(string value);
    partial void OnCapabilityStatusChanging(string oldValue, string newValue);
    partial void OnCapabilityStatusChanged(string value);
    partial void OnCapabilityStatusChanged(string oldValue, string newValue);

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
        var state = includeSubscriptions ? _stateHandler : null;
        var sensitive = includeSubscriptions ? _sensitiveHandler : null;
        var availability = includeSubscriptions ? _availabilityHandler : null;
        if (includeSubscriptions) { _stateHandler = null; _sensitiveHandler = _availabilityHandler = null; }
        return cleanup =>
        {
            RetireDraftCommands(adapter, session, ordinal, cleanup);
            if (state is not null) cleanup.Attempt(() => _providerCapabilities.StateChanged -= state);
            if (sensitive is not null) cleanup.Attempt(() => _lifetime.SensitiveDraftsInvalidated -= sensitive);
            if (availability is not null) cleanup.Attempt(() => _lifetime.AvailabilityChanged -= availability);
        };
    }
    private void DetachOriginalPublication(long ordinal, PresentationCleanup cleanup)
        => CaptureOriginalRetirement(ordinal, includeSubscriptions: false)(cleanup);
    private void AttachOriginalSubscriptions(PresentationVisitSnapshot visit, long ordinal)
    {
        EventHandler state = (sender, args) => { if (_recoveryActive && _visit.IsCurrent(visit)) OnStateChanged(sender, args); };
        Action sensitive = () => { if (_recoveryActive && _visit.IsCurrent(visit)) InvalidateDrafts(); };
        Action availability = () => { if (_recoveryActive && _visit.IsCurrent(visit)) OnAvailabilityChanged(); };
        _stateHandler = state; _sensitiveHandler = sensitive; _availabilityHandler = availability;
        _providerCapabilities.StateChanged += state;
        if (ordinal != _transitionOrdinal) { _providerCapabilities.StateChanged -= state; return; }
        _lifetime.SensitiveDraftsInvalidated += sensitive;
        if (ordinal != _transitionOrdinal) { _lifetime.SensitiveDraftsInvalidated -= sensitive; return; }
        _lifetime.AvailabilityChanged += availability;
        if (ordinal != _transitionOrdinal) _lifetime.AvailabilityChanged -= availability;
    }
    private void NotifyRetiredPresentation(long ordinal, bool tokenChanged, bool recipientChanged, bool consentChanged)
    {
        if (tokenChanged)
        {
            if (ordinal != _transitionOrdinal) return; OnPropertyChanging(nameof(AccessTokenDraft));
            if (ordinal != _transitionOrdinal) return; OnPropertyChanging(nameof(CanCheck));
            if (ordinal != _transitionOrdinal) return; OnPropertyChanged(nameof(AccessTokenDraft));
            if (ordinal != _transitionOrdinal) return; OnPropertyChanged(nameof(CanCheck));
        }
        if (recipientChanged)
        {
            if (ordinal != _transitionOrdinal) return; OnPropertyChanging(nameof(ServiceAddressDraft));
            if (ordinal != _transitionOrdinal) return; OnPropertyChanging(nameof(CanCheck));
            if (ordinal != _transitionOrdinal) return; OnPropertyChanged(nameof(ServiceAddressDraft));
            if (ordinal != _transitionOrdinal) return; OnPropertyChanged(nameof(CanCheck));
        }
        if (consentChanged)
        {
            if (ordinal != _transitionOrdinal) return; OnPropertyChanging(nameof(ConsentDraft));
            if (ordinal != _transitionOrdinal) return; OnPropertyChanged(nameof(ConsentDraft));
        }
        string[] names = [nameof(IsBusy), nameof(IsConfigurationLoaded), nameof(HasConfiguration), nameof(IsConnectionEnabled), nameof(HasAccessToken), nameof(ConnectionStatus), nameof(TokenStatus), nameof(CheckedAtText), nameof(CapabilityStatus), nameof(ActionStatus), nameof(CanLoad), nameof(CanSave), nameof(CanCheck), nameof(CanDisable), nameof(CanForget)];
        foreach (var name in names)
        {
            if (ordinal != _transitionOrdinal) return;
            OnPropertyChanged(name);
        }
    }

    private void NotifyPrivateDraftClear(PublicationOwner owner, bool tokenChanged, bool recipientChanged, bool consentChanged)
    {
        bool Current() => SamePublicationOwner(owner) && string.IsNullOrEmpty(_accessTokenDraft) && string.IsNullOrEmpty(_serviceAddressDraft) && !_consentDraft;
        if (tokenChanged)
        {
            if (!Current()) return; OnPropertyChanging(nameof(AccessTokenDraft));
            if (!Current()) return; OnPropertyChanging(nameof(CanCheck));
            if (!Current()) return; OnPropertyChanged(nameof(AccessTokenDraft));
            if (!Current()) return; OnPropertyChanged(nameof(CanCheck));
        }
        if (recipientChanged)
        {
            if (!Current()) return; OnPropertyChanging(nameof(ServiceAddressDraft));
            if (!Current()) return; OnPropertyChanging(nameof(CanCheck));
            if (!Current()) return; OnPropertyChanged(nameof(ServiceAddressDraft));
            if (!Current()) return; OnPropertyChanged(nameof(CanCheck));
        }
        if (consentChanged)
        {
            if (!Current()) return; OnPropertyChanging(nameof(ConsentDraft));
            if (!Current()) return; OnPropertyChanged(nameof(ConsentDraft));
        }
    }
    private void NotifyAvailability(PublicationOwner owner)
    {
        string[] names = [nameof(CanLoad), nameof(CanSave), nameof(CanCheck), nameof(CanDisable), nameof(CanForget)];
        foreach (var name in names) { if (!IsCurrentPublicationOwner(owner)) return; OnPropertyChanged(name); }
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

    private bool ClearOperationDrafts(PublicationOwner owner, bool recipient = true, long? expectedCredentialEditVersion = null)
    {
        if (!IsCurrentPublicationOwner(owner) || !SamePublicationOwner(owner) ||
            expectedCredentialEditVersion is { } expectedVersion && expectedVersion != _credentialEditVersion) return false;
        var oldAddress = _serviceAddressDraft; var consent = _consentDraft;
        var tokenChanged = !string.IsNullOrEmpty(_accessTokenDraft);
        var recipientChanged = recipient && !string.IsNullOrEmpty(_serviceAddressDraft);
        _accessTokenDraft = string.Empty; _credentialPrivacyCleared = true;
        if (recipient) { _serviceAddressDraft = string.Empty; _recipientPrivacyCleared = true; }
        if (tokenChanged || recipientChanged) MarkCredentialDraftChanged();
        var clearedVersion = _credentialEditVersion;
        bool Current() => SamePublicationOwner(owner) && _credentialEditVersion == clearedVersion && string.IsNullOrEmpty(_accessTokenDraft) && _consentDraft == consent &&
            (recipient ? string.IsNullOrEmpty(_serviceAddressDraft) : _serviceAddressDraft == oldAddress);
        if (tokenChanged)
        {
            if (!Current()) return false; OnPropertyChanging(nameof(AccessTokenDraft));
            if (!Current()) return false; OnPropertyChanging(nameof(CanCheck));
            if (!Current()) return false; OnPropertyChanged(nameof(AccessTokenDraft));
            if (!Current()) return false; OnPropertyChanged(nameof(CanCheck));
        }
        if (recipientChanged)
        {
            if (!Current()) return false; OnPropertyChanging(nameof(ServiceAddressDraft));
            if (!Current()) return false; OnPropertyChanging(nameof(CanCheck));
            if (!Current()) return false; OnPropertyChanged(nameof(ServiceAddressDraft));
            if (!Current()) return false; OnPropertyChanged(nameof(CanCheck));
        }
        return Current();
    }

    private void ClearRefusedTokenDraft(PublicationOwner owner, long expectedCredentialEditVersion)
    {
        if (!SamePublicationOwner(owner) || expectedCredentialEditVersion != _credentialEditVersion) return;
        var oldAddress = _serviceAddressDraft; var oldRecipientCleared = _recipientPrivacyCleared; var consent = _consentDraft;
        var tokenChanged = !string.Equals(_accessTokenDraft, string.Empty, StringComparison.Ordinal);
        _accessTokenDraft = string.Empty; _credentialPrivacyCleared = true;
        if (tokenChanged) MarkCredentialDraftChanged();
        var clearedVersion = _credentialEditVersion;
        bool Current() => SamePublicationOwner(owner) && _credentialEditVersion == clearedVersion &&
            string.IsNullOrEmpty(_accessTokenDraft) && _consentDraft == consent &&
            _serviceAddressDraft == oldAddress && _recipientPrivacyCleared == oldRecipientCleared;
        if (tokenChanged)
        {
            if (!Current()) return; OnPropertyChanging(nameof(AccessTokenDraft));
            if (!Current()) return; OnPropertyChanging(nameof(CanCheck));
            if (!Current()) return; OnPropertyChanged(nameof(AccessTokenDraft));
            if (!Current()) return; OnPropertyChanged(nameof(CanCheck));
        }
    }
    private bool ApplyCached(PublicationOwner owner)
    {
        var before = CaptureProviderCopy();
        if (!IsCurrentPublicationOwner(owner)) return false;
        var status = _providerCapabilities.GetCachedStatus();
        return Apply(status, owner, before);
    }

}
