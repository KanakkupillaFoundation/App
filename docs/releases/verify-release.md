# Verify Kanakkupilla Release Evidence

Release evidence is useful only when it is bound to the exact artifact being installed. Official
release records publish artifact hashes, SPDX SBOMs, and GitHub attestations without publishing
private signing keys.

## Verify Checksums

Place `SHA256SUMS` beside the downloaded files and run one of:

```bash
# macOS
shasum -a 256 -c SHA256SUMS

# Linux
sha256sum -c SHA256SUMS

# PowerShell
Get-FileHash -Algorithm SHA256 .\Kanakkupilla-* | Format-Table Hash, Path
```

For PowerShell, compare every printed hash with the matching `SHA256SUMS` entry. A filename or
hash mismatch means the artifact is not verified.

## Verify GitHub Attestations

Install an up-to-date [GitHub CLI](https://cli.github.com/) and authenticate if GitHub requests it:

```bash
gh attestation verify Kanakkupilla-App-<commit>.tar.gz --repo Kanakkupilla/App
```

To require the SPDX 2.3 SBOM predicate:

```bash
gh attestation verify Kanakkupilla-App-<commit>.tar.gz \
  --repo Kanakkupilla/App \
  --predicate-type https://spdx.dev/Document/v2.3
```

Verification must identify the `Kanakkupilla/App` repository and the expected workflow/ref. An
attestation from a fork or different repository does not authorize an official release. GitHub
documents the trust model and command behavior in its
[artifact attestation guide](https://docs.github.com/en/actions/concepts/security/artifact-attestations).

## Inspect The SBOM

`Kanakkupilla-App.spdx.json` uses SPDX 2.3 JSON. The repository validator checks required document
metadata, packages/relationships, prohibited strong-copyleft licenses, and private workstation path
leakage:

```bash
python3 scripts/release/validate-spdx.py Kanakkupilla-App.spdx.json
```

The source SBOM describes the clean commit archive and restored dependency metadata. Platform
binary/package SBOMs are generated and attested separately by their distribution workflows once
the final store-signed artifacts exist; a source SBOM must not be presented as a binary SBOM.

## Verify Distribution Notices

The full application and third-party licence bodies are packaged separately from the SBOM.
The [notice catalogue](../../packaging/licenses/README.md) records their immutable inputs and
the production dependency profiles actually reviewed. From the exact producing source checkout,
verify the packaged file against the reviewed generated notice:

```bash
python3 scripts/release/verify-distribution-notices.py --layout macos Kanakkupilla.app
python3 scripts/release/verify-distribution-notices.py --layout android-apk Kanakkupilla.apk
```

Use `ios`, `android-aab` or `desktop` for the corresponding bundle or payload. The check rejects
missing, empty, altered, symlinked and ambiguous archive entries. It establishes notice identity;
unproduced platforms still require their own resolved dependency and attribution review.

## Verify iOS Simulator Release Symbols

The iOS Release producer uses `DebugType=None` and `DebugSymbols=false` for the host
and its referenced projects. `NoSymbolStrip=false` enables the normal Apple SDK strip
step for the main executable; the SDK retains its per-item protection for runtime dylibs.
AOT, interpreter, trimming and signing settings still apply. These are supported
[compiler options](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/compiler-options/code-generation)
and [Apple build properties](https://learn.microsoft.com/en-us/dotnet/ios/building-apps/build-properties#nosymbolstrip).

From the producing checkout, run `scripts/release/apple/validate-simulator-app.sh`
on the Release simulator bundle. Its symbol guard requires the six first-party root
DLLs, rejects CodeView and embedded-PDB records in those DLLs and any packaged PDB,
and scans every regular bundle file for current checkout, temporary and private task
paths in UTF-8 and UTF-16. HOME paths fail in first-party binaries, resources and other
non-vendor files. HOME-only matches in named vendor binary locations are reported as
qualified findings: an independent review must establish their SDK provenance before
artifact acceptance. This handles CI HOME names that coincide with upstream build
paths; it does not waive checkout or task-path failures in vendor files. Symlinks and
malformed PE debug data fail validation. Simulator validation does not establish
device or store acceptance.

## Verify Native Signatures

Checksums and GitHub attestations prove artifact identity and workflow provenance. They do not
replace native distribution verification:

- Android: confirm the APK/AAB signing certificate and Play App Signing identity.
- iOS/iPadOS: confirm the App Store/TestFlight signature and provisioning identity.
- macOS: run `codesign --verify --deep --strict` and `spctl --assess` on the notarized package.
- Windows: inspect the Authenticode/MSIX publisher certificate and package signature.

The dated release evidence record lists the expected certificate identities, store validation,
artifact hashes, devices, and any unresolved limitation.
