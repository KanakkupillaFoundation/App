# Changelog

All notable user-facing App changes should be documented here.

This project follows a pre-1.0 development model until the first stable public release.

Current development version: `0.2.2` (build `100202000`).

## [Unreleased]

- Framework Wave 35 Zero-Loss Migrations, Pre-Update Snapshot Restore, Custody Upgrade Continuity, `.NET 10.0.405` / `Xcode 27.3` Lockstep & Signed `Kanakkupilla.app` (`0.2.2`/`100202000`): synced `global.json` via `sync-toolchain.py` (`10.0.405` / `10.0.405.2`), `scripts/public-source.json` (`2606579a...`), `eng/PublicSourceReadiness.json`, `Wave32SovereignAndMultiAbiPolicyTests.cs`, and `ReleaseToolchainPolicyTests.cs` (`10.0.405` / `10.0.405.2` fallbacks) to `Framework` Wave 35 (`fe7094fd99a824c572b93f163063aaa8304972c7`, `PublicSource.json` SHA-256 `0d11bcf45c9ddc9c080eaa0bb58836d3258c167208be71e7f96ce939e2ea39e3`, `912` listed files, `22` excluded); wrapped `DatabaseInitializationService.MigrateWithSafetyBackupAsync` inside `InnvtDatabaseMigrationSnapshotGuard.ExecuteProtectedUpgradeAsync` (`LocalSource`) / `InnvtContractDatabaseMigrationSnapshotGuard.ExecuteProtectedUpgradeAsync` (`OpenSource`) with rolling SHA-384 snapshots under `migration-snapshots/`, `DatabaseMigrationRecoveryRequiredException` (`DowngradeRequired`, `MigrationFailedRestored`) inheriting `InvalidOperationException`, and unknown-migration classification in `DatabaseMigrationHistory`; wired Wave 35 calm recovery actions (`CanRestoreFromBackup`, `BackupSummaryPreview`, `RestoreFromBackupRequested`, `RetryRequested`) through `StartupDatabaseRecoveryHandlers`, `LocalStartupRefusalView.axaml.cs`, `App.axaml.cs`, and `DesktopDatabaseRecoveryCoordinator` (non-destructive verified snapshot & `.kpbackup` restore discovery + retry); added Wave 35 snapshot, downgrade, custody-promotion (`CustodyUpgradeMasterKeyProvider`), and UI regression tests (`DatabaseInitializationServiceTests.cs`, `MacOsCustodyUpgradeContinuityTests.cs`, `Wave34CalmStartupRecoveryTests.cs`) and updated 5 pre-existing schema tests to `Assert.ThrowsAnyAsync<InvalidOperationException>`; synced Figma `MQZMwj40dCqJ507jWyczeQ` `02 · Desktop` (`1829:8560` `WAVE 35 · Desktop · Snapshot Restore & Downgrade Protection`, visually screenshot-verified); refreshed Wave 46 corresponding source (`snapshot-wave46-20270101` + `03bae3c5c66a1daf66338a279aeeade1653c57eb678953fa52bc8bfe2b441cbb` zip), `catalog.json` (`Microsoft.NET.ILLink.Tasks/10.0.16` for `macos` & updated `SQLitePCLRaw.core/3.0.6-innvt.owned2` hash), `shared-source-components.json`, `THIRD-PARTY-NOTICES.txt` (`967,977` B), and `provenance.json`; rebuilt, ad-hoc signed, and verified `artifacts/release-wave46/Kanakkupilla.app` (`net10.0-macos`, `osx-arm64`, `0.2.2`/`100202000`, `201M`, `executableSHA256=32c8bcf2131b2b53eaeeb29f230081a61d047566a2564aaefeb37d0676972c02`, `validate-macos-app.sh`, `codesign --verify --deep --strict`, `verify-distribution-notices.py` `3e73e3ce...`, and isolated `CFFIXED_USER_HOME` cold/warm launch `COLD_ALIVE=1`, `WARM_ALIVE=1`, `SECURITY_AGENT_DELTA=0`, `0` stdout/stderr).
- Framework Wave 34 Calm Single-Surface Startup Recovery, `ResetForFreshStart()` & `c376dfd2` Lockstep (`0.2.2`/`100202000`): updated `LocalStartupRefusalView.axaml` (`MaxWidth="620"` unclipped surface) and `LocalStartupRefusalView.axaml.cs` (`DatabaseKeyUnavailable` calm plain-English `ErrorTitle`/`ErrorSummary` with zero `"Keychain"`/`"SQLCipher"`/`"vault"` jargon, `OnboardingLogoHelper.CreateLogoBadge(36)` `LogoContent`, and technical Keychain/SQLCipher/vault recovery details moved strictly inside collapsed-by-default `"Technical details"` `DetailDiagnostics`); added `ResetForFreshStart()` to `IOnboardingExperienceService` and `OnboardingExperienceService` (`_gate.ResetForFreshStart()` across `LocalSource` & `OpenSource`) and wired `DesktopDatabaseRecoveryCoordinator.ArchiveCore` to reset onboarding state immediately after archiving unreadable legacy database files so reopening routes cleanly into persistent Wave 33 Visual Onboarding (`FirstTimeOnboarding`); synced `scripts/public-source.json`, `eng/PublicSourceReadiness.json`, and `Wave32SovereignAndMultiAbiPolicyTests.cs` to `Framework/eng/PublicSource.json` SHA-256 `c376dfd27b8c14545606beafbba7f2bf1c524c827b5ca0b367b691773f3daec4` (`904` listed files, `22` excluded); added headless UI & integration regression tests (`Wave34CalmStartupRecoveryTests.cs` + `Wave33OnboardingExperienceServiceTests.cs` `ResetForFreshStart` & `legacy-*` terms re-onboarding); synced Figma `MQZMwj40dCqJ507jWyczeQ` `02 · Desktop` (`1827:8690` `WAVE 34 · Desktop · Calm Startup Recovery`, screenshot-verified); passed targeted Release checks (`OpenSource` `Architecture.Tests` `81/81` & `Domain.Tests` `290/290`, `LocalSource` `Architecture.Tests` `81/81`, `Application.Tests` `MacOsLegacyMigrationAndArchiveTests` `10/10`, `Infrastructure.Tests` `Wave33|ProtectedLocalDatabaseRecovery` `6/6`, `UI.Tests` `LocalStartupRefusal|StartupRefusal|Wave33|Wave34` `33/33`, `Kanakkupilla.Platform.Desktop` `osx-arm64` `net10.0` `0w/0e`, `dotnet format whitespace` `0`, Python `136/136`, metadata & literacy validators). Refreshed `net10.0-macos` `.app` bundle build via `build-macos-app.sh` stopped at `_ValidateXcodeVersion` because host `Xcode 27.3 (27C47)` conflicts with pinned workload `27.2.10029` and `Framework/eng/AppleToolchain.targets` (`IAPPLE001`), leaving `artifacts/release-wave45/Kanakkupilla.app` intact pending host Xcode/workload alignment.
- `Agenda` `Calendar.Core` `OpenSource` Alignment & Framework `077e1b39` Lockstep (`SLOT-2` Polish Batch): gated the remaining `3` downstream `Agenda` files (`Application/Features/Agenda/AgendaDateRangeCalculator.cs`, `UI/Features/Agenda/UnifiedAgendaViewModel.cs`, `tests/ui/Kanakkupilla.UI.Tests/UnifiedAgendaViewModelTests.cs`) behind `#if INNVT_FRAMEWORK_LOCALSOURCE` with self-contained portable `#else` civil-range and browse-state implementations (`0` remaining ungated `Innvt.Framework.Calendar.Core` usages across `Domain`/`Application`/`UI`/`UI.Tests`, matching `RecurrenceCalculator.cs` `a9d4254`); bumped `scripts/public-source.json`, `eng/PublicSourceReadiness.json`, and `Wave32SovereignAndMultiAbiPolicyTests.cs` to the governance-excluded `Framework/eng/PublicSource.json` SHA-256 `077e1b3968c83fbb1b3594026e1ceb75ee0d29b57eab42cb4342bc0188ac2772` (`902` files, `22` excluded).
- `Domain/RecurrenceCalculator.cs` `OpenSource` Mode Alignment (`SLOT-2`): added self-contained portable civil recurrence helpers behind `#else` (`!INNVT_FRAMEWORK_LOCALSOURCE`) matching `Innvt.Framework.Calendar.Core` parity in `LocalSource` while eliminating compile/runtime `Calendar.Core` coupling in `OpenSource` and `OfficialPackage` modes, plus cross-mode end-of-month/leap-day clamping tests in `RecurrenceCalculatorTests.cs`.
- Wave 45 / Phase 4 Step 24 Wave A1 — Zero-Clutter Visual Onboarding, Encrypted Backup Destination Preference, 3-State Startup Gate, CNSA 2.0 Notice Convergence & Repo Governance (`0.2.2`/`100202000`): adopted Framework Wave 33 onboarding across all platforms (`IOnboardingExperienceService` / `OnboardingExperienceService` with dual `LocalSource` + `#if INNVT_FRAMEWORK_OPENSOURCE` support, `IAppOverlayCoordinator` / `AppOverlayCoordinator`, `PickFolderAsync` folder-picker abstraction with ADR 0024 rationale gate, `KanakkupillaOnboardingContent` / `OnboardingLogoHelper` / `Wave33FrameworkBridge`, flash-free `LoadingShell`, persistent `FirstTimeOnboarding` -> once-per-version `WhatsNewUpdate` auto-shown on reaching `DashboardViewModel` -> `WorkspaceReady`, `Settings` re-entry with embedded `InnvtBackupPreferenceStep`, `"View What's New"` & `"Read full Terms & Privacy"` modals, and best-effort `0600` `innvt-backup.manifest.v1.json` sidecar writes on manual backup); updated `AGENTS.md` (`SharedServices <-> Framework` exclusive gateway rule), canonical `.githooks/pre-push` across all 4 repos (`App`, `Website`, `Server`, `Tools`), and Framework Wave 33 lockstep (`scripts/public-source.json` `070ab0be...`, `eng/PublicSourceReadiness.json` `de4427a9...`, `shared-source-components.json` `snapshot-wave45-20261230` `903` files, `catalog.json` `132` packages aligned to CNSA 2.0 `BouncyCastle.Cryptography/2.7.0` + `Microsoft.*.Cryptography/10.0.16` + `Innvt.Framework.Contracts*`, `THIRD-PARTY-NOTICES.txt` & `provenance.json`); synced official Figma `MQZMwj40dCqJ507jWyczeQ` Wave 33 Desktop (`1825:8529`) & Mobile (`1825:22552`) parity frames (`Pending` tags, screenshot-verified); staged & validated `artifacts/release-wave45/Kanakkupilla.app` (`osx-arm64`, `201M`, `executableSHA256=a4561ff825c0f9a30b4a311cc44b73365c3a192267654f07864e10c11a5909c9`, `Distribution notices verified` `SHA256=377a7d82...`, `codesign` & isolated `6s` `CFFIXED_USER_HOME` smoke `0` stdout/stderr); documented pre-existing `OpenSource` `RecurrenceCalculator.cs` (`Calendar.Core`) gap separately outside Wave 33 (`1049/983/66` `[x]` counts preserved pending human/Coordinator review).
- Wave 44 / 44.1 Mobile Polish, `PlanViewModel` Crash Fix & Live `AlarmManager` Smoke Preparation (`0.2.2`/`100202000`): fixed narrow phone (`< 600dp`) Welcome card clipping (`"01 · CLARIT"`) and mid-word tip/badge wrapping (`"SMART MC"`, `"Spendin\ng"`) cleanly in shared portable Avalonia layout (`OnboardingView.axaml` / `OnboardingView.axaml.cs`), resolved cross-platform unhandled UI command crash caught on Android API 36 by adding shared `RunDomainMutationAsync` + guarded `RefreshLocalNotificationsAsync` in `PlanViewModel.cs` (covering `AddLoanEmiAsync`, `AddSubscriptionAsync`, `AddRecurringExpenseAsync`, `AddGoalAsync`, and all `Delete*`/`Archive*`/`Toggle*` commands so 0-account `"Start empty"` policy refusals display in status instead of crashing), added targeted headless UI tests (`56/56` `PlanLifetimeTests`/`Wave35UiParityTests`/`Onboarding` pass, `0` warnings in modified files), staged `scripts/dev/wave44_android_host_smoke.py` (with `logcat -d -t 120`, zero-account non-crash check, `"Wave44Checking"` account creation, `"Wave44Loan"` EMI -> `ALARMS_BEFORE_COUNT > 0`, `adb install -r`, and `ACTION_MY_PACKAGE_REPLACED` `ALARMS_AFTER_COUNT > 0`), and rebuilt & validated Wave 44.1 bundles in `artifacts/release-wave44/` (`Android` Release APK `58bb07a4...` + AAB `6d13e441...` `304` ELF & Debug APK `66f5424d...` `824` ELF all `16 KB` aligned + notices verified; `macOS` `Kanakkupilla.app` `196M` `7897aa29...` `validate-macos-app.sh` & isolated launch `0` stderr; `iossimulator-arm64` Release `120M` `c48c7899...` `validate-simulator-app.sh` + Debug `90361463...` `codesign` & notices verified). `G064.02.08.02.05` (`[x]`, `1049/983/66`) closed via Coordinator live API 36 run (`KAN_W441_RC=0`: Debug `3997` + Release coexistence, `Start empty` -> `Local reminders: On`, zero-account `Add EMI` non-crashing `ADD_EMI_PID=4204`, `"Wave44Checking"` + `"Wave44Loan"`, `ALARMS_BEFORE_COUNT=3` -> `adb install -r` `LocalNotificationReceiver` `proc 6846` -> `ALARMS_AFTER_COUNT=4` `origWhen=1798774200000`, plus `/Applications/Kanakkupilla.app` Wave 44.1 strict-signed install); `G064.02.08.02` & `G065.02.02.06` stay `[ ]` pending Apple notification delegate/inventory and Figma/publication acceptance.
- Adopted Framework Wave 32 (`PublicSource.json` `0da1a76c...` across `871` files, `168,575` B, `tokens.json` `75f6e6a4...`, `snapshot-wave43-20261229`, deterministic corresponding-source archive `0ffe606f...` `3,119,718` B, `THIRD-PARTY-NOTICES.txt` `872,703` B `c25cd03b...`), synced `Repositories/Website` Framework Wave 32 `design-tokens.css` (`aria-current` navigation styling) & `source-manifest.json`, configured `Kanakkupilla.Platform.iOS.csproj` fast simulator interpreter settings (`MtouchLink=None`, `UseInterpreter=true`, `MtouchInterpreter=all`, `RunAOTCompilation=false`, `MtouchUseLlvm=false` for `iossimulator-arm64`/`iossimulator-x64` while preserving device AOT), added `artifacts/framework-build` runtimeconfig fallback in `validate-simulator-app.sh`, applied Android soft-keyboard `WindowSoftInputMode = SoftInput.AdjustResize` (`MainActivity.cs`) & `PlanView`/`FinanceFeatureView` action-row spacing, and passed full pre-release verification (`5,080/5,080` App `.NET` + `59/59` Server + `136/136` Python + `7/7` Website + `5/5` Next.js) alongside validated `macOS` (`196M`, clean + Wave 42 upgrade `CFFIXED_USER_HOME` smoke), multi-ABI `Android` (`304`/`824` 16 KB ELF, `zipalign`, AAB `target_sdk=36`, `predictive_back_enabled=true`), and `iossimulator-arm64` (`120M` Release + Debug, `6/273/0`) builds in `artifacts/release-wave43/`. Staged `scripts/dev/wave43_android_host_smoke.py` & `scripts/dev/wave43_ios_host_smoke.py` for Coordinator host execution; Coordinator host runs verified `/Applications/Kanakkupilla.app` (`codesign --strict` PASS), `iPhone 18 Pro` (`5D7535B1...`) Debug/Release distinct containers + `UNUserNotificationCenter` logs + `kanakkupilla-wave43-ios-launch-10s.png`, and `Tapal_Resume_API36` (`emulator-5554`) Debug/Release coexistence (`PIDs 4018/4284`) + `ACTION_MY_PACKAGE_REPLACED` `LocalNotificationReceiver` wakeup (`proc 5951`), promoting `G064.02.07.02` (`[x]`, `1049/982/67`) while keeping live `AlarmManager` schedule/reschedule (`ALARMS=0`) and Welcome narrow-phone card wrap polish `[ ]`.
- Adopted Framework Wave 31 (`PublicSource.json` `2e8cfc0f...` across `866` files, `snapshot-wave42-20261229`, deterministic corresponding-source archive `e7251512...`, `THIRD-PARTY-NOTICES.txt` `872,703` B `ecb0aeb8...`): wired `InnvtDesktopBootstrap`, `DesktopShutdownDrainCoordinator` (with synchronous `NotifyShuttingDown()` on desktop close), `InnvtStartupRecoveryHost` + `SolidSurfaceAdaptation` on `DatabaseKeyUnavailable`, `ProfileArchiveCoordinator` (`archive-receipt.json`), `LegacyKeychainMigrationCoordinator`, `DeduplicateUnchangedSourceNotifications => true`, and `InnvtDesktopSecureStorageAdapter` (`secrets.v1.enc` with non-destructive Wave 41 `secure-storage.mac.v1.vault` / `secure-storage.v1.json` auto-upgrade and Wave 31 `-34018` `TeamIdSignedUnentitled` -> `Local0600` safeguard); staged signed `artifacts/release-wave42/Kanakkupilla.app` (`0.2.2`/`100202000`, `196M`, `executableSHA256=3120355e669f6770741464b7e6d1a73319bc59bc8e0337ce5edf8eab46ff8bd1`, `170/170` targeted `.NET` + isolated clean & Wave 41 upgrade smoke pass, `SECURITY_AGENT_DELTA=0`).
- Synced Framework Wave 30 (`PublicSource.json` `f2b70276...` across `843` files, `tokens.json` `75f6e6a4...`), updated `shared-source-components.json` + `THIRD-PARTY-NOTICES.txt` + `provenance.json` + `snapshot-wave40-20261228`, updated Website `Innvt` `source-manifest.json`, and wired Ava Wave 30 `19/19` C-ABI Firecrawl exports (`A7E17894-3253-318C-8105-111B907C3EA3`, `8` ABI-1 + `7` `ava_memkernel_*` + `4` `ava_firecrawl_*`, `FirecrawlV1` on `AvaRuntimeStatusDto`, and optional offline `IFirecrawlEngine` DI registration via `KanakkupillaUnifiedAiHost`), verified on `SLOT-1` (`Architecture` `78/78`, `Application` `5/5`, `Infrastructure` `16/16`, `UI` `11/11`, `Next.js` `5/5`, `Python` `136/136`, staged signed `artifacts/release-wave40/Kanakkupilla.app` `195M`) while preserving `OfflineOnly` air-gap and `[T]/[A]` trust-ring isolation.
- Synced Framework Wave 29 / relocated sibling `Framework` (`PublicSource.json` `98fc5abc...` across `840` files, `tokens.json` `75f6e6a4...`), updated `shared-source-components.json` + `THIRD-PARTY-NOTICES.txt` + `snapshot-wave39-20261228`, synced Website `Innvt` tokens/manifest, and adopted Ava Phase 20 (`BAECFE8C-5241-3539-987F-295FEEE39A7D`, `15/15` C-ABI symbols = `8` ABI-1 + `7` `ava_memkernel_*`, `6` Stage-2 / `56` total catalog models, `IMemKernelStore` DI & native runtime integration via `KanakkupillaUnifiedAiHost`) while preserving `OfflineOnly` defaults and financial PII redaction.

