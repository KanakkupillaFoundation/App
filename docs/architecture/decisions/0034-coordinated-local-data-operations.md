# ADR 0034: Coordinated Local Data Operations

- Status: Accepted
- Date: 2026-09-30
- Extends: [ADR 0003](0003-offline-product-boundary.md) and [ADR 0019](0019-statement-import-reconciliation.md)

## Context

Singleton view models previously retained scoped persistence graphs resolved from the root.
Parallel dashboard reads, background Plan work and rapid navigation could share one EF context
or join an unrelated unit-of-work transaction. Giving each method a new context alone would still
allow races between confirmation, erasure and database replacement.

## Decision

- UI consumers request the explicit `LocalDataServiceKeys.Ui` registration. Typed singleton
  facades enter `ILocalDataOperationCoordinator`, create one asynchronous dependency scope,
  await the complete operation and dispose the scope before releasing the gate.
- The runner requests the gate before scheduling work, then dispatches the entire scope, service resolution,
  operation and disposal to the worker pool. A free gate may complete synchronously, and
  [Microsoft.Data.Sqlite async I/O executes synchronously](https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/async).
  `ConfigureAwait(false)` alone cannot protect the presentation thread from that work. Current-profile
  calls capture their generation before waiting and recheck it on the worker before resolving the scope.
  Native prompts and presentation updates remain outside the runner; callers await their results
  on their presentation context. The shared gate still serializes complete operations.
- Ordinary application services stay scoped. Nested calls inside a use case use that same scope,
  context and unit of work without reacquiring the outer gate. Legitimate atomic transactions
  are preserved. Ambient ownership, reflection-generated proxies and per-repository locks are
  excluded from this boundary.
- Startup and deferred content synchronization acquire the same gate around their ordinary scope.
  Native notification reconciliation runs outside that scope to avoid nested gate acquisition.
- A separate bounded singleton retains only one statement preview, source bytes and immutable
  workflow data. Confirmation consumes its token once and recomputes against current data inside
  the operation scope. Scoped EF objects never escape into preview state.
- Background, lock, restore and erasure invalidate relevant presentation generations and previews.
  Late view loads and authentication results cannot publish or unlock another visit or replaced
  profile. An already requested atomic financial write may finish; departed UI cannot publish it.
- Commands that resolve an implicit current profile or latest target capture the data generation
  before waiting for the gate. This includes setup/security and appearance preferences, layout,
  category presentation, capture defaults/templates, latest statement-review undo, manual FX,
  recovery/erasure, and report or personal-data exports. If that generation changed, the runner
  rejects the queued operation before resolving a scope or consuming its input/output stream.
  An operation that already entered keeps its owned atomic lifetime. Explicit-ID financial
  operations retain their canonical ownership checks and ordinary coordinated scope.
- `PresentationVisit` provides explicit visit snapshots and cancellation for consumers and their
  embedded editors. Departure invalidates synchronously; parent views propagate it to children.
  Inputs and mutation targets are copied before awaiting. Late success, failure, busy state,
  callbacks and navigation require their original visit and applicable selection/request owner.
- Navigation centrally rejects protected destinations and back-stack handling while locked,
  before resolving or configuring a protected view. Existing Lock and Onboarding visits are
  retained so late navigation cannot restart native authentication or interrupt initialization.
  Startup and Lock remain public entry points;
  synchronous and asynchronous lifecycle failures are observed without stopping lock routing.
- A stale security-write completion keeps a conservative lock barrier and routes through a fresh
  startup policy read instead of configuring disabled protection or unlocking from the old view.
  Startup policy results require the original request and data generation; invalidated results
  remain on a fail-closed retry screen. A current PIN-enabled policy requires fresh verification.
- Every committed restore and successful erasure establishes conservative protection and routes
  to a new Onboarding policy read. Settings cannot apply a post-commit disabled policy itself.
  Committed erasure with incomplete managed-file cleanup may retain a cleared, protected Settings
  screen for an owned cleanup retry; a departed completion uses Onboarding instead. External
  files chosen by the person are preserved.
- Lifecycle lock enforcement preserves public Onboarding initialization and retry. A deferred
  dispatcher callback rechecks the current protection policy, unlocked state and destination;
  an old enforcement request cannot replace a fresh startup decision.
- Native notification permission holds neither the data gate nor native schedule gate. Each data
  phase checks its original profile and generation inside its coordinated scope. A separate native
  gate orders schedule replacement and disable; changed intent or owner discards pending work.
- iOS covers snapshots on transient inactivity and invalidates work on actual background entry.
  A system biometric sheet must not invalidate its own request. Restored PIN policy requires
  fresh verification; missing credentials fail closed.
- Android's native document activity pauses the app that requested it. One explicit document
  lease retains its original visit and data generation across that activity; no data gate is held.
  With PIN lock enabled, the app locks immediately and replaces the protected view with a
  temporary authentication view. Its hidden navigation stack cannot be reached through Back.
  A native file handle remains inside the adapter until current authentication resumes that same
  visit with unchanged data ownership. Wrong PIN cannot release it. Navigation, cancellation,
  replaced data, or backgrounding the authentication screen cancels the lease and disposes late
  native handles. An unlocked return resumes the existing visit without reloading or clearing
  its captured request. Disabled-lock mode retains the explicitly requested picker; other platforms
  keep their existing lifecycle. Statement previews are invalidated even during this transition.

## Consequences

Presentation calls receive isolated persistence state and serialize complete data operations.
This favors correctness over parallel database throughput on the single-device store. Native
prompts remain responsive, financial atomicity stays local, and all boundaries are explicit for
native AOT. Regression and native acceptance remain final gates for the changed source.
