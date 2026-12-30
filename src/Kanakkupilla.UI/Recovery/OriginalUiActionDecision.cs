namespace Kanakkupilla.UI.Recovery;

// Ordinary product return data. It grants no admission, replay, effect or ACK authority.
internal enum OriginalUiActionDecisionKind { NormalBeforeDomain, DomainReturned, HeldOrUnresolved }
internal sealed record OriginalUiActionDecision(OriginalUiActionDecisionKind Kind);
