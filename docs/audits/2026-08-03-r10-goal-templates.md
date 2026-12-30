# R10 Goal Templates and Creation Evidence Audit

Date: 2026-08-03  
Final mobile revalidation: 2026-08-10

Status: Source, automated acceptance, the exact-current Android package, and R10 functional/adaptive
UI acceptance on Android phone/tablet are complete after the final shared-source rebuild. The
previous Apple mobile, macOS, and Windows R10 packages and human evidence remain valid for their
recorded snapshot but were superseded by later shared R08/R09 UI repairs; fresh exact-current
packages and targeted revalidation remain open. macOS human flow remains owner-gated by the existing
Keychain ACL prompt.

## Scope

This snapshot covers the working-tree implementation of R10 goal templates and the existing
`goal-progress-v1` presentation:

- Five optional localized create-only examples: emergency fund, home, education, healthcare, and
  travel.
- Template selection that changes only the unsaved name and packaged icon.
- Immutable goal name, icon, owner, currency, local start date, and manual opening baseline after
  creation, enforced by the editor, application service, and SQLite trigger.
- Editable positive target amount and optional target date through contiguous append-only
  revisions.
- Explicit manual-baseline, confirmed-contribution, total, and remaining progress values.
- Literal daily and 30.44-day monthly required pace with the `goal-progress-v1` method disclosure.
- Included-source and excluded-source explanations, privacy-aware monetary presentation, and
  definition/contribution history.
- Exact 74-key `Goal.*` parity, including composite-format placeholders, across all twelve bundled
  language dictionaries.

R10 adds no amount, currency, date, account, schedule, return, assumption, contribution, or
transaction default from a template. It adds no forecast, success probability, advice, bank
connection, account-balance inference, automatic transfer, remote inference, or second ledger.

## Evidence Boundary

A template is a UI-only value with exactly a stable key, localized display name, and icon key.
Selecting one does not persist anything. Saving continues through the canonical goal service and
creates the existing initial revision atomically.

After creation, name, icon, owner, currency, start date, and manual opening baseline are historical
evidence. The edit UI fixes those controls, `GoalService.UpdateAsync` rejects changed values, and
migration `20260803030742_EnforceImmutableGoalCreationEvidence` upgrades the direct SQLite trigger.
Its downgrade restores the preceding owner/currency/start-date trigger so historical migration
paths remain valid. Target amount and target date remain mutable while active, and every material
change appends a revision.

Displayed saved progress remains the validated sum of the manual opening baseline and immutable
confirmed linked saving/investment contribution snapshots in the goal currency. Account balances,
asset values, unconfirmed plans, and estimated returns are visibly excluded. Required daily and
monthly pace is deterministic linear calendar arithmetic, not a forecast or recommendation.
[ADR 0033](../architecture/decisions/0033-goal-templates-and-creation-evidence.md) amends the prior
editability clause in ADR 0021 and records the complete boundary.

## Adaptive And Localized UI

One shared Avalonia create/edit surface and one shared goal card serve every host. The template
picker is create-only, shows icon plus localized name, and preserves every financial/date field.
The edit form visibly fixes creation evidence while keeping target amount/date available. Goal
cards use bounded content, wrapping actions and metrics, packaged icons, accessible labels, shared
privacy controls for all monetary strings, and on-demand revision/contribution details.

All twelve dictionaries contain the same 74 `Goal.*` keys. Automated checks compare complete key
sets, non-empty values, and exact composite-format placeholders. All edited dictionaries and goal
views also pass direct XML parsing.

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
| XML | All 60 Avalonia resource dictionaries and views parsed successfully |
| Release/content scripts | Metadata and literacy validators passed; 8 Android alignment, 11 release, and 4 literacy-validator tests passed |
| Whitespace | `git diff --check` passed; existing CRLF-to-LF working-copy notices remain informational |

The .NET projects ran in Release with no restore where assets were current and NuGet auditing
disabled. Focused evidence included 25 goal/UI structure tests, the complete legacy migration and
downgrade/re-upgrade test, and 15 goal service/persistence tests.

