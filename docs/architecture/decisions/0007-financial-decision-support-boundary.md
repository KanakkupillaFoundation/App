# ADR 0007: Financial Decision-Support Boundary

- Status: Accepted
- Date: 2026-07-19

## Context

Kanakkupilla records household assets and needs an explainable way to compare user-supplied sell, hold, and repair assumptions. A personalized recommendation about securities or investment products would cross a materially different regulatory, suitability, and evidence boundary.

SEBI's investor guidance describes personalized investment advice as work performed by registered advisers and ties recommendations to goals, risk tolerance, risk profiling, suitability, transparency, and record keeping. The current App does not perform that regulated advisory process.

Primary references:

- [SEBI Investor: Understanding Investment Advisors](https://investor.sebi.gov.in/investment_advisor.html)
- [SEBI Investment Advisers Regulations, last amended 10 February 2025](https://www.sebi.gov.in/legal/regulations/feb-2025/securities-and-exchange-board-of-india-investment-advisers-regulations-2013-last-amended-on-february-10-2025-_92319.html)
- [SEBI Investor: Due Diligence](https://investor.sebi.gov.in/due_diligence.html)

## Decision

The offline App provides a deterministic **Asset Option Worksheet**, not an adviser or recommendation engine.

- The worksheet is unavailable for `Investment` and `Retirement` asset categories.
- It never emits buy, sell, hold, repair, replace, or product recommendations.
- It never ranks options, predicts market prices, guarantees outcomes, or invents assumptions.
- Current recorded valuation may prefill the worksheet, but debt payoff, costs, post-repair value, and hold period remain explicit user assumptions.
- All worksheet amounts use one displayed currency. No implicit cross-currency comparison is allowed.
- Every output displays its literal arithmetic formula.
- Calculations run on an in-memory snapshot and cannot mutate assets, valuations, liabilities, transactions, or ledger entries.
- The operating-cost break-even result is shown only when post-repair monthly carrying cost is lower. It excludes financing, tax, inflation, depreciation, opportunity cost, and price uncertainty.
- UI copy identifies missing factors and directs users to an appropriately qualified professional for a personalized decision.

## Consequences

The worksheet is auditable and useful for arithmetic comparison while staying outside the App's unsupported advisory boundary. It is intentionally incomplete as a real-world suitability assessment. Any future feature that ranks actions or covers securities requires separate legal review, documented risk profiling and suitability methodology, conflict disclosures, advice records, validation data, and explicit product approval.
