# ADR 0015: Subscription Renewal Ledger Evidence

- Status: Accepted
- Date: 2026-07-20

## Context

A subscription schedule predicts a possible renewal, but it is not proof that money moved. The
offline app cannot observe a merchant charge or contact the merchant. Treating every scheduled date
as an expense would fabricate financial history, while advancing the configured billing anchor would
also make missed, skipped, and historical occurrences difficult to audit.

## Decision

- A renewal becomes financial history only after the user explicitly confirms the due occurrence as
  paid. The two-stage UI states that this creates a local expense and does not contact or charge the
  merchant.
- `SubscriptionRenewal` is immutable evidence containing the subscription, occurrence date,
  amount/currency snapshot, canonical transaction identifier, and UTC record time. A unique database
  index permits one renewal per subscription occurrence and one renewal per transaction.
- Confirmation atomically creates one `Expense` transaction and one debit `LedgerEntry` against the
  active, current-profile account whose currency matches the subscription. The linked transaction
  cannot be edited or deleted through the transaction workflow.
- Recorded renewals and explicit skips resolve occurrences without changing `NextBillingDate`, which
  remains the cadence anchor. Daily, weekly, biweekly, month-based, custom-month, end-date, and
  exclusive cancellation boundaries use the same domain recurrence calculator.
- A future, stale, duplicate, paused, archived, canceled, account-less, or currency-mismatched
  confirmation is rejected. A subscription with renewal evidence is archived instead of deleted and
  cannot change its cadence or date range.
- Renewal evidence participates in next-due previews, reminders, cancellation-at-next-renewal,
  personal-data export, encrypted-backup erasure and restore validation, migration metadata, and the
  compiled AOT model.

## Consequences

Planned commitments remain distinct from recorded spending, and the user can explain exactly which
renewals were paid or skipped. Historical amount and account evidence survive later subscription
edits. The app still makes no claim that a bank or merchant action occurred automatically.
