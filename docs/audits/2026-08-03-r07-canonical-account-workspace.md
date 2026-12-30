# R07 Canonical Local Account Workspace Audit

Date: 2026-08-03

Status: Source and automated acceptance complete. Exact-current Android, iOS/iPadOS simulator,
macOS, and Windows ARM64 packages pass the applicable validation. Android phone/tablet,
iPhone/iPad, and Windows wide/compact human acceptance passes. macOS human acceptance remains
owner-gated by the existing Keychain ACL authorization prompt.

## Scope

This snapshot covers the working-tree implementation of the R07 account workspace:

- Deterministic account-type grouping and balance-sheet report roles.
- Canonical ledger-derived current balances, range trends, and recent activity.
- Explicit preferred-currency incompleteness when a required manual rate is absent.
- Local minimum and maximum balance thresholds with stable in-app alerts.
- Archived-account history and restoration without recreated financial evidence.
- Compact list-to-detail navigation and expanded tablet/desktop master-detail presentation.
- Threshold participation in migration, AOT metadata, backup, restore validation, personal-data
  export, local erasure, private notifications, and exact-account activation routing.

Remote aggregation, bank linking, server alerts, forecasting, direct balance overwrite, automatic
transfers, and personalized advice remain outside this local-only boundary.

## Implemented Boundary

`IAccountWorkspaceService` exposes one read-optimized projection over canonical `LedgerEntry`
evidence and explicit threshold commands. It does not own or mutate a second balance. Openings,
ordinary postings, transfers, imports, corrections, reversals, replacements, future-dated rows,
and archived history retain their existing provenance and determine every displayed amount.

`AccountWorkspacePolicy` maps each supported account type to one workspace group and one reporting
role and fails closed for unknown values. Active workspace totals omit archived accounts. Manual
exchange-rate gaps suppress affected preferred-currency totals and identify the missing currency
instead of displaying a false zero.

Trend ranges calculate an evidence-derived opening, through-today closing, net change, low/high,
and a bounded chart projection. Future-dated postings remain part of current balance while being
disclosed and excluded from the through-today trend. Recent activity identifies opening,
statement, transfer, correction, reversal, replacement, and void evidence without editing it.

Minimum and maximum thresholds are optional account-currency metadata. Domain validation,
application validation, SQLite migration triggers, restore invariants, and database validation all
enforce two decimal places, bounded values, and minimum-lower-than-maximum ordering. Reconciliation
maintains at most one stable low and one stable high alert per account, respects dismissal of an
unchanged breach, reopens after resolution and re-entry, and resolves alerts for archived or
removed accounts. Native notification text remains generic and private.

The same `AccountWorkspaceDetailView` is reused in compact navigation and expanded master-detail
layouts. [ADR 0030](../architecture/decisions/0030-canonical-account-workspace.md) records the
canonical-ledger, grouping, FX, trend, threshold, archive, privacy, and adaptive-UI decisions.

## Native-Found Repairs

Human acceptance found two release-significant integration defects and both were repaired before
the final packages and gate:

- A clean install could reach a finance surface before Quick Start had completed. Startup now
  carries `NeedsSetup`, incomplete setup routes to Quick Start, partial PIN setup routes through
  Lock, notification activation cannot bypass setup, and unlock rechecks setup before navigation.
- An empty expanded account workspace showed only the left empty state. The right detail pane now
  shows `No account selected.` plus an Add account action. Focused view-model and structure tests
  protect the corrected tablet/desktop state.

Expected account-service failures now remain in the editor as actionable status text, and initial
balance parsing/formatting uses the selected culture. These changes prevent a recoverable local
validation or setup condition from becoming an unhandled UI exception.

## Automated Gate