The first complete Infrastructure attempt exposed two older fixtures that tried to rewrite the
manual baseline or name. Both were updated to revise only target evidence, passed in isolation, and
the entire 410-test suite then passed. Format verification also found and prompted removal of the
EF-generated UTF-8 BOM from the new migration before the final clean format run.

Native maximum-text testing then exposed three shared-layout defects: a compact Home overview used
two competing columns, the goal identity/target header used three competing columns, and fixed
150/142-DIP metric cells could split `Recorded contributions` inside the word. The shared Avalonia
layouts now reflow the compact overview into one column, use a two-row goal header, and use wrapping
240/232-DIP metric cells without a fixed item height. A focused structure regression test raises the
UI count to 221. The complete authoritative gate above was rerun after the final repair.

The later R08/R09 native pass exposed an unsupported Android numeric-spinner glyph, a missing
`AutoCompleteBox` theme contract on the shared `CategoryPicker`, and tablet editor auto-scroll caused
by selected-swatch focus visibility. Those shared repairs add one UI regression, raising the current
gate to 1,111, and required the exact Android package rebuild recorded below.

The security-related NuGet audit parser test and every live dependency-vulnerability, secret,
broad, deep, or repository security command were intentionally excluded.

## Exact Android Package

The current R10 source produced the universal Release APK and AAB with zero warnings and zero
errors. Both artifacts contain `arm64-v8a` and `x86_64`, and all 276 inspected native libraries in
each artifact satisfy the strict 16 KB load-segment alignment validator. The APK also passed the
official `zipalign -P 16` verification.

| Artifact | SHA-256 |
| --- | --- |
| `com.kanakkupilla.kanakkupilla-Signed.apk` | `c6212e351b3835508854f4244db2c577328faf7e82b02378ec2525e6db7309cb` |
| `com.kanakkupilla.kanakkupilla-Signed.aab` | `e0a9ff401788611b93938379578e187aa5bca861e6bfa1c83161b2362087fca9` |

Package metadata is application ID `com.kanakkupilla.kanakkupilla`, version `0.2.0`
(`100200000`), minimum API 31, and target API 36. The manifest has no `INTERNET` permission. This
acceptance artifact uses debug signing because no publication keystore was supplied; it is not
claimed as a store-signable publication binary.

## Android Human Evidence

The R10 checkpoint APK was upgrade-installed and human-operated on the dedicated Android 17/API
37.1 16 KB phone and tablet AVDs. After the later shared repairs, the exact-current APK above was
again upgrade-installed on both AVDs. Both guests reported a 16,384-byte runtime page size.

On the 1280x2856 phone, the compact Goals empty state, add form, five-item template picker, populated
card, details, and edit form rendered without visible clipping or overlap. Selecting Travel changed
only the unsaved name and icon. Saving a `12000` target, `1000` manual opening baseline, and optional
target date produced the expected 8% card, source disclosures, required pace, initial definition
revision, and zero-contribution history. Edit fixed the name, icon, currency, start date, and manual
baseline while leaving target amount/date available. A force-stop/relaunch preserved the goal and
its Home summary. The first cold trace was invalidated because the Windows VM was concurrently
saturating the host. The final exact APK was therefore rerun alone: Activity Manager reported a
1.384-second cold activity start, while app readiness advanced from `initialization-started` at
01:21:45.190 to `ready:dashboard` at 01:21:47.088, about 1.898 seconds. The final compact Home and
goal card used one-column overview/metrics, retained every word, and showed the complete pace,
evidence, and action surfaces. The process remained alive, the crash buffer was empty, and Android
reported no ANR since boot.

On the 2560x1600 tablet, the expanded empty state and centered bounded form rendered cleanly.
Selecting Education left target `0`, manual baseline `0`, currency `INR`, start date, and disabled
target-date state unchanged. Saving a `50000` target, `5000` manual baseline, and 09 August 2027
target produced the expected 10% card, `5000` total/manual progress, zero recorded contributions,
`45000` remaining, literal daily/monthly pace, and included/excluded evidence copy. Details showed
one contiguous creation revision and no contribution records; edit fixed all immutable creation
evidence and kept target amount/date enabled. A force-stop/relaunch restored Education on Home and
Goals. The final exact APK cold start reported 1.332 seconds through Activity Manager. Its expanded
card kept all four 240-DIP progress metrics on one row with no split or overlap and retained the
complete pace, evidence, and actions. The process remained alive, the crash buffer was empty, and
Activity Manager reported no ANR since boot.

