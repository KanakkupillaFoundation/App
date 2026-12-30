# Governance

Kanakkupilla is an open-source project maintained in the public `Kanakkupilla/App` repository.
This document defines how project decisions are made and who may approve releases.

## Principles

- Product and technical decisions are made in the open unless they contain a vulnerability,
  credential, signing material, private financial data, or private operational information.
- Contributions are judged on technical merit, user safety, accessibility, maintainability, and
  alignment with the documented offline product scope.
- No contributor receives preferred technical treatment because of employment, sponsorship, or
  commercial interest.
- The Code of Conduct applies to every project space and interaction.

## Roles

### Contributors

Anyone who reports issues, improves documentation, reviews changes, or submits code is a
contributor. Contributors certify commits under the Developer Certificate of Origin 1.1.

### Maintainers

Maintainers have repository triage or write access and are listed in `MAINTAINERS.md`. They:

- review and merge changes;
- maintain architecture, security, privacy, accessibility, and release policy;
- triage issues and private vulnerability reports;
- nominate new maintainers and record role changes; and
- protect private data, credentials, signing material, and coordinated disclosures.

### Release Owner

For each release, a maintainer is named as Release Owner in the release evidence record. The
Release Owner coordinates versioning, quality gates, platform evidence, artifact signing,
publication, and rollback readiness. A maintainer may prepare a release but may not omit a
required sign-off merely because the project currently has a small maintainer group.

## Decision Making

Routine changes use lazy consensus through a pull request. A maintainer may merge after required
checks pass, review concerns are resolved, and the change satisfies `CONTRIBUTING.md`.

The following changes require an Architecture Decision Record (ADR) or an update to an existing
ADR before merge:

- trust boundaries, cryptography, authentication, backup, or privacy behavior;
- project/layer dependencies or platform-host responsibilities;
- network, cloud, analytics, or server integration;
- supported operating-system baselines;
- persisted data or public backup formats; and
- release-signing or distribution policy.

Maintainers seek consensus for significant decisions. If consensus cannot be reached, the
maintainers record the alternatives and objections in the issue or ADR, then decide by simple
majority. With only one active maintainer, that maintainer may decide but must record the decision
and the single-maintainer limitation. Code of Conduct and security matters follow their private
escalation paths and are not decided by public vote.

## Reviews And Conflicts

- Authors do not dismiss unresolved correctness, security, privacy, data-loss, or accessibility
  findings on their own changes.
- A maintainer with a material conflict of interest discloses it and recuses from the final
  decision when another maintainer is available.
- Security-sensitive releases should receive independent review. Until the project has enough
  maintainers, any missing independent review is a documented release blocker, not an implicit
  approval.
- Conduct disputes follow `CODE_OF_CONDUCT.md`. Vulnerabilities follow `SECURITY.md`.

## Becoming A Maintainer

An existing maintainer may nominate a contributor who has demonstrated sustained, constructive
work; sound technical judgment; respectful review; and care for user data. The nomination is
recorded publicly, allows at least seven days for maintainer feedback, and is accepted by
maintainer consensus or majority vote. `MAINTAINERS.md` and repository permissions are updated
together.

## Inactivity And Succession

A maintainer who expects to be unavailable for 90 days should say so and arrange coverage. After
180 days without project activity or response, the other maintainers may move that person to the
emeritus list after attempting private contact. Emeritus maintainers may return through the normal
nomination process.

If no maintainer is reachable, established contributors should use a public issue to coordinate
continuity without exposing private material. Repository ownership, signing credentials, and
security-advisory access must be transferred through verified private channels and recorded in the
maintainer history.

## Changes To Governance

Governance changes use a pull request, at least seven days of public review, and approval from a
majority of active maintainers. Emergency security restrictions may take effect immediately but
must be documented after coordinated disclosure permits it.
