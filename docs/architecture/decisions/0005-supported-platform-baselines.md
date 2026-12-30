# ADR 0005: Supported Platform Baselines

- Status: Accepted
- Date: 2026-07-19
- Owners: App maintainers

## Context

Kanakkupilla needs one explicit support promise for native APIs, package metadata, CI, tests, and
contributor setup. Framework support tiers and store requirements can change independently of the
App.

## Decision

Offline v1 supports:

| Platform | Minimum supported release |
| --- | --- |
| Android | Android 12 / API 31 |
| iOS | iOS 18 |
| iPadOS | iPadOS 18 |
| macOS | macOS 14 Sonoma |
| Windows | Windows 10 22H2 |

- iPhone and iPad use the same iOS host and feature set, with adaptive layouts selected by actual
  available size rather than device-name checks.
- macOS and Windows use the shared Desktop host with native packaging and secure-storage adapters.
- A minimum version is a release promise only after the primary acceptance suite passes on that
  baseline. Testing only the newest OS does not prove the minimum.
- iOS/iPadOS 18 is deliberately retained as a compatibility baseline while it is outside
  Avalonia's highest current support tier. This is a documented deviation and a release blocker
  until physical or representative baseline evidence passes.
- Android may target a newer SDK than its minimum. Store target deadlines are reviewed before
  each release and do not silently change the supported minimum.
- The current verified matrix, toolchain tuple, and outstanding evidence live in
  `docs/platforms/support-matrix.md`; this ADR changes only through explicit review.

## Consequences

- Code using newer native APIs requires availability guards and fallback behavior.
- CI and release evidence must cover minimum and current platform versions where the toolchain
  permits it.
- Raising a minimum requires user-impact analysis, migration/recovery guidance, release notes, and
  an ADR that supersedes this one.

## Verification

- Architecture tests compare mobile project metadata and public support documentation.
- Native package validators inspect minimum versions and platform declarations.
- Human release evidence covers phone, tablet, iPad, compact/wide desktop windows, enlarged text,
  and native input conventions.
