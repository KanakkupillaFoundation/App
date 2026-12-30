# ADR 0011: Recurring Plan Lifecycle and Calendar Anchor

- Status: Accepted
- Date: 2026-07-19

## Context

Recurring expenses, subscriptions, investments, and savings previously used `IsActive = false` for
both a temporary pause and archive. Ordinary edits then set active back to true. This made removal
ambiguous, allowed an edit to resurrect an archived row, and left no stable pause/resume workflow.
Schedule windows could also drift when a query started between occurrences.

## Decision

- `IsActive` represents whether a recurring plan currently participates in totals, funding, alerts,
  and future actions.
- `IsArchived` represents removal from ordinary lists. An archived row must also be inactive.
- A paused row is `IsActive = false` and `IsArchived = false`; it remains visible, editable, and
  resumable.
- Archive sets both inactive and archived. Ordinary edits preserve lifecycle state and cannot mutate
  an archived row.
- Upgrades map legacy inactive subscription, expense, investment, and saving rows to archived,
  because the old UI exposed inactive only through Archive.
- Pause dismisses EMI and subscription alerts. Resume restores their current deterministic alert.
- Resuming a schedule whose inclusive end date is already past is rejected until its dates are
  edited.
- Next-run previews are computed from the original schedule anchor. Daily and weekly schedules use
  exact day intervals; monthly schedules use an integral month interval and clamp the requested day
  to the target month's length without permanently losing a month-end anchor.
- Query windows never become new cadence anchors. One-time schedules have no occurrence after their
  single anchor date, and inclusive end dates suppress later previews.
- New or changed recurring expenses use the centralized canonical expense-category set shared with
  transactions and budgets. A legacy custom category may remain unchanged during an unrelated edit,
  but cannot be used as the source of a new arbitrary category.
- Recurring-plan dates are `DateOnly` calendar facts. Refresh, process restart, and time-zone change
  do not advance an anchor or create movement. Production money movement remains explicit and
  confirmation-only under ADR 0008; its unique rule/date key prevents duplicate posting. The
  unregistered compatibility generator also checks the same occurrence key and repairs stale
  cursors without duplicate rows.
- SQLite check constraints enforce archived-implies-inactive for the four newly extended tables;
  service policy and restore validation enforce the same rule for all five recurring plan families.

## Consequences

Pause, resume, edit, archive, totals, reminders, export, and migration now have distinct and
reproducible meanings. All UIs can display the same next occurrence without advancing persisted
state. A future skipped-occurrence model must be explicit event data and must not move or rewrite the
base cadence anchor.
