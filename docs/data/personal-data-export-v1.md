# Personal-data JSON export format 1

Kanakkupilla can write a human-readable copy of all user-owned local data to a destination selected through the operating system's native file provider. Export generation is entirely on-device.

## Security boundary

The JSON export is plaintext. It is intended for access, inspection, and user-controlled portability, not disaster recovery. The Settings flow requires a separate confirmation that names this risk before opening the save picker.

Use the encrypted `.kpbackup` format for backup and restore. A JSON export cannot be imported into Kanakkupilla and is not a substitute for an encrypted backup.

The export excludes:

- the PIN hash and its KDF parameters;
- failed-PIN counters and failure timestamps;
- active lockout timestamps;
- the SQLCipher database key, backup keys, platform secure-storage values, and biometric credentials;
- bundled financial-tip text that is already part of the application package.

It includes whether PIN, biometric unlock, and local reminders are enabled because those are user-visible settings. Financial-tip history contains only a bundled tip identifier, shown state, and shown date.

## Root object

| Property | Type | Meaning |
| --- | --- | --- |
| `formatVersion` | integer | `1` for this contract. |
| `exportedAtUtc` | ISO 8601 timestamp | Time at which export generation began. |
| `appVersion` | string | Application version that produced the file. |
| `securityNotice` | string | Plaintext-storage warning. |
| `profile` | object or `null` | Sanitized local profile and user-visible settings, including the hide-amount presentation preference. |
| `data` | object | Arrays described below. Empty collections remain present as empty arrays. |
| `recordCount` | integer | Profile plus every object written under `data`. |

## Data collections

Format 1 always emits these arrays in deterministic identifier order:

| Collection | Content |
| --- | --- |
| `householdMembers` | Household member names, order, and archive state. |
| `accounts` | Accounts, ownership links, opening values, currency, and archive state. |
| `incomeSources` | Income schedules, member/account links, net credited amount, and optional user-recorded gross and tax-withheld amounts. |
| `loanEmis` | Current loan, EMI, tenure, rate, schedule, closure, account, active, and archive fields. |
| `loanEmiServicingHistory` | Immutable payment, prepayment, rate-change, external-closure, and reopening evidence with complete before/after snapshots and canonical transaction links where money was recorded. |
| `subscriptions` | Current subscription amount, cadence, trial, renewal/cancellation snapshot, account, active, and archive fields. |
| `subscriptionPriceHistory` | Initial price and immutable later amount/currency changes with effective dates and reasons. |
| `subscriptionLifecycleHistory` | Append-only creation, trial, cancellation, and cancellation-reversal evidence. |
| `subscriptionRenewals` | User-confirmed renewal occurrences with amount/currency snapshots and canonical expense transaction links. |
| `recurringExpenses` | Recurring expense schedule, account link, active state, and archive state. |
| `recurringInvestments` | Typed investment schedules, debit account, optional asset/goal links, return assumption, active state, and archive state. |
| `recurringSavings` | Typed saving schedules, distinct source/destination accounts, optional goal link, return assumption, active state, and archive state. |
| `recurringContributions` | Immutable schedule occurrences linked to canonical transactions, with goal and exchange-rate snapshots when applicable. |
| `recurringOccurrenceSkips` | Reversible audit evidence for intentionally skipped EMI, subscription, expense, investment, and saving occurrences. |
| `budgets` | Category limits, periods, currencies, and status. |
| `budgetRevisions` | Append-only budget definition snapshots, including migration provenance and archive state. |
| `goals` | Current target definition, manual progress, validated total, dates, and archive/completion state. |
| `goalRevisions` | Append-only goal definition snapshots, including migration provenance and archive state. |
| `recurringTransactions` | Transaction-generation rules and cursors. |
| `transactions` | User-visible transaction aggregates, transfer/recurrence links, opening provenance, and append-only correction/void evidence. |
| `transactionSplits` | Ordered immutable category allocations for mixed manual expenses. |
| `statementImports` | Immutable source file, schema, hash, account, period, opening/closing balance, movement, and UTC import evidence. |
| `statementImportRows` | Immutable source-row snapshots, reconciliation resolutions, stable references/hashes, and original transaction links. |
| `merchantAliases` | User-created local phrase mappings to one transaction type, category, and label set, including active state. |
| `categoryPresentationPreferences` | Profile-scoped label, parent group, packaged icon, accessible color, visibility, optional expense nature, search aliases, and sort overrides keyed to canonical transaction type/category identity. |
| `statementReviewDecisions` | Append-only apply, dismiss, and undo evidence with immutable statement-row and correction-transaction links. |
| `ledgerEntries` | Canonical account debit and credit postings. |
| `tags` | User-defined tag names and display colors. |
| `transactionTags` | Transaction-to-tag relationships. |
| `transactionCaptureDefaults` | Last confirmed account/category choice per manual transaction type; presentation preference only. |
| `transactionCaptureTemplates` | Explicit user-named shortcuts for primary manual transaction fields; never ledger evidence. |
| `assets` | Asset identity, category, notes, and archive state. |
| `assetOwnerships` | Member ownership shares. |
| `assetValuationSnapshots` | Append-only valuation history and supersession links. |
| `liabilities` | Liability values and optional asset/EMI links. |
| `exchangeRates` | User-entered offline conversion rates and provenance notes. |
| `financialAlerts` | Local alert content, related record, due date, and state. |
| `whatIfScenarios` | Saved deterministic scenario inputs. |
| `auditLogEntries` | User-visible local mutation history. |
| `setupProgress` | Versioned setup state, stable step identifiers, and explicit Quick Start decisions/progress. |
| `financialTipHistory` | Per-user display state for bundled tips, without bundled content. |

