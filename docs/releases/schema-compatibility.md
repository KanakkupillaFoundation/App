# Schema Compatibility

Kanakkupilla is currently pre-1.0 and has no publicly supported downgrade path. The app may
upgrade a database only when every applied migration ID is known to the running build. Unknown
or newer migration IDs stop startup and restore without changing the database.

The table records implemented migration/restore support. Historical test claims describe their
original evidence; the 30 September 2026 working-tree changes require the final acceptance gate.
They do not inherit an earlier all-pass result.

## Compatibility Table

| Migration | Release status | Startup upgrade | Portable restore | Notes |
| --- | --- | --- | --- | --- |
| `20260521143648_InitialPhaseOneLocalCore` | Pre-1.0 development | Supported | Supported and tested | First local profile, account, transaction, budget, goal, recurrence, tag, and tip schema. |
| `20260525180909_WorkbookFinanceModel` | Pre-1.0 development | Supported | Supported and tested | Adds workbook planning, household, FX, alerts, audit, investment, and saving data. |
| `20260717115155_HardenPinCredentials` | Pre-1.0 development | Supported | Supported and tested | Adds PIN retry and lockout state. |
| `20260718000705_PersistSetupProgress` | Pre-1.0 development | Supported | Supported and tested | Adds durable, retry-safe setup progress. |
| `20260718032418_EnforceLedgerIntegrity` | Pre-1.0 development | Supported | Supported and tested | Adds positive-amount and transfer-shape checks, recurring-rule validity checks, case-insensitive tag uniqueness, and one generated transaction per rule/date. |
| `20260718041948_ProtectLedgerAccountHistory` | Pre-1.0 development | Supported | Supported and tested | Prevents cascade deletion of transaction and recurrence history when an account is removed. |
| `20260718043113_AddCanonicalLedgerEntries` | Pre-1.0 development | Supported | Supported and tested | Backfills and enforces canonical account postings; transfers receive linked equal debit and credit entries. |
| `20260718161724_AddBalanceSheet` | Pre-1.0 development | Supported | Supported and tested | Adds assets, ownership, valuation snapshots, liabilities, and balance-sheet links. |
| `20260719001327_AddLocalNotificationPreference` | Pre-1.0 development | Supported | Supported and tested | Adds local reminder consent and scheduling state. |
| `20260719150852_AddIncomeGrossAndTaxEvidence` | Pre-1.0 development | Supported | Supported and tested | Preserves optional user-recorded gross income and tax-withheld evidence. |
| `20260719154355_AddCanonicalOpeningBalances` | Pre-1.0 development | Supported | Supported and tested | Converts non-zero opening balances into immutable canonical transactions and postings. |
| `20260719165607_AddRecurringLifecycleState` | Pre-1.0 development | Supported | Supported and tested | Adds pause, archive, and lifecycle boundaries to recurring plans. |
| `20260719173039_AddRecurringContributions` | Pre-1.0 development | Supported | Supported and tested | Adds typed saving/investment plans and immutable confirmed-contribution evidence. |
| `20260719182047_AddRecurringOccurrenceSkips` | Pre-1.0 development | Supported | Supported and tested | Adds durable one-occurrence skip evidence across recurring plan families. |
| `20260719185609_AddSubscriptionLifecycleHistory` | Pre-1.0 development | Supported | Supported and tested | Adds subscription trials, cancellation state, price history, and lifecycle evidence. |
| `20260719193714_AddSubscriptionRenewalEvidence` | Pre-1.0 development | Supported | Supported and tested | Adds confirmed renewal evidence linked to canonical expense transactions. |
| `20260719203210_AddLoanEmiServicingHistory` | Pre-1.0 development | Supported | Supported and tested | Adds immutable EMI payment, prepayment, rate-change, and closure evidence. |
| `20260719213243_AddAppendOnlyTransactionCorrections` | Pre-1.0 development | Supported | Supported and tested | Adds correction and void chains without mutating recorded transactions. |
| `20260719213720_EnforceAppendOnlyTransactionTriggers` | Pre-1.0 development | Supported | Supported and tested | Adds SQLite update/delete guards for append-only transaction evidence. |
| `20260719223347_AddTransactionCategorySplits` | Pre-1.0 development | Supported | Supported and tested | Adds exact child category allocations without duplicating cash movement. |
| `20260719232939_AddStatementImportReconciliation` | Pre-1.0 development | Supported | Supported and tested | Adds immutable statement, row, preview, and reconciliation evidence. |
| `20260720014000_NormalizeLegacyBudgets` | Pre-1.0 development | Supported | Supported and tested | Normalizes legacy budget categories, cadence, and lifecycle state. |
| `20260720014250_AddBudgetPolicyHistory` | Pre-1.0 development | Supported | Supported and tested | Adds immutable budget revisions, FX-aware policy state, and alert evidence. |
| `20260720014733_EnforceBudgetHistoryTriggers` | Pre-1.0 development | Supported | Supported and tested | Enforces immutable contiguous budget history and current-snapshot parity. |
| `20260720024600_NormalizeLegacyGoals` | Pre-1.0 development | Supported | Supported and tested | Normalizes legacy goal lifecycle and explicit opening-progress baselines. |
| `20260720024717_AddGoalProgressHistory` | Pre-1.0 development | Supported | Supported and tested | Adds immutable goal revisions and linked progress evidence. |
| `20260720024841_EnforceGoalProgressTriggers` | Pre-1.0 development | Supported | Supported and tested | Enforces immutable contiguous goal history and current-snapshot parity. |
| `20260801201155_AddFourDecisionQuickStart` | Pre-1.0 development | Supported | Supported and tested | Upgrades setup progress to schema v2 with four independent local quick-start decisions and legacy-completion adoption. |
| `20260801230238_AddPrivacyPresentationPreference` | Pre-1.0 development | Supported | Supported | Adds the local hide-amount presentation preference, defaulting existing profiles to visible values. |
| `20260802123949_AddTransactionFastCapture` | Pre-1.0 development | Supported | Supported | Adds local capture defaults and explicit user-owned templates; neither is ledger evidence. |
| `20260802170118_AddMerchantReviewQueue` | Pre-1.0 development | Supported | Supported | Adds local merchant aliases and immutable explicit statement-review decisions. |
| `20260802193133_AddAccountWorkspaceThresholds` | Pre-1.0 development | Supported | Supported | Adds recorded account buffer thresholds and liquidity presentation inputs. |
| `20260802232249_AddCategoryPresentationPreferences` | Pre-1.0 development | Supported | Supported | Adds profile-owned presentation overrides while preserving canonical category identity. |
| `20260803030742_EnforceImmutableGoalCreationEvidence` | Current pre-1.0 schema | Current | Supported | Protects goal name, icon and manual opening baseline as creation evidence. |

