# R04 Local Fast Capture Audit

Date: 2026-08-02

Status: Source and automated acceptance complete. Exact-current Android, iOS/iPadOS simulator,
macOS, and Windows ARM64 packages pass static validation. Windows wide/compact human acceptance
passes; Android phone/tablet, iPhone/iPad, and macOS human acceptance remains pending.

## Scope

This snapshot covers the working-tree implementation of R04 for the offline App:

- Expense, income, and transfer segmented modes over the existing canonical transaction service.
- Direct keyboard amount entry and a bounded decimal calculator with stable keypad dimensions.
- Safe per-user account/category defaults learned only after a confirmed successful transaction.
- At most 24 explicitly named local templates that populate, but never submit, the form.
- Progressive date, note, tags, split, and correction details.
- A private two-stage review where leaving or choosing `Keep editing` writes nothing.
- Compact single-column and expanded two-column layouts with keyboard navigation and full-width
  compact actions.
- Backup, restore validation, personal-data export, preference reset, and erasure coverage for the
  new local preference rows.

No second ledger, bank connection, payment initiation, network dependency, automatic posting,
merchant inference, telemetry, or fabricated financial value was added.

## Implemented Boundary

`ITransactionCaptureService` validates and orchestrates local defaults/templates. It never owns a
financial write. `ITransactionService` remains the only manual transaction and append-only
correction boundary. Template application only fills the form; the first review action only
validates; the second explicit confirmation is the sole path that can call the canonical service.

Defaults exist only after a successful local transaction and are isolated by user and transaction
type. Template/default references must point to owned active accounts, use approved categories, and
preserve same-currency transfer constraints. A preference persistence failure after a successful
ledger commit cannot turn that commit into an apparent failure and invite a duplicate retry.

Migration `20260802123949_AddTransactionFastCapture` adds bounded user-owned preference tables with
ownership foreign keys, unique case-insensitive template names, positive-amount and shape checks,
and account-delete cascades. The migration snapshot and AOT compiled model carry the same shape.

[ADR 0027](../architecture/decisions/0027-local-fast-transaction-capture.md) records the canonical
write, calculator, safe-default, template, review, adaptive-layout, and data-lifecycle decisions.

## Automated Gate

| Gate | Result |
| --- | --- |
| Architecture | 54 passed |
| Domain | 194 passed |
| Application | 181 passed |
| Infrastructure | 377 passed |
| UI | 184 passed |
| Total .NET | 990 passed, 0 failed, 0 skipped |
| Formatting | Repository-wide `dotnet format --verify-no-changes --no-restore` passed |
| Working-tree whitespace | `git diff --check` passed apart from already-known CRLF notices |
| R04 service/persistence coverage | Ownership, active-account/category/currency validation, template cap/name uniqueness, defaults-after-success, preference-failure isolation, migration, export, backup/restore validation, reset, and erasure pass |
| R04 interaction coverage | Calculator and keyboard amount entry, template no-write/apply behavior, progressive details, private review, keep-editing no-write, second-confirmation canonical write, correction, and adaptive layout pass |

The exact full test command was `dotnet test Kanakkupilla.slnx --no-restore` using .NET SDK
`10.0.302` on the 2026-08-02 working tree based on commit
`4a3ff1637d12905bafdd42403afb93c630da4848`. The repository contains intentional uncommitted work,
so this result applies to that working tree and is not a claim about the base commit alone.

No new broad, deep, dependency-vulnerability, or repository-wide security scan was run for this
checkpoint. Per the owner-approved sequencing rule, the comprehensive scan runs only after all
roadmap implementation, exact package validation, six-form-factor human UI acceptance, and repairs
are complete. Already-known findings remain eligible for immediate remediation.

## Native Acceptance

| Target | Exact-current result |
| --- | --- |
| Android phone | Exact-current universal APK/AAB built and statically validated; install and human compact-flow acceptance pending |
| Android tablet | The same exact-current adaptive APK/AAB is statically valid for both required ABIs; install and human expanded-flow acceptance pending |
| iPhone | Exact-current arm64 simulator bundle built and statically validated; install and human compact-flow acceptance pending |
| iPad | The same exact-current adaptive simulator bundle is statically valid for iPadOS; install and human expanded-flow acceptance pending |
| macOS | Exact-current arm64 `.app` built and statically validated; human UI remains owner-gated by the existing Keychain ACL prompt |
| Windows | Exact-current self-contained ARM64 GUI payload passes native validation and isolated-profile wide/compact R04 human acceptance |

## Exact Artifacts

