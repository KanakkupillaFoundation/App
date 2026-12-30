# R08 Canonical Category Presentation Audit

Date: 2026-08-03  
Final Android revalidation: 2026-08-10

Status: Source, automated acceptance, the exact-current Android universal APK/AAB, and dedicated
Android phone/tablet human UI acceptance are complete. Native testing found and repaired three
shared presentation defects before the final Android rebuild. The resulting shared-source change
requires fresh Apple mobile, macOS, and Windows packages; their current-binary human matrices remain
open and no older package is claimed as exact-current evidence.

## Scope

This snapshot covers the working-tree implementation of the R08 category system:

- Profile-scoped presentation preferences keyed by transaction type and canonical category key.
- One bounded presentation group above every canonical category.
- Localized defaults plus optional custom label, icon, accessible color, visibility, ordering,
  search aliases, and Must/Need/Want expense nature.
- One shared alias-aware picker across transaction, split, budget, recurring-expense, statement
  review, and cash-flow automation entry.
- Presentation propagation through transaction history, budgets, reports, account activity,
  imports, review, capture defaults/templates, and automation.
- Migration, compiled-model, encrypted backup, authenticated restore, plaintext personal-data
  export, preference reset, complete erasure, and profile ownership behavior.

User-defined accounting keys, arbitrary-depth trees, category merging, automatic classification,
remote taxonomies, advice, affordability scoring, and nature-driven budget rules remain outside
R08.

## Canonical Boundary

Transactions, splits, budgets, imports, rules, and reports continue to store and aggregate one
canonical category key. A presentation preference can change only how that key is grouped,
displayed, ordered, and found. Renaming `food` to `Meals`, moving it under another presentation
group, or finding it through `Lunch` still submits and exports `food` as accounting identity.

Hidden categories are removed from new-choice lists but remain available wherever existing
transactions, templates, budgets, imports, review evidence, or edits reference their canonical
key. Search aliases are local explicit-selection aids; they never classify or write a transaction.
Must/Need/Want is nullable, expense-only presentation metadata and is not used as a score, rule, or
reporting identity. [ADR 0031](../architecture/decisions/0031-canonical-category-presentation.md)
records these decisions.

## Adaptive UI

The Category workspace shares one view model and data contract across hosts. Compact widths use
single-pane category-to-editor navigation. Expanded widths retain the grouped category list beside
the editor. The editor uses packaged icon choices, an accessible color swatch set, a visibility
toggle, bounded alias input, and an optional expense-nature choice.

`CategoryPicker` is the reusable selection control for all seven category-entry locations. It
searches localized labels, group labels, canonical keys, and accent-insensitive aliases while
binding the owning view model only to the canonical key. Free-form display text cannot become a
submitted category. All twelve dictionaries contain the same 77 `Category.*` resources.

## Persistence And Portability

`CategoryPresentationPreferences` has one unique row per profile, transaction type, and canonical
key. Domain/application validation and SQLite constraints bound every value. The preference is
included in the generated AOT model, encrypted backup, restore validation, local erasure, and
reset-preferences flow.

Personal-data format 1 emits `categoryPresentationPreferences` with structured `searchAliases`.
It does not expose the internal `SearchAliasesJson` storage field. The complete-entity export gate
now expects 41 data collections.

The full migration run exposed a historical downgrade defect in R07: SQLite could attempt to
rebuild `Accounts` while two statement-validation triggers still referenced that table. R07 Down
now drops those triggers, removes the two threshold columns in deterministic order, and recreates
the exact validation triggers afterward. A downgrade-to-R06/re-upgrade integration test protects
both trigger survival and account data. Validation was preserved; no trigger was weakened.

## Automated Gate

| Gate | Result |
| --- | --- |
| Architecture | 55 passed |
| Domain | 232 passed |
| Application | 192 passed |
| Infrastructure | 410 passed |
| UI | 222 passed |
| Total .NET | 1,111 passed, 0 failed, 0 skipped |
| Infrastructure duration | 12m40s in the uninterrupted final Release run |
| Formatting | Repository-wide `dotnet format --verify-no-changes` passed |
| Build | Generic desktop Release build passed with 0 warnings and 0 errors |
| EF parity | `dotnet ef migrations has-pending-model-changes` reported no changes |
| Release/content scripts | Metadata and literacy validators passed; 8 Android alignment, 11 release, and 4 literacy-validator tests passed |

