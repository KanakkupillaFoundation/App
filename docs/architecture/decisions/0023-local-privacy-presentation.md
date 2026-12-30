# ADR 0023: Local Privacy Presentation

- Status: Accepted
- Date: 2026-08-02

## Context

Kanakkupilla already prevents financial UI from appearing before local authorization, replaces
sensitive navigation state when the app locks, suppresses Android Recents capture, overlays Apple
inactive-window snapshots, and emits generic local-notification text. A user may still want to
show the app to another person or work in a shared physical space without exposing read-only
financial values.

## Decision

- Settings exposes one optional, local-only `Hide financial amounts` preference. It requires no
  account, network access, subscription, or platform-specific implementation.
- The preference is stored on the encrypted local profile, included in encrypted backup and
  sanitized personal-data export, reset with other presentation preferences, and restored before
  the first financial destination is shown.
- One shared inherited Avalonia property drives every `SensitiveTextBlock`. The control retains its
  bound source value but renders and exposes `Amount hidden` as its accessibility name while the
  preference is enabled. Screen readers therefore do not announce the underlying value.
- Read-only totals, balances, transaction values, planning rows, projections, history, imported
  statement values, alerts, and amount-bearing explanatory text use the shared control. Editable
  amount fields stay visible so users can enter, review, and explicitly confirm a financial write.
- Hiding amounts never changes ledger data, calculations, reconciliation, reports, backups, or
  exports. User-invoked exports intentionally contain the real values and retain their existing
  plaintext/encryption warnings.
- Account names and dates remain visible because the offline schema stores no bank account number,
  card number, bank credential, or remote identifier. A future feature that stores such an
  identifier must add an explicit masked presentation kind before release.
- App lock, recent-app shielding, notification privacy, and hide-amount presentation remain
  independent layers. Disabling one must not weaken another.

## Consequences

The behavior is identical on Android phone/tablet, iPhone/iPad, macOS, and Windows because hosts
inherit the same UI state and controls. New read-only financial surfaces must use
`SensitiveTextBlock`; structural tests guard the principal workflows. Migration
`20260801230238_AddPrivacyPresentationPreference` defaults existing profiles to visible amounts,
so an upgrade never silently changes presentation.
