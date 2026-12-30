# ADR 0021: Goal Progress Evidence and History

- Status: Accepted; amended by [ADR 0033](0033-goal-templates-and-creation-evidence.md)
- Date: 2026-07-20
- Amended by: [ADR 0033: Goal Templates and Creation Evidence](0033-goal-templates-and-creation-evidence.md)

## Context

The original goal model stored one editable saved amount. It did not distinguish a user-declared
baseline from money recorded through Kanakkupilla, physically deleted definitions, hid completed
goals, and had no durable definition history. That made the displayed total impossible to audit and
could imply that changing a form had created an account transaction.

## Decision

- A goal has immutable owner, currency, and local calendar start date. Name, positive target,
  optional target date, icon, and non-negative manual progress remain editable while unarchived.
- Manual progress is a user declaration only. Editing it does not create a transaction or ledger
  posting. Confirmed linked recurring-saving and recurring-investment contributions are separate,
  immutable evidence with amount, currency, occurrence, transaction, and historical FX snapshots.
- Current saved progress is a validated cache equal to manual progress plus the sum of linked
  contribution `GoalAmount` snapshots in the goal currency. It is never an independent input.
- `goal-progress-v1` reports capped completion, non-negative remaining amount, required daily
  progress, and required monthly progress using 30.44 days per month with two-decimal
  away-from-zero rounding. A due-today goal requires its full remainder today; an overdue goal has
  no future required-rate result.
- On-track state compares actual completion with linear elapsed calendar time from the immutable
  start date to the target date. It is deterministic pacing, not a forecast, probability,
  recommendation, return estimate, or guarantee.
- Completed goals remain visible. Deadline states are no deadline, active, due today, overdue, and
  completed. Behind-schedule, due-today, and overdue alerts use deterministic identities;
  same-state dismissal persists, escalation reactivates, and completion resolves the alert.
- Create, material update, and archive atomically append immutable contiguous `GoalRevision`
  snapshots. A no-op update appends nothing. Archive replaces physical deletion and preserves the
  definition, contribution evidence, history, and exportability.
- Legacy databases receive an explicit manual baseline derived from the old saved total after
  subtracting linked contribution evidence and one `MigratedSnapshot`. SQLite constraints,
  immutable triggers, restore invariants, AOT metadata, backup/restore, local erasure, and
  personal-data export enforce the same contract.

## Consequences

Goal screens can truthfully separate manual, recorded, and total progress, disclose the calculation
version and lifecycle state, and show both definition history and linked contribution evidence.
Direct account-balance inference, arbitrary contribution buttons, probabilistic success claims,
automatic bank movement, inflation/return forecasting, and goal dependencies require later
decisions.
