# Encrypted backup format 1

`.kpbackup` is the portable encrypted database format selected by [ADR 0004](../architecture/decisions/0004-portable-encrypted-backup.md). This contract describes the current [BackupService](../../src/Kanakkupilla.Infrastructure/Services/BackupService.cs) writer and reader and the [backup interface](../../src/Kanakkupilla.Application/Interfaces/IBackupService.cs). It documents bytes and current acceptance limits; it does not certify a third-party implementation or a cross-platform recovery run.

The payload is a SQLCipher database snapshot with a fresh database key, encrypted again with a separate payload key. Both keys are wrapped using a key derived from the recovery password. The live platform database key is not exported. This is a private recovery file, distinct from the sanitized, plaintext [personal-data JSON export](personal-data-export-v1.md), [report exports](report-exports.md) and [statement import](transaction-statement-import-v1.md). The database snapshot is not a sanitized field projection. This envelope does not copy device-bound Keychain, Keystore or DPAPI state.

## Encodings and sizes

All sizes below are bytes. `U16LE`, `I32LE` and `I64LE` are the unsigned 16-bit or signed 32/64-bit little-endian integers written by `BinaryWriter`. Byte arrays have exactly the stated length, with no implicit prefix or terminator. Metadata strings use an explicit `U16LE` UTF-8 byte count, followed by those bytes.

The **outer body-length field is different**: the existing writer uses `BitConverter.GetBytes(Int32)` and the reader uses `BitConverter.ToInt32`, both in host byte order. The core and its inner length remain little-endian. The outer field therefore has no source-defined endian marker; interchange between hosts with different byte order is not promised by this implementation. Readers must not reinterpret every integer as having a single universal byte order.

Let:

```text
A = UTF-8 byte length of appVersion
S = UTF-8 byte length of databaseSchemaVersion
D = databaseSize: byte length of the portable SQLCipher database
C = ceil(D / 65536)
```

The fixed core fields occupy 112 bytes, including the two string-length fields. Thus `coreLength = 112 + A + S`, `bodyLength = 84 + coreLength`, and the complete file has `240 + A + S + D + 16*C` bytes. No compression or padding is added by the outer container.

## File layout

Fields appear consecutively in this order:

| Field | Encoding / length | Meaning |
| --- | --- | --- |
| Magic | 8 bytes | UTF-8/ASCII `KNKPBAK1`, with no terminator. |
| Body length | Signed Int32, host byte order | Number of bytes in the header body below. |
| Core length | `I32LE` | Number of following core bytes. This field starts the body. |
| Core | `coreLength` bytes | Metadata and cryptographic parameters, in the next table. |
| Wrapped keys | 64 bytes | AES-GCM ciphertext of the two independent keys. |
| Wrapping tag | 16 bytes | AES-GCM tag for the wrapped keys and core. This ends the body. |
| Header checksum | 32 bytes | SHA-256 of the complete body: inner core-length field, core, wrapped keys and wrapping tag. |
| Payload chunks | `D + 16*C` bytes | Each chunk's ciphertext followed immediately by its 16-byte tag. |

The magic and outer body-length field are outside the public header checksum. The checksum detects structural damage; it is not keyed and does not authenticate a backup or its metadata.

## Core layout

| Field | Encoding / length | Current writer value or meaning |
| --- | --- | --- |
| Format version | `U16LE` | `1`. Other versions are rejected as unsupported. |
| Created at | `I64LE` | UTC Unix seconds; the reader requires a valid `DateTimeOffset` value. |
| App version length | `U16LE` | `A`, at most 128. |
| App version | `A` UTF-8 bytes | App version recorded by the exporting build. |
| Database schema version length | `U16LE` | `S`, at most 256. |
| Database schema version | `S` UTF-8 bytes | Latest applied migration ID in ordinal order, or `unversioned` when none is present. |
| Database size | `I64LE` | `D`, the portable encrypted database length. |
| Chunk size | `I32LE` | `65536`. |
| Chunk count | `I32LE` | `C`. |
| KDF algorithm | 1 byte | `1`, the implementation's Argon2id identifier. |
| KDF version | 1 byte | `19`. |
| KDF memory | `I32LE` | `19456` KiB. |
| KDF iterations | `I32LE` | `2`. |
| KDF parallelism | `I32LE` | `1`. |
| Salt | 16 bytes | Fresh random password-derivation salt. |
| Wrapping nonce | 12 bytes | Fresh random AES-GCM nonce for the key envelope. |
| Payload nonce prefix | 8 bytes | Fresh random prefix shared by this file's payload chunks. |
| Payload checksum | 32 bytes | SHA-256 of the portable SQLCipher database bytes before outer payload encryption. |

The reader requires the core to end exactly after its checksum field. It decodes metadata with strict UTF-8 and rejects incomplete or invalid encodings. The writer enforces only each string's upper byte limit and can encode an empty string; the reader requires lengths `1..128` and `1..256` respectively. An empty metadata string is therefore not accepted for restore or metadata preview.