Evidence is retained under
`artifacts/ui-audit/2026-08-09/r10/android-phone` and
`artifacts/ui-audit/2026-08-09/r10/android-tablet` for the complete functional flows and under the
matching `2026-08-10` directories for final exact-package cold-start and repaired-layout evidence.
A final exact-current cold launch restored `Travel` on phone and `Education` on tablet, including
the complete progress, pace, included/excluded evidence, and actions in their compact and expanded
layouts. Both processes remained alive, both crash buffers were empty, and Android reported no ANR
since boot. Evidence is under the existing 2026-08-10 Android directories with the
`final-r08-r09-rebuild-*` prefix.

A transient Android System UI responsiveness dialog occurred during the earlier host-contention
interval; it was not a Kanakkupilla ANR and both final isolated runs completed normally.

## Prior Apple Mobile Package

The R10 checkpoint shared-layout source produced one Release `iossimulator-arm64` bundle for both dedicated
Apple form factors in 39m22.80s with zero warnings and zero errors. Strict validation passed for
bundle ID `com.kanakkupilla.kanakkupilla`, version `0.2.0` (`100200000`), minimum iOS `18.0`, platform
`iPhoneSimulator`, and a 698 MB bundle. The executable SHA-256 is
`7456529a761adb65e09be3f30bd3252b244bb63836db952eac7152d8f2cc96cf`.
This package predates the later shared R08/R09 repairs and is not claimed as exact-current.

## Apple Mobile Human Evidence

The same final bundle was upgrade-installed on the dedicated iPhone 17 Pro and iPad Pro 13-inch
(M5) simulators. Standard and maximum Dynamic Type were exercised on Home, Goals, goal details, and
the editor. The first maximum-text pass found the shared overview/header/metric defects described
above; the repaired bundle was rebuilt from scratch and accepted on both simulators.

On iPhone, maximum text produced a one-column Home goal overview, a two-row goal header, and
one-column progress metrics with `Recorded contributions` intact. The complete pace, evidence, and
edit surfaces remained reachable. After restoring standard text, a cold relaunch restored the
dashboard and persisted goal state. The process remained alive and no crash or watchdog diagnostic
was generated; the retained simulator log contained only UIKit trait/launch-metric warnings.

On iPad, Healthcare was created from the template after confirming that selection changed only
name/icon and left target/manual amounts at zero, currency `INR`, and target date disabled. A
`60000` target, `6000` manual baseline, and 10 August 2027 target date produced 10% progress, one
creation revision, and no contributions. Editing preserved all immutable creation evidence while a
target revision to `65000` produced 9%, `59000` remaining, and two contiguous changes. Maximum text
showed the repaired metrics as three cells plus `Remaining` on the next row with complete words,
pace, evidence, and actions. After restoring standard text, a cold relaunch restored Healthcare at
`6000` of `65000`. The process stayed alive for more than one minute and generated no crash or
watchdog diagnostic.

Final Apple screenshots are retained under `artifacts/ui-audit/2026-08-10/r10/apple`.

## Prior macOS Package

The R10 checkpoint source produced a self-contained `osx-arm64` application with zero warnings and zero
errors. Strict validation passed for version `0.2.0` (`100200000`), minimum macOS `14.0`, native
`arm64`, ad-hoc code signing, and a 171 MB bundle. The executable SHA-256 is
`ef8e35fc46d05c148879b9b70d5bce7b29ef3b248fb564d4035f1f02a6e8b0b3`.
This package predates the later shared R08/R09 repairs and is not claimed as exact-current.

The exact application launched and remained alive while macOS presented `SecurityAgent` for the
existing Keychain item ACL. Automation did not operate that security boundary, delete the Keychain
item, or change its policy. The test process and lingering prompt were closed without an application
crash. Package/static acceptance is complete; human R10 acceptance remains owner-gated at that
authorization step.

