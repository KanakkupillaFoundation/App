# Gateway capabilities protocol v1

This public wire contract is implemented independently by the App and the separately owned
gateway. It has no dependency on the gateway's private source or packages. This document specifies
the first connection milestone; implementation and runtime acceptance are pending.

## Request

Send exactly one authenticated `GET` to `api/v1/capabilities`, relative to the configured base
address. A base address must be an absolute HTTPS URI, at most 2,048 characters, without user-info,
query or fragment. Preserve a configured path prefix and append a trailing slash before the fixed
relative route: `https://example.org/kanakkupilla` becomes
`https://example.org/kanakkupilla/api/v1/capabilities`. Do not follow redirects or action URLs.

Headers are `Accept: application/json` and `Authorization: Bearer <access token>`. Tokens contain
32–256 printable ASCII characters without whitespace. They are supplied by the gateway owner;
the App does not generate them or reuse exchange-rate keys. No request body or financial/device
identifier is sent. Cookie storage is disabled and normal TLS validation remains enabled.

Discovery is disabled until explicitly configured on the gateway and requires authentication
when enabled. Gateway owners may configure up to eight access tokens for rotation. A disabled
gateway returns HTTP 503. Missing or invalid credentials return HTTP 401; authentication never
returns a supplied token, key identity or internal configuration. Non-HTTPS requests to the
discovery endpoint receive HTTP 426. Health/version routes retain their existing behavior.

## Successful response

HTTP 200 with `Content-Type: application/json` and this camel-case shape:

```json
{
  "protocolVersion": 1,
  "gatewayStatus": "ready",
  "capabilities": []
}
```

Each optional capability has exactly these semantic fields:

```json
{
  "id": "example.capability",
  "state": "notConfigured",
  "executionLocation": "serverLocal"
}
```

An ID has 1–64 ASCII characters from `a-z`, `0-9`, `.`, `_` and `-`; IDs are unique. States are
`disabled`, `notConfigured`, `notVerified`, `available`, `unavailable` or `unsupported`.
Locations are `serverLocal`, `remoteProvider` or `notApplicable`. A gateway cannot assert that a
model exists on the connecting device. Device-local capability detection uses a separate App
platform port. Configuration without implemented/qualified capability is at most `notVerified`.
The foundation advertises an empty list because no inference/product provider is installed.

The client rejects missing/malformed required fields, duplicate or invalid IDs, unknown state or
location values, unsupported protocol versions and a gateway status other than `ready`. Unknown
valid IDs are metadata only; they never enable code, an extra request or financial mutation.
Successful discovery is a dated observation from the client clock, not an inference guarantee.

## Limits and errors

| Boundary | Limit |
| --- | --- |
| Capability rows | 32 |
| Successful response body | 32 KiB, enforced while streaming even without truthful Content-Length |
| Protected App configuration | 16 KiB |
| Full client HTTP operation | 15 seconds including response reads |
| Native-storage caller wait | 2 seconds; an entered native operation retains real ownership |
| Gateway discovery processing | 5 seconds |
| Gateway discovery admission | 30 requests/minute globally, no queue; at most 8 owned discovery operations |
| Authorization header | 512 bytes |

The gateway applies these limits to discovery only. A timed-out provider retains its owned
concurrency permit until the actual worker settles; a deadline cannot admit unlimited abandoned
provider work. Its error body is a small JSON object with a
fixed `code` value, never an exception message, address or credential. Codes are
`gatewayDisabled`, `unauthorized`, `httpsRequired`, `rateLimited`, `unavailable`,
`invalidRequest` and `invalidCapabilities`. A body-bearing discovery GET is rejected without
reading or logging its body, using HTTP 400 and `invalidRequest`. HTTP 429 means admission was
rejected; HTTP 503 means disabled/unavailable
or a failed capability provider. The App maps non-success, timeout, cancellation, TLS/network
failure and invalid responses to bounded typed status. It does not display raw error bodies or
automatically retry. A malformed success cannot establish connection acceptance.

There is no inference, model enumeration/download, ledger upload or generic forwarding operation
in v1. A later named operation requires its own request contract, access control, data consent,
cost policy and actual capability acceptance.
