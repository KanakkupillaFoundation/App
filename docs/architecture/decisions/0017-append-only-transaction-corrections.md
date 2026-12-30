# ADR 0017: Append-Only Transaction Corrections

- Status: Accepted
- Date: 2026-07-20

## Context

Changing or deleting a posted transaction rewrites the evidence used by account balances, budgets,
reports, and exports. A local-first personal ledger still needs a visible explanation for mistakes,
including transfers whose two account movements must be reversed together. Generated opening,
contribution, subscription-renewal, loan-payment, and cash-flow records already have owning
workflows and must not be silently changed through the ordinary transaction editor.

## Decision

- An ordinary edit is a correction, not an update. It atomically appends an exact reversal and a
  replacement linked to the unchanged original transaction. A void appends only the exact reversal.
- The reversal preserves the original amount, currency, type, category, note, date, source account,
  and transfer destination. Its canonical postings invert every account movement. A transfer
  reversal credits the original source and debits the original destination by the same amount.
- The reversal and replacement preserve the same required, user-provided reason and UTC record
  time. Replacements may be corrected later, forming an acyclic, fully traceable chain. Reversals
  and already-superseded records cannot be corrected again.
- Current cash-flow, budget, category, and report calculations use only records with no reversal and
  no later reversal child. Account balances remain derived from every canonical posting, where each
  original and reversal cancel exactly and the current replacement remains.
- Transaction history and user-readable exports retain originals, reversals, replacements, reasons,
  links, and timestamps. The adaptive UI labels each role and requires a reason before correction or
  void confirmation.
- Opening balances and generated cash evidence remain immutable through their owning workflows.
  Cash-flow automation may still undo its latest generated occurrence under its existing guarded
  policy; that is not a manual transaction correction.
- SQLite constraints enforce correction-row shape, unique reversal/replacement links, restrictive
  self-references, and append-only update/delete triggers. Restore validation additionally checks
  ownership, chronological order, exact snapshots, inverse postings, paired replacements, protected
  evidence, uniqueness, and acyclic chains.
- Encrypted erasure removes correction leaves before roots inside one transaction while temporarily
  suspending and restoring the two immutability triggers. Migration and native-AOT compiled metadata
  preserve the same model.

## Consequences

Every balance-changing correction has durable local evidence and all financial views resolve to one
canonical posting history. Users see why an entry changed without a fabricated income, expense, or
bank action. The ledger grows with correction evidence; high-volume performance and retention remain
release tests. Category splits, transaction-file import, and statement reconciliation require their
own reviewed schemas and are not implied by this decision.
