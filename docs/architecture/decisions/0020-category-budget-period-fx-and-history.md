# ADR 0020: Category Budget Period, FX, and History

- Status: Accepted
- Date: 2026-07-20

The manual-only current conversion source is amended by
[ADR 0038](0038-optional-cached-exchange-rates.md) on 1 October 2026. A complete enabled provider
cache may supply dated indicative conversion; manual fallback, missing-rate incompleteness, native
expense evidence, budget identity, and immutable revision history remain unchanged.

## Context

The original budget slice accepted arbitrary category text, used calendar/fiscal buckets instead of
the saved start-date anchor, summed mixed currencies as though they already matched the budget
currency, physically deleted definitions, and had no durable change history or generated alerts.
Those behaviors could show financially false totals and made changes or removal unauditable.

## Decision

- Version 1 budgets are flat, non-overlapping definitions for canonical leaf expense categories.
  Income, refund, transfer, investment, opening, and reserved split-parent categories are excluded.
- Only one active definition is allowed per user/category. Category, currency, and start date are
  immutable identity; limit, cadence, and inclusive end date remain editable while active.
- One-time and repeating periods derive only from the saved start date. Day-based cadences use exact
  intervals; month-based cadences preserve the month anchor with end-of-month clamping. No balance
  rolls into another period.
- Current expense evidence counts once. Split expenses contribute matching allocations; correction
  chains contribute only their current unreversed row. Income/refunds never silently reduce spend.
- Source-currency subtotals are converted once into the budget currency through explicit active
  manual rates to INR. A missing source or target rate makes the result incomplete instead of zero.
- Current, complete usage is near limit from 80% through 100% and over budget above 100%.
  Budget/period alert IDs are deterministic. Same-severity dismissal persists, escalation
  reactivates, correction below threshold resolves, and a new period receives a new ID.
- Create, material update, and archive atomically append immutable ordered snapshots. Older databases
  receive one `MigratedSnapshot`. Archive replaces ordinary deletion and dismisses active alerts.
- A filtered unique index, check constraints, immutable SQLite triggers, restore invariants, AOT
  compiled metadata, backup/restore, personal-data export, and local erasure enforce one contract.

## Consequences

Budget cards can disclose exact inputs, method version, period, currency completeness, negative
remaining value, alert state, and revision count without guessing. Legacy custom categories remain
readable in migrated history but cannot seed new definitions. Nested/global budgets, custom category
creation, rollover, forecasting, cloud sharing, and automated payments require a later decision.
