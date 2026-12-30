# ADR 0036: Recorded Loan Principal

- Status: Accepted
- Date: 2026-09-30
- Amends: [ADR 0016](0016-loan-amortization-and-servicing-evidence.md)

## Context

An EMI can include interest. Multiplying EMI by remaining months cannot establish principal.
Some creation paths used that total as a baseline or silently substituted it when the person
entered zero. Debt can also remain after the recorded schedule runs out or is paused.

## Decision

- New loans require explicit positive recorded outstanding principal. Creation uses that amount
  as its principal baseline; EMI, tenure and annual rate remain separate recorded terms.
  Financial input arithmetic is bounded and reports validation rather than overflow.
- Metadata edits preserve recorded principal evidence and servicing history. Before servicing
  history exists, an explicit financial correction may raise the principal baseline to the greater
  of its old value and the newly entered outstanding principal; lowering outstanding does not
  lower that baseline. This correction uses the explicit amount and never infers it from EMI or
  tenure. Once servicing history exists, that established baseline is preserved.
  Resumable legacy setup follows the same guarded application policy. Metadata edits hydrate
  the actual recorded rate and retain eligible historical zero states.
- Zero scheduled tenure does not erase positive outstanding debt. Scheduled payment and
  tenure-dependent recalculation require valid schedule inputs; supported residual settlement
  and principal recovery retain their explicit local servicing evidence.
- Debt totals retain positive unarchived recorded principal, including paused/residual loans.
  Monthly payments include only valid active, unarchived, unclosed positive-principal schedules
  with remaining tenure. A linked liability uses its owned loan's canonical state; pausing,
  archiving or closing the loan cannot revive the liability's obsolete manual snapshot.
- Exactly zero debt requires no exchange rate. Nonzero foreign debt and positive or negative
  foreign ledger balances require valid active manual rates and explicit completeness.

## Consequences

Principal, scheduled cost and recorded account movement remain distinct. Explicit corrections
before servicing history can raise creation evidence; servicing facts are not retroactively guessed.
Loan projections retain their disclosed assumptions and do not contact a lender or claim a
verified lender balance.
