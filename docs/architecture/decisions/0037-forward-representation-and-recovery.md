# ADR 0037: Forward Representation and Recovery

- Status: Accepted
- Date: 2026-09-30
- Extends: [ADR 0004](0004-portable-encrypted-backup.md) and [ADR 0029](0029-deterministic-local-statement-review.md)

## Context

Historical SQLite-created identifiers can use a different text representation from parameterized
EF lookups. Corrected Unicode alias normalization also requires recomputing derived keys without
changing source text. These repairs must not rewrite an applied migration or discard a collision.

## Decision

- After known migrations, live initialization and staged restore apply the same current
  representation repair before invariant validation. A static reviewed column inventory and
  typed connection-local functions canonicalize parseable identifiers to upper-case D form.
  NULL stays NULL; logical identity, references and financial evidence stay unchanged.
- One owned serializable transaction preflights canonical primary/unique keys, references and
  owner/type/normalized-alias uniqueness. Malformed values, genuine collisions, unsupported
  schema/index shapes and dangling references stop with recovery details and no partial repair.
  The repair never chooses or deletes an owner's conflicting row.
- Exact existing trigger DDL is retained, temporarily removed and restored inside that same
  transaction. Deferred foreign keys are checked before commit. Derived alias-key swaps use a
  preflighted temporary namespace; rollback restores data and guards together on any failure.
- Unicode combining marks remain meaningful. Bounded normalization preserves phrase boundaries
  and does not merge distinct Indic text by stripping its marks.
- Safety copies require a complete successful WAL checkpoint. Migration and restore validate
  staged data before accepting or replacing active data; external user-selected backups remain
  separate from app-managed recovery storage.
- Confirmed erasure removes active owned data and app-managed safety/migration recovery files.
  If the database commit succeeds but recovery-file cleanup fails, the result explicitly reports
  partial completion and offers cleanup retry. It never claims the active data remains intact or
  silently deletes external exports.

## Consequences

Compatible historical data becomes queryable without altering migration history. Unsupported or
ambiguous data requires explicit recovery instead of automatic loss. Representation, trigger,
collision, restore, checkpoint and cleanup regressions remain part of final acceptance.
