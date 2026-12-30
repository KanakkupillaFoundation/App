# R09 Literal Budget Pacing Audit

Date: 2026-08-03  
Final Android revalidation: 2026-08-10

Status: Source, automated acceptance, the exact-current Android universal APK/AAB, and dedicated
Android phone/tablet human UI acceptance are complete. Fresh Apple mobile, macOS, and Windows
packages plus their current-binary human matrices remain open after the shared Android-found UI
repairs; no older package is claimed as exact-current evidence.

## Scope

This snapshot covers the working-tree implementation of R09 budget pacing:

- Separate current-period limit usage and inclusive period-elapsed progress.
- Current actual, limit, and remaining amounts from the existing canonical budget calculation.
- Immediately preceding anchored-period actual comparison for recurring budgets.
- Literal 80% near-limit and above-100% over-budget explanations.
- Strict current/prior manual-FX incompleteness without a fabricated comparison.
- Exact current/prior transaction evidence routes by expense type, canonical category, and date.
- Privacy-aware current, prior, and difference amounts plus complete budget copy in all twelve
  bundled language dictionaries.

R09 adds no rollover, forecast, same-day normalization, score, recommendation, affordability
judgment, remote inference, network dependency, automatic mutation, or second ledger.

## Arithmetic And Evidence

Limit usage remains `current canonical category spending / configured limit`. Period progress is
`inclusive elapsed calendar days / inclusive anchored period days`, clamped before and after the
period. The previous period is resolved from the same configured start-date anchor and cadence;
one-time and first-period budgets expose no comparison. Month-end anchors retain no-drift behavior.

The comparison is current actual minus previous actual: positive is more and negative is less.
Both periods use the existing correction-aware, void-aware, split-aware expense repository and the
same strict manual exchange-rate map. If either period lacks a required rate, no difference is
shown. The UI displays the missing-rate action instead of presenting an unverifiable zero.

Current and previous evidence actions configure the shared transaction history with the exact
expense type, canonical category key, and period dates. A presentation label is used only for
display, and the canonical key remains the filter identity even when the result is empty.
[ADR 0032](../architecture/decisions/0032-literal-budget-pacing-and-period-evidence.md) records the
complete boundary and the `category-budget-pacing-v1` method identifier.

## Adaptive And Localized UI

One shared Avalonia card is used by every host. Text and actions wrap at compact widths, the
three amount metrics reflow without changing their dimensions, and content is bounded on expanded
windows. Usage and elapsed time have separate progress bars and accessible names. Current and
previous amounts, including the difference sentence, use the shared privacy presentation control.

All twelve dictionaries contain the same 59 `Budget.*` resources. An automated parity guard checks
the complete key set, non-empty values, and exact composite-format placeholders for every language.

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
| Whitespace | `git diff --check` passed; existing CRLF-to-LF working-copy notices remain informational |

The .NET projects ran with repository-local SDK `10.0.302`, Release configuration, no restore where
the assets were current, single-node MSBuild, and `NuGetAudit=false`. The generic desktop project
needed one scoped restore after prior platform-specific work had replaced its plain `net10.0`
assets target; the repeated Release build then passed cleanly.

The security-related NuGet audit parser test and every live dependency-vulnerability, secret,
broad, deep, or repository security command were intentionally excluded.

The 2026-08-10 current-source rerun supersedes the original 1,105-test R09 checkpoint. Android
testing also exercises the shared category picker and editor repairs described in the R08 audit.

## Exact Android Artifact

| Artifact | SHA-256 |
| --- | --- |
| Local audit universal AAB | `e0a9ff401788611b93938379578e187aa5bca861e6bfa1c83161b2362087fca9` |
| Local audit universal APK | `c6212e351b3835508854f4244db2c577328faf7e82b02378ec2525e6db7309cb` |

Both artifacts contain 276 native libraries across `arm64-v8a` and `x86_64`, pass strict 16 KiB
ELF/RELRO validation, and the APK passes official `zipalign -c -P 16 -v 4`. Metadata remains package
`com.kanakkupilla.kanakkupilla`, version `0.2.0` (`100200000`), minimum API 31, and target API 36.
Preserved copies are under `artifacts/release/r09-literal-budget-pacing/android/`.

## Native Acceptance Status

| Target | Exact-current result |
| --- | --- |
| Android phone | Exact APK; INR 100 anchored monthly budget with INR 80 current and INR 50 prior actuals, 80% limit use, 100% elapsed, INR 30 more, exact current/prior routes, 1.4x text, privacy persistence, cold relaunch, and stability passed |
| Android tablet | Same exact APK and arithmetic; expanded comparison/routes, fixed action reachability at 1.4x text, cold persistence, and stability passed |
| iPhone | Exact-current rebuild/install and compact standard/maximum-text budget acceptance pending |
| iPad | Exact-current rebuild/install and expanded budget acceptance pending |
| macOS | Exact-current arm64 rebuild/static validation and human wide/compact acceptance pending; Keychain authorization remains owner-gated |
| Windows | Fresh source-hash verification, exact-current ARM64 publish, and wide/compact human acceptance pending |

The phone and tablet each used real local accounts and two explicitly confirmed expense records.
Current and prior drill-downs resolved the exact category/date evidence; privacy masking replaced all
five monetary surfaces and survived a cold restart. Evidence is retained under
`artifacts/ui-audit/2026-08-10/r08-r09/android-phone/` and
`artifacts/ui-audit/2026-08-10/r08-r09/android-tablet/`.

## Security Sequencing

No broad, deep, dependency-vulnerability, secret, or repository-wide security scan ran during
this checkpoint. Per owner instruction, the comprehensive scan runs only after every roadmap item,
automated gate, exact package, six-form-factor human UI matrix, and resulting repair is complete.
Already-known findings remain eligible for repair when encountered.

## Remaining R09 Work

- Produce and statically validate exact-current iOS/iPadOS simulator, macOS, and Windows artifacts.
- Resume the Windows 11 ARM guest and verify a fresh source snapshot before publishing.
- Clean-install and human-test limit usage, elapsed progress, threshold copy, prior comparison,
  missing-FX behavior, privacy masking, current/prior evidence routes, localization, keyboard/focus,
  large text, and compact/expanded adaptation on iPhone/iPad, macOS, and Windows.
- Re-run the authoritative non-security gate after any native-found repair.
