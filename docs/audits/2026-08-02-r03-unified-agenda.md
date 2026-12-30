# R03 Unified Local Agenda Audit

Date: 2026-08-02

Status: Source and automated acceptance complete. Exact-current Android, iOS/iPadOS simulator,
macOS, and Windows ARM64 packages pass static validation. Windows wide/compact human acceptance
passes; Android phone/tablet, iPhone/iPad, and macOS human acceptance remains pending.

## Scope

This snapshot covers the working-tree implementation of R03 for the offline App:

- One read-only local agenda for planned income, recurring expenses, loan instalments,
  subscriptions, recurring savings, recurring investments, and goal target reviews.
- Day, Monday-to-Sunday week, and calendar-month periods with deterministic previous, today, and
  next navigation.
- Explicit overdue behavior, stable occurrence identity, duplicate suppression, bounded results,
  and paused/archive exclusion.
- A compact Home preview and a complete agenda surface in Plan using the same application contract.
- Private local reminders and explicit two-stage local recording for evidence-backed cash movement.
- Compact and expanded adaptive layout, privacy-masked amounts, keyboard focus, and accessible
  action names.

No agenda-specific ledger, automatic payment, bank connection, merchant contact, investment
instruction, network dependency, telemetry, or fabricated financial value was added.

## Implemented Boundary

`IUnifiedAgendaService` projects existing canonical Plan DTOs and uses the shared
`RecurrenceCalculator`; UI code does not query SQLite or calculate an independent cadence. Exact
recorded and skipped occurrence dates suppress duplicates. Planned income and recurring expenses
remain planned-only because they do not yet have per-occurrence evidence. EMI, subscription,
saving, and investment rows expose `Record locally` only when due, and the second explicit action
delegates to the existing servicing/renewal/contribution service. Goal dates are review prompts and
never create money movement.

The current period carries at most the oldest unresolved overdue occurrence for each
evidence-backed schedule. Paused and archived definitions remain in their owning management views
but are absent from the agenda. Projection is capped at 512 rows with visible truncation disclosure.
Occurrence keys, sorting, date windows, and period movement are deterministic.

Home shows at most three current-month upcoming/overdue rows and links to the complete Plan agenda.
When the user has already enabled local notifications, the coordinator schedules generic private
reminders across the current and following month. An alert and agenda occurrence for the same
source/date produce one request; notification title/body never contain a name or amount.

[ADR 0026](../architecture/decisions/0026-unified-local-agenda.md) records the source-of-truth,
date, overdue, archive, confirmation, reminder, privacy, and bounded-result decisions.

## Automated Gate

| Gate | Result |
| --- | --- |
| Architecture | 54 passed |
| Domain | 194 passed |
| Application | 181 passed |
| Infrastructure | 371 passed |
| UI | 179 passed |
| Total .NET | 979 passed, 0 failed, 0 skipped |
| R03 date/service coverage | Day/week/month ranges, every approved kind, inactive exclusion, exact recorded/skip suppression, overdue carry, deterministic sort, and truncation pass |
| R03 interaction coverage | Period navigation, privacy-ready amounts, Home three-row preview/lock boundary, explicit two-stage confirmation, canonical refresh callback, private reminders, and source/date deduplication pass |

The exact full test command was `dotnet test Kanakkupilla.slnx --no-restore` using .NET SDK
`10.0.302` on the 2026-08-02 working tree based on commit
`4a3ff1637d12905bafdd42403afb93c630da4848`. The repository contains intentional uncommitted work,
so this result applies to that working tree and is not a claim about the base commit alone.

## Native Acceptance

| Target | Exact-current result |
| --- | --- |
| Android phone | Exact-current universal APK built and statically validated; install and human compact-flow acceptance pending |
| Android tablet | The same exact-current adaptive APK is statically valid for both required ABIs; install and human expanded-flow acceptance pending |
| iPhone | Exact-current arm64 simulator bundle built and statically validated; install and human compact-flow acceptance pending |
| iPad | The same exact-current adaptive simulator bundle is statically valid for iPad; install and human expanded/adaptive-flow acceptance pending |
| macOS | Exact-current arm64 `.app` built and statically validated; human UI remains owner-gated by the existing Keychain ACL prompt |
| Windows | Exact-current self-contained ARM64 GUI payload passes native validation and isolated-profile wide/compact human R03 acceptance; current x64 and signed/store package evidence remain pending |

Earlier R02 packages and screenshots predate the agenda implementation and are not R03 evidence.

## Exact Artifacts