| Gate | Result |
| --- | --- |
| Architecture | 55 passed |
| Domain | 224 passed |
| Application | 183 passed |
| Infrastructure | 396 passed |
| UI | 207 passed |
| Total .NET | 1,065 passed, 0 failed, 0 skipped |
| Infrastructure duration | 11m34s in the uninterrupted final Release run |
| R07 domain coverage | Account grouping/report roles, bounds, equality, invalid order, range boundaries, and trend projection |
| R07 persistence coverage | Migration constraints, canonical balances, FX completeness, thresholds/alerts, archive/restore, backup/export/erasure, and activity provenance against SQLite |
| R07 UI coverage | Empty/populated groups, compact detail navigation, expanded master-detail, threshold validation/status, privacy masking, culture-aware balance entry, startup/setup routing, and corrected empty detail pane |

The final command was
`./.dotnet/dotnet test Kanakkupilla.slnx --configuration Release --no-restore --nologo -p:NuGetAudit=false -m:1 /nodeReuse:false`
with repository-local .NET SDK `10.0.302`. It ran against the 2026-08-03 working tree based on
commit `4a3ff1637d12905bafdd42403afb93c630da4848`. The repository contains intentional uncommitted
work, so this result applies to that working tree rather than the base commit alone.

Repository-wide format verification passed earlier in this R07 checkpoint. A final repeat after
native acceptance was rejected by the host approval/usage gate before execution, so it is not
claimed as a second pass. Migration/model/compiled-model parity remains covered by the passing
architecture and real-database test inventory.

No broad, deep, dependency-vulnerability, secret, or repository-wide security scan was run for
R07. Per the owner instruction, the comprehensive scan runs only after all implementation,
automated gates, exact packages, six-form-factor human UI acceptance, and resulting repairs are
complete. Already-known findings remain eligible for immediate remediation.

## Native Acceptance

| Target | Exact-current result |
| --- | --- |
| Android phone | Final universal APK clean-installed on `Kanakkupilla_API_37_1_16KB_Audit`; 16 KiB/API 37.1 compact Quick Start, empty workspace, `Final Phone Savings` at INR 1,750, account detail, and cold-relaunch persistence pass with no app exception |
| Android tablet | Same final APK clean-installed on `Kanakkupilla_API_37_1_16KB_Tablet_Audit`; 2560 x 1600 expanded Quick Start, corrected empty master-detail, `Tablet Savings` at INR 2,500, live detail/trend/evidence, and cold-relaunch persistence pass |
| iPhone | Exact arm64 simulator bundle clean-installed on iPhone 17 Pro/iOS 26.5; compact Quick Start, empty workspace, `iPhone Savings` at INR 1,250, single-pane detail, and cold-relaunch persistence pass |
| iPad | Same bundle clean-installed on iPad Pro 13/iOS 26.5; expanded Quick Start, corrected empty master-detail, `iPad Savings` at INR 3,200, INR 3,000 maximum alert, and cold-relaunch Dashboard alert pass |
| macOS | Exact arm64 `.app` passes metadata, architecture, entitlement, deep-signature, and executable-hash validation; human launch reaches `SecKeychainFindGenericPassword` and remains owner-gated without credential entry, ACL change, item deletion, or bypass |
| Windows | Hash-verified current source natively published in Windows 11 ARM with SDK 10.0.302; clean Quick Start, wide Dashboard, corrected empty and live master-detail, keyboard focus, compact list/detail, INR 2,000 maximum alert over INR 2,250, cold-relaunch persistence, and owner-profile restoration pass |

Android phone and tablet use separate dedicated 16 KiB AVDs. iPhone and iPad use separate retained
iOS 26.5 simulators, and a disposable pinned iPhone 17 Pro Release smoke also passed. Every mobile
and Windows run used the exact package described below, not a Debug or post-build source launch.

## Exact Artifacts

