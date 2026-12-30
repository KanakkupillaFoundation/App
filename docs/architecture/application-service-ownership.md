# Application Service Ownership

Kanakkupilla keeps application orchestration in `Kanakkupilla.Application` and keeps persistence,
native APIs, and Avalonia controls behind injected interfaces. Service files follow these ownership
rules so contributors can change one workflow without searching a catch-all module.

## File Rules

- One public application service per file. The filename matches the public service type.
- Small internal policies may have their own file when more than one service uses the invariant.
- DTO mapping that belongs to one use case stays private to that service.
- Pure financial arithmetic belongs in Domain services and must have direct domain tests.
- Repository implementations, EF transactions, and native APIs do not move into Application.
- UI state, commands, and adaptive layout behavior remain in `Kanakkupilla.UI`.

## Phase-One Split

`PhaseOneServices.cs` predates this convention and accumulated five unrelated service types. The
safe extraction order is deliberately behavior-preserving:

1. `PhaseOneAlertService.cs` (complete)
2. `PhaseOneDashboardService.cs` (complete)
3. `PhaseOneReportExportService.cs` (complete)
4. `PhaseOnePlanService.cs` (complete)
5. `PhaseOneSetupService.cs` (complete)

Each extraction keeps the namespace and public API unchanged. The source split is complete and is
accepted only after the full format, architecture, unit, integration, UI, and Release build gates
pass. Later decomposition
inside an individual service requires a real ownership boundary or independently testable policy;
line count alone is not permission to create indirection.

The same audit found the former `WorkbookServices.cs` bundle. It is now split into
`WorkbookSetupService.cs`, `NavigationPreferenceService.cs`, `LocalAssistantService.cs`, and the
non-service `FeatureIds.cs` catalog.

`TransactionCaptureService.cs` owns bounded local defaults and named shortcuts for the manual
transaction form. It does not own ledger writes: confirmed financial evidence remains exclusively
with `TransactionService.cs`.

`FinanceAiIntelligenceService.cs` routes opt-in receipt categorization, cashflow anomaly insights,
natural-language ledger Q&A, and semantic embeddings through `IUnifiedAiClient` (`Ava Core`) under
strict offline-first and redaction policies without mutating ledger state.

`CompanionExperienceService.cs` projects privacy-masked-by-default companion wrist snapshots
(watchOS/Wear OS), uncommitted quick-capture handoffs, and spatial Reports workspaces (visionOS/Android XR)
using existing Application read services.

## Review Gate

A pull request that adds a second public service to an existing service file must explain why the
types share one lifecycle and cannot be independently owned. New catch-all `Helpers`, `Managers`,
or `Common` modules are rejected unless their responsibility is named and bounded.

`ApplicationServiceOwnershipPolicyTests` enforces at most one public `*Service` class per
Application service file and requires that service's filename to match its type.

## Operation lifetime

UI consumers use the explicit keyed service registrations described by
[ADR 0034](decisions/0034-coordinated-local-data-operations.md). Their typed facades own an outer
coordinated operation and a fresh asynchronous scope; ordinary nested application services share
that scope and its atomic unit of work. A singleton view model must never retain an ordinary
scoped data service from the root provider. Native prompts and platform adapters remain outside
the data gate, with owner/generation checks inside each data phase where required.
