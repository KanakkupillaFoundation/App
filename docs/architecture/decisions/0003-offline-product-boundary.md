# ADR 0003: Offline Product Boundary

- Status: Accepted
- Date: 2026-07-19
- Owners: App maintainers

This dated decision's blanket network prohibition is amended by
[ADR 0038](0038-optional-cached-exchange-rates.md) on 1 October 2026 for a disabled-by-default,
user-configured ExchangeRate-API adapter, and by
[ADR 0039](0039-optional-gateway-capability-connections.md) on 3 October 2026 for explicitly
requested, authenticated HTTPS capability discovery against an optional owner-configured gateway.
Its independent local operation, financial-data authority,
no telemetry, and no required Server/Website boundaries remain in force. The original text below
records the earlier decision; ADRs 0038 and 0039 govern the two bounded network exceptions and
their verification. Neither connection is required for local use; no private Server project or
model weights/downloads enter the public App dependency graph.

## Context

The public App, private Server, and private Website have separate ownership and release lifecycles.
The first App release must remain useful when the device has no network and must not quietly turn
private household data into a remote-service dependency.

## Decision

- Offline v1 is a strict no-network product. Its production packages do not request or require
  internet access, and setup, daily use, reports, reminders, backup, restore, and erase must work
  without a server account.
- Server and Website code are not dependencies of the App build or runtime.
- All current product data is authoritative in the local encrypted database. No analytics,
  advertising, remote crash reporting, telemetry, cloud sync, or remote content is included.
- Every on-device feature and local record is free and unlimited. Future paid offerings may cover
  only opt-in services with a continuing remote cost.
- The first-release helper is deterministic, local, and truthfully described. It is not called AI
  unless a reviewed on-device model is actually shipped.
- Local notifications are permitted because they require no server. They need explicit platform
  permission, non-sensitive default previews, local scheduling, and deep-link authorization tests.
- Manual FX rates with source and as-of provenance satisfy offline v1. A signed rate-pack import is
  optional future work, never a launch dependency.
- Future networking must live behind a separate application interface and disabled feature flag,
  obtain explicit user consent, document data flows and deletion, update privacy/store disclosures,
  and receive a new threat model and ADR before any permission is added.

## Consequences

- Network clients and internet permissions are prohibited in the offline release dependency graph.
- Fonts, icons, education content, calculation rules, and help required for supported workflows are
  bundled with the App.
- Errors cannot depend on remote support content.
- Opt-in remote services may be designed later without changing the authority of existing local
  data by default.

## Verification

- Package inspection proves the Android manifest has no `INTERNET` permission.
- Architecture and dependency checks must reject accidental network clients.
- Release acceptance denies networking at the OS level while exercising every primary workflow
  and watches for DNS, HTTP, and socket activity.
