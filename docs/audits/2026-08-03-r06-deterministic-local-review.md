# R06 Deterministic Local Statement Review Audit

Date: 2026-08-03

Status: Source and automated acceptance complete. Exact-current Android, iOS/iPadOS simulator,
macOS, and Windows ARM64 packages pass the applicable static validation. Windows wide/compact
human acceptance passes. Android phone/tablet, iPhone/iPad, and macOS human acceptance remains
pending.

## Scope

This snapshot covers the working-tree implementation of the first R06 review boundary:

- A profile-scoped queue for imported statement rows that have not yet received a review decision.
- Deterministic local merchant aliases for category and label suggestions.
- Visible match, no-match, and ambiguity reasons with no score or model claim.
- Explicit individual apply, selected bulk apply, dismiss, latest-decision undo, and alias
  enable/disable actions.
- Two-stage confirmation before individual or bulk financial-history changes.
- Canonical append-only transaction corrections rather than direct transaction mutation.
- Immutable review decisions, encrypted backup/restore validation, personal-data export, and local
  erasure coverage.
- Compact one-column and wider review-workspace layouts.

Remote categorization, telemetry, networking, probabilistic scoring, background mutation, automatic
application, merchant enrichment, and shared/cloud alias learning are outside this boundary.

## Implemented Boundary

`IStatementReviewService` exposes one local-only queue and explicit commands for individual apply,
selected bulk apply, dismiss, undo latest, and alias activation. A suggestion never changes a
transaction until the user confirms it. Bulk apply validates the complete selection before writing
and rolls back the entire operation if any selected row no longer has a valid suggestion.

The matcher normalizes text with Unicode compatibility normalization, invariant uppercase, and
deterministic letter/digit token boundaries. It requires the same transaction type and a complete
phrase, selects the longest matching alias, and refuses equally specific ambiguity instead of
guessing. Every row exposes a literal reason when a local alias matched, when no active alias
matched, when source text is unavailable, or when the result is ambiguous.

Applying a changed category or label set uses the existing append-only correction/reversal/
replacement contract. The original statement reference remains attached to the current canonical
transaction. Review decisions are database-immutable. Undo writes the compensating canonical
correction required to restore the prior category/labels, while undoing a dismissal reopens the row
without changing financial history. Disabling an alias affects future suggestions only and leaves
existing transactions and decisions unchanged.

Migration `20260802170118_AddMerchantReviewQueue` adds the profile-owned alias and review-decision
tables as the 31st migration. The EF compiled model, migration snapshot, database invariants,
backup/restore, personal-data export, and delete-local-data order include the new records.

[ADR 0029](../architecture/decisions/0029-deterministic-local-statement-review.md) records the
deterministic matching, local-only ownership, ambiguity, confirmation, append-only correction,
bulk atomicity, and undo boundaries.

## Automated Gate

| Gate | Result |
| --- | --- |
| Architecture | 54 passed |
| Domain | 202 passed |
| Application | 181 passed |
| Infrastructure | 388 passed |
| UI | 190 passed |
| Total .NET | 1,015 passed, 0 failed, 0 skipped |
| Focused R06 infrastructure | 6 passed, including mixed-validity bulk rollback |
| Formatting | Repository-wide `dotnet format --verify-no-changes --no-restore` passed |
| EF model parity | `dotnet ef migrations has-pending-model-changes` reported no pending changes |
| Working-tree whitespace | `git diff --check` passed apart from already-known CRLF notices |
| Matcher coverage | Unicode/punctuation/whitespace vectors, longest complete phrase, transaction type, partial-word rejection, ambiguity, missing source, and no-match reasons pass |
| Service coverage | Migration preservation, apply/alias/bulk/undo, dismiss/reopen, atomic rollback, decision immutability, export, and erasure pass against SQLite |
| UI coverage | Queue navigation, reasons, suggestions, history, aliases, two-stage individual/bulk confirmation, dismiss, and undo commands pass |