- Added optional localized emergency-fund, home, education, healthcare, and travel goal templates
  that prefill only name and icon. Goal creation now fixes name, icon, owner, currency, start date,
  and manual opening baseline as evidence across the editor, service, and SQLite boundary; target
  amount/date revisions remain append-only. Goal cards publish included/excluded sources and
  literal daily/monthly required pace without forecast, advice, account inference, or auto-posting.
- Added literal local budget pacing with separate limit-usage and inclusive period-elapsed
  progress, anchored previous-period actual comparison, published 80%/100% threshold language,
  strict manual-FX incompleteness, privacy-aware amounts, and exact canonical transaction evidence
  routes. The method adds no score, forecast, advice, rollover, second ledger, or network service.
- Added a profile-scoped category presentation workspace with one-level grouping, localized custom
  labels, packaged icons, accessible colors, visibility, ordering, optional Must/Need/Want expense
  nature, and alias-aware search across transaction, budget, import-review, and automation pickers.
  Canonical category keys remain unchanged for ledger, split, budget, report, import, correction,
  backup, and export behavior.
- Added a canonical local account workspace with deterministic account groups and reporting roles,
  ledger-derived trends and recent activity, archived history, explicit manual-FX incompleteness,
  private minimum/maximum balance alerts, and one adaptive detail surface for compact navigation
  and expanded tablet/desktop master-detail layouts.
