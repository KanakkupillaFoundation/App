# Public corresponding source

Kanakkupilla owns its public-source policy and thin command adapters. Innvt Framework
owns the single materializer, inspector, retained process handling and publication
mechanism. These development tools do not change application features, themes,
financial records or the standalone offline runtime.

## Current boundary

`scripts/public-source.json` selects shared protocol 2: genuine committed App Git
blobs plus an independently approved Framework file inventory. The bundle mounts
them at `App/` and `Dependencies/InnvtFramework/`. The Framework inventory currently
declares `repository: null`; neither a hosted repository nor a Framework Git commit
is invented. Aquavelle's approved-workspace protocol 3 has different control paths
and licensing and is not Kanakkupilla's source authority.

`eng/PublicSourceReadiness.json` currently holds `codingComplete: false` and
`publicationApproved: false`. Source integration alone does not establish accepted
coding readiness, a clean committed App tree, an executable carrier or a release.
After the relevant coding work and independent source acceptance, the source owner
records the genuine accepted readiness document and its prior SHA-256. The exporter
requires that exact digest, coding readiness and the matching App consumer control
before it imports shared bootstrap code. It does not set readiness itself.

The initial reviewed selector/launcher pair uses either the portable sibling
`Dependencies/InnvtFramework/` or the developer organization sibling
`Framework/`. `INNVT_FRAMEWORK_ROOT` selects source data through
that already reviewed selector; it does not choose executable bootstrap code.
An existing portable pair or explicitly owner-provisioned developer pair is required.
No tool downloads a Framework carrier, updates a Git checkout, or activates an
unreviewed source root. Hosted acquisition remains a separate pending boundary.

## Commands after acceptance

Use the approved Python interpreter on an admitted 64-bit Linux or macOS host:

```text
python3 -B scripts/export_public_tree.py --approved-readiness-sha256 <prior-accepted-digest> /absolute/new-private-parent/source
python3 -B scripts/inspect_public_export.py /absolute/new-private-parent/source
```

The exporter consumes one shared captured token. Its destination must be outside
both source roots, within an existing empty user-owned private parent. The shared
owner verifies actual clean App HEAD and blob identities, the current Framework
inventory/tool pins, required licences/provenance, both source checkers and complete
materialized readback. Exporting produces a candidate, never release approval.

Inspection intentionally remains available while coding readiness is held. Its
shared Git bootstrap captures controls and authenticated helpers; the read-only
inspection path creates no Git command owner or child process. It reports retained
declarations conservatively and never deletes, overwrites, retries, repairs or
publishes artifacts. A coherent result still has `releaseApproved: false`.
If an operation stops, preserve its retained artifacts and process/descriptor
custody for explicit diagnosis; a filename or declaration grants no cleanup replay.

## App policy and existing CI

The first checker enforces Kanakkupilla governance files and private repository,
configuration, signing, database, backup and generated-output boundaries. The
second scans supported current-tree text formats for credential signals, printing
only locations/categories. Both reject scan errors and cap reported findings;
they are bounded policy checks on the shared owner's finite source tree, not a
general privacy review of images, fixtures or financial content.

The existing `security.yml` full-history TruffleHog scan remains a separate gate.
Its `git archive HEAD` artifact and source SBOM describe the App commit only. They
do not acquire or deliver the separate Framework corresponding-source component,
prove this mixed-origin bundle, or satisfy native release/distribution acceptance.
That workflow retains its current behavior and permissions until an authentic
hosted Framework carrier and full source-distribution path are approved.

The App-owned adapters, checkers and policy documents are MIT, following the App
licence. Shared code retains its separate Apache-2.0/MPL-2.0 notices and legal
inventory; Kanakkupilla's licence does not replace component licences.
