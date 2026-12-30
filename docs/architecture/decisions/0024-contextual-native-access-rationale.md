# ADR 0024: Contextual Native Access Rationale

- Status: Accepted
- Date: 2026-08-02

## Context

Kanakkupilla uses native notification authorization, biometric authentication, and system document
pickers. The previous notification flow already explained private local reminders before the system
prompt, but it was implemented only inside Settings. Biometric opt-in and picker workflows did not
share the same cancellation, accessibility, lifecycle, or test contract. Future contributors could
also add a camera, photo, microphone, location, or broad-storage permission without a consistent
product decision.

Android recommends asking in context, permitting cancellation of educational UI, and degrading
gracefully after denial. Apple likewise says to request protected access only when a feature clearly
needs it and generally not at launch. Avalonia's storage provider delegates selection to native
pickers; on sandboxed platforms the chosen item is the scoped access grant rather than permission to
scan user storage.

## Decision

- The root Avalonia shell owns one `INativeAccessRationaleState`. Native access is requested only
  after an explicit feature action; startup, navigation, refresh, and background reconciliation may
  inspect existing status but never show a native authorization prompt.
- Only one rationale may be active. The rest of the app is disabled while it is visible, the
  continue action receives keyboard focus, Escape/system Back cancels it, and backgrounding,
  inactivity lock, or sensitive-navigation replacement cancels the pending operation.
- Copy states what happens next, why it is needed, what remains local, and what cancellation means.
  It uses the active localization resources with readable English fallback and names Android,
  iOS/iPadOS, macOS, or Windows where the system boundary matters.
- A purpose accepted during the current process is not repeated for every explicit action. A
  retryable Android denial is the exception: the rationale is shown again before another system
  request. A Settings-required denial never invokes the native request API again; UI explains that
  the user must change the operating-system setting and provides an explicit status recheck.
- Notification authorization distinguishes `NotDetermined`, retryable `Denied`,
  `SettingsRequired`, `Authorized`, `Provisional`, and `Unsupported`. Android uses
  `ShouldShowRequestPermissionRationale` to distinguish retry from Settings. Apple and Windows
  denied states require Settings.
- Biometric rationale is attached to explicit opt-in in Quick start and Settings. The native
  fingerprint/face prompt remains attached to the explicit unlock action. Kanakkupilla receives
  only success/cancellation; the operating system retains biometric data and PIN fallback.
- Every `IUserFileService` operation passes through one `RationaleGatedUserFileService`. Each
  request declares whether it is backup save/restore, plaintext personal-data export, statement
  import, or report export. The system picker remains the authority that grants access to the one
  selected source or destination. Canceling before or inside the picker performs no mutation.
- Camera, photo-library, microphone, location, media-library, and broad external-storage
  permissions are absent from v1 packages. A future feature must add a separate ADR, threat-model
  update, manifest/privacy declaration, contextual copy, denial matrix, accessibility acceptance,
  and platform runtime evidence before adding any such permission.

## Consequences

The shared rationale state is presentation-only and session-only; it stores no finance data and
does not replace native authorization status. Platform adapters remain responsible for truthful OS
status, while application coordination decides whether scheduling can proceed. New native-access
workflows must declare a purpose and reuse this gate rather than adding page-specific dialogs.

The current implementation has automated coverage for no-prompt startup state, continue/cancel,
single-active-request enforcement, once-per-session acknowledgement, forced retry rationale,
background cancellation, notification denial transitions, biometric opt-in, picker decoration, and
absence of unused sensitive permissions. Human screen-reader copy review and minimum-baseline
physical-device denial matrices remain release evidence.

## References

- [Android runtime permission workflow](https://developer.android.com/training/permissions/requesting)
- [Apple Human Interface Guidelines: Privacy](https://developer.apple.com/design/human-interface-guidelines/privacy/)
- [Avalonia storage provider](https://docs.avaloniaui.net/docs/services/storage/storage-provider)
- [Avalonia storage bookmarks and scoped access](https://docs.avaloniaui.net/docs/services/storage/bookmarks)
- [Windows app notification settings](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.windows.appnotifications.appnotificationsetting)
