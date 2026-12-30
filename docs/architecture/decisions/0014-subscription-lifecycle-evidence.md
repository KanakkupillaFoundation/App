# ADR 0014: Subscription Lifecycle Evidence

- Status: Accepted
- Date: 2026-07-20

## Context

A recurring amount and next-billing date are not enough to explain a free trial, a user-requested
cancellation, or a changed subscription price. Overwriting those values would make historical cost
and lifecycle decisions impossible to audit. Cancellation also must not be confused with pausing or
archiving, and the app must not imply that it contacted a merchant or moved money.

## Decision

- `Subscription` keeps the current trial end, renewal mode, and explicit cancellation snapshot.
  Cancellation records the effective date, bounded reason, request timestamp, prior active state,
  and prior automatic-renewal state.
- `SubscriptionPriceChange` is append-only. Every subscription has exactly one initial-price row;
  later amount or currency edits record previous/current values, effective date, reason, and UTC
  evidence time. The current subscription price must match the latest record.
- `SubscriptionLifecycleEvent` is append-only and records creation, trial configuration/removal,
  cancellation scheduling, and cancellation reversal. Evidence timestamps advance monotonically per
  subscription even when several actions share one clock tick.
- Cancellation is confirmed as "cancel at renewal", immediately removes the recurring commitment and
  reminder, and treats its effective date as an exclusive recurrence boundary. It does not create a
  charge, refund, merchant request, or transaction. Reversal restores the active/paused state that
  existed before cancellation.
- Price and lifecycle writes share the same EF unit of work as the subscription snapshot and alert
  mutation. SQLite checks, filtered uniqueness, restore invariants, migration backfill, encrypted
  backup erasure, personal-data export, and the compiled AOT model govern the records.
- A row with substantive price or lifecycle history is archived instead of hard-deleted. A newly
  created row that has only structural initial/creation evidence can still be deleted; its structural
  children cascade with it.

## Consequences

Trial, cancellation, and price changes are understandable and reversible without pretending that the
offline app controls a merchant. Legacy subscriptions retain their existing renewal behavior and gain
initial price/creation evidence during migration. Confirmed renewal payments use the canonical,
user-confirmed expense boundary defined in
[ADR 0015](0015-subscription-renewal-ledger-evidence.md), rather than a lifecycle flag.
