# Release Evidence Record — Kanakkupilla Wave 42 macOS Preview Candidate (`0.2.2` / `100202000`)

Appended companion release evidence record following `docs/releases/evidence-template.md`. Non-macOS targets (Windows, iOS, Android, Website) remain on Mac-First hold under standing human direction pending macOS sign-off (`G064.04`).

## Identity

| Field | Value |
| --- | --- |
| Version/build | `0.2.2` (`100202000`) |
| Framework baseline | Wave 31 (`eng/PublicSource.json` SHA-256 `2e8cfc0f7daa09bbd29e153a3d78f716d2d9b7185e7a8573016918f6e2037c03`, `866` files; `design/tokens.json` SHA-256 `75f6e6a4ae973c4622d500d299fe78c7809448becfc717072b198aa8029176dd`) |
| Clean checkout / workspace | Isolated Build Slot `SLOT-1` (`InnvtBuildArtifactsBase=Repositories/App/artifacts/framework-build`; `0` writes to `Framework/.artifacts/framework`) |
| Evidence date (UTC) | `2026-12-29` |
| Release Owner | Kanakkupilla Engineer (staged for Human `G064.04` macOS sign-off) |
| Changelog/schema compatibility reviewed | Reviewed (`CHANGELOG.md`, `Directory.Build.props`, `validate-release-metadata.py --root .`) |

## Toolchains

- **macOS Host:** Darwin (`osx-arm64`), OS `27.3`, Xcode `27.2` (`27B52`)
- **.NET SDK / Workload Set:** `10.0.401` (`<InnvtToolchains>/dotnet`), workload set `10.0.405.1`
- **SQLCipher Native Root:** `<Framework>/artifacts/native/sqlcipher/macos-default-commoncrypto-4.19.0-wave10-20261216-r1` (`libe_sqlcipher.dylib`)
- **Corresponding Source:** `packaging/licenses/corresponding-source/snapshot-wave42-20261229` (`873` files) & `packaging/licenses/corresponding-source/kanakkupilla-wave42-20261229-corresponding-source.zip` (`873` members, `3,085,524` B, SHA-256 `e7251512ef37128b43a022b98afb31588b753e5b4be1318f09d448735b24bab8`)

## Artifacts

| Platform/artifact | Architecture | Size | SHA-256 | Signature/provenance | Validator result |
| --- | --- | --- | --- | --- | --- |
| macOS package (`artifacts/release-wave42/Kanakkupilla.app`) | `arm64` (`osx-arm64`, `net10.0-macos`) | `196M` | Executable (`Contents/MacOS/Kanakkupilla`): `3120355e669f6770741464b7e6d1a73319bc59bc8e0337ce5edf8eab46ff8bd1` | Local ad-hoc (`codesign --verify --deep --strict --verbose=2`, `allow-jit`, `PDB_COUNT=0`, notices `872,703` B SHA-256 `ecb0aeb8fe0add6c481f106c73493e216a2eb3a75123c7d0bf96796a19d8cc96`, `SHA256SUMS.txt` `8` members) | `validate-macos-app.sh osx-arm64` PASS |
| Android APK/AAB | `android-arm64`, `android-x64` | Held (`Mac-First`) | — | Held pending Human Mac sign-off | Held |
| iOS/iPadOS archive | `ios-arm64`, `iossimulator-arm64` | Held (`Mac-First`) | — | Held pending Human Mac sign-off | Held |
| Windows package | `win-arm64`, `win-x64` | Held (`Mac-First`) | — | Held pending Human Mac sign-off | Held |

Component checksums in `artifacts/release-wave42/SHA256SUMS.txt`:

- `Kanakkupilla.app/Contents/Info.plist`: `873f2788c86049e2bce47b45c699fd7284659105a01250ffe5538b2ca0e342e3`
- `Kanakkupilla.app/Contents/MacOS/Kanakkupilla`: `3120355e669f6770741464b7e6d1a73319bc59bc8e0337ce5edf8eab46ff8bd1`
- `Kanakkupilla.app/Contents/MonoBundle/Kanakkupilla.dll`: `42755ed6034542c67137a881166ba180278f305fefb068dc554afd91886e72c5`
- `Kanakkupilla.app/Contents/MonoBundle/Kanakkupilla.UI.dll`: `c7cdc27ff03fae29e265f64a5cf581bc31b77507fa1e158613e347865e2f91af`
- `Kanakkupilla.app/Contents/MonoBundle/Innvt.Framework.Avalonia.Desktop.dll`: `b254e25badbd5056fac8bdb0bd1056984df7bee7b4f60db5be3b0483832c0582`
- `Kanakkupilla.app/Contents/MonoBundle/libe_sqlcipher.dylib`: `a9f0a87837b1af66edeb43fb213f9e45e6214adc23b2c5c103ba399b3b4a5ac3`
- `Kanakkupilla.app/Contents/MonoBundle/runtimes/osx-arm64/native/libava_mobile_ffi.dylib`: `c809f683dab94df4f96a00dadf9bf78519df4d8c1615b0123e796d9a4806d085`
- `Kanakkupilla.app/Contents/MonoBundle/runtimes/osx-arm64/native/libinnvt_profile_darwin.dylib`: `8ad177d77bcb1423b12a2b9af5d5dfd16919e918f0fc7d110b77188001f6bec1`