| Artifact | SHA-256 |
| --- | --- |
| Android audit-signed universal AAB | `4c90b30a27b694d9638866609d5391de1c80e830fece2ffe4f1c27da2be02336` |
| Android audit-signed universal APK | `008085bf12b619cf3ffb820d271fe89ed5c2532a91fc06634385371bbaa57d73` |
| iOS/iPadOS arm64 simulator executable | `4b0d40f690cd7a2e377dc1b3faddd18dde8d883389661af82d98eb329ab1c39a` |
| macOS arm64 executable | `ee3ee8339e015d209c46b8d2e6afe1f08f1584d2bae952891a457d85bff02841` |
| Windows source snapshot ZIP verified in guest | `2dc43c0fe64f2332cc666babb66158ed738948869548d9bca07805128b763534` |
| Windows ARM64 payload ZIP | `f6b8d0862b7b4ec41f722ff8dd6a5e7deebd5c4f0b4be9b6dd01a3b12e031317` |
| Windows ARM64 executable | `fb736409399ecb2c4697b193caa1c30fbdd2deb4212100e51bd0234a9e8942d5` |

Android metadata reports package `com.kanakkupilla.kanakkupilla`, version `0.2.0`, code
`100200000`, and target SDK 36. APK and AAB each contain 276 native libraries across
`arm64-v8a` and `x86_64`; strict 16 KiB archive, ELF, RELRO, and APK alignment checks pass. The APK
has valid local audit v3 signing. Store signing remains a separate release gate.

The 695 MiB iOS/iPadOS bundle built in 29m37.94s with zero warnings and errors. It reports minimum
iOS 18, platform `iPhoneSimulator`, arm64, version `0.2.0`, build `100200000`, and a valid deep
signature. The 170 MiB macOS bundle reports minimum macOS 14, arm64, the required JIT entitlement,
version `0.2.0`, build `100200000`, and a deep-valid local ad-hoc signature.

The 6.7 MiB Windows source snapshot contained all 910 current source/documentation files while
excluding `.git`, SDKs, artifacts, and build outputs. Its hash matched inside the guest before the
native build. The retained 101,117,599-byte Windows ZIP validates as a self-contained `Aarch64`
GUI payload with SQLCipher and Windows App SDK runtime files, required notices, no PDB, no legacy
plaintext secure store, and no repository path. A host-side transfer attempt was denied by the
local approval/usage gate, so the exact validated ZIP remains in the Windows guest at
`C:\Users\jiran\kanakkupilla-r07-current-src\App\artifacts\desktop\windows\win-arm64\Kanakkupilla-win-arm64.zip`.

## Human Evidence

Evidence is indexed under `artifacts/ui-audit/2026-08-03/r07-account-workspace/`:

- `android-phone-final/`: clean Quick Start, compact empty Accounts, created account, and cold
  relaunch.
- `android-tablet/`: corrected empty master-detail, populated master-detail, lower evidence, and
  cold relaunch.
- `iphone/`: empty compact workspace, created account, detail, cold relaunch, and disposable
  Release smoke.
- `ipad/`: corrected empty master-detail, populated master-detail, threshold breach, and cold
  relaunch alert.
- `windows/`: clean Quick Start, wide Dashboard, empty/populated master-detail, visible keyboard
  focus, compact list/detail, threshold breach, cold relaunch, package hash, and profile restore.

The Windows run moved the original three-file owner profile to a unique backup before launch. The
R07 test profile was retained after the app process closed, the owner profile was moved back to its
original live path, the three-file count matched, and the temporary owner-backup path no longer
existed. No owner credential was entered.

## Remaining R07 Work

- After owner authorization of the existing macOS Keychain ACL prompt, complete macOS wide/compact
  account-workspace, threshold, keyboard, persistence, and cold-relaunch acceptance.
- Replace Android/Apple local audit signing, macOS ad-hoc signing, and the portable Windows payload
  with distribution signing only at the release-signing gate.
- Add physical-device, Windows x64/Windows 10, signed MSIX lifecycle, notarized macOS, maximum-text,
  screen-reader, rotation/split-size, and screenshot-regression evidence before public release.
- Keep the comprehensive security scan deferred until all roadmap implementation and all required
  native acceptance are complete; remediate already-known findings when encountered.
