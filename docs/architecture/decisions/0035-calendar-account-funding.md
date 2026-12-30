# ADR 0035: Calendar Account Funding

- Status: Accepted
- Date: 2026-09-30
- Extends: [ADR 0011](0011-recurring-plan-lifecycle-and-calendar-anchor.md)

## Context

Monthly cadence equivalents answer a different question from scheduled account movement in a
selected calendar month. Using them for account funding omitted multi-occurrence schedules,
historical subscription anchors and saving destinations. Summing foreign amounts without their
rates also produced an apparently complete requirement.

## Decision

- `calendar-account-funding-v1` counts anchored occurrences between the first and last local
  dates of the selected month, inclusively, for valid active schedules and owned active accounts.
  Month-end clamping, custom cadence and subscription billing/cancellation boundaries use the
  canonical schedule policies. Exhausted or closed loans supply no future scheduled payment.
- The method represents the complete scheduled month, including already confirmed occurrences
  and excluding explicitly skipped occurrences. It is not the remaining unpaid agenda.
- Income credits its recorded account; obligations and investments debit their funding account.
  Recurring savings debit the source and credit the distinct destination, preserving both sides.
- Rows expose converted scheduled inflow, outflow, net movement and a top-up requirement of
  `max(0, outflow - inflow)`. Opening/current account balances are not subtracted from that
  requirement. The UI labels this method rather than implying a minimum-balance forecast.
- Only valid active manual rates can convert nonzero foreign amounts. Partial converted totals
  carry explicit missing currencies and cannot be displayed as a complete funding answer.
- Current liquidity retains negative/overdraft account balances. Missing evidence suppresses
  dependent conclusions instead of substituting zero or an optimistic positive-only sum.
- Existing monthly-equivalent cashflow and `recurring-contribution-v1` return projections keep
  their published semantics; this method does not reinterpret their stored or historical results.

## Consequences

Dashboard and Plan share one deterministic funding policy with explicit provenance and currency
completeness. The method records no transactions, initiates no transfer, contacts no bank and
provides no guarantee that a scheduled amount will occur.
