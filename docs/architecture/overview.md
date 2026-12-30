# App Architecture

Kanakkupilla App uses Clean Architecture, canonical Innvt Framework presentation and thin platform hosts. Product finance and local-data authority remain in the App.

```text
Platform.Android -----\
Platform.iOS ----------+--> Kanakkupilla.UI --> Kanakkupilla.Application --> Kanakkupilla.Domain
Platform.Desktop -----/

Platform.iOS ---------\
                       +--> Kanakkupilla.Platform.Apple --> Kanakkupilla.Application
Platform.Desktop(mac)-/

Kanakkupilla.Infrastructure implements Application interfaces and is wired in by host projects.
```

## Layer Rules

- `Domain` owns entities, value objects, enums, domain services, and domain rules.
- `Application` owns use cases, DTOs, validation, orchestration, and platform abstraction interfaces.
- `Infrastructure` owns persistence, local storage, export, encryption, and non-host-specific infrastructure adapters.
- `UI` owns feature MVVM, App composition, product wording, palette, finance presentation and host adapters to canonical presentation.
- Innvt Framework owns reusable layout/navigation, design/icon/motion/accessibility conventions, localization mechanisms and the optional Chat renderer. App descriptors, translations, financial semantics, permission decisions and lifecycle authority remain product-owned.
- The canonical Framework README owns the cross-app application/layer/folder/binding/command conventions; this App overview records their concrete Kanakkupilla boundaries.
- `UI` also owns the reusable rationale gate shown immediately before native permission prompts and
  document pickers; hosts remain the authority for actual operating-system status and access.
- Platform hosts own startup, packaging, lifecycle, permissions, and native service implementations.
- `Platform.Apple` multi-targets iOS and macOS for native behavior shared by those hosts; it does not own product workflows.

## Dependency Rules

- Domain has no project dependency.
- Application references Domain and the portable Framework Abstractions and AI.Abstractions contracts.
- Infrastructure references Application, Domain and Framework Core. Its internal adapter uses canonical operation admission; Application lifetime ports expose Tasks/delegates, never Core reservation types.
- UI references Application, Domain and Framework Core, Design, Avalonia and Modules.Chat.
- Android, iOS and Desktop hosts reference only their matching Framework.Platform adapter, alongside UI/Application/Infrastructure. iOS and macOS Desktop also use the narrowly scoped App Platform.Apple project; that project references Application.
- Hosts compose one real service graph per App/profile lifetime. Reusable mechanisms stay canonical; product workflows and native authority retain their named owners.

## Physical Ownership and Composition

`UI/Features/<Feature>` co-locates feature views and models; `Shell` owns host navigation/composition,
`Presentation` holds cross-feature models, and `Localization` holds App dictionaries/loaders.
`Views/MainView` remains the native root. Inner-layer features keep their genuine owning layer.
Tests live under `tests/architecture`, `tests/unit`, `tests/integration` and `tests/ui` with their
existing project identities. Explicit XAML Link metadata preserves compiled resource URLs;
physical moves do not rename namespaces, assemblies, public types or persisted keys.

Neutral Framework tokens load before App palette/role aliases and canonical styles. Product
styles preserve finance, theme and accessible wording. Existing host leases project initialized
preferences/activity into the canonical motion policy; unknown, inactive or retired owners cannot
grant animation. The final shared theme/template reconciliation remains source work; current
composition is not a claim of runtime parity across all three apps.

## Local Persistence Startup

- Schema migration and security-preference loading run through a bounded asynchronous startup coordinator.
- A generated EF Core model avoids rebuilding relational metadata during every cold process start.
- The generated model initializes on the bounded startup worker because EF's helper-thread path deadlocks under Android Mono AOT.
- Approved financial-literacy and local-notification reconciliation run after the first usable lock or dashboard route.
- Reference-content synchronization removes withdrawn corpus rows while preserving display history for surviving stable IDs.
- Database initialization failures keep the app on a non-sensitive, retryable startup surface.

