# R05 Preview-First OFX Interoperability Audit

Date: 2026-08-02

Status: Source and automated acceptance complete. Exact-current Android, iOS/iPadOS simulator,
macOS, and Windows ARM64 packages pass static validation. Windows wide/compact human acceptance
passes. Android phone/tablet, iPhone/iPad, and macOS human acceptance remains pending.

## Scope

This snapshot covers the working-tree implementation of the first R05 interoperability boundary:

- Preview-first OFX 1.x SGML and OFX 2.x XML statement import through the native file picker.
- The existing strict `kanakkupilla-statement-csv-v1` contract without behavioral relaxation.
- One normalized preview, duplicate/conflict classifier, stale-state recomputation, and atomic commit
  path for all supported statement formats.
- File-derived period and balance fields, a masked source-account suffix, deterministic visible
  fallback categories, and exact opening/closing reconciliation.
- Compact one-column and wider two-column statement forms.
- Immutable statement provenance in history, export, encrypted backup/restore validation, and local
  erasure ordering.

Mapped CSV, XLSX, bank linking, payment initiation, remote categorization, merchant inference,
telemetry, networking, and background import are outside this boundary.

## Implemented Boundary

`IStatementImportService` now exposes a dedicated OFX preview entry point. Both OFX variants are
strictly parsed into the existing normalized preview rows and then use the same current-profile,
duplicate, conflict, exact-equation, stale-preview, single-use-token, and transactional commit
logic as the CSV v1 path. No parser path writes financial data.

The OFX parser accepts exactly one bank or credit-card statement/account, status code zero, one
supported currency, bounded dates, unique `FITID` values, signed two-decimal amounts, and a closing
ledger balance. It derives the opening balance exactly from closing balance minus movement. It
rejects transfers because importing one visible side would invent or omit the counter-account
movement.

Input is limited to 5 MiB, 10,000 transactions, 100,000 elements, and depth 64. XML DTDs and
external entities are prohibited. OFX 1.x SGML permits its standard unclosed leaf tags but remains
bounded and allowlisted. Supported text encodings are UTF-8, Windows-1252/ASCII, ISO-8859-1, and
XML BOM-declared Unicode. Source-account disclosure is limited to a masked final four digits.

OFX has no Kanakkupilla category identity, so positive rows visibly use `Other Income` and negative
rows visibly use `Other`. The preview explains this policy before confirmation and each row shows
its fallback. No opaque categorization score or inferred merchant is created.

[ADR 0028](../architecture/decisions/0028-preview-first-ofx-interoperability.md) records the format,
parser, no-write preview, fallback-category, transfer, and local-only decisions.

## Automated Gate

| Gate | Result |
| --- | --- |
| Architecture | 54 passed |
| Domain | 194 passed |
| Application | 181 passed |
| Infrastructure | 382 passed |
| UI | 185 passed |
| Total .NET | 996 passed, 0 failed, 0 skipped |
| Formatting | Repository-wide `dotnet format --verify-no-changes --no-restore` passed |
| Working-tree whitespace | `git diff --check` passed apart from already-known CRLF notices |
| OFX parser/service coverage | XML, SGML unclosed leaves, Windows-1252, UTF-16 BOM, extension enforcement, hostile DTD/entity rejection, multi-account rejection, duplicate FITID rejection, transfer rejection, stale recomputation, and single-use commit pass |
| R05 interaction coverage | OFX-first format selection, native picker contract, read-only file-derived values, masked source, visible fallbacks, exact preview, commit, duplicate blocking, and adaptive form pass |

The exact full test command was `NuGetAudit=false dotnet test Kanakkupilla.slnx --no-restore`
using .NET SDK `10.0.302` on the 2026-08-02 working tree based on commit
`4a3ff1637d12905bafdd42403afb93c630da4848`. The repository contains intentional uncommitted work,
so this result applies to that working tree and is not a claim about the base commit alone.

Human testing found two stale CSV-only labels in the format-neutral file action and statement
rationale. Both were repaired to say `statement`, all twelve statement-action dictionaries were
updated, the fallback rationale was corrected, and focused rationale/import tests plus the full
996-test gate passed before final packaging.

No new broad, deep, dependency-vulnerability, or repository-wide security scan was run for this
checkpoint. Per the owner-approved sequencing rule, the comprehensive scan runs only after all
roadmap implementation, exact package validation, six-form-factor human UI acceptance, and repairs
are complete. Already-known findings remain eligible for immediate remediation.

## Native Acceptance

| Target | Exact-current result |
| --- | --- |
| Android phone | Exact-current universal APK/AAB built and statically validated; install and human compact-flow acceptance pending |
| Android tablet | The same exact-current adaptive APK/AAB is statically valid for both required ABIs; install and human expanded-flow acceptance pending |
| iPhone | Exact-current arm64 simulator package built and statically validated; install and human compact-flow acceptance pending |
| iPad | The same exact-current adaptive simulator package is statically valid; install and human expanded-flow acceptance pending |
| macOS | Exact-current arm64 `.app` built and statically validated; human UI remains owner-gated by the existing Keychain ACL prompt |
| Windows | Exact-current self-contained ARM64 GUI payload passes native validation and isolated-profile wide/compact R05 human acceptance |

## Exact Artifacts

