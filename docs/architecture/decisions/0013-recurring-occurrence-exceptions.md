# ADR 0013: Recurring Occurrence Exceptions

- Status: Accepted
- Date: 2026-07-19

## Context

Pause and archive operate on an entire schedule. They cannot represent a user intentionally
skipping one EMI, subscription, household expense, investment, or saving occurrence while keeping
the original cadence active. Advancing a stored anchor would lose that distinction and cause
calendar drift. Investment and saving confirmations also need to distinguish a skipped occurrence
from an unrecorded one.

## Decision

- One immutable `RecurringOccurrenceSkip` records the current user, occurrence date, reason,
  timestamp, and exactly one of the five supported schedule links.
- SQLite checks enforce exactly one schedule link. Filtered unique indexes permit only one skip per
  schedule/date, and restrictive foreign keys prevent deletion of referenced schedules.
- Skip-next is allowed only for an active, non-archived schedule with a valid next occurrence. Undo
  removes only the latest skip action for that schedule.
- Next-run calculations preserve the original day/week/month anchor and advance past all recorded
  skips. Investment and saving outstanding dates treat both immutable contributions and skips as
  resolved occurrences.
- EMI and subscription alerts are recalculated after skip and undo. Native notification planning
  consumes the same next-run application DTOs.
- A schedule with skip history may be archived but not hard-deleted. Cadence, anchor, due day, and
  date range cannot change until its skips are restored; descriptive and amount fields remain
  editable.
- Backup, restore validation, the version-1 personal-data export, and the compiled AOT model include
  skip evidence. Restore rejects missing, cross-household, duplicate, or off-cadence rows.

## Consequences

Users can represent one-off exceptions without pausing a whole plan or silently shifting future
dates. The app retains a reversible audit trail and contribution confirmation cannot fill a skipped
slot. Projections continue to describe the configured cadence before individual skips; a forecast
that prices calendar-specific exceptions will require a separately versioned method.
