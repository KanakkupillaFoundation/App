# ADR 0025: Home Overview Information Hierarchy

- Status: Accepted
- Date: 2026-08-02

## Context

Home previously led with net worth and then a long recorded-data snapshot explanation. Accounts,
required obligations, budgets, goals, and alerts were either below that explanation, represented
only by a count, or absent. The result did not provide a stable first-screen answer to the local
household questions that matter most: what is available, what is required, what needs attention,
and where to continue.

R02 must improve scanability without turning Home into a second calculation engine, exposing
hidden financial values, adding commerce, or absorbing the unified agenda planned for R03.

## Decision

- Home is a read-only composition over application-service DTOs. It does not query repositories,
  mutate finance records, or independently recalculate balances, budgets, goals, or alerts.
- The top hierarchy is stable: dashboard period and refresh, net worth and recorded cash flow, then
  Accounts, Required obligations, Budget pace, Goal progress, and Alerts. Setup guidance and deeper
  factor explanations follow the overview instead of interrupting it.
- Every overview tile is one keyboard-focusable command with a non-sensitive accessible name and an
  obvious route to the owning Accounts, Plan, Budgets, Goals, or Alerts workflow.
- Accounts show the balance-sheet `CashAndAccounts` total only when that cross-currency snapshot is
  complete. Otherwise Home says `Incomplete` and preserves the manual-rate route. The preview lists
  at most three non-archived accounts in user sort order, then name order.
- Required obligations include active EMIs, subscriptions in the selected month, and recurring
  household expenses in the selected month. Planned investments, savings, and goal contributions
  are intentionally excluded. Missing exchange rates affect this summary only when one of those
  required obligations needs the rate.
- Budget pace considers current budget periods only. The highlighted budget is chosen by alert
  severity, then usage, then category name. Goal progress shows visible goals, prioritizing
  incomplete and attention-needed goals before target date and name. Home displays at most three
  rows per section and delegates complete history and editing to the source workflow.
- The inherited privacy-presentation state masks balances, totals, percentages, and amount-derived
  status text. Account/category/goal names may remain visible under ADR 0023. Screen-reader names on
  commands never contain a financial value.
- `AdaptiveLayoutPolicy` owns Compact (`<600`), Medium (`600-839.99`), and Expanded (`>=840`)
  content tiers. Home uses two, three, or five overview columns and one, two, or three detail columns
  without forking feature code by operating system.
- Empty, incomplete-currency, loading, and local-storage-error states keep the hierarchy stable and
  provide an explicit next action. Home contains no promotion, rewards, credit marketplace,
  advertisement, or remote-content slot.

## Consequences

Android phones, Android tablets, iPhones, iPads, macOS, and Windows receive the same finance
contract with dimensions appropriate to the available content width. Application services remain
the source of financial truth, while Home owns deterministic selection and presentation only.

R03 remains responsible for a unified dated agenda. R02 may link to Plan and Alerts but must not
invent a second occurrence engine or flatten future obligations into an unverified timeline.
