# Release Process

Kanakkupilla is pre-1.0. Release automation should stay conservative until the public support matrix is fully validated.

Current personal-preview status (13 October 2026): **NOT READY**. Source work remains open;
tests and end verification are deferred.

## Release Rules

- Keep user-facing changes in `CHANGELOG.md`.
- Never commit signing keys or provisioning profiles.
- Build and test before tagging.
- Validate Android AAB artifacts directly before Play Store upload.
- Validate iOS/iPadOS builds on supported simulator or device targets before TestFlight/App Store work.
- Validate desktop builds on supported Windows and macOS baselines before publishing desktop packages.
- The external/manual update owner must resolve unfinished PIN setup/change, ExchangeRate-API key,
  and Gateway address/token input, or obtain an acknowledged protected Save/handoff, before
  requesting update-driven close or replacing the app. Wait for the original save operation,
  including entered protected-storage work, to settle; otherwise postpone the update.
- Empty drafts, `IsBusy=false`, a timeout, process exit, or a portable database backup do not
  establish safe handoff. Preserve ordinary lock/background draft clearing and transient unlock
  PIN behavior; do not auto-submit credentials or restore plaintext after close.
- Update and verify the [schema compatibility table](schema-compatibility.md) whenever a migration is added.
- Run the full-history secret scan, restored NuGet vulnerability audits, dependency license review,
  SPDX validation, and final artifact checksum/provenance jobs.
- Follow the public [release verification guide](verify-release.md) and attach a completed
  [release evidence record](evidence-template.md).
- Run `scripts/release/validate-release-metadata.py --release`. The committed shared display/build
  version must match every host/template and a dated changelog section; store workflows may not
  invent or override a version after checkout.

## Android Signing

Signing credentials must be provided through CI secrets or a private local signing configuration. They must not be committed.

## Supply-Chain Evidence

`.github/workflows/security.yml` uses immutable action revisions for a no-verification full-history
secret scan, pull-request vulnerability/license review, restored NuGet audits, a clean commit
archive, SPDX 2.3 SBOM, and deterministic SHA-256 manifest. GitHub Sigstore-backed provenance and
SBOM attestations run only when the repository is public, because private-repository availability
depends on the GitHub plan.

Each platform distribution workflow must additionally generate checksums, a binary/package SBOM,
and provenance for its final signed artifact. Source-archive evidence does not substitute for an
APK/AAB, Apple archive/package, or MSIX attestation.
