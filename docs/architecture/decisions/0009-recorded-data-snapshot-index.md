# ADR 0009: Recorded-Data Snapshot Index

- Status: Accepted
- Date: 2026-07-19

## Context

The dashboard draft asks for a financial-health score. That phrase can imply a validated assessment,
a comparison with other households, lending eligibility, or individualized advice. Kanakkupilla has
only the amounts recorded by the user. It does not administer the Consumer Financial Protection
Bureau (CFPB) Financial Well-Being Scale, verify income, observe every obligation, or know the
household's risk tolerance and circumstances.

The CFPB states that financial well-being cannot be reduced reliably to familiar measures such as
income, net worth, or credit score and publishes a separately validated questionnaire and scoring
procedure. SEBI's investor-education material supports recording income and expenses and cautions
that borrowing capacity depends on repayment ability. RBI's financial-education material describes
an emergency fund as a planning reserve, commonly at least three months and higher where income is
less secure. These sources inform the disclosure and choice of observable inputs; Kanakkupilla does
not claim to reproduce any regulator's measure.

## Decision

The App labels this feature the **recorded-data snapshot index**. Version
`recorded-data-v1` is a transparent, unvalidated product index from four factors:

```text
monthly obligation room = max(0, (monthly income - required obligations) / monthly income) x 35
debt payment room       = max(0, 1 - monthly EMI / monthly income) x 25
liquid runway           = min(liquid account balance / required obligations, 6) / 6 x 25
net position            = clamp(net worth / (monthly income x 12), 0, 1) x 15
score                   = rounded factor points summed to a maximum of 100
```

Each factor is bounded to its stated maximum and rounded to a whole point using midpoint-away-from-
zero rounding. Required obligations are active EMIs, subscriptions, and recurring household
expenses for the selected month. Planned saving, investing, and goal targets are excluded because
they are allocations rather than required outflows. When required obligations are zero, liquid
runway is defined as six months and receives its maximum factor points.

The obligation-room factor includes EMI and the debt-payment factor isolates EMI again. This is an
explicit product weighting: the first shows remaining room after all required obligations, while the
second makes recorded debt-payment pressure independently visible. It must not be described as a
statutory debt-to-income ratio, borrowing capacity, or lender decision.

Version 1 is calculated for the current local calendar month's planned recurring amounts and the
current balance-sheet snapshot. The dashboard labels that timing explicitly. Historical month
navigation is deferred until historical account balances and asset/liability valuations can be
reconciled for the same effective date; the App must not combine a past plan with today's net worth
and present it as one historical snapshot.

The index is unavailable, rather than zero, when there is no positive active income, no active
liquid account, or a manual exchange rate is missing for an input used by the index. Missing rates
for goal targets, planned saving, or planned investing may make broader dashboard totals incomplete
but do not suppress this independent index. Negative net worth is valid input and yields zero points
for the net-position factor.

The UI and exports must show the method version and disclose that the index is not:

- the CFPB Financial Well-Being Scale;
- a credit score, lending-eligibility result, or affordability decision;
- a comparison with other people or households; or
- personalized financial, investment, retirement, tax, or legal advice.

No category such as `poor`, `healthy`, or `excellent`, recommendation, ranking, prediction, or
benchmark may be derived from the score. A formula, weight, input, cap, rounding, or missing-data
change requires golden-vector updates and a superseding decision record with a new method version.

## Verification

The domain test suite contains golden households for surplus, deficit, no-income, high-debt, and
incomplete-currency states. Service tests verify the displayed factors and prove that missing FX for
an unrelated goal does not invalidate the index. UI and export tests verify the version, boundary,
factor formula visibility, unavailable state, and non-health-score labeling.

## References

- [CFPB Financial Well-Being Resources](https://www.consumerfinance.gov/consumer-tools/educator-tools/financial-well-being-resources/)
- [CFPB Financial Well-Being Scale](https://www.consumerfinance.gov/data-research/research-reports/financial-well-being-scale/)
- [SEBI Management of Income and Expenses](https://investor.sebi.gov.in/moneymatters-inc-exp.html)
- [SEBI Borrowing Money](https://investor.sebi.gov.in/moneymatters-borrowmoney.html)
- [RBI Financial Education: I Can Do](https://www.rbi.org.in/FinancialEducation/content/I%20Can%20Do_RBI.pdf)

## Consequences

Users can inspect the literal arithmetic behind a local planning signal and distinguish unavailable
inputs from a low result. The App cannot market or interpret the number as a validated measure of
financial health. Product review and native acceptance remain mandatory before release.