## Prior Windows Package And Human Evidence

The clean R10 checkpoint source was transferred read-only to the Windows 11 ARM guest. Its source ZIP
SHA-256 matched independently on macOS and Windows:
`312cf8c189e047a2dec163e221941be1d9730b88d552795c668523989589f521`.
The guest's .NET SDK 10.0.302 then produced the exact self-contained `win-arm64` payload. The release
script verified version `0.2.0`, 96.6 MB size, ARM64 PE machine type, GUI subsystem, Windows App SDK,
SQLCipher, no PDB files, and no plaintext secure-store fallback. The payload ZIP SHA-256 is
`ee103537dae3228865b21878ae0e387f88d78bc1645c153d645acfdcc6e5ed36`.
These hashes describe the R10 checkpoint before the later shared R08/R09 repairs; a fresh source
archive and payload are required for exact-current status.

Human testing used a fresh isolated local profile while preserving the owner's profile intact. Quick
Start selected INR, an empty starting point, and no app lock. The expanded Goals surface exposed
exactly five templates. Selecting Emergency fund changed only name/icon; target amount, manual
baseline, currency, and target-date state remained unchanged. Saving a `75000` target and `7500`
manual baseline without a target date produced 10% progress, one creation revision, and no
contributions. The edit surface fixed creation evidence and allowed a target-only revision to
`80000`, producing 9% progress, `72500` remaining, and two contiguous definition changes.

The wide goal card kept all four metrics on one row. A medium window reflowed them three plus one.
At a measured 560x820 window, the shell switched to one-column content and bottom navigation, the
goal metrics became one column, immutable-field guidance wrapped, and all actions remained in
bounds. Settings-driven 1.4x text was then applied; compact Home, Goals, and Edit remained readable
without clipped labels or overlapping controls. A cold relaunch restored the 9% revised goal and
the 1.4x preference. The process remained alive and responding, and the Windows Application log
contained zero Kanakkupilla error events during the audit interval.

After testing, the isolated audit profile was retained separately, the untouched owner profile was
restored atomically, and a launch reconfirmed its original local unlock screen. The exact app was
closed, the transfer ISO disconnected, and the VM suspended successfully.

## Native Acceptance Status

| Target | Exact-current result |
| --- | --- |
| Android phone | Exact APK install, compact R10 functional UI/persistence, repaired adaptive layout, 16 KB runtime, and isolated cold-start/stability acceptance passed |
| Android tablet | Exact APK install, expanded R10 functional UI/persistence, repaired adaptive layout, 16 KB runtime, and isolated cold-start/stability acceptance passed |
| iPhone | Prior R10 compact standard/maximum-text acceptance passed; exact-current shared-source rebuild/install and targeted revalidation pending |
| iPad | Prior R10 expanded standard/maximum-text acceptance passed; exact-current shared-source rebuild/install and targeted revalidation pending |
| macOS | Prior R10 arm64 package passed strict static validation; exact-current rebuild pending and human acceptance remains owner-gated by the Keychain ACL prompt |
| Windows | Prior R10 ARM64 payload/human matrix passed; fresh source-hash verification, publish, and targeted exact-current revalidation pending |

Only the Android package and Android reruns above are exact-current after the shared R08/R09 repair.

## Security Sequencing

No broad, deep, dependency-vulnerability, secret, or repository-wide security scan ran during
this checkpoint. Per owner instruction, the comprehensive scan runs only after every roadmap item,
automated gate, exact package, six-form-factor human UI matrix, and resulting repair is complete.
Already-known findings remain eligible for repair when encountered.

## Remaining R10 Work

- Rebuild and validate exact-current Apple mobile, macOS arm64, and Windows ARM64 packages; repeat
  targeted R10 persistence/adaptive-layout checks on iPhone, iPad, and Windows.
- Complete the macOS human flow after the owner authorizes the existing Keychain ACL prompt, then
  exercise the same R10 wide/compact, keyboard/focus, large-text, privacy, and persistence checks.
- Complete any explicitly scheduled broader assistive-technology and cross-locale native matrix that
  is outside this focused English R10 workflow audit.
- Re-run the authoritative non-security gate after any native-found repair.
