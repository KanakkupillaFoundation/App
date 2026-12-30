# Release Evidence Record

Copy this template to a versioned release record. Do not edit a signed historical record; add a
new addendum that links to it.

## Identity

| Field | Value |
| --- | --- |
| Version/build | |
| Commit/tag | |
| Clean checkout | Yes / No |
| Evidence date (UTC) | |
| Release Owner | |
| Changelog/schema compatibility reviewed | |

## Toolchains

Record exact .NET SDK/workload set, Java/JDK, Android SDK/NDK/build tools, Xcode/SDK, macOS host,
Windows SDK, package-manager lock state, and CI run links.

## Artifacts

| Platform/artifact | Architecture | Size | SHA-256 | Signature/provenance | Validator result |
| --- | --- | --- | --- | --- | --- |
| Android APK/AAB | | | | | |
| iOS/iPadOS archive | | | | | |
| macOS package | | | | | |
| Windows package | | | | | |

Attach SBOMs, checksums, build provenance, signing certificate identity, notarization/store
validation, and reproducibility comparison. Never attach private signing material.

## Automated Gates

- [ ] Restore uses locked/controlled dependency sources.
- [ ] Compiler, analyzers, formatting, unit, integration, architecture, and package tests pass.
- [ ] Secret, dependency-vulnerability, and license scans pass or have reviewed exceptions.
- [ ] SBOM and provenance are generated from the final artifacts.
- [ ] Database migrations, backup corruption, restore rollback, and offline-denial suites pass.
- [ ] Performance, reliability, screenshot, and accessibility suites pass.

## Platform Matrix

For every device/OS/runtime record clean install, upgrade, setup, CRUD, restart, offline operation,
lock/privacy, backup/restore, export/share, notification deep link, erase, orientation/window tiers,
maximum text, keyboard/pointer/touch, screen reader, errors, and evidence paths.

For upgrades, record the external/manual update owner, unfinished-input disposition
(explicitly resolved / acknowledged protected Save or handoff / postponed), and original save
producer settlement before close/replacement. Unknown or unsettled submission requires postponement;
empty drafts, busy flags, timeout, process exit, and a DB-only backup are insufficient.

| Platform/device | OS/build | Artifact hash | Result | Evidence |
| --- | --- | --- | --- | --- |
| Android phone | | | | |
| Android tablet | | | | |
| iPhone | | | | |
| iPad | | | | |
| macOS | | | | |
| Windows ARM64 | | | | |
| Windows x64 | | | | |

## Security And Privacy

- [ ] Threat model and MASVS review match the final binary.
- [ ] Permissions, entitlements, privacy manifest, Data Safety, and App Privacy answers agree.
- [ ] Key/PIN/backup secrets do not appear in logs, exports, caches, temporary files, or artifacts.
- [ ] App-switcher and notification previews reveal no sensitive information.
- [ ] Git history and package contents contain no credentials, signing keys, private requirements,
      internal URLs, or private household data.
- [ ] Data-loss recovery and release rollback drills pass.
- [ ] Whole-profile preservation separately covers DB PIN hash/security flags, the device encryption
      key, FX key/configuration, Gateway bearer/address/consent, and actual native references.
      A portable DB-only backup is not a complete baseline; unknown/unsupported readers refuse
      without overwriting saved state. Record outcomes, never secret values.
- [ ] Update rollback preserves later credential rotations and current key/native references rather
      than rewinding external stores.
- [ ] Historical DB restore is explicitly authorized and recovery-password-authenticated; record
      the restored PIN policy, fresh startup policy read/required authentication, and failure consent.

Current restore disables FX updates and Gateway consent before backup authentication/staging.
A failed attempt may leave optional services disabled; device-owned credentials are retained.
This behavior is distinct from update rollback. Ordinary lock/background privacy clearing and
transient unlock PIN behavior remain unchanged.

Personal preview remains **NOT READY** while Source work is open; tests and end verification
are deferred. This template records evidence, not installation authorization.

## Known Risks And Exceptions

List every accepted deviation with severity, rationale, compensating control, owner, expiry/review
date, and tracking issue. An unresolved critical/high security or data-loss risk blocks release.

## Sign-Off

| Role | Reviewer | Decision | Date | Evidence/notes |
| --- | --- | --- | --- | --- |
| Release Owner | | | | |
| Product Owner | | | | |
| Security Reviewer | | | | |
| Accessibility Reviewer | | | | |
| Android Reviewer | | | | |
| Apple Reviewer | | | | |
| Windows Reviewer | | | | |
