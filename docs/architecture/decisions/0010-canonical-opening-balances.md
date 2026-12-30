# ADR 0010: Canonical Opening Balances

- Status: Accepted
- Date: 2026-07-19

## Context

An account's starting value affects every later balance, but storing it only as account metadata
makes the ledger incomplete. Adding metadata to ledger totals also creates two calculation paths and
allows setup edits, migrations, reports, and exports to disagree about provenance.

Kanakkupilla needs one reproducible source for current balances while retaining the value originally
declared during account setup.

## Decision

- `Account.InitialBalance` remains declared account metadata for setup resume, inspection, and
  export compatibility.
- A nonzero declared balance has exactly one transaction with `IsOpeningBalance = true`, the
  canonical `opening-balance` category, and exactly one matching ledger posting.
- A positive value is an income-shaped credit. A negative value is an expense-shaped debit whose
  transaction and posting amount store the absolute value.
- A zero declared balance has no opening transaction.
- Account creation and metadata updates create, replace, or remove the opening posting in the same
  database save. The transaction identity and original transaction date remain stable across a
  nonzero metadata edit.
- Current and total balances are calculated only from ledger postings. Account metadata is never
  added separately.
- Opening transactions are visible in account history and data exports but cannot be edited or
  deleted through the ordinary transaction workflow. They change only with their account metadata.
- Cash-flow reports, category spending, dashboards, and report totals exclude opening transactions;
  they are balance provenance, not period income or spending.
- An account whose only dependent row is its opening transaction can be deleted; that transaction
  and posting are deleted in the same operation. Any other history or planning dependency preserves
  the account through archive behavior.
- SQLite enforces one opening transaction per account and its basic shape. Restore validation also
  checks amount, sign, currency, posting integrity, and agreement with account metadata.
- The schema migration backfills one canonical transaction and posting for every legacy account
  whose declared opening balance is nonzero.

## Consequences

Every displayed balance has one ledger derivation and an inspectable origin. Account setup remains
resumable without double counting, and legacy databases acquire the same invariant during upgrade.
Any future opening-balance workflow must update account metadata and canonical provenance together;
ordinary transaction mutation APIs remain unavailable for this system-owned row.