## Password and key envelope

Export requires a non-whitespace recovery password whose .NET `string.Length` is at least 12. That is a UTF-16 code-unit count, not a UTF-8 byte count. Import requires a nonempty password; it does not impose the new-password length/whitespace rule on an existing backup. The implementation passes the password's UTF-8 bytes to Argon2id without trimming or normalization. The password is not stored in the file.

Argon2id derives a 32-byte key-encryption key from those password bytes, the 16-byte salt and the encoded memory/iteration/parallelism parameters. The current writer values and reader acceptance limits differ:

| Parameter | Writer | Reader accepts |
| --- | --- | --- |
| Algorithm identifier | `1` | Exactly `1`. |
| Version byte | `19` | Exactly `19`. |
| Memory in KiB | `19456` | `7168..65536`. |
| Iterations | `2` | `1..10`. |
| Parallelism | `1` | `1..4`. |

The key material is exactly `databaseKey[32] || payloadKey[32]`. Each export generates these keys independently. AES-GCM encrypts this 64-byte material using the derived key, the wrapping nonce and a 16-byte tag. Its associated authenticated data (AAD) is **the exact core bytes**, excluding the inner core-length field and every outer field.

A successful envelope unwrap authenticates the core metadata and recovers both keys. A wrong password or altered envelope/core fails authentication. This success does not yet authenticate the payload or establish database compatibility.

## Payload chunks

The outer encryption's plaintext is the already encrypted portable SQLCipher database. Chunks have no separate length prefix. For each zero-based chunk index `i` from `0` through `C-1`:

```text
L(i) = min(65536, D - i*65536)
nonce(i) = payloadNoncePrefix[8] || I32BE(i)
AAD(i) = SHA256(core)[32] || I32BE(i) || I32BE(L(i))
onDisk(i) = AES-GCM-ciphertext[L(i)] || authenticationTag[16]
```

Here `I32BE` is a signed 32-bit **big-endian** encoding. AES-GCM uses the independent 32-byte payload key and a 16-byte tag. Every chunk except possibly the last contains 65,536 database bytes; the final length is derived from `D`, not from an untrusted per-chunk field. Reordering or changing a chunk's index/expected length changes its nonce/AAD. After decrypting all expected chunks, the reader rejects any additional trailing byte and compares the restored portable database's SHA-256 with the core's payload checksum.

## Current reader limits and preview

Before password derivation, the header reader checks the magic, body length `128..4096`, body checksum, core length `64..4096`, and exact body equation `bodyLength = 4 + coreLength + 64 + 16`. It then enforces the complete core layout, format version, text and KDF limits above, exact fixed-array lengths, and these payload parameters:

- `512 <= D <= 65536 * Int32.MaxValue`.
- Chunk size is exactly `65536`; chunk count equals `ceil(D / 65536)`.
- The core contains no extra bytes.

The fixed layout and metadata bounds further constrain a valid core/body within those outer allocation limits. Import also checks available local staging space before derivation: `3*D + currentDatabaseAndWalSize + 8 MiB`. Export estimates `currentDatabaseAndWalSize + 8 MiB` for its local temporary snapshot. These checks describe current local storage admission, not a guarantee that a chosen destination/provider has sufficient capacity.

`ReadMetadataAsync` reads the header **at the stream's current position**, returns format/time/app/schema/size metadata and stops before the payload. It neither rewinds nor requires or authenticates the payload. Passing the public header checks is not password authentication, a whole-file integrity result, proof of provenance or permission to replace active data. Treat previewed metadata as untrusted until envelope authentication succeeds; payload and database validation remain separate steps afterward. Callers must position or reopen the stream explicitly before a later import that expects to read its header.

## Restore and compatibility

`ImportAsync` reads and bounds the header, checks local storage, derives the envelope key and authenticates/unwraps the independent keys. It then decrypts all payload chunks into a portable SQLCipher file, rejects trailing data, verifies the portable-file checksum, opens and validates that encrypted database, and checks its actual migration history. The header's schema string alone is not the migration authority.

Only then does restore convert into a separate staged database, check known migrations, migrate, reconcile current representations and validate database invariants and SQLite integrity. The existing replacement/recovery path creates a pre-restore safety copy before replacing active data. It retains the newest three same-device safety copies; these do not replace a user-controlled portable backup. Reading the header or unwrapping keys does not enter this replacement path by itself.

See [schema compatibility](../releases/schema-compatibility.md) for the current pre-1.0 policy. Unknown/newer migration IDs or missing migration history refuse restore; downgrade is unsupported. A matching format version does not guarantee that another app build can migrate the contained database. The file and recovery password are the portable recovery inputs; no account, service or project-held password reset is supplied by this format.

Changes to these byte meanings require a new format version and the compatibility work in ADR 0004. This source-derived contract does not establish cross-platform restore, reinstall recovery, hostile-input coverage or release acceptance; those require their own evidence for the shipped implementation.
