namespace Kanakkupilla.UI.Recovery;

/// <summary>Nonsecret memory copy. The original typed credential is intentionally excluded;
/// this is not a complete protected unfinished-credential handoff or key-usability evidence.</summary>
public sealed record FxFormRawInput(bool IsLiveEnabled, bool CredentialRequired,
    bool CredentialDraftWasPrivacyCleared)
{
    public override string ToString() => "FxFormRawInput (credential excluded)";
}