Identifiers are lowercase JSON strings in standard GUID form. References use the corresponding `...Id` property and remain stable within one export. `DateOnly` values use `yyyy-MM-dd`; timestamps are normalized to UTC ISO 8601 values. Decimal values are JSON numbers and enum values use their canonical source names.

For income sources, `amount` remains the net cash credited to the linked account. The nullable
`grossAmount` and `taxWithheldAmount` properties are user-recorded evidence only; the export does
not contain a calculated tax result.

For accounts, `initialBalance` is the declared setup value. A nonzero value is also represented by
one canonical transaction with `isOpeningBalance: true` and one matching `ledgerEntries` row. This
is intentional provenance, not duplicate cash movement. Consumers calculating balances must use
ledger entries and must not add `accounts.initialBalance` separately.

For manual corrections, the original transaction remains unchanged. An exact counter-entry has
`reversalOfTransactionId`; a corrected replacement has `supersedesTransactionId`. Both rows carry
the same `correctionReason` and `correctionRecordedAtUtc`. A reversal without a replacement means
the original was voided. Consumers calculating current income, spending, categories, or transaction
counts must ignore reversal rows and any original that has a reversal child. Consumers calculating
account balances must use all `ledgerEntries`, where the original and its reversal cancel exactly.

For a transaction whose category is `split`, `transactionSplits` contains 2 to 20 ordered,
distinct-category allocations whose amounts total the parent transaction exactly. The parent still
has one canonical account posting. Category budgets and reports use allocation amounts; they must
not add the parent amount as another category. Reversals copy the original allocation snapshot.

For budgets, `budgets` contains the current definition and `budgetRevisions` explains each local
create, update, and archive action. A `MigratedSnapshot` is the compatibility baseline recorded
when an older database first adopted revision history; it does not claim that the earlier edits
were known. Category, currency, and start date are stable within one budget identity. Spending is
period-specific, does not roll over, and requires explicit manual exchange rates when source and
budget currencies differ.

For goals, `manualSavedAmount` is the user's declared non-ledger baseline and does not claim an
account transaction. `savedAmount` is the validated cache of that baseline plus immutable linked
`recurringContributions.goalAmount` snapshots in the goal currency. `startDate`, owner, and currency
are immutable within one identity. `goalRevisions` explains create, material update, archive, and
legacy-migration snapshots; archived and completed goals remain part of the export. Consumers must
not add `savedAmount` and linked contribution values together.

