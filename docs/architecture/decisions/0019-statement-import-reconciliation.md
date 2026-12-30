# ADR 0019: Statement Import And Reconciliation

- Status: Accepted
- Date: 2026-07-20

## Context

Users need to bring a financial statement into an offline ledger without trusting a report export as
an input format, duplicating account movement, or silently choosing between ambiguous local rows.
Imported evidence must remain explainable after correction, backup, restore, and local-data erase.
The file boundary is hostile: malformed encodings, formulas, duplicate references, oversized input,
and state changes between preview and confirmation must not produce partial financial records.

## Decision

- Offline v1 accepts only the separately versioned `kanakkupilla-statement-csv-v1` contract. Report
  CSV, plaintext personal-data JSON, and encrypted backup each retain their own one-way purpose.
- Input is strict UTF-8 CSV with an exact header, a 5 MiB limit, and at most 10,000 oldest-first
  income or expense rows. Every row has a unique bounded reference, positive two-decimal amount,
  account-matching currency, type-compatible category, bounded note/tags, and optional running
  balance supplied either for every row or none.
- The user selects one active account and declares the period plus statement opening and closing
  balances. Preview writes nothing and must satisfy both the statement equation and the local ledger
  opening/closing equations.
- Each row is classified as `ImportNew`, `MatchExisting`, `SkipDuplicate`, or `Conflict`. Matching
  requires one exact eligible local transaction. A reused reference with different source facts or
  multiple matching candidates is a blocking conflict; the app does not guess.
- Confirmation consumes a single-use in-memory preview token and recomputes reconciliation against
  current database state. One EF transaction writes all new canonical transactions, ledger entries,
  tags, the statement batch, and immutable row evidence, or writes nothing.
- Imported income and expense rows create exactly one canonical posting each. Exact local matches
  and previously reconciled rows create no additional account movement. Transfers, opening
  balances, category-split parents, generated occurrences, and system workflows are never inferred
  by this importer.
- `StatementImport` and `StatementImportRow` preserve source hash, schema, period, balances,
  references, normalized source snapshots, resolution, linked transaction, and UTC evidence time.
  SQLite checks, indexes, validation triggers, and update/delete triggers enforce the durable shape.
- Correcting an imported transaction follows the ordinary append-only correction workflow. The
  statement row continues to reference its original immutable transaction; reversal and replacement
  evidence is appended without rewriting what the statement originally reconciled.
- Plaintext export, encrypted backup/restore, transaction history, and CSV/PDF history preserve the
  statement provenance. Local-data erase temporarily removes the owned immutability triggers,
  deletes child-before-parent data, and reconstructs every trigger before returning.

## Consequences

The app can reconcile bounded statement files deterministically without bank connectivity or hidden
money movement. Preview is repeatable, stale confirmation fails closed, duplicate imports are
detectable by account and content hash, and audit evidence survives later correction. Native picker,
compact/expanded layout, accessibility, and form-factor acceptance remain release evidence rather
than properties of the source contract.