The exact full test command was `NuGetAudit=false dotnet test Kanakkupilla.slnx --no-restore`
using .NET SDK `10.0.302` on the 2026-08-03 working tree based on commit
`4a3ff1637d12905bafdd42403afb93c630da4848`. The repository contains intentional uncommitted work,
so this result applies to that working tree and is not a claim about the base commit alone.

No new broad, deep, dependency-vulnerability, secret, or repository-wide security scan was run for
this checkpoint. Per the owner-approved sequencing rule, the comprehensive scan runs only after all
planned implementation, automated gates, exact package validation, six-form-factor human UI
acceptance, and resulting repairs are complete. Already-known findings remain eligible for immediate
remediation.

## Native Acceptance

| Target | Exact-current result |
| --- | --- |
| Android phone | Exact-current universal APK/AAB built and passed metadata, archive, 16 KiB alignment, ELF, and RELRO checks; install and human compact-flow acceptance pending owner approval |
| Android tablet | The same exact-current adaptive APK/AAB is statically valid for both required ABIs; install and human expanded-flow acceptance pending owner approval |
| iPhone | Exact-current arm64 simulator package built and statically validated; install and human compact-flow acceptance pending owner approval |
| iPad | The same exact-current adaptive simulator package is statically valid; install and human expanded-flow acceptance pending owner approval |
| macOS | Exact-current arm64 `.app` built and statically validated; human UI remains owner-gated by the existing Keychain ACL prompt |
| Windows | Exact-current self-contained ARM64 GUI payload passes native validation and isolated-profile wide/compact R06 human acceptance |

## Exact Artifacts

| Artifact | SHA-256 |
| --- | --- |
| Android audit-signed universal AAB | `936c3d2d0a62437f1f4e00fc63480e37a28a8881dbeaae3232c056f9bdf3fb06` |
| Android audit-signed universal APK | `dd80a58b58c1f62f39e8ba04b9cb98ef954238d2d16b814a747b176c908b9946` |
| macOS arm64 executable | `25731c1ca585c734e4cc05c8b83d68f193656f992c38177316f3f512c16581cd` |
| iOS/iPadOS arm64 simulator executable | `483030f1fd8441625146291585e36fae97c3d005266f15cb56572a5af85c5d36` |
| Windows source snapshot ZIP verified in guest | `bf611efac939c02b7a0e0d25dec7b0e0d1215e19b00f9e8d5f1c99e7fa15bb82` |
| Windows ARM64 payload ZIP | `74ae327f9442aa9de94d5834679595812fec4e6148feca8420749f1b829834f9` |
| Windows ARM64 executable | `fb7364d9399ecb2c4697b193caa1c30fbdb2de84212100e51bd0234a9e8942d5` |

The Android Release built with 0 warnings/errors. APK and AAB each contain 276 native libraries
across `arm64-v8a` and `x86_64`; strict 16 KiB native alignment, ELF/RELRO validation, and official
APK ZIP alignment pass. Metadata reports package `com.kanakkupilla.kanakkupilla`, version `0.2.0`,
code `100200000`, target SDK 36, and predictive Back enabled. The AAB publication validator rejects
only the intentional local debug certificate because `AndroidKeyStore=false`; this is an audit
install, not a store-signed publication artifact.

The 170 MiB macOS bundle built with 0 warnings/errors in 21.62 seconds and validates as version
`0.2.0`, build `100200000`, minimum macOS 14, arm64, and deep-valid local ad-hoc signing. Runtime
human acceptance remains gated by the existing Keychain item ACL prompt; no credential, ACL, or
item was changed.