The current source imports the owned Core/provider/native graph and uses the canonical prepared
SDK phase for EF tooling. Fresh compiled-model output belongs in a disposable source copy and
requires complete independent generated-source admission before runtime-model adoption. Earlier
Android AOT observations retain their original inputs; they do not verify the current graph.

## Work and Orderly Close

App Task-only lifetime ports cover actual producer completion, including external invocation,
scoped database work, native/handle ownership and async finalization. Caller timeout/cancellation
is not producer quiescence. Ordinary Desktop close seals admission, retires UI/navigation on UI,
requests cancellation, joins actual work, then retains one root-provider async disposal Task.
Mobile suspension and OS process termination retain platform limits; no universal async shutdown
or external native-resource settlement is promised.

## Optional Connections

Application owns public connection DTOs and interfaces; Infrastructure supplies two narrowly
allowed HTTPS adapters for direct exchange rates and optional gateway capability discovery.
The private Server repository is developed separately and is not an App build dependency.
Local financial authority and startup remain independent of either connection. Live FX is
default off with a replaceable protected user key. Manual/cached valuation stays available;
provider updates never rewrite recorded amounts, account-native balances or saved FX evidence.
Saved keys are not read back into presentation; credentials stay out of logs and financial backups.

The optional-services Settings child reads only safe in-memory status on navigation. Protected
configuration loads, complete replacement saves, checks, disable and forget are explicit actions.
Only Check connection sends the fixed body-free discovery request. Its lifecycle owner invalidates
optional checks and sensitive drafts on departure, lock or background; foreground schedules no
load, native prompt, timer or request. Late publication requires the current unlocked visit and
local-data generation. Native work retains its real ownership beyond a caller deadline.

Gateway consent is device-owned and excluded from financial backups/exports. Restore/reset disable
it, and erase removes it before database mutation. Unknown or unsuccessful cleanup blocks that
mutation. The explicit Local Command Helper route composes the canonical optional Chat view
through bounded App metadata/templates and current visit/privacy admission. Its deterministic
local commands remain App-owned. Opt-in offline-first personal-finance AI operations
(`IFinanceAiIntelligenceService`) route exclusively through Framework `IUnifiedAiClient` /
`KanakkupillaUnifiedAiHost` backed by compiled `Ava (Ava Core)` (`OfflineOnly` default, explicit
cloud opt-in and linear-time financial PII guard); `LocalAssistantViewModel` keeps AI disabled by
default until explicitly opted in, `ReportsViewModel` and `StatementReviewViewModel` surface strictly
advisory non-mutating AI insights/suggestions, and automatic financial writes remain prohibited.
Portable companion and spatial projection contracts (`ICompanionExperienceService`) support
privacy-masked watchOS/Wear OS glances, non-mutating quick-capture drafts, and visionOS/Android XR
workspace views alongside foldable Android (`AndroidFoldableWindowHelper`) and iOS multi-scene
(`IosAdaptiveViewportObserver`) adapters.

## Source and Execution Readiness

Use the [development guide](../contributing/development.md) for explicit Framework root,
selected SDK, owned feed and matching native/RID operands. Reuse canonical root/process/SDK
policy rather than a second App resolver. The workspace CHECKLIST and coding gate are the live
source authorities. Final shared theme/source rebind, corresponding-source availability, EF
generated-source admission and platform/runtime verification remain separate prerequisites.
Old package/test/native observations retain their dated inputs; source adoption alone grants no
build, test, generator, export or release result.

## Architecture Decisions

