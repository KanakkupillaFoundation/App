# Kanakkupilla Open-Core Self-Hosting Reference Bundle (`G066.01`)

> [!IMPORTANT]
> Local household finance in Kanakkupilla **always runs offline with zero mandatory server** (`SovereignHostingMode.LocalOnly`).
> Under Coordinator **Decision D5** (`2026-12-28`), **Apache-2.0** governs the public sovereign self-hosting open-core boundary (`G066`), while the private server and website repositories remain strictly separate and private.
> These MIT-licensed reference templates demonstrate how an operator can terminate HTTPS and expose the public `GET /api/v1/capabilities` discovery contract without depending on any private server source or binary.

## Single-Node Operator Baseline (`PersonalSingleNode`)

| Dimension | Baseline Target | Verification Reference |
| --- | --- | --- |
| Compute / Storage | >= 2 CPU cores, >= 2048 MiB RAM, >= 20 GiB free persistent disk | `SelfHostDeploymentPreflightEvaluator` (`PersonalSingleNode`) |
| TLS Termination | HTTPS only (`TLSv1.2`/`TLSv1.3`); HTTP requests rejected with `426 httpsRequired`; zero inline private keys | [Caddyfile.example](Caddyfile.example), [nginx.conf.example](nginx.conf.example) |
| Public Wire Contract | Static / fail-closed `GET /api/v1/capabilities` returning `protocolVersion: 1`, `gatewayStatus: "ready"`, `capabilities: []` | [capabilities.sample.json](capabilities.sample.json), [Gateway Capabilities v1](../../docs/contracts/gateway-capabilities-v1.md) |
| Admission & Limits | Empty-body `GET` enforced (`400 invalidRequest`), rate-limited (`429`), no cookies or redirects | [Caddyfile.example](Caddyfile.example), [nginx.conf.example](nginx.conf.example) |
| Redacted Logs & Health | `/health` and `/ready` return status only; access logs omit query strings, headers, Bearer tokens, and amounts | [nginx.conf.example](nginx.conf.example), [docker-compose.selfhost.yml](docker-compose.selfhost.yml) |
| Backup & Data Exit | Full portability preserved via `.kpbackup` (`KNKPBAK1`), `personal-data-export-v1`, CSV/OFX statements, and PDF/XLSX/CSV reports | `KanakkupillaSovereignBaselineService.BuildDefaultDataExitPlans()` |

## Files Included

- [`capabilities.sample.json`](capabilities.sample.json): valid v1 empty capability discovery response.
- [`Caddyfile.example`](Caddyfile.example): reference Caddy TLS reverse-proxy and discovery configuration.
- [`nginx.conf.example`](nginx.conf.example): reference Nginx TLS reverse-proxy with strict redacted logging (`$request_method $uri $status`).
- [`docker-compose.selfhost.yml`](docker-compose.selfhost.yml): read-only root container example isolating TLS volumes from application assets.

## Upgrade, Drain & Rollback Boundaries

1. Before upgrading any operator node or host binary, capture and verify an encrypted `.kpbackup` archive (`SafetyBackups/` / user-chosen destination).
2. Stop incoming requests cleanly before container/proxy restart; verify `/health` and `/ready` return minimal JSON status with zero credential exposure.
3. Preserve all client-side device keys, PIN verifiers, FX keys, and gateway tokens outside server backups — server disconnection never impairs local-only finance.
