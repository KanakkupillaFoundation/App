# ADR 0026: Unified Local Agenda

## Status

Accepted - 2026-08-02

## Context

Income, recurring expenses, loan instalments, subscriptions, recurring savings, recurring
investments, and goal deadlines already have local dates, but they are spread across separate
features. A useful agenda must not become another ledger, silently infer that money moved, or
calculate recurrence differently from the established planning services.

R03 also needs day, Monday-to-Sunday week, and calendar-month views; explicit overdue behavior;
duplicate-safe confirmation; and the same content contract on phones, tablets, and desktops.

## Decision

- `IUnifiedAgendaService` is a read-only application projection over `IPhaseOnePlanService` DTOs.
  It does not query SQLite from the UI and does not persist agenda rows.
- Recurrence always uses `RecurrenceCalculator` with the saved anchor, cadence, day-of-month,
  inclusive end date, skip dates, and immutable servicing/renewal/contribution occurrence dates.
- Day, week, and month windows are inclusive. Weeks start on Monday. Queries and ordering use
  local `DateOnly` values supplied by the shared `TimeProvider`.
- Income and recurring expenses are labelled planned-only because they currently have no
  occurrence-confirmation ledger. They are never presented as paid, received, or overdue.
- Loan instalments, subscription renewals, saving contributions, and investment contributions
  expose a confirmation action only when due today or earlier. Confirmation delegates to the
  existing canonical service and always requires a second explicit user action. The agenda never
  contacts a lender, merchant, bank, or investment provider.
- Goal target dates are review prompts. A goal review does not create a contribution or change its
  saved amount.
- When the user has explicitly enabled local reminders, the existing coordinator schedules
  lock-screen-private reminders for upcoming agenda dates. An alert and agenda occurrence with the
  same source/date produce one request, and notification content never includes names or amounts.
- The current period carries at most the oldest unresolved overdue occurrence for each
  evidence-backed schedule into view. This surfaces backlog without expanding years of missed
  history. Occurrences inside the selected window remain individually visible.
- Paused and archived schedules are excluded. Their definitions and evidence remain available in
  the owning management screen and are never deleted by the agenda.
- Occurrence keys combine kind, source identifier, and date. Stable sorting is overdue/date, kind,
  normalized title, source identifier, which makes the projection deterministic and duplicate-safe.
- The result is bounded. If the safety limit is reached, the contract reports truncation instead of
  returning a partial result without disclosure.

## Consequences

All supported platforms receive one financial timeline without creating a second source of truth.
The agenda can be rebuilt from local records after migration or restore, and every confirmed cash
movement retains the provenance and validation rules of its existing service.

Archived rows do not clutter the daily workflow, planned-only items cannot be mistaken for ledger
evidence, and future work can add another schedule type by mapping its existing canonical evidence
to the agenda contract rather than adding agenda-specific storage.