- Rebuilt manual transaction entry as adaptive local fast capture with expense/income/transfer
  segments, bounded decimal calculator input, direct keyboard entry, per-type confirmed defaults,
  explicit named templates, progressive split/date/note/tag details, and a separate review step
  before the existing canonical transaction or append-only correction service is called.
- Added one local-only agenda for planned income, recurring expenses, EMIs, subscriptions,
  recurring savings, recurring investments, and goal reviews. Home shows a compact preview, Plan
  provides deterministic day/week/month views, due cash movement requires two-stage confirmation
  through the existing evidence services, and optional reminders remain generic and private.
- Rebuilt Home around one local-only, evidence-backed first viewport for net-worth completeness,
  accounts, required monthly obligations, budget pace, goal progress, and alerts. Compact, medium,
  and expanded layouts share the same calculations, privacy masking, accessible actions, and
  drill-down ownership without promotions, advice, or fabricated values.
- Added a localized, accessible shell Back affordance for hosts without a reliable native Back
  gesture while preserving feature-owned internal Back behavior and Android system Back handling.
- Rebuilt goals around explicit non-ledger manual progress plus immutable linked saving/investment
  contribution evidence, deterministic versioned pacing and deadline alerts, visible completed
  goals, native target dates, immutable definition history, migration backfill, and archive-only
  lifecycle semantics.
