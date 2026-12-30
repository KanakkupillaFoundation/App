# ADR 0012: Recurring Contribution Ledger and Projection

- Status: Accepted
- Date: 2026-07-19

## Context

Recurring investments and savings were projection-only amounts. Investments named an asset class
but not an instrument, asset, or goal. Savings named only a destination account, so recording one
could not identify where the money came from. Neither schedule produced auditable ledger evidence,
and the existing net-worth projection silently treated contributions as simple cash outflow.

## Decision

- Investment schedules record a typed instrument, instrument name, funding account, optional
  investment/retirement asset, optional goal, and optional expected annual return.
- Saving schedules record a typed instrument, distinct same-currency source and destination
  accounts, optional goal, and optional expected annual return. Legacy rows retain a null source
  until the user edits them; migration never invents an account transfer.
- Confirming a due investment creates a canonical `Investment` transaction with one account debit.
  It is excluded from household expense totals. The optional linked asset is not automatically
  revalued because contribution cost is not evidence of current market value.
- Confirming a due saving creates one canonical `Transfer` transaction with equal source debit and
  destination credit. It is neither income nor expense.
- One immutable `RecurringContribution` links each schedule occurrence to exactly one transaction.
  Filtered unique indexes prevent duplicate schedule/date rows, and a transaction can have at most
  one contribution record.
- Confirmation is explicit, due-only, ordered from the first outstanding anchored occurrence, and
  atomic across transaction, postings, contribution evidence, and optional goal progress.
- Cross-currency goal progress requires current user-entered rates. The contribution stores the goal
  amount and both rates used so later rate edits cannot rewrite history. Same-currency progress needs
  no synthetic rate.
- A schedule with contribution history may be archived but not hard-deleted. Its transaction and
  contribution evidence cannot be edited or deleted through ordinary transaction workflows.
- `recurring-contribution-v1` is a deterministic nominal projection. It assumes contributions at the
  start of each scheduled month and monthly compounding of a user-entered annual percentage. It
  excludes fees, tax, inflation, contribution growth, market volatility, and guarantees. A missing
  return means zero percent, not an inferred market rate. Projection never mutates ledger, goal, or
  valuation data.

## Consequences

Planned and realized contributions now have distinct meanings and trace to canonical account
postings. Saving transfers reconcile without invented income, while investment cash cost remains
separate from independently sourced asset valuation. Future correction support must use explicit
reversal/supersession evidence rather than editing these rows. More sophisticated forecasts require
a new method version and independently reviewed assumptions.
