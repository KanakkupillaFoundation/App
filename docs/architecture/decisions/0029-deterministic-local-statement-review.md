# ADR 0029: Deterministic Local Statement Review

- Status: Accepted
- Date: 2026-08-02
- Extends: [ADR 0017](0017-append-only-transaction-corrections.md),
  [ADR 0019](0019-statement-import-reconciliation.md), and
  [ADR 0028](0028-preview-first-ofx-interoperability.md)

## Context

OFX statements do not carry Kanakkupilla canonical category or label identities. ADR 0028 therefore
commits visible `other_income` and `other` fallbacks rather than guessing. Repeated local review can
still be made faster when a user explicitly teaches the app that one bounded phrase represents a
prior confirmed category and label choice. This must remain deterministic, explainable, local,
reversible, and separate from immutable statement-source evidence.

## Decision

- Add a dedicated review queue only for validated OFX 1.x SGML and OFX 2.x XML rows. Strict CSV v1
  already contains an explicit canonical category and remains outside this queue.
- A merchant alias is a user-created local preference scoped to the profile and transaction type.
  It stores the visible phrase, its Unicode NFKC/case/punctuation-normalized form, one canonical
  category, one bounded canonical label set, and active state. It contains no bank credentials,
  remote identifier, telemetry, confidence score, or learned model state.
- Matching requires the normalized alias as a complete phrase in the normalized immutable source
  description. The longest phrase wins. Equally specific matches are ambiguous and produce no
  suggestion. Income aliases never match expenses and expense aliases never match income.
- Every queue row displays the source description, current category/labels, proposed
  category/labels, and literal match or no-match reason. The product calls this deterministic local
  matching, not AI, machine learning, merchant inference, or automatic categorization.
- Suggestions never write financial history. Individual apply, dismiss, and bulk apply are explicit
  user actions; apply and dismiss use two-stage UI confirmation. Bulk apply accepts at most 100
  selected unambiguous suggestions and commits all corrections and decision evidence atomically.
- Applying a category or label change uses the canonical append-only transaction boundary: the
  original remains unchanged, an exact reversal cancels it, and a replacement preserves account,
  amount, currency, type, date, and source description while carrying the reviewed category and
  labels. The immutable statement row continues to reference the original reconciliation snapshot;
  review evidence links the replacement back to that source row.
- Each apply, dismiss, and undo appends a `StatementReviewDecision`. Database triggers reject
  cross-profile/source/transaction shapes and prohibit decision update or delete. Only the latest
  active review decision can be undone. Undo of an apply appends another canonical correction that
  restores the prior category/labels; undo of a dismiss reopens the queue without a ledger write.
- Alias enable/disable changes only future suggestions. It does not rewrite prior transactions or
  review evidence. A saved alias must itself match a complete phrase in the row being reviewed.
- Queue results are bounded to 500 rows per request, search text to 100 characters, aliases to 120
  characters, labels to 20 entries/500 snapshot characters, correction traversal to 64 links, and
  bulk apply to 100 rows.
- Aliases and decisions participate in migrations, generated AOT metadata, encrypted backup and
  restore validation, plaintext personal-data export, and complete local erasure.
- The shared Avalonia workspace reflows each editor from two columns to one below 560 DIP and uses
  the same service and commands on Android phone/tablet, iPhone/iPad, macOS, and Windows.

## Consequences

Repeated statement cleanup becomes faster without adding bank connectivity or a second ledger
write path. The matching behavior is portable and golden-vector testable, every suggestion remains
auditable, and an incorrect choice has a visible reverse-order correction path. Partial-word,
ambiguous, inactive, wrong-type, stale, cross-profile, voided, split, and duplicate-row cases fail
closed. General merchant enrichment, remote categorization, fuzzy similarity, background review,
and automatic transaction mutation remain outside this decision.