| Artifact | SHA-256 |
| --- | --- |
| Android audit-signed universal APK | `1e2bd33602d47ee14f9ed9067cd25ffd3ff67f9f4f9580a917d9bd967b4f4a44` |
| Android audit-signed universal AAB | `bdfdec4ea5b382bdab45865ad88373ab06f017edf55a9980ca02d349d64c98d6` |
| macOS arm64 executable | `2ea65e4c18f780d91064213667b29a640b5c120ee4f20d77cad640df3503874a` |
| iOS/iPadOS arm64 simulator executable | `a970aa57e2602f49ffb57f1ed94c4eb70ce5bae6f935933caebf4567042c1b6a` |
| Windows source ZIP verified in guest | `5d412640f0df12d23d36399e75151f7d8706369755e888be544fe746af4fba34` |
| Windows ARM64 payload ZIP | `2f21c8aeb196d41a4b3624b754e4a6a9009ccb8b7311189d59b861958068d586` |
| Windows ARM64 executable | `fb7364d9399ecb2c4697b193caa1c30fbdb2de84212100e51bd0234a9e8942d5` |

The Android Release built with 0 warnings/errors. Both the 49,626,049-byte APK and 49,537,275-byte
AAB contain 266 native libraries across `arm64-v8a` and `x86_64`; strict ELF/RELRO validation and
the official 16 KB ZIP-alignment check pass. Metadata reports package
`com.kanakkupilla.kanakkupilla`, version `0.2.0`, code `100200000`, target SDK 36, and predictive
Back enabled. The local debug certificate is suitable only for audit installs and is not a store
signature.

The 170 MiB macOS bundle built with 0 warnings/errors and validates as version `0.2.0`, build
`100200000`, minimum macOS 14, arm64, required JIT entitlement present, and deep-valid local ad-hoc
signing. An exact-package launch on macOS 26.6 reached `SecKeychainFindGenericPassword` and waited
for access to the existing item before App UI. The audit did not enter a credential, change the ACL,
delete the item, or bypass the prompt.

The exact iOS/iPadOS `iossimulator-arm64` Release completed in 49m42.80s with 0 warnings/errors.
The 687 MiB bundle passes the repository validator and strict deep code-sign verification as an
arm64 iPhone Simulator app with identifier `com.kanakkupilla.kanakkupilla`, version `0.2.0`, build
`100200000`, and minimum iOS 18. This is package evidence only; no R03 `simctl` install or launch is
claimed.

The Windows 11 ARM guest independently verified the clean source ZIP before publishing with .NET
SDK `10.0.302`. The self-contained `win-arm64` payload passes the repository validator as an
`Aarch64` GUI executable; the retained publish directory is 272 MiB. Human testing used a fresh,
isolated local profile and covered Setup, one account, one subscription, a due-today EMI, wide and
snapped compact layouts, bottom navigation, day/week/month and previous/today/next agenda controls,
visible and hidden amount states, cold-restart persistence, and keyboard focus. `Keep pending`
dismissed the first confirmation without recording. The second explicit confirmation created one
canonical expense, removed the occurrence from Home and Plan, and left exactly two visible
transactions: that expense plus the account-opening entry. The original three-file DPAPI/encrypted
owner profile was restored and verified at its pre-existing lock screen; no owner PIN was guessed or
entered. Screenshots are indexed under
`artifacts/ui-audit/2026-08-02/r03-agenda/`.

## Required Human Matrix

- Confirm Home displays no more than three upcoming/overdue agenda rows and `View all` opens Plan.
- Exercise Day, Week, Month, previous, today, and next controls at compact and expanded widths.
- Verify empty, loading, failure/retry, overdue, due-today, truncation, and maximum-text states.
- Verify hidden amounts and accessibility names disclose no financial values.
- Verify the first `Record locally` action writes nothing; `Keep pending` dismisses; the second
  confirmation creates exactly one canonical record and refreshes Home, Plan, and reminders.
- Verify goal review navigates without changing progress or creating a transaction.
- Verify generic notification delivery, tap/deep link, duplicate cancellation, restart
  reconciliation, lock-screen privacy, Back, keyboard, screen reader, and rotation/resize behavior.
- Re-run the complete affected automated and package gates after repairing any native finding.

## Remaining R03 Work

- Replace local Android/Apple audit signing and the portable Windows payload with distribution
  signing only at the release-signing gate.
- Complete the remaining human matrix on Android phone/tablet, iPhone/iPad, and macOS.
- Replace every pending row with dated, exact-binary evidence before marking R03 fully accepted.
- Keep the comprehensive repository security scan deferred until all roadmap implementation and
  native acceptance are complete; remediate any already-known finding immediately if encountered.
