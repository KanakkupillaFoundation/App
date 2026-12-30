# App Threat Model

Status: Release-controlled living document  
Last reviewed: 2026-10-03 (source boundaries; release verification pending)

## Scope

This model covers the open-source, local-first Kanakkupilla App on Android, iOS, iPadOS, macOS, and
Windows, including its two separate optional connections: direct ExchangeRate-API updates
([ADR 0038](../architecture/decisions/0038-optional-cached-exchange-rates.md)) and explicit gateway
capability discovery ([ADR 0039](../architecture/decisions/0039-optional-gateway-capability-connections.md)).
Both are disabled by default; local financial workflows remain independently usable offline.
This is a source-boundary model, not current platform or release acceptance. The private website
and Server deployment, future inference, synchronization and other service operations require
their own threat models; the public client has no private Server project dependency.

## Protected Assets

| Asset | Location | Primary protection |
| --- | --- | --- |
| Financial database | App-private storage | SQLCipher and platform-wrapped random database key |
| Database key | Android Keystore envelope or Apple Keychain | OS access control and app sandbox |
| Exchange-rate key, consent and cache | Separate native secure-storage entry | Device-owned protection; excluded from financial backups and exports; cached public quotes retain disclosed provenance |
| Gateway address, token and consent | Separate versioned native secure-storage entry | Device-owned protection; excluded from financial backups and exports; saved secrets and raw addresses never return to presentation |
| PIN verifier | Encrypted database | Versioned Argon2id hash with random salt |
| Backup | User-selected file | Versioned authenticated encryption and recovery password |
| Reports and exports | User-selected destination | Explicit native save action and OS destination controls |
| Audit records | Encrypted database | Profile ownership and database integrity checks |
| App screenshots | Display compositor and app switcher | Lock lifecycle, Android Recents suppression, Apple inactive-window privacy shield, and optional in-app amount hiding |
| Notification text | OS notification service | Generic native payloads contain no names, balances, amounts, or due details |
| Logs and diagnostics | OS logging | No secrets should be logged; final leakage testing remains required |

## Adversaries

| Adversary | Relevant capability | Release position |
| --- | --- | --- |
| Casual device user | Opens an unattended unlocked device | PIN/biometric lock and lifecycle relock mitigate access |
| Nearby observer | Views an authorized screen in a shared physical space | User-invoked amount hiding replaces read-only values visually and for accessibility |
| Lost-device finder | Possesses a locked or unlocked device | OS lock, app lock, sandbox, Keychain/Keystore, and SQLCipher reduce exposure |
| Malicious local app | Attempts cross-app file or key access | Platform sandbox and private storage are trusted boundaries |
| Backup thief | Copies a `.kpbackup` file | Authenticated encryption and recovery-password derivation protect content |
| Import attacker | Supplies malformed or hostile backup content | Bounded parser, authentication, schema checks, and restore invariants reject it |
| Malicious dependency or contributor | Introduces exfiltration or weakens controls | Review, dependency audit, secret scanning, and reproducible builds are required |
| Hostile or compromised configured service | Returns malformed metadata, stalls, redirects or attempts credential disclosure | HTTPS validation, no redirects/cookies, bounded input and operation ownership, fixed errors, and no financial-data request payload |
| Root/jailbreak attacker | Controls or instruments the OS | Outside the supported security assurance boundary |

## Trust Boundaries

| Boundary | Trusted responsibility | Required validation |
| --- | --- | --- |
| Shared UI to native host | Lifecycle, picker, biometric, notification, secure-storage calls | Contextual rationale, truthful status, cancellation, platform integration, and human runtime tests |
| App process to Keychain/Keystore | Key isolation and access policy | Native policy tests and device/runtime evidence |
| App process to SQLCipher | Database confidentiality and integrity | Wrong-key/open tests and encrypted-file inspection |
| App to native file picker | User-selected source/destination | Cancellation, replacement warning, and atomic restore tests |
| App sandbox to OS backup/transfer | No implicit database/key migration | Manifest inspection and OEM acceptance |
| App to native notifications | Minimal, non-sensitive preview content | Consent, scheduling, cancellation, restart reconciliation, delivery, and deep-link acceptance |
| App to ExchangeRate-API | Separate opt-in direct indicative-rate request | Protected replaceable key, shared dated cache, bounded retry/backoff, no financial uploads, and manual offline fallback |
| App to optional gateway | Explicit authenticated HTTPS capability-only request | Public v1 protocol, protected consent/token, hostile-response bounds, fixed errors, actual-operation ownership and no provider activation |
| App to later service operations | No current inference, sync or generic proxy operation | Separate accepted protocol, consent, privacy and abuse threat model before integration |

