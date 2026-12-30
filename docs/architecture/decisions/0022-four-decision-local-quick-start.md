# ADR 0022: Four-Decision Local Quick Start

- Status: Accepted
- Date: 2026-08-02

## Context

The original setup flow collected more household and finance detail than Kanakkupilla needs to open
a useful local workspace. It also mixed first-run progress with the broader setup feature and could
encourage placeholder accounts, balances, or sample records. The offline-first release needs a
short, restart-safe path that works identically across phone, tablet, and desktop form factors
without requiring an account or network connection.

## Decision

- First run asks exactly four decisions: base currency, how to begin, optional local app lock, and a
  final review before entering Home.
- Start method is an intent: empty workspace, statement import, or encrypted-backup restore. Quick
  start does not open a picker, import data, restore data, or create an account automatically.
- Completion never fabricates accounts, balances, transactions, income, budgets, goals, or sample
  records. Import and restore continue through their existing explicit preview and confirmation
  workflows.
- `SetupProgress` schema v2 stores the current step and independent decision values locally after
  each forward transition. Relaunch resumes at the first incomplete decision and identifies that
  saved progress was restored.
- Quick-start completion is projected independently from the broader setup feature. A completed
  legacy profile is adopted as completed during migration; incomplete legacy profiles start at the
  first decision without invented values.
- Base currency remains the only required financial choice. App lock is optional; when enabled, a
  four-to-eight-digit PIN is protected by platform secure storage and the existing local lock
  service. PIN entry fields use the shared sensitive numeric-input contract with suggestions off.
- The shared view model and XAML workflow remain single-source. Adaptive layout policy chooses
  bottom navigation or a rail and constrains form width; platform hosts provide lifecycle, secure
  storage, biometrics, file pickers, and other native capabilities.

## Consequences

New users can reach an honest empty Home quickly, while returning users retain their selected
currency and start intent across process death. Setup status can no longer be inferred solely from
the presence of a user profile, so dashboard projections and migrations must preserve the explicit
state. Adding a fifth first-run decision, auto-creating financial records, or making online identity
mandatory requires a later decision and migration.
