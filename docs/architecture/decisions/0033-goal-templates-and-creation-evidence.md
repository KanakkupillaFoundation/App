# ADR 0033: Goal Templates and Creation Evidence

- Status: Accepted
- Date: 2026-08-03
- Amends: [ADR 0021](0021-goal-progress-evidence-and-history.md)
- Extends: [ADR 0003](0003-offline-product-boundary.md) and
  [ADR 0023](0023-local-privacy-presentation.md)

## Context

`goal-progress-v1` already separates an explicit manual opening baseline from confirmed linked
saving and investment contributions. Reference-product review also showed that familiar examples
can shorten goal setup, but templates become misleading when they silently choose money, dates,
accounts, returns, or transactions. The prior ADR allowed editing the name, icon, and manual
baseline after creation, which conflicted with the roadmap's requirement to preserve those values
as creation evidence.

## Decision

- The create screen offers five optional, localized examples: emergency fund, home, education,
  healthcare, and travel. A template is a UI-only value containing exactly a stable key, display
  name, and packaged icon key.
- Selecting a template changes only the unsaved name and icon fields. It does not set or mutate the
  target amount, manual baseline, currency, start date, target date, account, assumption,
  transaction, contribution, return, or schedule. The person must review and save the form through
  the existing goal service.
- Name, icon, owner, currency, local start date, and manual opening baseline are creation evidence
  and are immutable after the goal is saved. The editor visibly fixes these fields, the application
  service rejects attempted changes, and the SQLite update trigger rejects direct writes. This
  decision supersedes ADR 0021 only where that ADR described name, icon, and manual progress as
  editable.
- Positive target amount and optional target date remain editable while the goal is active. Every
  material change uses the existing atomic, contiguous, append-only `GoalRevision` history. Archive
  remains the only removal lifecycle for established goal evidence.
- Displayed progress remains `manual opening baseline + confirmed linked recurring-saving and
  recurring-investment contribution snapshots` in the goal currency. Direct account balances,
  asset values, unconfirmed plans, and estimated returns are explicitly excluded.
- The UI exposes the existing `goal-progress-v1` required daily pace and required monthly pace.
  Monthly pace uses the published 30.44-day convention. Both are literal linear calendar
  arithmetic from the remaining amount and date; they are not a forecast, probability,
  recommendation, success claim, or expected return.
- Goal amounts, required-pace values, and monetary history use the shared privacy-presentation
  control. Template and goal copy has exact key and composite-placeholder parity in all twelve
  bundled language dictionaries.
- R10 adds no registration, network call, remote inference, bank connection, automatic transfer,
  account mutation, transaction creation, second ledger, or financial advice. Changing those
  boundaries requires a new ADR and acceptance evidence.

## Consequences

Goal setup is faster without turning an example into an undisclosed financial assumption. Creation
evidence remains stable across the form, service, database, migration, backup, and export
boundaries, while target revisions and confirmed contribution history remain auditable. People who
need a different name, icon, currency, start date, or opening baseline create a new goal and archive
the old evidence instead of rewriting history.
