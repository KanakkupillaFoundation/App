# ADR 0016: Loan Amortization and Servicing Evidence

- Status: Accepted
- Date: 2026-07-20

## Context

An EMI schedule predicts a repayment path but does not prove that money moved. Principal, interest,
remaining tenure, EMI, and rate also change together, so editing only the current loan row would erase
the explanation for later balances. The offline app cannot observe a lender account, initiate a
payment, or verify a settlement.

## Decision

- `LoanAmortizationCalculator` is the pure domain authority for EMI, tenure, payment split, and
  schedule calculations. It uses nominal monthly interest, decimal half-away-from-zero currency
  rounding, a final-payment adjustment, and explicit rejection of negative amortization.
- `LoanEmiServicingEvent` is immutable append-only evidence. Every event records the effective date,
  UTC record time, full before/after balance, rate, EMI, tenure and active-state snapshots, plus the
  action-specific strategy and note.
- A scheduled payment or prepayment atomically creates one canonical local `Expense` transaction,
  one debit ledger posting, and one servicing event. The linked transaction cannot be edited,
  deleted, or reused by subscription-renewal or recurring-contribution evidence.
- Scheduled payments resolve the earliest outstanding anchored monthly occurrence. Explicit skips
  also resolve occurrences; neither action moves `StartDate` or changes the day-of-month anchor.
  Future, stale, duplicate, backdated, account-less, cross-profile, or currency-mismatched payments
  are rejected.
- A prepayment is principal-only and explicitly chooses either reduced tenure with EMI held fixed or
  reduced EMI with tenure held fixed. A rate change explicitly chooses either fixed EMI or fixed
  tenure. Every recalculation is preserved in the event snapshot chain.
- Full payment closes the loan as `PaidOff`. A user may instead mark a loan settled outside the app,
  which creates no transaction and closes it as `SettledExternally`. Only that external closure can
  be reversed; reopening restores its exact previous snapshot, including a previously paused state.
- Once servicing evidence exists, financial snapshot and cadence edits use dedicated actions, and
  hard deletion is replaced by archive. Current-state, event-chain, cadence, owner, transaction, and
  closure invariants are checked during encrypted restore and by database constraints or triggers.
- Servicing and closure evidence participates in due previews, local reminders, amortization
  summaries, plaintext personal-data export, encrypted backup/restore and erase, schema migration,
  and the native-AOT compiled model.

## Consequences

The user can reconcile every displayed loan balance to immutable local evidence, compare the effect
of prepayment or rate changes, and reverse an accidental external-settlement marker without
fabricating cash movement. Projections remain estimates based on user-entered terms and exclude
lender-specific fees, day-count conventions, taxes, penalties, and unrecorded rate changes. Every UI
confirmation states that Kanakkupilla records local evidence only and does not contact or pay a lender.
