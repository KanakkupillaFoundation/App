# ADR 0038: Optional Cached Exchange Rates

- Status: Accepted design; platform acceptance remains a release gate
- Date: 2026-10-01
- Amends: [ADR 0003](0003-offline-product-boundary.md)

## Context

The product owner requested ExchangeRate-API rates using a replaceable user-owned account key.
The app must still start and operate independently with no Kanakkupilla server, required sign-in,
or required network. Repeated requests for unchanged provider data waste quota without improving
accuracy. The reviewed free plan updates daily; other accounts may have different update schedules.

## Decision

- Provider access is optional and disabled by default. Saving a key does not make a request.
  The user separately enables updates. Foreground refresh uses the same shared coordinator as
  explicit Refresh; backgrounding or locking cancels pending work.
- One fixed HTTPS Standard `latest/INR` request supplies the complete supported currency table.
  `ExchangeRateApiClient` is the sole exchange-rate network adapter. The separate optional gateway
  capability adapter is governed by [ADR 0039](0039-optional-gateway-capability-connections.md);
  it does not share keys, consent, timers or refresh traffic with exchange rates. This adapter sends the provider key and
  base currency, with no profile, account, transaction, balance, or other financial record.
  Redirects and cookies are disabled; normal platform TLS validation remains enabled.
- The provider's next-update timestamp controls cache reuse, rather than an assumed daily timer.
  Concurrent callers share one request. Bounded error backoff prevents automatic retry storms.
  A replacement key requires its own validation; an earlier cache cannot validate that key.
  Persisted transient retries start at five minutes and double to a six-hour cap. Quota,
  rejected-key, inactive-account, malformed-request, and unsupported-currency failures wait
  24 hours. Repeating the same key or consent state does not reset that waiting period.
- The protected, versioned device configuration contains the key, consent, last complete quote
  snapshot, and safe retry/validation state. It is outside the financial database and is excluded
  from backups, personal-data exports, logs, source, and distributable artifacts. There is no
  bundled shared key, key getter, key reveal, or key copy action.
- Provider INR-base quotes are inverted into decimal INR per currency unit for USD, EUR, GBP,
  AED, and SGD. INR is exactly one. Bounded parsing rejects an incomplete, invalid, or nonpositive
  table as a whole; it never substitutes zero or one for a missing foreign rate.
  A shared quote policy accepts 0.000001 through 1,000,000 INR per foreign unit and keeps decimal
  reciprocal precision. The client, protected cache, and valuation resolver use these same bounds.
- Current converted reports, budget comparisons, dashboard/planning figures, account workspace,
  and net worth use a complete enabled cache. Each local operation captures one immutable rate
  set. Display/export provenance identifies the provider, its as-of time, fetch time, next update,
  and stale status. An older last-good snapshot remains an explicitly dated indicative estimate
  during an outage; it is never described as newly live or used as proof of key validation.
- Disabling updates or having no complete cache restores the original manual-rate calculation.
  Missing manual rates preserve the existing incomplete-result behavior. The manual editor can
  preview a cached quote and stage it with provenance for the user's ordinary Save action.
- Refresh never changes native transaction amounts, append-only ledger evidence, asset valuation
  rows, liability principal, or saved recurring-contribution FX/goal snapshots. Actual contribution
  posting retains its existing reviewed manual-rate policy. Historical reports use current-rate
  conversion of native recorded facts; these are indicative valuations, not historical deal rates.
- HTTP runs outside the local-data gate. Configuration/key changes cancel old work before waiting;
  response persistence rechecks cancellation, configuration epoch, and local-data generation.
  Departed/backgrounded views clear key drafts and cannot publish late completions.
- Remove key disables updates and retains only the public cached quote table. Local erase removes
  the provider configuration and cache before the financial-data erase. Restore and preference
  reset disable updates while retaining device-local key/cache; consent is never restored from a
  backup. Secure-storage failure prevents the following database mutation. These cross-store steps
  are not one transaction: a failed database step can leave provider settings cleared or disabled.
  Provider cleanup failure before erase retains the financial profile and its UI state; it must
  be distinguished from recovery-copy cleanup failure after the active database was erased.

## Privacy, Security, and Provider Terms

The provider receives the key, base currency, and normal connection metadata such as the device's
public IP. Rates are informational/indicative, not an executable transaction price. Private end-use
caching is allowed; this app does not redistribute a programmatic rate service. Accounts, quota,
terms, and update cadence belong to the user's provider account. Changing an account requires only
replacing the key; the app does not create accounts, change plans, or issue provider credentials.

Responses are size/time bounded and parsed using AOT-compatible source-generated JSON metadata.
Only typed safe errors reach presentation. Raw response bodies, HTTP exception text, and credential
URIs never enter logs or exports. Native secure storage and device security remain the credential
boundary. No analytics, telemetry, cloud synchronization, or remote notification service is added.

## Verification

After implementation and complete source review, meaningful fake-provider tests cover conversion,
complete-batch rejection, cache reuse, concurrent refresh, cancellation/key replacement, quota and
transport errors, protected storage failures, immutable financial facts, and consistent provenance.
Architecture checks allow only this adapter and ADR 0039's separately bounded gateway adapter,
with Android's required `INTERNET` permission; notification
code stays local and cleartext/TLS bypass remains prohibited. Native desktop/iOS/Android acceptance
checks default-off operation, key replacement, lifecycle cancellation, cached offline behavior, and
a bounded authorized provider request. Source implementation does not establish these runtime passes.

Primary references: [Standard requests](https://www.exchangerate-api.com/docs/standard-requests),
[API overview](https://www.exchangerate-api.com/docs/overview), and
[provider terms](https://www.exchangerate-api.com/terms).
