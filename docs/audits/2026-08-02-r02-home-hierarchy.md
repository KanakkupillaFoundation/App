# R02 Home Hierarchy Audit

Date: 2026-08-02

Status: Source and automated acceptance complete. A later exact-current R03 Windows ARM64 binary
supersedes and passes the corrected R02 Home checks. Android phone/tablet, iPhone/iPad, and macOS
human acceptance remains in progress after an acceptance-found shell Back defect was repaired.

## Scope

This snapshot covers the working-tree implementation of R02 for the offline App Home surface:

- Compact, medium, and expanded first-viewport information hierarchy.
- Net-worth completeness and manual-FX disclosure.
- Accounts, required monthly obligations, budget pace, goal progress, and alerts.
- Local-only drill-downs into the existing canonical feature workspaces.
- Empty, error, incomplete-FX, privacy-masked, keyboard, accessibility, and shell-navigation states.

No recommendation, promotion, account aggregation, payment, network, telemetry, or fabricated
financial value was added.

## Implemented Boundary

Home composes existing dashboard, account, budget, and goal services concurrently. It presents five
named overview actions and adapts them at the shared 600/840-DIP boundaries: compact uses a 2+2+1
grid, medium uses a stable multi-column overview, and expanded uses one scanning row followed by
the setup/completeness band and up to three evidence-backed details. Required obligations use the
canonical monthly obligation calculation; budget and goal summaries use their existing immutable
evidence and FX-completeness contracts. Privacy mode masks values and accessibility names without
hiding nonfinancial state.

[ADR 0025](../architecture/decisions/0025-home-overview-information-hierarchy.md) records the
information, calculation, adaptive-layout, privacy, and navigation decisions.

Human iPhone testing found that a Home drill-down could open Plan without a visible way back on an
Apple host. The shared shell now derives one `CanGoBack` state from shell history, exposes one
localized accessible Back command only for shell-stack navigation, leaves internal feature Back
ownership unchanged, and unsubscribes cleanly. Focused view-model and structure tests cover stack,
internal-only, and disposal behavior.

## Automated Gate

| Gate | Result |
| --- | --- |
| Architecture | 54 passed |
| Domain | 194 passed |
| Application | 172 passed |
| Infrastructure | 371 passed |
| UI | 174 passed |
| Total .NET | 965 passed, 0 failed, 0 skipped |
| Python verifier suites | 26 passed |
| Format | Repository-wide `dotnet format --verify-no-changes` passed |
| Desktop composition | Release build passed with 0 warnings and 0 errors |
| Metadata/content | Release metadata and financial-literacy validators passed |
| Working-tree hygiene | Touched-file `git diff --check` passed; existing CRLF conversion notice only |

## Native Acceptance

| Target | Exact-current result |
| --- | --- |
| Android phone | Pending rerun after the corrected APK rebuild |
| Android tablet | Pending rerun after the corrected APK rebuild |
| iPhone | Pending corrected-bundle rerun; the pre-fix compact Home and Required drill-down rendered cleanly and exposed the missing Back affordance |
| iPad | Pending corrected-bundle run |
| Windows | Superseded by the exact-current R03 ARM64 payload and isolated-profile run: wide and compact Home hierarchy, cards, agenda, privacy masking, cold restart, keyboard focus, and bottom navigation pass |
| macOS | Rebuilt and statically validated; human launch is currently owner-gated by the locked Mac and existing Keychain ACL prompt |

## Exact Artifacts

| Artifact | SHA-256 |
| --- | --- |
| Android signed APK | `b062e866bcc3cfd3eb2d61b615c9428c0672d1a20045a63e0ef49f51b1ddf46a` |
| Android signed AAB | `4b5b07b44cb5fc07a67f6a47a81536a365379dbf24dd9bf84b83674be6ab4aa4` |
| iOS simulator executable | `6fc012c8594b32d482be9366ec2ed65a7f575f2f7daf224bd6fcc6ea1d0ad00b` |
| macOS arm64 executable | `0fdf1d0a91590622e0b95947e1f03c3e1aa9d1f1b2881daa0357e199cb7f3125` |
| Superseding Windows ARM64 source ZIP | `5d412640f0df12d23d36399e75151f7d8706369755e888be544fe746af4fba34` |
| Superseding Windows ARM64 executable | `fb7364d9399ecb2c4697b193caa1c30fbdb2de84212100e51bd0234a9e8942d5` |
| Superseding Windows ARM64 payload ZIP | `2f21c8aeb196d41a4b3624b754e4a6a9009ccb8b7311189d59b861958068d586` |

The Android APK/AAB contain 266 native libraries across `arm64-v8a` and `x86_64`; strict ELF/RELRO
validation and the official 16 KB ZIP-alignment check pass. The iOS simulator bundle validates as
version `0.2.0`, build `100200000`, minimum iOS 18, arm64, 685 MB, and deep-valid. The macOS bundle
validates as version `0.2.0`, build `100200000`, minimum macOS 14, arm64, with deep-valid local
ad-hoc signing. Android uses a local debug certificate for emulator testing only. Distribution
signing is not claimed.

## Evidence Index

R02 evidence is under `artifacts/ui-audit/2026-08-02/r02-home/`:

- `android-phone/` and `android-tablet/`: exact-current replacements pending.
- `ios-iphone/`: pre-fix compact Home and Required drill-down that exposed the shell Back defect;
  corrected replacements pending.
- `ios-ipad/`: corrected compact/expanded and Back-navigation evidence pending.
- `windows/`: pre-fix expanded Home evidence is retained for history. The later exact-current
  corrected evidence is under `artifacts/ui-audit/2026-08-02/r03-agenda/windows/` and covers wide
  and compact Home, keyboard focus, privacy masking, cold restart, and owner-profile restoration.

An accidental launcher capture produced during the post-reboot Android renderer failure is named
`environment-renderer-failure-launcher.*` and is not acceptance evidence.

## Remaining R02 Work

- Complete exact-current Android phone/tablet Home, drill-down, shell Back, native Back, adaptive,
  and accessibility-tree acceptance.
- Complete exact-current iPhone/iPad Home, drill-down, and shell Back acceptance.
- Retry macOS human acceptance after owner unlock/Keychain approval; retain static validation if the
  owner does not approve the prompt.
- Replace every pending row and stale pre-fix screenshot before marking R02 complete.