- [Balance Sheet Architecture](balance-sheet.md)
- [Financial-Literacy Content Policy](../content/financial-literacy.md)
- [ADR 0001: Native Secure Storage](decisions/0001-native-secure-storage.md)
- [ADR 0002: Shared Navigation And System Back](decisions/0002-shared-navigation-and-system-back.md)
- [ADR 0003: Offline Product Boundary](decisions/0003-offline-product-boundary.md)
- [ADR 0004: Portable Encrypted Backup](decisions/0004-portable-encrypted-backup.md)
- [ADR 0005: Supported Platform Baselines](decisions/0005-supported-platform-baselines.md)
- [ADR 0006: Date and Time Semantics](decisions/0006-date-time-semantics.md)
- [ADR 0007: Financial Decision-Support Boundary](decisions/0007-financial-decision-support-boundary.md)
- [ADR 0008: Cash-Flow Suggestion Mode](decisions/0008-cash-flow-suggestion-mode.md)
- [ADR 0009: Recorded-Data Snapshot Index](decisions/0009-recorded-data-snapshot-index.md)
- [ADR 0010: Canonical Opening Balances](decisions/0010-canonical-opening-balances.md)
- [ADR 0011: Recurring Plan Lifecycle and Calendar Anchor](decisions/0011-recurring-plan-lifecycle-and-calendar-anchor.md)
- [ADR 0012: Recurring Contribution Ledger and Projection](decisions/0012-recurring-contribution-ledger-and-projection.md)
- [ADR 0013: Recurring Occurrence Exceptions](decisions/0013-recurring-occurrence-exceptions.md)
- [ADR 0014: Subscription Lifecycle Evidence](decisions/0014-subscription-lifecycle-evidence.md)
- [ADR 0015: Subscription Renewal Ledger Evidence](decisions/0015-subscription-renewal-ledger-evidence.md)
- [ADR 0016: Loan Amortization and Servicing Evidence](decisions/0016-loan-amortization-and-servicing-evidence.md)
- [ADR 0017: Append-Only Transaction Corrections](decisions/0017-append-only-transaction-corrections.md)
- [ADR 0018: Transaction Category Splits](decisions/0018-transaction-category-splits.md)
- [ADR 0019: Statement Import and Reconciliation](decisions/0019-statement-import-reconciliation.md)
- [ADR 0020: Category Budget Period, FX, and History](decisions/0020-category-budget-period-fx-and-history.md)
- [ADR 0021: Goal Progress Evidence and History](decisions/0021-goal-progress-evidence-and-history.md)
- [ADR 0022: Four-Decision Local Quick Start](decisions/0022-four-decision-local-quick-start.md)
- [ADR 0023: Local Privacy Presentation](decisions/0023-local-privacy-presentation.md)
- [ADR 0024: Contextual Native Access Rationale](decisions/0024-contextual-native-access-rationale.md)
- [ADR 0025: Home Overview Information Hierarchy](decisions/0025-home-overview-information-hierarchy.md)
- [ADR 0026: Unified Local Agenda](decisions/0026-unified-local-agenda.md)
- [ADR 0027: Local Fast Transaction Capture](decisions/0027-local-fast-transaction-capture.md)
- [ADR 0028: Preview-First OFX Interoperability](decisions/0028-preview-first-ofx-interoperability.md)
- [ADR 0029: Deterministic Local Statement Review](decisions/0029-deterministic-local-statement-review.md)
- [ADR 0030: Canonical Account Workspace](decisions/0030-canonical-account-workspace.md)
- [ADR 0031: Canonical Category Presentation Overlay](decisions/0031-canonical-category-presentation.md)
- [ADR 0032: Literal Budget Pacing and Period Evidence](decisions/0032-literal-budget-pacing-and-period-evidence.md)
- [ADR 0033: Goal Templates and Creation Evidence](decisions/0033-goal-templates-and-creation-evidence.md)
- [ADR 0034: Coordinated Local Data Operations](decisions/0034-coordinated-local-data-operations.md)
- [ADR 0035: Calendar Account Funding](decisions/0035-calendar-account-funding.md)
- [ADR 0036: Recorded Loan Principal](decisions/0036-recorded-loan-principal.md)
- [ADR 0037: Forward Representation and Recovery](decisions/0037-forward-representation-and-recovery.md)
- [ADR 0038: Optional Cached Exchange Rates](decisions/0038-optional-cached-exchange-rates.md)
- [ADR 0039: Optional Gateway Capability Connections](decisions/0039-optional-gateway-capability-connections.md)
- [App Threat Model](../security/threat-model.md)