The .NET projects ran with repository-local SDK `10.0.302`, Release configuration, no restore,
single-node MSBuild, and `NuGetAudit=false`. The security-related NuGet audit parser test and every
live dependency, secret, broad, deep, or repository security command were intentionally excluded.

The 2026-08-10 current-source rerun supersedes the original 1,092-test R08 checkpoint. R08 coverage
includes policy bounds, ownership, localization, search, alias normalization,
accent-insensitive matching, hidden/history behavior, canonical picker synchronization, adaptive
view structure, service propagation, split/budget/report aggregation, migration constraints,
compiled-model initialization, backup/restore/export/erase/reset, and historical downgrade parity.
The added UI regression coverage fixes the custom picker's inherited theme contract, removes an
unsupported Android numeric-spinner glyph, and restores the category editor to its real top when a
selected color swatch otherwise requests focus visibility in a short expanded viewport.

## Exact Android Artifact

| Artifact | SHA-256 |
| --- | --- |
| Local audit universal AAB | `e0a9ff401788611b93938379578e187aa5bca861e6bfa1c83161b2362087fca9` |
| Local audit universal APK | `c6212e351b3835508854f4244db2c577328faf7e82b02378ec2525e6db7309cb` |

The exact-current local acceptance build completed with zero warnings and errors. Both artifacts
report package `com.kanakkupilla.kanakkupilla`, version `0.2.0`, code `100200000`, target SDK 36,
minimum SDK 31, Predictive Back enabled, and native ABIs `arm64-v8a` and `x86_64`. Each contains 276
native libraries and passes strict 16 KiB ELF/RELRO validation; the APK also passes 16 KiB ZIP
alignment and v3 local debug signing validation. Archive integrity passes. These artifacts are for
emulator/device acceptance only and are not publication-signed.

The preserved copies are under `artifacts/release/r08-category-presentation/android/`.

## Native Acceptance Status

| Target | Exact-current result |
| --- | --- |
| Android phone | Exact APK upgrade-install; compact rename/move/alias search, canonical-key preservation, hide/show, two-stage reset, 1.4x text, cold persistence, and stability acceptance passed |
| Android tablet | Exact APK install on the 2560x1600 expanded AVD; master-detail rename/save/reset, corrected editor top position, 1.4x text, cold persistence, and stability acceptance passed |
| iPhone | Exact-current rebuild/install and compact standard/maximum-text category acceptance pending |
| iPad | Exact-current rebuild/install and expanded master-detail category acceptance pending |
| macOS | Exact-current arm64 rebuild/static validation and human wide/compact acceptance pending; Keychain authorization remains owner-gated |
| Windows | Fresh source-hash verification, exact-current ARM64 publish, and wide/compact human acceptance pending |

Phone evidence covers `Groceries` renamed to `Pantry`, moved from `Essentials` to `Lifestyle`, found
through alias `market`, hidden from new choices, shown through the explicit hidden-category mode, and
restored to canonical defaults through the two-stage reset. Tablet evidence covers the same
canonical boundary in expanded master-detail form and the native-found scroll-position repair.
Evidence is retained under `artifacts/ui-audit/2026-08-10/r08-r09/android-phone/` and
`artifacts/ui-audit/2026-08-10/r08-r09/android-tablet/`.

## Security Sequencing

No broad, deep, dependency-vulnerability, secret, or repository-wide security scan ran during
this checkpoint. Per owner instruction, the comprehensive scan runs only after all roadmap source
work, automated validation, exact packages, six-form-factor human UI acceptance, and resulting
repairs are complete. Already-known findings remain eligible for repair when encountered.

## Remaining R08 Work

- Build and validate the exact-current iOS/iPadOS arm64 simulator and macOS arm64 packages with the
  already-verified Xcode 26.6 build `17F113` toolchain.
- Resume the Windows 11 ARM guest, hash-verify a fresh source snapshot, and produce its exact-current
  self-contained ARM64 payload.
- Human-test category grouping, search aliases, hidden/history behavior, editing, reset, persistence,
  keyboard/focus, large text, and compact/expanded adaptation on iPhone/iPad, macOS, and Windows.
- Re-run the authoritative non-security gate after any native-found repair.
