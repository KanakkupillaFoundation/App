# ADR 0004: Portable Encrypted Backup

- Status: Accepted
- Date: 2026-07-19
- Owners: App maintainers

## Context

Platform Keychain, Keystore, and DPAPI state is deliberately device-bound. Users still need a
portable, serverless recovery path across supported platforms without exporting the live SQLCipher
key or leaving an app-private plaintext database.

## Decision

- `.kpbackup` format 1 is the public portable-backup boundary.
- The [format-1 byte contract](../../data/kpbackup-format-v1.md) describes the current
  writer/reader and distinguishes header preview from authenticated restore; the contract
  does not replace cross-platform recovery verification.
- Each backup has independent random database and payload keys. A user-created recovery password
  of at least 12 characters derives only an Argon2id envelope key; the password is never stored.
- The bounded header records format/app/schema versions, creation time, cryptographic parameters,
  sizes, nonces, hashes, per-chunk authentication data, and a header checksum.
- Payload encryption uses chunked AES-GCM. Restore authenticates and bounds all input before
  replacing active data.
- Export and import use a native user-selected destination/source. Cancellation and write failure
  remove partial output where the provider permits it.
- Restore decrypts into a SQLCipher-encrypted staging database, migrates and validates it, creates
  an encrypted safety backup, and atomically replaces active data with rollback on failure.
- The newest three same-device safety backups are retained. They are not a substitute for a
  user-controlled portable backup.
- Share actions may share the encrypted backup directly. Readable reports must not be staged as
  plaintext in app-private files; a future share adapter must stream in memory or share a file the
  user already selected.

## Consequences

- Losing both platform secure-storage state and the recovery backup/password is unrecoverable by
  design.
- The project cannot reset or recover a user's backup password.
- Every public schema needs restore/migration compatibility evidence before release.
- Changes to the binary format require a new version, compatibility policy, hostile-input tests,
  and this ADR to be superseded.

## Verification

- Integration tests cover authenticated round trips, wrong passwords, corruption, truncation,
  oversized input, schema upgrades, rollback, and invariant failures using real SQLCipher.
- Release acceptance must include cross-platform restore and uninstall/reinstall recovery without
  a server.
