# ADR 0027: Local Fast Transaction Capture

- Status: Accepted
- Date: 2026-08-02

## Context

Manual transaction entry already owns canonical account postings, tags, category splits, search,
and append-only corrections. Its original form exposed every field at once, used a plain amount
box and type menu, and wrote immediately when Save was invoked. That shape was slow on a phone,
underused desktop keyboards, and gave reusable choices no governed local persistence boundary.

Fast capture must reduce entry effort without creating a second ledger, inferring financial facts,
contacting a bank, or turning a shortcut into an automatic transaction.

## Decision

- The existing `ITransactionService` remains the only manual transaction write boundary. Fast
  capture is presentation and local-preference orchestration over that service.
- Expense, income, and transfer are first-class segmented modes. Investment contributions remain
  owned by the recurring-contribution evidence workflow.
- Amount entry accepts direct desktop keyboard input and a shared decimal calculator. Stored values
  are positive, use at most two decimal places, and stay within the SQLite `decimal(18,2)` range.
- Account and category are safe defaults only after the user has confirmed a successful local
  transaction of that type. A preference failure after the ledger commit cannot report the
  transaction as failed or invite a duplicate retry.
- A user may keep at most 24 explicitly named templates. A template stores amount, type, source
  account, category, and transfer destination only. It never stores date, note, tags, split rows,
  correction reason, or generated schedule evidence. Applying one only fills the form.
- Templates and defaults validate current-profile ownership, active source/destination accounts,
  transaction-specific categories, and same-currency transfers. Archived account references stay
  visible as unavailable templates until the user deletes them or account deletion cascades them.
- Date, note, tags, and category splits are progressive advanced details. Correction reason remains
  visible and required when correcting immutable history.
- The first action performs validation and opens a private review state. Only the second explicit
  confirmation may call `AddAsync` or `CorrectAsync`. Leaving review writes nothing.
- Compact widths use one vertical capture path and full-width actions; tablet and desktop widths
  use a two-column amount/details workspace. Controls retain 48 dp minimum targets, wrapping text,
  amount masking, keyboard access, and stable calculator dimensions.
- Defaults and templates are user-owned SQLite rows, included in encrypted whole-database backup,
  plaintext personal-data export, restore validation, preference reset, and local-data erasure.
  They are preference records, not ledger or audit evidence.

## Consequences

One shared workflow serves phones, tablets, and desktops without cloning business behavior. Users
can repeat common entries quickly, but every financial write still has a fresh date, visible review,
and explicit confirmation. Template storage adds two bounded preference tables and migration/AOT
model work, while keeping canonical transaction, correction, split, and reporting invariants intact.
