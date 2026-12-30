# Balance Sheet Architecture

The balance-sheet module is the single source of truth for household net worth. It operates offline and uses the same Domain, Application, Infrastructure, and Avalonia UI layers on every supported platform. Optional provider refresh separately supplies a dated local exchange-rate cache.

## Canonical Formula

```text
net worth = cash and account balances
          + investment asset valuations
          + other asset valuations
          - liabilities
```

- Cash and account balances come from canonical debit and credit `LedgerEntry` postings.
- Investment value comes from the latest valuation of active `Investment` and `Retirement` assets.
- Other asset value comes from the latest valuation of every other active asset category.
- Liabilities include active explicit `Liability` records and active EMIs that are not already linked to an explicit liability.
- A linked EMI supplies the live outstanding value for its explicit liability and is counted once.
- Ownership shares describe beneficial ownership. The household value of an asset is counted once, never once per owner.

`BalanceSheetSnapshotDto.Lines` records every included source amount, source currency, converted amount, base currency, effective rates, value date, and provenance label so the total can be independently reproduced. Snapshot FX metadata identifies manual conversion or the dated optional provider cache.

## Domain Invariants

- Asset ownership rows are unique per owner and total exactly 100 percent.
- A household member can own only assets in that member's household.
- Asset valuations are non-negative and include currency, as-of date, method, source, confidence, and optional notes.
- Valuations are append-only. A correction creates a new snapshot with `SupersedesSnapshotId`; it cannot change the original value or date.
- A valuation can supersede only a snapshot belonging to the same asset, and a snapshot can be superseded once.
- Liability balances are non-negative and interest rates remain between 0 and 100 percent.
- Secured assets and linked EMIs must belong to the same household as the liability.

Application validation, relational constraints, migration triggers, restore validation, and focused tests enforce these rules at independent boundaries.

## Offline Currency Conversion

Exchange rates are INR per currency unit. The original user-managed table remains the offline fallback. When the optional provider is enabled and has a complete cache, a local immutable copy supplies current indicative conversion. Conversion from a source currency to the preferred base currency uses:

```text
base amount = source amount * source-to-INR rate / base-to-INR rate
```

INR has a fixed rate of 1. Calculation reads never perform a network lookup. Optional refresh runs separately and caches one complete provider response; its as-of, fetched-at, next-update, and stale status are disclosed. An older cache remains a dated estimate, never a newly live rate. Disabled updates or no complete cache use manual rates. When a required rate is absent, the affected line is excluded, the snapshot is marked incomplete, and the missing currencies are returned to the UI.

Manual non-INR rates remain editable in the balance-sheet workspace. A saved rate requires a positive INR-per-unit value and a source or provenance note; its UTC save time is recorded separately from a provider quote's as-of time in its note. A cached provider quote can be previewed and staged for ordinary Save. Saved manual rates remain separate from the protected provider cache, and the persisted one-rate-per-user-and-currency constraint remains unchanged. [ADR 0038](decisions/0038-optional-cached-exchange-rates.md) defines the provider and immutable-record boundaries.

The same conversion contract applies outside the balance sheet:

- Dashboard, plan, projection, and goal-obligation totals convert into the user's preferred currency through the INR rate table.
- A same-currency value requires no exchange rate. A cross-currency value requires both its source rate and the preferred-currency rate.
- Monthly reports and their CSV, XLSX, and PDF exports exclude unconvertible transactions and report the missing currencies and excluded-row count.
- INR detail rows expose rate availability explicitly; the UI shows `Manual rate needed` rather than presenting an excluded value as zero.
- Dashboard, plan, and finance-feature screens expose incomplete-calculation warnings that route to the manual-rate editor.

## Persistence Boundary

`IBalanceSheetRepository` and `BalanceSheetRepository` own this aggregate. The module is intentionally separate from the older multi-interface phase-one repository.

The `AddBalanceSheet` migration adds:

- `Assets`
- `AssetOwnerships`
- `AssetValuationSnapshots`
- `Liabilities`
- check constraints, ownership/link integrity triggers, and append-only valuation triggers

The EF compiled model is regenerated whenever this schema changes because mobile hosts use it during AOT startup.

## Adaptive UI

`BalanceSheetView` uses one feature workflow on every platform:

- Below 720 DIP, master lists and editors stack vertically for phones and narrow windows.
- At 720 DIP and above, assets and liabilities use list-and-detail columns for tablets, iPad, desktop, and wide windows.
- Text input, date selection, option controls, commands, and accessibility names remain shared.
- The manual exchange-rate editor stays vertically reflowable and does not depend on a desktop-only dialog.
- Native hosts continue to own only lifecycle, security, packaging, and platform integration.

## Asset Option Worksheet

The existing-asset editor composes one shared, responsive option worksheet for non-investment and non-retirement assets. It prefills only the latest effective recorded valuation and its currency. Debt payoff, sale costs, repair cost, post-repair value, monthly carrying costs, and hold months are explicit unsaved assumptions.

`AssetDecisionCalculator` returns deterministic sell, unchanged-value hold, repair-then-sell, repair-then-hold, repair-value-change, and monthly-carrying-change figures. Every result includes its literal formula. The worksheet never ranks or recommends an option, never changes the ledger, and never fetches prices. See [ADR 0007](decisions/0007-financial-decision-support-boundary.md) for the legal and product boundary.
