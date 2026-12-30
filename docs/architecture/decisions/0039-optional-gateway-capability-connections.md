# ADR 0039: Optional gateway capability connections

- Status: Accepted architecture; implementation and verification pending
- Date: 2026-10-03
- Owners: App maintainers

## Context

The App remains an independent household accountant. The separately owned private .NET API is
being developed as a gateway for optional services. Future inference may use a server provider or
a supported platform-managed local model; the App does not package or download model weights.
The existing Local Command Helper remains deterministic. This decision selects capability
discovery as the first connected operation, without selecting an inference or financial-write
feature.

## Decision

The public App owns its interfaces, wire DTOs and HTTPS adapter. It has no reference to private
Server projects. The gateway uses its existing ASP.NET Core composition root and inward project
dependencies, with explicit capability-provider ports. Existing health and version endpoints
remain. The archived distributed architecture stays historical.

An explicit user action may make one `GET api/v1/capabilities` request to a configured HTTPS base
address. [The v1 contract](../../contracts/gateway-capabilities-v1.md) defines the exact route,
authentication, response and limits. The request has no body, profile/device identifier, prompt,
ledger, account, transaction or balance. It sends only an owner-configured bearer access token and
ordinary HTTP connection metadata. This consent permits discovery only. Saving configuration
starts no request. Startup, foreground, unlock, local navigation and construction start no request
or native secure-storage access. There is no automatic retry, discovery scan or provider probe.

The UI provides a separate optional-connection section with explicit load, save, check, disable
and forget actions. Configured consent does not schedule future traffic. Disabled, absent,
unreachable or incompatible gateways leave all local finance workflows and the helper available.
Memory-only status distinguishes unknown configuration, disabled consent, missing configuration,
an active check, a dated successful connection and fixed typed failures. A successful discovery
does not prove an inference capability works. Unknown capability IDs cannot activate an operation.

Capabilities have stable IDs, honest states and execution locations. Server-local execution is
distinct from device-local execution. The current platform-managed local-model port reports
unsupported; no model SDK, download or inference is introduced. Configuration alone cannot mark
an unimplemented provider available. Later AI and non-AI services require named contracts and
their own consent/data-flow review. Remote results never directly mutate financial records.

## Ownership and protection

Endpoint, consent and an optional access token live together in a small versioned native
secure-storage entry. They are outside the financial database, backups and exports. Saved tokens
never return to presentation; status and string representations redact secrets and raw addresses.
Each platform's existing account prefix remains authoritative. Access is lazy and explicitly
requested, off the UI thread. Native calls have no cancellation contract: a caller deadline does
not release the entered operation's real serialization gate or invent a completed write.
Unknown protected state cannot silently overwrite existing configuration.

Concurrent checks for one configuration share a worker. Caller cancellation does not cancel
another caller's request. Configuration replacement/disable, lock/background, visit departure and
data-generation invalidation cancel or invalidate owned work. A late result cannot replace a newer
configuration or fill an invalid visit. An invalidated HTTP worker retains its admission until
its actual task settles; a replacement check is unavailable during that settlement. No HTTP or
native prompt holds the local-data gate or a financial persistence scope; the service only observes
the coordinator's generation.

Restore and preference reset disable device-owned gateway consent before the local operation;
erase removes the protected entry before erasing financial data. Those protected operations run
outside the finance gate and must establish their postcondition before database mutation. Unknown
state, failed cleanup or timeout stops the following mutation. A subsequent database failure does
not undo already completed protected cleanup. Ordinary local reads/writes remain independent of
optional protected configuration.

The dedicated client preserves normal OS certificate validation, disables redirects and cookies,
streams a bounded response and uses AOT-safe JSON metadata. It accepts HTTPS only, with no
user-info, query or fragment. No cleartext/ATS exception, certificate bypass, arbitrary proxy,
response-provided action URL, cloud/model SDK or private project dependency is added. Mobile
loopback denotes that device, not the developer's computer. HTTP/native exceptions map to fixed
errors; tokens, raw URIs, bodies and exception messages are not logged.

## Consequences and verification

ADR 0003's blanket network prohibition is narrowly amended for this adapter, alongside ADR 0038's
optional direct exchange rates. Local data authority, unlimited free on-device functionality and
the absence of telemetry or a required server account remain. Public privacy text describes the
capability-only request; private deployment and configuration details stay outside App.

Author regressions for disabled zero-network/zero-native access, secret redaction, malformed and
oversized responses, authenticated requests, full-operation deadlines, shared ownership, native
late settlement, lifecycle invalidation, reset/erase cleanup and unchanged offline workflows.
Execute them and affected platform checks only after all coding and source review closes.
Capability discovery acceptance is separate from future inference and native-model acceptance.
