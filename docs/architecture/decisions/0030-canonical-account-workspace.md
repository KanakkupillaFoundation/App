# ADR 0030: Canonical Local Account Workspace

- Status: Accepted
- Date: 2026-08-03
- Extends: [ADR 0010](0010-canonical-opening-balances.md),
  [ADR 0017](0017-append-only-transaction-corrections.md),
  [ADR 0019](0019-statement-import-reconciliation.md), and
  [ADR 0023](0023-local-privacy-presentation.md)

## Context

Accounts need a useful daily workspace without becoming another balance store. Users need grouped
account types, selected-range balance trends, local minimum and maximum balance reminders,
archived history, and a clear relationship to balance-sheet reporting. Every figure must remain a
projection of canonical ledger evidence, including opening balances, transfers, imported statement
rows, corrections, reversals, and replacements. Multi-currency summaries must not imply complete
totals when a manual exchange rate is absent.

## Decision

- Current and historical balances are derived only from canonical `LedgerEntry` rows. Account
  metadata, trends, thresholds, alerts, and UI state never add a second balance or directly adjust
  financial history.
- Account types map deterministically to one workspace group and one report role. Savings, current,
  cash, and wallet accounts are everyday liquid assets; credit cards are credit liabilities; fixed
  deposits, recurring deposits, post-office accounts, and chit funds are savings assets. Unknown
  enum values fail closed.
- Workspace totals exclude archived accounts. Archived accounts remain available on explicit
  request with their immutable ledger, statement, correction, threshold, and activity history, and
  can be restored without recreating or reposting financial records.
- Preferred-currency account and group totals use only active, manually recorded local exchange
  rates. A missing rate makes the affected group and complete workspace total unavailable and lists
  the missing currency; missing conversion is never represented as zero.
- Trends use signed canonical movements through the local current date. The current balance still
  includes future-dated postings, while the detail surface discloses their count and excludes them
  from the through-today trend. Range boundaries, opening/closing balance, net change, low/high,
  and the bounded 120-point chart projection are deterministic domain calculations.
- Optional minimum and maximum thresholds are account-currency metadata with two-decimal and
  `decimal(18,2)` bounds. Minimum must be lower than maximum. A breach is literal: balance below
  minimum or above maximum; equality is within range. Application validation, SQLite constraints
  or equivalent migration triggers, and restore validation enforce the same rule.
- Threshold reconciliation creates at most one stable local low-balance alert and one stable local
  high-balance alert per account. Dismissing an unchanged breach remains respected. Resolution and
  later re-entry reopen the same alert identity. Archived or removed accounts resolve their alerts.
  Native notifications contain generic private text and route, after unlock, to the exact local
  account evidence without exposing balances in the notification payload.
- Recent activity is a read-only projection over immutable ledger and source evidence. It visibly
  identifies opening balances, transfers, statement references, corrections, reversals,
  replacements, and voided records; it never edits those rows in place.
- One reusable Avalonia detail view serves compact navigation and expanded master/detail layouts.
  Compact phone widths show a grouped list and navigate to detail. Wider tablet and desktop widths
  retain a bounded master pane beside the same detail state. Chart shapes and financial
  accessibility values are suppressed by the shared hide-amount presentation policy.
- Threshold metadata participates in migrations, generated AOT metadata, encrypted backup,
  authenticated restore validation, plaintext personal-data export, and complete local erasure.

## Consequences

The account workspace can become richer without weakening accounting integrity or the offline
product boundary. Every displayed balance can be traced to immutable local evidence, archived
history remains recoverable, and incomplete currency conversion stays explicit. Thresholds are
reminders rather than automation: they do not move money, modify transactions, contact a server,
or infer advice. Bank connectivity, account aggregation, remote alerts, automatic transfers,
forecasting, and direct balance overwrite remain outside this decision.