- Rebuilt category budgets around start-date-anchored periods, canonical expense categories,
  strict manual FX completeness, split/correction-aware actuals, deterministic near-limit and
  over-budget alerts, immutable definition history, migration backfill, and archive semantics.
- Replaced free-text recurring-expense categories with the canonical household expense set across
  setup, Plan, and the feature editor, while preserving unchanged legacy categories during edits;
  added explicit service-restart idempotence coverage for recurrence materialization.
- Added strict, preview-first statement CSV import for active accounts with exact opening/closing
  reconciliation, deterministic new/match/duplicate/conflict outcomes, stale-preview revalidation,
  10,000-row and 5 MiB limits, canonical ledger posting, immutable source evidence, transaction
  provenance, export/backup/restore/erasure coverage, and hostile-input protection.
- Added category splits for ordinary manual expenses: two to twenty distinct allocations must
  equal one parent transaction exactly, while account movement remains one canonical posting.
  Budgets, filters, reports, history, CSV/PDF, JSON export, encrypted backup/restore, correction
  reversals, SQLite guards, and local-data erasure now preserve the same allocation evidence.
- Replaced ordinary transaction edits and deletes with reason-required, append-only corrections:
  corrections atomically append an exact reversal and current replacement, while voids append only
  the reversal. Balances, budgets, reports, account activity, CSV/PDF output, JSON export, encrypted
  backup/restore, erasure, SQLite constraints, and the adaptive history UI share the same evidence.
