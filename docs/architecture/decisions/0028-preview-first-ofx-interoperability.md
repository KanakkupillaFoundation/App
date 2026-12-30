# ADR 0028: Preview-First OFX Interoperability

- Status: Accepted
- Date: 2026-08-02
- Extends: [ADR 0019](0019-statement-import-reconciliation.md)

## Context

The existing statement importer accepts one strict, versioned Kanakkupilla CSV contract and already
owns hostile-input limits, no-write preview, exact opening/closing equations, duplicate/conflict
classification, single-use stale-preview rejection, atomic canonical posting, immutable evidence,
backup, export, and erase behavior. Users also need to import statement files exported by financial
institutions without adding bank connectivity or weakening that reconciliation boundary.

The [Financial Data Exchange OFX Work Group](https://financialdataexchange.org/about-fdx/ofx-work-group/)
documents that OFX 1.x SGML and OFX 2.x XML both remain in use. The
[OFX Banking 2.3 specification](https://www.financialdataexchange.org/common/Uploaded%20files/OFX%20files/OFX%20Banking%20Specification%20v2.3.pdf)
defines the current XML statement structures. Local interoperability therefore needs both syntaxes,
but only the posted bank/credit-card statement subset required by the offline ledger.

## Decision

- Keep `kanakkupilla-statement-csv-v1` unchanged. Add `ofx-sgml-v1` and `ofx-xml-v2` as explicit
  immutable evidence schemas that normalize into the same preview/commit pipeline.
- Accept local `.ofx` and `.qfx` files only through the rationale-gated native picker. Do not add an
  OFX endpoint, institution directory, credentials, OAuth, networking, telemetry, or background
  import.
- Bound every source to 5 MiB, 10,000 posted transactions, 100,000 parsed elements, and 64 nesting
  levels. XML prohibits DTDs and external entities. SGML uses a deterministic bounded parser for
  unclosed OFX 1.x leaf tags and accepts only declared UTF-8, Windows-1252/ASCII, or ISO-8859-1 text.
- Require exactly one successful bank or credit-card statement response, one source account,
  supported currency, period boundaries, closing ledger balance, nonzero two-decimal posted
  amounts, unique bounded `FITID` references, and dates inside the statement period.
- Derive opening balance exactly as closing balance minus signed posted movement. Display the
  masked source account and file-defined period/opening/closing values read-only before confirmation.
- Treat the sign of `TRNAMT` as one-sided income or expense. Reject OFX transfer rows because this
  importer must not invent the other account or create a partial transfer.
- OFX does not carry Kanakkupilla canonical categories. Use the visible deterministic fallback
  `other_income` for positive rows and `other` for negative rows, disclose that policy above the
  preview, and show the category on every row. Do not claim categorization or AI inference. R06 may
  later add an explicit local review queue without changing this source snapshot.
- Preserve `FITID`, normalized date/type/amount/currency/category/note, source hash, schema, period,
  balances, resolution, transaction link, and import time through the existing immutable evidence.
  Only the last four source-account characters are shown; the raw account identifier is not added
  to durable app data.
- Reuse the existing exact-match, duplicate, conflict, local-ledger equation, single-use token,
  stale-state recomputation, EF transaction, rollback, correction, backup, restore validation,
  export, and local-data erase boundaries without a second write path.
- The import form uses one-column layout below 600 DIP and two columns at wider sizes. OFX fields
  derived from the file are read-only; CSV fields remain explicit user input. Both paths retain the
  same private preview and explicit confirmation action.

## Consequences

The app can consume common offline bank and card exports while retaining deterministic accounting
and no-network guarantees. Legacy parser complexity is isolated before reconciliation, malformed or
ambiguous documents fail without writes, and OFX categories remain visibly generic instead of being
guessed. Investment, loan, multi-account, pending-transaction, mapped CSV/XLSX, category-suggestion,
and transfer-import workflows remain outside this decision.
