# ADR 0018: Transaction Category Splits

- Status: Accepted
- Date: 2026-07-20

## Context

One card or cash payment can contain spending from several budget categories. Recording separate
transactions would invent multiple account movements, while storing only one parent category would
make category budgets and reports inaccurate. Split evidence must also survive append-only
correction, backup, export, and local-data erasure without weakening the canonical ledger.

## Decision

- Offline v1 permits category splits on ordinary manually recorded expenses only. Income,
  transfers, investments, opening balances, and generated contribution, renewal, loan, or
  automation evidence are not split through this workflow.
- A split expense has one parent `Transaction`, one debit `LedgerEntry`, and between 2 and 20
  ordered `TransactionSplit` allocations. The parent category is the reserved `split` key.
- Every allocation has a distinct non-reserved category, a positive amount with at most two decimal
  places, and a stable order. Allocation amounts must total the parent amount exactly.
- Account balances and cash-flow totals continue to use the parent posting once. Budgets, category
  filters, spending breakdowns, and reports expand the allocations and never count the parent
  category in addition to them.
- A correction may replace the allocation set. Its exact reversal copies the original ordered split
  snapshot; a void does the same without creating a replacement. Allocation rows are append-only.
- Transaction history, CSV/PDF output, the plaintext personal-data export, and encrypted backup
  preserve allocation categories and amounts. The form discloses the exact-total rule and uses
  accessible category/amount controls at compact and expanded widths.
- SQLite checks and indexes enforce positive values, reserved-category exclusions, bounded order,
  and per-transaction category/order uniqueness. Insert and immutability triggers guard parent
  shape, over-allocation, update, and deletion. Restore validation additionally enforces count,
  exact total, chronology, generated-evidence exclusion, and reversal snapshot equality.

## Consequences

Users can represent a mixed purchase without fabricating account movement, and category consumers
share one allocation source. The parent and child rows add persistence and export complexity, but
the ledger remains single-posted and correction history remains complete. Statement import and
reconciliation are governed separately by [ADR 0019](0019-statement-import-reconciliation.md);
native form-factor acceptance remains separate F05 release evidence.