- Added deterministic loan amortization, user-confirmed EMI payments, principal prepayment with
  reduce-tenure or reduce-EMI strategies, rate changes with fixed-EMI or fixed-tenure strategies,
  payoff countdowns, immutable servicing snapshots, and reversible external settlement. Payment
  evidence creates a canonical local expense only and never contacts or instructs a lender.
- Added two-stage subscription-renewal confirmation that creates one immutable local expense and
  canonical debit posting, advances due previews and reminders from evidence without moving the
  cadence anchor, and participates in migration, export, restore, and guarded archive behavior. The
  action does not contact or charge the merchant.
- Added subscription trials, explicit cancel-at-renewal confirmation and restoration, automatic-
  renewal state, immutable price/lifecycle history, legacy backfill, restore/export enforcement, and
  transactional rollback; cancellation does not contact a merchant or fabricate a charge/refund.
- Added reversible, auditable skip-next controls for EMI, subscription, recurring-expense,
  investment, and saving schedules; next-run previews and reminders advance without changing the
  anchored cadence, and schedules with skip history use archive instead of hard deletion.
- Replaced hard-coded recurring-form defaults with editable cadence, account, start/end, billing,
  due-day, loan-balance, tenure, interest-rate, and essential-subscription fields. All five schedule
  families now expose edit, pause/resume, archive, and guarded-delete controls.