| Artifact | SHA-256 |
| --- | --- |
| Android audit-signed universal APK | `3b0f97797b0e398d796ad84760f313163593b22d55045f3cc57dfc9ea8b27ac8` |
| Android audit-signed universal AAB | `9211c372d8c2c5d0fd35ea33a5cd7d91cd3571c4b868e95c964e3d3dd77c4fbd` |
| macOS arm64 executable | `528a0b2277e05818fe0621b0acb44662da5f69db435397ba55db7f6d9ccd50d7` |
| iOS/iPadOS arm64 simulator executable | `0d6f3e5b6ab511d5a266d5ae94796c1feae87cdca0f57cb1d486726c8b7e6240` |
| Windows base source ZIP verified in guest | `abde1878ccf783dbb790a97a4b0fd3520306c642ede0c3279413c26d1ceb5ceb` |
| Windows final UI-copy overlay verified in guest | `0e6d51acc82fec9740fe34e3f74a6cba33e8ac7fc457a0353603ca1982559f39` |
| Windows final host source snapshot ZIP | `94a3374c150e36d54b9410e771e056ff7802aad4015019b69a27129dcb76ebce` |
| Windows ARM64 payload ZIP | `b386c68547921730045311b7812c764810d09f43e25d766801c54bffd896b075` |
| Windows ARM64 executable | `fb7364d9399ecb2c4697b193caa1c30fbdb2de84212100e51bd0234a9e8942d5` |

The Android Release built with 0 warnings/errors. APK and AAB each contain 276 native libraries
across `arm64-v8a` and `x86_64`; strict native alignment, ELF/RELRO validation, and the official
16 KiB APK ZIP-alignment check pass. Metadata reports package
`com.kanakkupilla.kanakkupilla`, version `0.2.0`, code `100200000`, target SDK 36, and predictive
Back enabled. The 50,978,680-byte APK and 50,946,428-byte AAB use local audit signing and are not
store-signed release artifacts.

The 170 MiB macOS bundle built with 0 warnings/errors and validates as version `0.2.0`, build
`100200000`, minimum macOS 14, arm64, and deep-valid local ad-hoc signing. Runtime human acceptance
remains gated by the existing Keychain item ACL prompt; no credential, ACL, or item was changed.

The 689 MiB iOS/iPadOS arm64 simulator bundle built with 0 warnings/errors in 27m24.91s. The strict
Apple validator reports bundle `com.kanakkupilla.kanakkupilla`, version `0.2.0`, build `100200000`,
minimum iOS 18, platform `iPhoneSimulator`, valid on-disk signing, and a satisfied designated
requirement. Its executable SHA-256 was independently reproduced after validation. Simulator
installation and launch were not attempted because replacement native runtime testing remains an
explicit owner-approval gate.

The Windows 11 ARM guest natively published the self-contained payload with .NET SDK `10.0.302`.
The final correction overlay was independently SHA-256 verified before publish. The retained
101,071,813-byte ZIP validates as a 272 MiB `Aarch64` GUI payload. The unchanged native launcher
hash is expected; corrected managed resources are inside the package.

## Windows Human Acceptance

Testing used a fresh, isolated local profile and the exact guest-built R05 payload. The flow created
one INR savings account named `R05 OFX` with zero opening balance, then verified:

- OFX/QFX is the explicit default format and CSV v1 remains a separate selectable contract.
- File-derived statement dates and opening/closing balances are read-only.
- The rationale and native Windows dialog use format-neutral statement copy; the native filter
  accepts `.ofx` and `.qfx`.
- An OFX 2.x XML bank statement displayed only `Bank account ending 5678`, two rows, INR 100 credit,
  INR 40 debit, zero opening difference, and zero closing difference.
- The preview visibly disclosed `Other Income` and `Other` fallback categories and wrote nothing
  before the explicit confirmation.
- Confirmation created exactly two canonical transactions with statement references and changed
  the account from INR 0 to INR 60.
- Reopening the same file classified both rows as duplicates, showed `Skip duplicate`, reported
  zero new rows and two duplicates, and disabled commit.
- A forced 500 x 900 guest window produced a true one-column form with readable disabled values,
  stable scrolling, visible keyboard focus, and no overlap.

The app process was closed before cleanup. The isolated test profile was retained under the dated
`Kanakkupilla-r05-test-profile-20260802-2142` archive, and the original owner profile was restored
with its original three files. No owner credential was entered. Evidence is indexed under
`artifacts/ui-audit/2026-08-02/r05-ofx/windows/`.

## Required Human Matrix

- Android phone: install the exact APK and verify compact native picker, preview scrolling, IME and
  safe-area behavior, Back, rotation, maximum text, restart persistence, one canonical commit, and
  duplicate blocking.
- Android tablet: verify the expanded two-column form, resize/rotation, keyboard, pointer, focus,
  maximum text, exact reconciliation, canonical refresh, and duplicate blocking.
- iPhone: verify compact Files picker, safe areas, VoiceOver names, Dynamic Type, Back, preview and
  confirmation privacy, persistence, canonical commit, and duplicate blocking.
- iPad: verify expanded/split-size reflow, Files picker, hardware keyboard, pointer, focus, Dynamic
  Type, canonical refresh, and duplicate blocking.
- macOS: after owner authorization of the existing Keychain ACL prompt, verify wide/compact resize,
  keyboard, native file picker, preview/confirm privacy, persistence, canonical refresh, and
  duplicate blocking.
- Re-run affected automated and exact-package gates after repairing any native finding.

## Remaining R05 Work

- Complete Android phone/tablet, iPhone/iPad, and macOS human acceptance with immutable exact-binary
  evidence before marking R05 fully accepted.
- Treat governed column-mapped CSV/XLSX as later R05 work; do not relax CSV v1 or OFX strictness.
- Replace local Android/Apple audit signing and the portable Windows payload with distribution
  signing only at the release-signing gate.
- Keep the comprehensive repository security scan deferred until all roadmap implementation and
  native acceptance are complete; remediate any already-known finding immediately if encountered.
