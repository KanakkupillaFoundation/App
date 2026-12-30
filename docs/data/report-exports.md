# Report Export Contract

Kanakkupilla report exports are user-readable snapshots, not database backups or import formats.
The app writes them directly to a destination selected through the operating system.

## Current Scope

Each PDF, XLSX, and CSV report contains two explicitly separate sections:

- **Recorded actuals** for the current local calendar month: income, expenses, net amount,
  transaction count, and any transactions excluded because a required exchange rate is missing.
- **Planned snapshot**: net worth, recurring income, committed recurring expenses, cash flow,
  the versioned recorded-data snapshot index, account/commitment counts, and the deterministic
  projection. The index always travels with its unvalidated-product, CFPB-scale, credit/lending,
  household-comparison, and personalized-advice boundary.

Recorded totals never substitute planned amounts when a month has no transactions. A zero actual is
exported as zero.

Opening-balance transactions remain visible in transaction-history CSV and PDF exports and are
identified as opening provenance. They are excluded from recorded income, expense, net, transaction
count, and category-spending totals because they establish an account's starting position rather
than activity in the selected period.

Corrected and voided originals plus their reversal/replacement rows remain visible in transaction
history exports with role, reason, and amount evidence. Recorded totals and category breakdowns use
only the current unsuperseded record, so audit rows are not misclassified as new income or spending.

A mixed manual expense remains one account movement and one recorded expense total. Transaction
history CSV/PDF output identifies it as split and preserves each category allocation. Category
breakdowns and budgets consume the allocations instead of the reserved parent category, so the
parent amount is never counted twice.

A reconciled statement transaction remains an ordinary canonical transaction. Transaction-history
CSV/PDF output identifies its statement reference; later correction evidence remains visible under
the append-only correction rules. Statement metadata is preserved in personal-data export and
encrypted backup rather than being added to summary totals.

## Currency

Recorded transactions retain their native amounts. Their report valuation uses the current local
rate snapshot: a complete enabled ExchangeRate-API cache, otherwise user-managed rates to INR.
This is current-rate conversion of recorded facts, not the exchange rate of an earlier transaction.
Provider metadata identifies source, as-of, fetched-at, next-update, and stale status; an older cache
is an explicitly dated estimate. Report, net-worth, and planning sections disclose their FX source.
One scoped resolver captures a consistent rate set for a local export operation; export does not
make a network request. Saved contribution conversions and financial records are never rewritten.
INR is the only implicit rate. When a required source or preferred-currency rate is
missing, the affected transaction is excluded and the export records both the excluded count and
the missing currencies. Planned values follow their owning dashboard/plan calculation contract.
See [ADR 0038](../architecture/decisions/0038-optional-cached-exchange-rates.md).

## Compatibility

- PDF and XLSX are presentation documents.
- CSV is a stable two-column `Metric,Value` summary within app version `0.2.x`, followed by a
  projection table. Consumers must match metric names rather than row numbers.
- Every CSV cell beginning with `=`, `+`, `-`, or `@` after leading whitespace is prefixed with a
  literal apostrophe before output so spreadsheet software does not evaluate user text as a formula.
- None of these formats can be imported into Kanakkupilla.
- Transaction statement input uses the separate
  [`kanakkupilla-statement-csv-v1`](transaction-statement-import-v1.md) contract.
- The versioned plaintext personal-data JSON export is the machine-readable access format; the
  encrypted `.kpbackup` container is the recovery format.

## Privacy And Failure Behavior

Reports contain financial data in plaintext. The operating-system file provider controls the final
location. Canceling before selection writes nothing; a failed write requests deletion of the partial
document where the provider permits it. Kanakkupilla does not upload or share the file automatically.
