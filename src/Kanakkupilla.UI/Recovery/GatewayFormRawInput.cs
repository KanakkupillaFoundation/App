namespace Kanakkupilla.UI.Recovery;

/// <summary>Exact nonsecret consent draft only. The original address/token are excluded by
/// the existing clearing policy, not inferred absent from storage or supplied by a saved token.</summary>
public sealed record GatewayFormRawInput(bool ConsentDraft, bool CredentialRequired,
    bool RecipientDraftWasPrivacyCleared, bool CredentialDraftWasPrivacyCleared)
{
    public override string ToString() => "GatewayFormRawInput (recipient and credential excluded)";
}