- Added typed recurring investment and saving instruments, optional goal/asset links, explicit
  saving source/destination accounts, versioned return projections, and confirmation-only immutable
  contribution transactions with duplicate protection and atomic goal progress.
- Separated pause/resume from archive for EMIs, subscriptions, recurring expenses, investments, and
  savings; paused rows stay visible and editable, reminders follow active state, and every row shows
  an anchor-preserving next-run preview.
- Corrected recurrence catch-up so a query that starts between occurrences cannot shift the saved
  daily, weekly, month-end, or custom-month cadence.
- Made every nonzero account opening balance an immutable, visible canonical transaction and ledger
  posting; legacy databases are backfilled, while cash-flow reports exclude opening provenance.
- Added optional user-recorded gross income and tax-withheld fields while preserving net credited
  income as the dashboard and cash-flow amount; Kanakkupilla does not calculate or advise on tax.
- Removed the synthetic USD exchange-rate fallback and added an offline manual-rate editor with required provenance and recorded timestamps.
- Made dashboard, plan, goal, projection, funding, report, and finance-detail calculations disclose missing manual rates; preferred-currency totals now use source and target rates instead of silently displaying excluded values as zero.
- Added a deterministic asset option worksheet that compares user-entered sell, hold, and repair arithmetic with visible formulas, no saved assumptions, no option ranking, and an explicit securities-advice boundary.
- Replaced the unreviewed 1,095-item financial-tip corpus with a four-item, versioned, officially sourced education manifest; upgrades remove withdrawn rows, active guidance is localizable across all 12 supported languages, and CI enforces the editorial boundary.
- Added confirmation-only cash-flow rules with due suggestions, canonical ledger posting, durable audit history, reverse-order undo, and a transparent monthly time-reclaimed estimate; no bank payment or external money movement is performed.
- Replaced the opaque dashboard health score with a versioned recorded-data snapshot index whose four factors, literal formulas, missing-input behavior, and unvalidated product boundary are visible to the user.
- Cleared cached dashboard values and factor details on tab/root navigation, blocked locked refreshes from requesting financial data, and forwarded shell lifecycle exits to the active feature.
- Added metadata-preserving edit, archive, and guarded delete workflows for income, recurring investments, and recurring savings, including current-profile and linked-account ownership enforcement.
- Required every cash-moving planning item to use an active account owned by the current local profile, with explicit account selection and account-currency defaults in all six feature forms plus a deterministic active-account fallback for older Plan forms.
- Documented calendar-date versus UTC-instant behavior and added month-end, leap-day, DST, and time-zone test vectors.
- Added reusable two-stage destructive confirmation for EMI, subscription, and recurring-expense
  deletion plus history-preserving budget/goal archive.
