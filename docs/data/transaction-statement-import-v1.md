# Transaction Statement CSV Format 1

`kanakkupilla-statement-csv-v1` is Kanakkupilla offline v1's bounded CSV statement contract.
The separate preview-first OFX contracts are documented in [ADR 0028](../architecture/decisions/0028-preview-first-ofx-interoperability.md).
Neither path is a bank-specific parser or connects to, scrapes, or acts on a bank.
The user obtains and controls the file, selects its account, supplies statement boundaries, previews
the result, and explicitly confirms the reconciled import.

## File Boundary

- Encoding: strict UTF-8, with or without a UTF-8 BOM.
- Format: RFC-style comma-delimited text with quoted fields supported.
- Maximum size: 5 MiB.
- Row limit: 10,000 transaction rows plus the header.
- Ordering: oldest transaction date to newest; equal dates preserve file order.
- File name: `.csv`, no more than 200 characters after native-picker normalization.
- Headers are case-sensitive and must appear exactly once in this order:

```csv
date,reference,type,amount,currency,category,note,tags,running_balance
```

Report CSV/PDF/XLSX, personal-data JSON, and `.kpbackup` files are not accepted by this importer.

## Columns

| Column | Required | Contract |
| --- | --- | --- |
| `date` | Yes | Gregorian calendar date in `yyyy-MM-dd`, inside the declared statement period. |
| `reference` | Yes | Stable statement reference, 1-120 characters, unique in the file ignoring case. |
| `type` | Yes | Literal `income` or `expense`; transfers and generated workflows are unsupported. |
| `amount` | Yes | Positive invariant-culture decimal, at most two decimal places. |
| `currency` | Yes | Supported currency enum name and an exact match for the selected account. |
| `category` | Yes | Canonical category key valid for the row type; reserved/system categories are rejected. |
| `note` | No | Source note, at most 500 characters. Quoted line breaks are allowed. |
| `tags` | No | Up to 20 distinct tags separated by `|`; each is at most 50 characters. |
| `running_balance` | No | Signed two-decimal balance. Supply it for every row or leave it blank for every row. |

Unsafe control characters, malformed quoting, extra/missing fields, duplicate headers or references,
unknown currencies, and values outside decimal storage bounds are rejected before any write.

## Declared Boundaries

The preview request also requires one active account, `periodStart`, `periodEnd`, `openingBalance`,
and `closingBalance`. Balances use at most two decimal places. The statement must satisfy exactly:

```text
openingBalance + sum(income) - sum(expense) = closingBalance
```

When `running_balance` is present, each row must independently satisfy the same cumulative equation.

## Reconciliation

Preview has no database side effects. It compares each row with current-profile evidence and returns:

| Resolution | Meaning at confirmation |
| --- | --- |
| `ImportNew` | Create one canonical transaction and one ledger posting. |
| `MatchExisting` | Link one exact eligible local transaction; create no movement. |
| `SkipDuplicate` | Link previously reconciled identical evidence; create no movement. |
| `Conflict` | Block confirmation because a reference differs or matching is ambiguous. |

An exact match includes account, date, type, amount, currency, category, note, and normalized tag set.
Only ordinary current income/expense transactions are eligible. Opening balances, reversals,
superseded originals, recurring/generated evidence, and system workflows are excluded.

The local ledger must equal the statement opening balance before `periodStart`. Its balance through
`periodEnd`, plus only `ImportNew` movement, must equal the statement closing balance. A previously
imported account/content SHA-256 hash also blocks confirmation.

## Confirmation And Evidence

A preview token is in memory and single use. Confirmation reruns reconciliation against the current
database, so an intervening ledger change cannot commit stale decisions. All transactions, ledger
entries, tags, statement metadata, and row evidence commit in one database transaction.

The statement batch and rows are append-only. Later transaction correction appends an exact reversal
and optional replacement while the statement evidence remains linked to the original transaction.
Personal-data export and encrypted backup preserve both the source snapshot and later correction
history; ordinary report exports identify statement provenance but are never round-trip inputs.

## Compatibility

Adding, removing, reordering, renaming, or reinterpreting a column requires a new schema identifier.
Readers of format 1 must not guess at unknown columns. Hostile-input, 10,000-row, migration,
immutability, rollback, export, restore, and erasure tests are release gates for this contract.