For statement reconciliation, `statementImports` records the selected account, source name and
SHA-256 hash, schema version, period, balances, total credits/debits, and import time.
`statementImportRows` preserves each normalized source row and whether it was imported, matched to
one existing transaction, or skipped as an already reconciled duplicate. Every row links the
original transaction used at confirmation time. A later correction appends reversal/replacement
transactions but does not rewrite that statement link. Consumers must not treat the statement row
and its linked transaction as two movements.

`merchantAliases` contains only user-created local phrase mappings. `statementReviewDecisions`
records explicit apply, dismiss, and undo actions over imported OFX rows. A category/label apply or
undo points to the append-only correction transaction it created; the immutable statement source
row remains linked to its original reconciled transaction. Alias matches are deterministic local
suggestions, not bank data, telemetry, machine-learning output, or automatic financial writes.

`categoryPresentationPreferences` changes only how a canonical category is displayed and found.
`canonicalCategoryKey` remains the accounting identity used by transactions, splits, budgets,
reports, imports, review decisions, and automation. `searchAliases` is emitted as a JSON array;
the internal serialized storage field is never exported. A missing preference means the packaged
localized defaults apply.

For recurring plan collections, `isActive: false` with `isArchived: false` means paused. An archived
row has `isArchived: true` and is also inactive. Next-occurrence previews are derived at runtime and
are not persisted in format 1.

For loans, `loanEmis` is the current snapshot and `loanEmiServicingHistory` is its append-only
explanation. Scheduled payments and prepayments link to dedicated immutable local expense
transactions; rate changes, external settlements, and reopenings do not fabricate transactions.
The event stream preserves principal/interest splits, strategy choices, and complete before/after
balance, rate, EMI, tenure, and active-state values. A closure does not claim that the app contacted
or paid a lender.

For subscriptions, a populated `cancellationEffectiveDate` means renewal was canceled locally and
the row is inactive without being archived. The effective date is an exclusive billing boundary;
the export does not claim that a merchant was contacted or that a charge/refund occurred. Current
`amount` and `currency` match the latest `subscriptionPriceHistory` row. A
`subscriptionRenewals` row means the user confirmed that scheduled occurrence as paid locally. Its
amount, currency, and date match the linked immutable expense transaction; it does not claim that
the app contacted or charged the merchant.

`expectedAnnualReturnPercent` is a nullable user assumption. Runtime projections use the versioned
`recurring-contribution-v1` nominal monthly-compounding method and do not mutate stored ledger,
asset valuation, or goal data. Recorded investment contributions debit the funding account without
claiming that cost is current market value; recorded saving contributions transfer between two own
accounts. A linked goal is updated atomically and the contribution preserves the converted amount
and rates used at that time.

## Compatibility

A machine-readable [JSON Schema](personal-data-export-v1.schema.json) describes the current
format-1 projection. The five additive Quick Start fields below remain optional in the schema
for earlier exports; the current producer always emits them. Other historical producer shapes
are not certified by this schema. Unknown optional properties remain allowed.

The schema describes structure only. It does not establish cross-record references, record-count
arithmetic, financial invariants, credential sanitization, encrypted-backup compatibility or
JSON import support.

Readers must ignore unknown properties. New optional properties may be added without changing `formatVersion`; removing or reinterpreting a property, changing identifier semantics, or changing the type of an existing property requires a new format version.

`profile.areAmountsHidden` records only the presentation preference. It never suppresses or
rewrites financial values in an explicit personal-data export.

`setupProgress` additionally includes `quickStartState`, `quickStartCompletedSteps`,
`quickStartMethod`, `quickStartStartedAtUtc`, and `quickStartCompletedAtUtc`. These preserve the
five persisted Quick Start fields independently of older legacy step fields. They are additive
format-1 properties; they do not claim ledger movement or restore support for plaintext JSON.

The JSON contract is one-way in format 1. No importer or round-trip compatibility is promised. Encrypted backup schema compatibility is governed separately by [schema compatibility](../releases/schema-compatibility.md).

## Maintenance gate

`PersonalDataExportService` writes scalar fields explicitly for native AOT safety and to prevent navigation cycles or accidental credential serialization. Its integration test verifies that every current EF entity type is represented by the sanitized profile or one `data` collection and rejects known PIN/lockout field names and values.
