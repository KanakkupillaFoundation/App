# SQLCipher Android Native Libraries

These libraries replace only the Android native asset from
`SQLitePCLRaw.lib.e_sqlcipher.android` 2.1.11. The package's managed provider
remains unchanged.

The NuGet AAR aligns ELF load segments to 16 KB, but its GNU RELRO region
shares a load segment with later writable data instead of ending at that
segment boundary. Android 17 reports that condition as an app-compat failure.
These binaries use the same SQLCipher and LibTomCrypt sources and build
configuration with the required page-size options. The non-functional linker
build-ID note is omitted so repeated clean builds are byte-for-byte identical:

```text
-Wl,-z,max-page-size=16384
-Wl,-z,common-page-size=16384
-Wl,--build-id=none
```

## Provenance

| Component | Version or revision |
| --- | --- |
| SQLite | 3.39.2 |
| SQLCipher Community Edition | 4.5.2 |
| SQLitePCLRaw native source (`ericsink/cb`) | `cd2922b8867e4360f0976601414bd24a3ad613d8` |
| LibTomCrypt | `5a3a12c9b343e219a0a1cbc3c47e997e5a39ffa6` |
| Android NDK | r29 (`29.0.14206865`) |

Rebuild from the repository root with:

```bash
ANDROID_SDK_ROOT="$HOME/Library/Android/sdk" \
  scripts/release/android/rebuild-sqlcipher-native.sh
```

The script checks out the exact revisions, builds all four Android ABIs, runs
the repository's ELF alignment gate, and replaces these files only after the
gate passes.

## SHA-256

| ABI | SHA-256 |
| --- | --- |
| `arm64-v8a` | `f66e479ce6bcb352857955b27b6769d0d0fa715954d7440f3510a60f2b67c024` |
| `armeabi-v7a` | `98dada923b0560dbc2eaf333129ebbefef22be771324830e1612b258578d91d6` |
| `x86` | `443d01cbc5fe3a21c474a822231b845de2e702f8ccc366a1ed24cb3e1b062364` |
| `x86_64` | `70be351d9ef28b5ff4ef4ccad45c00066f927b120ee0314812a0459bb65e2284` |

## Licenses

- SQLite is dedicated to the public domain.
- SQLCipher Community Edition is distributed under the included BSD-style
  license in `SQLCIPHER-LICENSE.txt`.
- LibTomCrypt is used under its public-domain option, recorded in
  `LIBTOMCRYPT-LICENSE.txt`.
- The SQLitePCLRaw native-source build scripts are Apache-2.0; see
  `SQLITEPCLRAW-CB-LICENSE.txt`.

SQLCipher is a trademark of Zetetic, LLC. These are unofficial community
builds and are not supported by Zetetic.