## Automated Gates

- [x] Restore uses locked/controlled dependency sources (`NuGet.Config` owned `SQLitePCLRaw.core` `3.0.6-innvt.owned2` via `framework-sdk-phase.py`).
- [x] Release compilation (`0w/0e` on `Kanakkupilla.Platform.Desktop`, `Kanakkupilla.UI`, `Kanakkupilla.Infrastructure`, `Kanakkupilla.Application`, `Kanakkupilla.Domain`, `Kanakkupilla.Architecture.Tests`, `Kanakkupilla.Application.Tests`, `Kanakkupilla.Infrastructure.Tests`), targeted Wave 42 `.NET` suites (**`170/170` PASS**: `Architecture` `32/32`, `Application` `10/10`, `Infrastructure` `6/6`, `UI` `122/122`), and Python suites + notice/metadata checks PASS.
- [x] Dependency license notices (`generate-dependency-notices.py --check --assets macos=...` & `verify-distribution-notices.py --layout macos`) and SPDX/provenance (`provenance.json`, `THIRD-PARTY-NOTICES.txt`) verified (`872,703` B, `ecb0aeb8...`).
- [ ] Full unfiltered pre-release `.NET` regression sweep across all platforms/projects (reserved strictly for pre-release gate per Standing Targeted Testing Policy).
- [ ] Apple Developer ID signing, Apple notarization, and App Store Connect submission (`MACOS_SIGNING_IDENTITY` production cert held pending distribution gate).

## Platform Matrix (Isolated macOS Verification)

| Platform/device | OS/build | Artifact hash | Result | Evidence |
| --- | --- | --- | --- | --- |
| macOS (`osx-arm64` clean cold profile) | macOS `27.3` | `3120355e...` | PASS | `alive_at_4s=True`, `exit_ms=25.1`, `SECURITY_AGENT_DELTA=0`, `secrets.v1.enc` (`108` B, `0o600`), `local-kek.v1.bin` (`32` B, `0o600`), `kanakkupilla.db` SQLCipher header encrypted, `ArchivedProfiles` absent |
| macOS (`osx-arm64` Wave 41 -> Wave 42 upgrade) | macOS `27.3` | `3120355e...` | PASS | Seeded via Wave 41.1 (`secure-storage.mac.v1.vault` `116` B + `.key` `48` B `0o600`); Wave 42 launch `alive_at_4s=True`, `exit_ms=29.9`, `SECURITY_AGENT_DELTA=0`, auto-upgraded to `secrets.v1.enc` (`108` B `0o600`) + `local-kek.v1.bin` (`32` B `0o600`) while retaining exact Wave 41.1 files unchanged; cold reopen `alive_at_3s=True`, `exit_ms=17.0`, `SECURITY_AGENT_DELTA=0` |
| Windows / iOS / Android | Held (`Mac-First`) | — | Held | Pending Human Mac sign-off |

## Security And Privacy

- Ad-hoc signed macOS preview builds trigger Framework Wave 31 `TeamIdSignedUnentitled` (`-34018`) -> `Local0600` master KEK custody (`local-kek.v1.bin` `0o600` + AES-256-GCM `secrets.v1.enc` `0o600`) with zero `SecurityAgent` prompts (`SECURITY_AGENT_DELTA=0`).
- Wave 41.1 `secure-storage.mac.v1.vault` upgrades automatically without deleting prior vault files, and failed/missing-key startup refuses safely via `InnvtStartupRecoveryHost` + `ProfileArchiveCoordinator` (`archive-receipt.json` SHA-256 manifest, zero deletions).

## Sign-Off

| Role | Reviewer | Decision | Date | Evidence/notes |
| --- | --- | --- | --- | --- |
| Engineering | Kanakkupilla Engineer | Staged | 2026-12-29 | Wave 42 macOS preview candidate verified (`170/170` targeted `.NET` + Python + `validate-macos-app.sh` + clean & Wave 41 upgrade smoke pass) |
| Human Acceptance (`G064.04`) | Pending Human Review | Pending | — | Ready for interactive Human Mac QA & sign-off before lifting Mac-First hold |