## Migration Safety

- Existing databases are checkpointed and copied before migration. Production copies retain the
  source SQLCipher encryption because the database file is never decrypted for this operation.
- Checkpoint contention or incomplete copying fails before a recovery copy is accepted. A
  successful migration is followed by an atomic current-representation repair before invariant
  validation; live initialization and staged restore use the same boundary.
- The repair canonicalizes existing Guid representations and recomputes derived alias keys from
  their source text without changing logical identity or financial evidence. Malformed values,
  canonical collisions, dangling references and unsupported schema shapes stop with recovery
  information. Trigger definitions and data changes share one owned transaction; failure rolls
  back both. Historical migrations are not rewritten.
- EF Core runs each current SQLite migration transactionally. The file-level copy remains the
  recovery boundary for a canceled migration, a migration that suppresses transactions, or a
  failed post-migration integrity check.
- Startup validates SQLite integrity, foreign keys, transaction/account currency, transfer
  ownership/currency, canonical posting shape/value/ownership, recurrence uniqueness/rule validity,
  case-insensitive tag uniqueness, account ownership, positive transaction amounts, and setup schema-v2 state.
- A failed migration restores the pre-migration file and its connection before startup reports
  the failure. The three most recent migration safety copies are retained in private app storage.

## Backup Compatibility

Portable format version 1 stores the source schema ID in authenticated metadata. Restore rejects
unknown schemas, decrypts into an encrypted temporary database, migrates a separate staged copy,
validates invariants, creates a pre-restore safety copy, and only then replaces the active file.
The same format and cryptographic parameters are used on Android, iOS, iPadOS, macOS, and Windows.

Downgrade is intentionally unsupported. An older app must never remove, rewrite, or silently
ignore data from a newer schema; the user must update the app or restore with a compatible build.
