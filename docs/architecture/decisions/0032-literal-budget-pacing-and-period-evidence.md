# ADR 0032: Literal Budget Pacing and Period Evidence

- Status: Accepted
- Date: 2026-08-03
- Extends: [ADR 0017](0017-append-only-transaction-corrections.md),
  [ADR 0018](0018-transaction-category-splits.md),
  [ADR 0020](0020-category-budget-period-fx-and-history.md), and
  [ADR 0031](0031-canonical-category-presentation.md)

[ADR 0038](0038-optional-cached-exchange-rates.md) amends the manual-only FX source on 1 October 2026.
Current and prior comparisons still use one identical local rate set, with source/age disclosure,
and never alter native recorded spending or manufacture a missing-rate comparison.

## Context

Category budgets already have anchored cadence, canonical category actuals, strict manual FX,
threshold alerts, immutable definition history, and archive semantics. People also need to see how
much of the limit and period has elapsed, compare actual spending with the immediately preceding
period, and inspect the transactions behind each number. An opaque pace score, extrapolated
forecast, or automatic rollover would introduce assumptions that do not belong in the offline
household-accounting boundary.

## Decision

- R09 exposes two independent, literal progress values. Limit usage is current canonical category
  spending divided by the configured limit. Period progress is inclusive elapsed calendar days
  divided by inclusive days in the anchored period, clamped before the period to zero and after it
  to the complete period.
- Current spending continues to come from the canonical expense transaction projection for the
  budget category and exact anchored period. Append-only corrections, voids, and category splits
  are resolved through the existing transaction repository and calculation policy; R09 creates no
  second ledger or pacing balance.
- The comparison period is the immediately preceding period resolved from the same configured
  start-date anchor and cadence. The first configured period and one-time budgets have no prior
  comparison. Month-end anchors retain their existing no-drift behavior.
- The comparison is actual current-period category spending minus actual prior-period category
  spending. Positive means more and negative means less. It is not normalized, projected,
  annualized, scored, or interpreted as advice.
- Current and prior calculations use the same explicit manual exchange-rate map. A period with a
  missing required rate is shown as incomplete. A difference is exposed only when both periods are
  complete, so the UI never presents an unverifiable zero or comparison.
- Current and prior evidence actions open the shared transaction history with exact expense type,
  canonical category key, and date-window filters. The route remains available when the result is
  empty and displays the category presentation label without submitting it as accounting identity.
- The UI publishes the existing 80% near-limit and above-100% over-budget thresholds in literal
  language. Usage and time elapsed remain visually separate and privacy-aware.
- The method identifier is `category-budget-pacing-v1`. The card discloses both this method and the
  existing `category-budget-v1` calculation method.
- Budget amounts do not roll over. R09 adds no forecast, recommendation, affordability judgment,
  score, remote inference, registration, sync dependency, or automatic financial mutation. A
  future change to any of these boundaries requires a new ADR and new acceptance evidence.

## Consequences

Budget cards can explain their arithmetic and route directly to immutable local evidence across
all hosts without weakening the canonical ledger. A prior period may be absent or explicitly
incomplete, which is more truthful than fabricating a comparison. Forecasting, same-day normalized
comparison, rollover, shared cloud budgets, and advice remain outside this decision.