- Replaced empty Budget and Goal list placeholders with responsive progress cards, edit/history,
  and guarded archive actions.
- Renamed the rule-based assistant to Local Command Helper and removed the nonfunctional voice affordance.
- Corrected monthly reports to convert with explicit manual FX rates, disclose excluded rows, and separate recorded actuals from planned recurring amounts in UI and exports.
- Added open-source governance files and contributor documentation.
- Added the planned cross-platform support matrix for Android, iOS, iPadOS, Windows, and macOS.
- Added repository architecture documentation for the public App boundary.
- Unified Android and Apple package versions through one guarded shared version source.
- Replaced steady-state deprecated Android encrypted preferences with a versioned Keystore envelope
  and tightened Apple Keychain items to unlocked, device-only protection.
- Added explicit Android backup/transfer exclusions, a mobile threat model, and a privacy notice.
- Prevented financial screens from appearing in Android Recents and Apple app-switcher previews.
- Added a local `Hide financial amounts` preference that masks read-only financial values and their
  accessibility names across shared Android, iOS/iPadOS, macOS, and Windows UI without changing
  ledger data, calculations, backups, reports, or user-invoked exports.
- Added one contextual native-access rationale for notifications, biometric opt-in, backup and
  statement pickers, personal-data export, and report export, with Back/background cancellation,
  keyboard focus, retryable-denial versus system-settings-required handling, and no launch-time
  prompts or unused camera/photo/location/storage permissions. Denial and rationale cancellation
  repaint their opt-in controls Off, while unsupported platform capabilities remain disabled.
- Added a persisted app text-size preference that combines with operating-system accessibility text
  scaling and is reapplied after startup and encrypted backup restore.
- Added a confirmed preference reset that preserves profile, security, setup, and financial data.
- Added a confirmed, native-picker personal-data JSON export with a documented plaintext format that
  excludes PIN credentials and lockout internals.
- Corrected local-data deletion to erase assets, ownership, valuation history, and liabilities and to
  reset per-user financial-tip display history.
