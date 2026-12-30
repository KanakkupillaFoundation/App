# Offline V1 Product Scope

Status: Candidate scope, not release approval  
Owner: App maintainers  
Last reviewed: 2026-10-03

Kanakkupilla offline v1 is a local household accountant for India. This document defines the
intended release boundary. A listed capability is not considered shipped until its acceptance and
platform evidence pass the release checklist.

## In Scope

- Resumable local household setup with currency, fiscal-year, language, and security preferences.
- Accounts, income, expenses, transfers, recurring expenses, subscriptions, EMIs, budgets, goals,
  and recurring savings/investments.
- Assets, ownership, append-only valuations, liabilities, and reconciled net worth.
- A single append-only accounting source for dashboard, budget, plan, alert, and report totals,
  including reasoned reversal/replacement evidence for ordinary transaction corrections and voids,
  plus exact category allocations for mixed manual expenses without duplicate account movement.
- Previewed import of the bounded, versioned local statement CSV and OFX 1.x/2.x contracts, with
  exact existing-row matching, duplicate/conflict detection, full opening/closing ledger
  reconciliation, and immutable source evidence. A separate local review queue can propose
  categories and labels from explicit user-created phrase aliases; every match is explained and
  requires confirmation. It does not infer transfers or contact a financial institution.
- Deterministic calculations directly needed by the accountant workflow: cash flow, committed
  outflow, emergency runway, EMI amortization, goal projection, budget status, and net worth.
- Explainable alerts and a deterministic local helper whose rules and limitations are visible.
- Confirmation-only recurring cash-flow suggestions with a local audit trail, reverse-order undo,
  and an explicitly estimated time-reclaimed formula; the App does not move money or contact banks.
- Local PDF, spreadsheet, and CSV reports; portable encrypted backup and restore; local-data erase.
- Optional app PIN/biometric unlock, lifecycle privacy shields, and non-sensitive local reminders.
- The same capabilities on supported Android phones/tablets, iPhone, iPad, macOS, and Windows,
  with layouts and input behavior adapted to available size and platform conventions.
- Every on-device feature and local record is free and unlimited.
- Optional ExchangeRate-API current indicative conversion using a user-owned replaceable key,
  default-off consent, a shared cache, explicit rate-age disclosure, and manual offline fallback.
  It requires no Kanakkupilla server and never rewrites recorded financial evidence. See
  [ADR 0038](../architecture/decisions/0038-optional-cached-exchange-rates.md); native acceptance
  remains required before claiming release readiness.
- Optional service connection settings and explicit authenticated capability discovery against an
  owner-configured HTTPS gateway. Saving/loading settings and local navigation send no gateway
  request; checking sends no financial records. Disabled/unavailable connections do not block
  local use. This is a connection foundation, not AI, synchronization or an inference feature;
  [ADR 0039](../architecture/decisions/0039-optional-gateway-capability-connections.md) defines its
  independent public contract and pending verification.

## Out Of Scope

- Accounts on a Kanakkupilla server, cloud sync, remote backup, analytics, advertising, telemetry,
  bank scraping, open-banking aggregation, or any required network connection.
- Tax filing/advice, trading recommendations, broad retirement advice, affordability scores,
  Monte Carlo simulation, and the unapproved research-workbook backlog.
- An AI or language-model claim. A deterministic rule-based helper is not marketed as AI.
- Historical trade-price feeds, automatic asset-price downloads, and a redistributed exchange-rate
  API. Signed offline rate packs may be considered later.
- Server-hosted product operations and Website functionality. Those repositories have independent
  private scopes; the optional public connection client has no reference to their projects.

## Product Decisions

- Production v1 preserves independent offline operation. The optional bounded FX adapter may use
  internet permission after explicit consent; the separate gateway client only checks capabilities
  on explicit request. Ordinary local workflows never require either connection, a server account
  or model execution/downloads. Platform-managed model support is currently unavailable.
- Local notifications are allowed and require no server.
- iOS/iPadOS 18 remains the minimum compatibility promise, subject to baseline acceptance evidence.
- User-created recovery passwords protect portable backups; the project cannot recover them.
- The complete 57-workbook research set is a governed backlog, not an implied release commitment.

## Release Rule

Public copy, store metadata, screenshots, and the README may describe only capabilities that have
completed their requirement, automated, human, accessibility, security, and platform evidence.
Known gaps must stay visible in the current release record and must not be converted into promises.

## Product modes and data portability

These boundaries describe the current source contracts; the release evidence rule above still applies.

| Mode | Current boundary |
| --- | --- |
| Local finance | Local records and the deterministic helper need no mandatory service, remote account or network. |
| Optional live FX | Direct ExchangeRate-API access needs separate default-off consent and a replaceable protected key. A dated shared cache and manual fallback support offline use; rates never rewrite recorded financial evidence. |
| Optional gateway | An explicit check requests only capability metadata from the configured HTTPS gateway, using its own token and consent. Saving settings sends no request; discovery does not activate inference. |
| Future shared modes | Team/workspace roles, remote identity, synchronization and federation remain unavailable and unselected. Configuring an endpoint does not supply those contracts or remote recovery. |

Choose a format for its documented purpose:

- [Personal-data JSON](../data/personal-data-export-v1.md) and its [schema](../data/personal-data-export-v1.schema.json)
  describe a one-way plaintext access export that excludes protected credentials; it cannot be imported.
- [Encrypted `.kpbackup`](../data/kpbackup-format-v1.md) is the portable recovery format. Restore needs
  the file, its recovery password and a compatible database schema/app build; the project cannot reset that password.
  Device-bound Keychain, Keystore and DPAPI state is not transferred.
- [CSV statement input](../data/transaction-statement-import-v1.md) and the separate [OFX contracts](../architecture/decisions/0028-preview-first-ofx-interoperability.md)
  require preview and explicit reconciled confirmation; neither connects to a bank.
- [PDF, spreadsheet and CSV reports](../data/report-exports.md) are presentation snapshots, not restore or import inputs.

These formats provide no remote identity or device-key recovery. The JSON schema describes structure,
not financial invariants or encrypted-backup compatibility.

> **Pending `G066.01` planning note:** Future optional self-hosted, private-server, and federated product
> modes are documented in the [self-hosting and open-core planning blueprint](../architecture/self-hosting-and-open-core-plan-v1.md).
> That planning blueprint selects no OSS license, remote protocol, or hosting topology; `G066` and `G066.01` remain Pending.