## Optional Connection Controls

The two credentials and consents are independent. An exchange-rate key is not a gateway token.
Neither connection sends ledger, account, transaction, balance, prompt, profile or device identifiers.
Services receive their configured credential and ordinary connection metadata, including an IP
address. Gateway discovery returns metadata only; it cannot enable a provider or financial write.
No model weights, model download or inference feature is included.

Gateway construction, startup, foreground, unlock and local navigation start no request or native
configuration read. Explicit load/save/disable/forget actions may access protected storage; saving
starts no request. Explicit Check connection uses HTTPS with normal OS certificate validation, no
user-info/query/fragment in the configured address, no redirects, cookies, TLS bypass or automatic
retry. The response is limited to 32 KiB, 32 capabilities and the exact versioned typed states;
the full HTTP operation has a 15-second deadline. Raw addresses, tokens, bodies and exception
messages are not logged. The separate FX adapter retains its own cache and backoff contract.

Protected configuration is read lazily off the UI thread, with a two-second caller wait. Native
calls have no cancellation contract: a deadline cannot free the actual serialization gate or
invent a completed write. Concurrent HTTP checks share owned work; a caller cancellation cannot
cancel another caller's request. Ownership remains until actual settlement, even if a response
deadline expires. Configuration, lifecycle, visit and data-generation changes invalidate obsolete
results. Unknown configuration cannot overwrite saved settings, and optional work holds no local
finance persistence gate.

Restore and preference reset disable optional-service consent before database mutation; erase
removes the protected entry first. A protected failure, unknown state or timeout blocks the next
database mutation. Completed protected cleanup is not rolled back if the later database action
fails. Backups restore neither connection's credentials or consent; see [the privacy notice](../../PRIVACY.md).

## Rooted And Jailbroken Devices

The App does not attempt to detect or block rooted/jailbroken devices in v1. Such detection is
evadable and must not be presented as a security boundary. The app continues to use platform and
cryptographic controls, but devices with a compromised OS are outside the supported confidentiality
assurance. Documentation and support responses must state this limitation without claiming perfect
prevention.

## Security Invariants

- Sensitive data is not queried or rendered before app authorization.
- A secure-storage error never generates a replacement key for an existing database.
- Every backup payload and key envelope is authenticated before restore mutation.
- Restore either completes atomically or retains the previous local database.
- Transaction and recurrence writes enforce profile ownership and ledger invariants.
- App-private data is excluded from automatic Android cloud and device transfer.
- Android Recents and Apple app-switcher previews do not contain the active financial interface.
- Hide-amount mode changes presentation only; it does not mutate finance records, calculations, backups, reports, or exports, and assistive technology receives the non-sensitive replacement text.
- Native permission prompts and document pickers follow an explicit user action and a cancelable
  shared rationale; startup/status refresh never requests access, and background or lock cancels a
  pending rationale.
- Document pickers grant access only to a user-selected source or destination. Production packages
  request no unused camera, photo, microphone, location, media, or broad-storage permission.
- Local workflows require no internet, gateway account or model. Android internet permission
  supports only the two accepted optional adapters; source allowlists and final package/native
  verification must establish that boundary, without asserting a blanket no-permission policy.
- Logs, exceptions, screenshots, exports, and test artifacts must not contain encryption keys,
  recovery passwords, PINs, or private financial values unless synthetic and explicitly controlled.

## Residual Risks

- Database-key release is not yet cryptographically bound to every app PIN/biometric unlock.
- Physical-device app-switcher capture timing still requires final Android phone/tablet and iPhone/iPad validation.
- Physical-device protected-data, enrollment-change, low-memory, and forensic leakage testing is
  still required.
- The Android migration-only AndroidX reader remains until the supported upgrade window closes.
- A signed and thinned Apple distribution archive has not completed store validation.
- Optional connection source review does not establish native secure-storage behavior, complete
  network-denial evidence, TLS/provider acceptance or hostile-input resilience. Those affected
  automated and platform checks remain required before release.

## Review Triggers

Maintainers must review and update this model when a release changes authentication, secure
storage, database schema or encryption, backup/import/export, notifications, permissions,
dependencies with native code, analytics, networking, cloud synchronization, or server identity.
The release checklist must record the reviewer, commit, changed boundaries, new evidence, accepted
residual risks, and follow-up owner.
