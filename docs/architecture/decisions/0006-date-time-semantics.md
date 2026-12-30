# ADR 0006: Date and Time Semantics

- Status: Accepted
- Date: 2026-07-19
- Owners: App maintainers

## Context

Kanakkupilla is offline-first and runs across operating systems and time zones. Financial dates such
as transaction days and due dates are user calendar facts, while security events, backup metadata,
and audit history need a globally ordered instant. Treating both categories as the same timestamp
would shift financial records after travel or a device time-zone change.

## Decision

- Calendar facts use `DateOnly`: transaction dates, budget/report ranges, recurrence start/end and
  occurrence dates, due dates, goal targets, valuation dates, and tip display dates.
- Calendar calculations use the proleptic Gregorian calendar. Locale changes affect parsing and
  presentation, not stored dates or calculation rules.
- Audit and lifecycle facts use UTC: creation/update times, setup/security events, exchange-rate
  recording times, backup creation, and export creation. Property and JSON names carry the `Utc`
  suffix and exported values use ISO 8601.
- `TimeProvider` is the only source of the current date or instant in application services. The
  current business day is derived from `GetLocalNow()`; persisted audit instants use `GetUtcNow()`.
- Reports and repository date ranges are inclusive local calendar ranges.
- Monthly requested days are capped to the last valid day of that month and return to the requested
  day in a later longer month. The generic recurring-transaction schema currently permits explicit
  days 1 through 28; workbook income, expense, and EMI due-day fields permit 1 through 31.
- A reminder is a local wall-clock commitment at 09:00 on the day before its due date. Each
  reconciliation converts that local value through the current device `TimeZoneInfo`; a time-zone
  or daylight-saving change therefore preserves local 09:00 and changes the UTC delivery instant.
- Moving the device clock forward may cause idempotent catch-up generation. Moving it backward does
  not remove generated records; unique recurring-occurrence keys prevent duplicates.

## Consequences

- Travel does not change the transaction day, due day, report month, goal date, or valuation date.
- Time-zone changes require notification reconciliation and must not merely reuse an old UTC instant.
- Alternate locale calendars are display concerns in this release; business calculation remains
  Gregorian and must be described truthfully if alternate-calendar input is added later.
- Changing the recurring-transaction explicit-day range requires a schema migration, invariant and
  restore updates, and new month-end acceptance evidence.

## Verification

- Recurrence tests cover month-end capping, returning to day 31, leap day, bounded ranges, end dates,
  and repeated-generation idempotence.
- Notification planner tests cover stable local time across a time-zone change, both sides of a DST
  transition, leap-day scheduling, private payloads, stable identifiers, ordering, and limits.
- Release acceptance still requires changing time zone and clock settings on each operating-system
  family while the app is terminated and while it is running.
