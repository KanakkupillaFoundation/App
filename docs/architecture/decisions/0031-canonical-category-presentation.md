# ADR 0031: Canonical Category Presentation Overlay

- Status: Accepted
- Date: 2026-08-03
- Extends: [ADR 0018](0018-transaction-category-splits.md),
  [ADR 0020](0020-category-budget-period-fx-and-history.md), and
  [ADR 0029](0029-deterministic-local-statement-review.md)

## Context

People need category search, hierarchy, recognizable color/icon cues, hidden rarely used choices,
local aliases, and an optional Must/Need/Want lens. Reports, budgets, imports, merchant aliases,
splits, corrections, and existing databases already depend on stable canonical category keys.
Creating user-defined accounting keys would fragment totals and weaken compatibility.

## Decision

- Canonical category keys and transaction type remain the only accounting identity. Ledger,
  transaction, split, budget, report, import, export, and merchant-review calculations continue to
  aggregate by those keys.
- A profile may store at most one presentation preference for each `(transaction type, canonical
  key)` pair. The preference may override the display label, parent presentation group, icon,
  color, visibility, sort order, search aliases, and optional expense nature.
- The hierarchy is exactly one presentation group above a canonical category in R08. Reparenting
  changes navigation only. It never changes historical rows or aggregation.
- Search aliases are bounded local strings parsed from structured JSON. They assist explicit user
  selection only and are separate from deterministic merchant aliases. They never classify or
  write a transaction automatically.
- Every category-entry surface uses one shared alias-aware picker. The picker searches localized
  labels, presentation groups, canonical keys, and local aliases while returning only the selected
  canonical key to the owning workflow; free-form display text is never submitted as accounting
  identity.
- Must, Need, and Want are optional user-authored labels for expenses. They are not a score,
  affordability judgment, recommendation, budget rule, or reporting identity. Income and transfer
  categories must remain unclassified.
- Hidden categories disappear from new-choice lists but remain visible wherever historical,
  template, budget, import, review, or edit evidence already references the canonical key.
- Color is restricted to a tested accessible swatch palette and icons to the packaged category
  resources. Default labels and group names use localization resources; user-authored labels and
  aliases are displayed exactly as local data.
- Preferences participate in migration, AOT metadata, encrypted backup, authenticated restore
  validation, personal-data export, complete local erasure, and profile ownership checks.
- Reset removes only the presentation preference and immediately restores the built-in overlay. It
  cannot modify transactions, splits, budgets, reports, imports, rules, or ledger postings.

## Consequences

The app gains a useful nested and customizable category experience while retaining one accounting
taxonomy. Existing and future consumers can resolve presentation metadata without changing their
canonical joins. Arbitrary-depth trees, user-defined accounting keys, category mergers, automatic
classification, remote taxonomies, and nature-based advice remain outside this decision.
