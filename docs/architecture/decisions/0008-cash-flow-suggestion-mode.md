# ADR 0008: Cash-Flow Suggestion Mode

- Status: Accepted
- Date: 2026-07-19

## Context

Kanakkupilla needs to reduce repetitive local bookkeeping without implying that it can access a
bank, move money, or reliably infer that an external payment occurred. The private draft
requirement also proposes a `time freedom` value, but the App has no measured personal task-time
telemetry and must not present a product estimate as observed user behavior.

The existing `RecurringTransaction` schedule and canonical double-entry ledger already provide the
durable model needed for due occurrences. Introducing a second rule aggregate would create two
competing recurrence cursors and make ledger reconciliation harder.

## Decision

The production App uses **suggestion-only cash-flow automation**.

- A rule stores its schedule trigger, active-account and uniqueness conditions, proposed local
  ledger action, enabled state, and scheduling cursor.
- The first UI supports weekly, monthly, quarterly, half-yearly, and yearly schedules. Month-based
  schedules require an explicit day from 1 through 28.
- A due occurrence is displayed as a proposal. Nothing is posted until the user confirms that exact
  occurrence, and future occurrences cannot be confirmed early.
- Confirmation creates one canonical transaction plus its balanced ledger entries in a unit of
  work. A unique rule/date constraint prevents duplicate posting.
- The feature never initiates a payment, contacts a bank, or claims that money moved externally.
- Rule creation, pause, enable, confirmation, and undo produce local audit entries.
- A confirmed occurrence is reversed by deleting the latest occurrence for that rule, restoring
  its cursor, and reactivating a completed finite rule when another valid occurrence remains. Older
  occurrences become undoable in reverse order. Direct mutation or deletion through the ordinary
  transaction service is rejected.
- The UI shows the 50 most recent audit events plus any older confirmation that is currently
  undoable, so reversibility does not expire with display-history pagination.
- `RecurringTransactionService.GeneratePendingTransactionsAsync` remains as an unregistered legacy
  compatibility component with regression tests. Production startup, UI, and platform hosts do not
  call or register it.

## Time-Reclaimed Estimate

The monthly estimate is deterministic:

```text
handled events = still-existing transactions created in the current local calendar month
                 with a CashFlowSuggestionConfirmed audit event
estimated minutes = handled events x 8
estimated hours = estimated minutes / 60, rounded to one decimal place
```

Undo deletes the confirmed transaction and therefore removes one handled event. Legacy batch
transactions, paused rules, unconfirmed suggestions, and deleted confirmations do not count.

Eight minutes is a visible product hypothesis derived by rounding the draft example of roughly
three hours for 23 events. It is not elapsed-time telemetry, a guarantee, or a personalized
measurement. Any change to that constant or the counted-event definition requires product approval,
updated copy, tests, and a superseding decision record.

## Consequences

The App can remove repetitive data entry while preserving user agency, auditability, and ledger
reproducibility. It cannot describe this feature as bank automation or claim measured time savings.
Every release must verify confirmation, duplicate prevention, reverse-order undo, audit retention,
metric arithmetic, offline behavior, and adaptive UI on every supported form factor.