| Artifact | SHA-256 |
| --- | --- |
| Android audit-signed universal APK | `631b7a7be1df343122d86fdf5c74cfba9ffe927fa6fc30ce492bece81c35d3cc` |
| Android audit-signed universal AAB | `253e1f8f003a3b2f562a166c13c1646c4e35d5515b561deedeba3243f30e87df` |
| macOS arm64 executable | `df980fa97f7caf69be8fc70b4c6f147ba2d967cb970573421ddd2239bb8d2d08` |
| iOS/iPadOS arm64 simulator executable | `9b574795b133606825c9631a7c5aa1ea46a2308eac688fe9c4a10be00b99f527` |
| Windows source ZIP verified in guest | `aea1682847780aebf425081011d7f72f7576204c54bd3003cf124324c501bdd2` |
| Windows ARM64 payload ZIP | `b189306767d4ab6918d2e6bca3036fedbe1b572c7368fe2720830d32c29ed228` |
| Windows ARM64 executable | `fb7364d9399ecb2c4697b193caa1c30fbdb2de84212100e51bd0234a9e8942d5` |

The Android Release built with 0 warnings/errors. APK and AAB each contain 266 native libraries
across `arm64-v8a` and `x86_64`; strict native alignment, ELF/RELRO validation, and the official
16 KB APK ZIP-alignment check pass. Metadata reports package
`com.kanakkupilla.kanakkupilla`, version `0.2.0`, code `100200000`, target SDK 36, and predictive
Back enabled. The local debug certificate is suitable only for audit installs and is not a store
signature.

The 170 MiB macOS bundle built with 0 warnings/errors and validates as version `0.2.0`, build
`100200000`, minimum macOS 14, arm64, and deep-valid local ad-hoc signing. Runtime human acceptance
remains gated by the existing Keychain item ACL prompt; no credential, ACL, or item was changed.

The exact iOS/iPadOS `iossimulator-arm64` Release completed in 49m26.39s with 0 warnings/errors.
The 689 MiB bundle passes the repository validator and strict deep code-sign verification as an
arm64 iPhone Simulator app with identifier `com.kanakkupilla.kanakkupilla`, version `0.2.0`, build
`100200000`, and minimum iOS 18. This is package evidence only; no R04 `simctl` install or launch is
claimed.

The Windows 11 ARM guest independently verified the source ZIP before publishing with .NET SDK
`10.0.302` and the workload resolver disabled to avoid the guest's stale manifest. The retained
self-contained `win-arm64` payload validates as an `Aarch64` GUI executable and is 272 MiB.

## Windows Human Acceptance

Testing used a fresh, isolated local profile and the exact guest-built R04 payload. The flow created
one INR savings account with an opening balance of 1,000, then verified:

- Wide two-column capture, preselected account, category selection, direct keyboard amount entry,
  calculator `12 + 3 = 15`, and progressive Advanced fields.
- A named `Lunch 15` template persisted locally; saving or applying it wrote no transaction.
- The first review displayed INR 15.00 and complete details; `Keep editing` wrote nothing.
- The second explicit confirmation created exactly one expense, changed the account from 1,000 to
  985, changed monthly outflow to 15, and left one Food & Dining expense plus the opening entry.
- Reopening capture preserved the template and safe account/category defaults while resetting the
  amount to zero.
- A forced 500 x 900 guest window produced a true one-column layout. Keyboard focus traversed the
  type modes, template, calculator, account, category, and Advanced controls without clipping.
- Compact review actions stacked full-width and remained stable with no overlap.

The app process was closed before cleanup. The isolated test profile was retained under a dated
local archive, and the original owner profile was restored with its original three files. No owner
credential was entered. Evidence is indexed under
`artifacts/ui-audit/2026-08-02/r04-fast-capture/windows/`, with restoration proof at
`artifacts/ui-audit/2026-08-02/r04-fast-capture/07-owner-profile-restored.png`.

## Required Human Matrix

- Android phone: verify one-handed calculator/keyboard entry, no-write template/review behavior,
  Back, IME insets, maximum text, rotation, privacy masking, restart persistence, and one canonical
  expense on the exact APK.
- Android tablet: verify expanded two-column layout, resize/rotation, keyboard, pointer, focus order,
  maximum text, review stability, and canonical refresh on the exact APK.
- iPhone: verify compact safe-area/keyboard behavior, Back, VoiceOver names, maximum Dynamic Type,
  review privacy, restart persistence, and one canonical expense on the exact bundle.
- iPad: verify expanded/split-size reflow, hardware keyboard, pointer, focus, maximum Dynamic Type,
  review stability, and canonical refresh on the exact bundle.
- macOS: after owner authorization of the existing Keychain ACL prompt, verify wide/compact resize,
  keyboard capture/calculator, focus, review privacy, persistence, and canonical refresh.
- Re-run affected automated and exact-package gates after repairing any native finding.

## Remaining R04 Work

- Complete Android phone/tablet, iPhone/iPad, and macOS human acceptance with immutable exact-binary
  evidence before marking R04 fully accepted.
- Replace local Android/Apple audit signing and the portable Windows payload with distribution
  signing only at the release-signing gate.
- Keep the comprehensive repository security scan deferred until all roadmap implementation and
  native acceptance are complete; remediate any already-known finding immediately if encountered.
