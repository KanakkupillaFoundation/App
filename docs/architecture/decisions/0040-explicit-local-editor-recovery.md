# ADR 0040: Explicit Local Editor Recovery

- Status: Proposed; source review and runtime verification pending
- Date: 2026-10-15
- Extends: [ADR 0004](0004-portable-encrypted-backup.md), [ADR 0034](0034-coordinated-local-data-operations.md) and [ADR 0037](0037-forward-representation-and-recovery.md)

## Context

The seven editor families already retain immutable raw input and descriptive submission
history through the shared `FormRecoverySession`. Memory snapshots do not survive process
termination. Saving a draft must also remain distinct from posting financial data or
applying provider settings, particularly when an earlier action has an uncertain outcome.

## Decision

- Reuse the shared conditional-document and recovery-session mechanisms. Application declares
  the fixed slot and pure codec ports; Infrastructure supplies the existing protected SQLite
  connection; UI owns exact raw payloads and an explicit Check/Keep/Resume/Discard panel.
- Use thirteen slots: one each for Account, Budget, Goal, Transaction, FX and Gateway, and
  one for each of the seven existing Finance features. Editing identifiers remain payload
  fields. A slot holds one current document or tombstone, rather than discovering draft files.
- Store documents inside the selected encrypted database. One SQL migration owns
  `RecoveryDocuments` and the payload-free `RecoveryDocumentIdentities` ledger. These are
  technical tables outside the EF entity model; the migration retains the preceding model.
- Encode the complete raw input and descriptive history with the seven registered
  source-generated JSON types. Format 1 accepts only its own canonical representation,
  validates the Finance context throughout its history, and limits payload bytes to 8 MiB.
  Invalid and whitespace input, cached values and opaque metadata remain intact.
- Exclude PINs, provider keys, gateway tokens and endpoint/recipient addresses. Portable
  history never carries Tasks, exceptions, live receivers, session identity or action authority.
- Capture the original request before the existing work queue. Use its original scoped
  connection and an immediate SQLite transaction for full-byte expected-state comparison,
  conditional write and provisional readback. Retain commit return and check exact contents
  again afterward. SQLite's writer lock ends at commit: verified completion additionally
  requires the genuine outer host all-writer frame to remain held and revalidate throughout.
  Interface labels, a queue or matching bytes cannot supply that frame.
- A current active draft keeps its identity and advances revision. Reactivating a retired slot
  requires a fresh identity checked against its ledger. Discard clears the payload and retains
  a tombstone. Conflicts, exhausted revisions, unsupported data and unknown outcomes do not
  cause retries, replacement identities, normalization or automatic history pruning.
- Read, Keep and Discard are explicit operations. Resume requires an unlocked current visit,
  the same editing target and resolvable current references before changing any fields. It
  restores editable input without applying financial or provider actions, busy/success flags
  or confirmation authority. Current credential fields remain untouched. A previous action
  may already have applied; reviewing a resumed draft is essential before an ordinary Save.
- Preserve the same original session, operation Tasks and first/cleanup failures across
  detachment. An uncertain close retains its original graph; a terminal Task alone cannot
  establish resource retirement. Existing lock and navigation privacy clearing still applies.
- Whole encrypted database backups include both tables. Restoring an authenticated old backup
  may restore an old draft and invalidates prior request generations; recovery is explicit
  afterward. Local erasure removes documents and identity history in its existing transaction.
  Discard and erasure do not promise forensic removal from WAL pages or external backups.

## Consequences

Draft recovery remains local and uses the existing financial-data ownership boundary. It adds
no server, provider call, background save loop, secondary work queue or separate plaintext
store. Native host admission remains a separate unresolved integration requirement; this
source decision does not establish operational readiness. Regression source, source-reading
reconciliation and final permitted build/native verification must qualify the implementation.