The 692 MiB iOS/iPadOS arm64 simulator bundle built with 0 warnings/errors in 30m46.25s. The strict
Apple validator reports bundle `com.kanakkupilla.kanakkupilla`, version `0.2.0`, build `100200000`,
minimum iOS 18, platform `iPhoneSimulator`, valid on-disk signing, and a satisfied designated
requirement. Its executable SHA-256 was independently reproduced after validation. Simulator
installation and launch were not attempted because replacement native runtime testing remains an
explicit owner-approval gate.

The Windows source snapshot was independently SHA-256 verified inside the Windows 11 ARM guest
before .NET SDK `10.0.302` natively published it. The retained 101,124,763-byte ZIP validates as a
272 MiB `Aarch64` GUI payload with SQLCipher and required runtime/notices files, no PDB, no plaintext
secure-storage file, and no repository path.

## Windows Human Acceptance

Testing used the exact guest-built R06 payload and an isolated profile seeded with the retained R05
OFX scenario. The original owner profile was backed up before the run. The test verified:

- Transactions exposes the review queue and the wide queue shows both imported OFX rows with
  source/date/type/private amount/current values.
- Copy identifies deterministic local aliases, exposes match reasons, and states that no change
  occurs until confirmation.
- A no-match row says that no active local alias matched; Apply remains disabled until category or
  labels differ.
- An individual review changed `R05-EXPENSE` from `Other` to `Food & Dining`, added label
  `reviewed`, and saved alias `Local expense` only after two explicit confirmation stages.
- History records the applied decision and alias reason. The transaction history preserves the
  statement reference and shows append-only correction, reversal, replacement, and correction
  reason evidence.
- A later OFX 2.x row named `R06-LOCAL-EXPENSE-1` imported through the native picker with exact INR
  60 opening, INR 15 debit, and INR 45 closing reconciliation.
- The later row automatically suggested `Food & Dining` plus `reviewed` with an explicit
  whole-phrase reason. Selected bulk apply required a second confirmation and applied exactly one
  selected suggestion.
- Undo latest restored that row to `Other` with no labels and recorded correction evidence.
- Disabling the alias changed its action to Enable, left existing transactions unchanged, and
  removed the future-row suggestion.
- A forced 500 x 900 window passed collapsed navigation, stacked search/actions, one-column
  category/labels, aligned private amounts, scrolling, visible keyboard focus, and no clipping or
  overlap.

The exact app process was stopped after testing. The live owner profile was restored and its three
file fingerprints matched the pre-run backup. The isolated R06 test profile was retained. No owner
credential was entered. Evidence is indexed under
`artifacts/ui-audit/2026-08-03/r06-review/windows/`.

## Required Human Matrix

- Android phone: install the exact APK and verify compact queue/search, native Back, IME, safe areas,
  rotation, maximum text, explicit individual/bulk confirmation, append-only history, undo, alias
  disable, restart persistence, and no clipping.
- Android tablet: verify the expanded queue, resize/rotation, keyboard, pointer, focus, maximum text,
  selected bulk behavior, transaction-history refresh, undo, and alias lifecycle.
- iPhone: verify compact safe areas, VoiceOver names/states, Dynamic Type, Back, confirmation privacy,
  persistence, append-only correction, undo, and alias lifecycle.
- iPad: verify expanded and split-size reflow, hardware keyboard, pointer, focus, Dynamic Type,
  selected bulk behavior, history refresh, undo, and alias lifecycle.
- macOS: after owner authorization of the existing Keychain ACL prompt, verify wide/compact resize,
  keyboard, focus, confirmation privacy, persistence, append-only history, undo, and alias lifecycle.
- Re-run affected automated and exact-package gates after repairing any native finding.

## Remaining R06 Work

- Complete Android phone/tablet, iPhone/iPad, and macOS human acceptance with immutable exact-binary
  evidence before marking R06 fully accepted.
- Replace local Android/Apple audit signing and the portable Windows payload with distribution
  signing only at the release-signing gate.
- Keep the comprehensive repository security scan deferred until all roadmap implementation and
  native acceptance are complete; remediate any already-known finding immediately if encountered.
