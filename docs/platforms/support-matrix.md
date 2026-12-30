# Platform Support Matrix

Official support starts at the following baselines:

| Platform | Supported baseline | Host project |
| --- | --- | --- |
| Android | Android 12 / API 31 | `Kanakkupilla.Platform.Android` |
| iOS | iOS 18 | `Kanakkupilla.Platform.iOS` |
| iPadOS | iPadOS 18 | `Kanakkupilla.Platform.iOS` |
| Windows | Windows 10 22H2 | `Kanakkupilla.Platform.Desktop` |
| macOS | macOS 14 Sonoma | `Kanakkupilla.Platform.Desktop` |

Older versions may work, but they are not part of the official support promise.

> [!NOTE]
> **v1 Scope & v2 Extended Form-Factor Rulings (`2026-12-28`, Decisions D1 & D5):**
> - **Linux Desktop (`D5`):** Linux desktop is explicitly scoped **out** of Kanakkupilla v1 (`Kanakkupilla.Platform.Desktop.csproj` targets `macOS` and `Windows` only).
> - **Extended Form Factors (`D1`):** Foldable Android/iOS, watchOS, Wear OS, visionOS, and Android XR targets (`G065.03.19`, `G065.03.21`, `G065.04.01–.06`) are deferred to [v2 Spatial & Wearable Roadmap](./v2-spatial-and-wearable-roadmap.md); v1 keeps 100% ship rigor on iOS Phone/iPad, Android Phone/Tablet, macOS, Windows, and Website.

iOS/iPadOS 18 is a deliberate compatibility baseline outside Avalonia's highest current support
tier. It remains provisional until the complete acceptance suite passes on representative baseline
devices. See [ADR 0005](../architecture/decisions/0005-supported-platform-baselines.md).

## Current Release Evidence

The **16 December 2026 (Team 1 Wave 6 / Wave 16 — `T1-KP-02`, Headless Only)** baseline is locked against Framework Wave 11.1 (`PublicSource.json` `127,121` B, `651` files, control SHA-256 `cfc3d9b26d12fcff6ea488b4eacd92183b0e0890e8adc841e06aa2a2441bacc8`; raw consumer `public-source.json` SHA-256 `a0a904e064b4603765bdab7309c252c0fd2b6ed357cf28d28dfd44343a33eadb`) and Ava `v2` manifest (`ava-native-handoff-manifest.json` `8,606` B, SHA-256 `18d09bc4f77930a03c018b7de3568c220fba3397ca9e9e0b7e20e83cf2b7b12f`, `6` RIDs incl. `android-x64` & `osx-arm64` `3fdd69e8eb58c6fdd79349f8ba03df25fe624163b2eab44cb081338c65ff92a6`), deterministic corresponding-source archive `kanakkupilla-wave16-20261216-corresponding-source.zip` (`2,537,763` bytes, SHA-256 `c3b2480229b2dfc309d09711921049de09900fa5f9955752edce8d28ec0c225a`), `THIRD-PARTY-NOTICES.txt` (`823,019` bytes, SHA-256 `2fe85e82481bc6b8a9a64ee993d5af5838dbc5adc094bc99973b49749440f7a1`), `provenance.json` (`627,442` bytes, SHA-256 `7d04b602df94e97b64b258b2aab786a81ab15b984c2091da63cb3610c972e381`), `generate-dependency-notices.py --check` (`exit 0`), `validate-release-metadata.py` (`mode=development`, `0.2.0`, `100200000`, `exit 0`), `14/14` `dotnet format whitespace --verify-no-changes --no-restore` (`0` failures), `133/133` Python unit tests (`InnvtFrameworkRoot` set), and `220/220` targeted Release tests (`Architecture` `72/72`, `Application` `FinanceAiIntelligenceServiceTests|Startup|Profile|Ava` filter `13/13`, `Infrastructure` `KanakkupillaUnifiedAiIntegrationTests|AvaLocalRuntimeServiceTests|ProtectedProfileAdmissionAdapterTests|SqlCipherRuntimeTests|ProtectedLocalDatabaseRegistrationTests|DatabaseProfileLease` filter `135/135` `-r osx-arm64`, proving live headless `osx-arm64` `Ava Core` unified finance AI; full `4,962` suite & mobile builds/emulators skipped per Coordinator Wave 16 headless policy). Mobile platform rows below reflect the prior **Wave 15** live simulator/emulator proofs (`Wave 11.1` mobile rebuild/re-verification queued for pre-release `T1-ALL-01`).

| Target | Latest verified evidence (16 December 2026) | Remaining release / hardware evidence |
| --- | --- | --- |
| `net10.0-ios` (`iossimulator-arm64`) | **Wave 15:** Offline `-m:1 -nr:false` Release build (`-p:ValidateXcodeVersion=true`, `-p:InnvtSqlCipherIosMinimumVersion=15.0`) `0w/0e` (`01:13:56.02`, `389M` bundle, executable `256,299,312` B SHA-256 `b2dc44b5eded694f85d27a1e88b21abe785f3a76d4ac93e552e5fac46e0a454b`), `generate-dependency-notices.py --check --assets ios=...` OK, `verify-distribution-notices.py --layout ios` OK (`821,257` B `96dd35b7...`), `verify-simulator-symbols.py` OK (`firstPartyDLLs=6`, `files=507`, `vendorHomeOnlyFiles=0`), `8/8` Ava ABI-1 `T` + `12/12` Profile v1 `T` + `_sqlite3_{key,rekey}{,_v2}` + `1` `_sqlite3_open`, `LEAK_COUNT=0`, `14/14` arm64 `codesign`; solo 14s `iPhone 18 Pro` (`5D7535B1-2FFC-4D4F-BF5C-A7F0355857D8`) cold launch (`IOS_PID=84720`, `ALIVE_14S=1`, `0` `OverflowException`, `NEW_IOS_IPS=0`, `IOS_BOOTED_AFTER=0`) created `Documents/Kanakkupilla/kanakkupilla.db.profile.lock` (`0` B, `0600`) & encrypted SQLCipher `kanakkupilla.db` (`1,032,192` B, `0644`, non-plaintext header `38822f8aea5926d2c57d05eb5a83ba79`) and rendered live Onboarding UI (`"Local quick start — Base currency 1 of 4"`) | Interactive Dashboard/navigation traversal (`G063.18.11.03`), Debug/Development channel runtime test, physical iOS/iPadOS/foldable iPhone devices, `ios-arm64` distribution signing |
| `net10.0-android` (`android-arm64`) | **Wave 15:** Release APK built `0` errors (`-m:1 -nr:false`) against Framework Wave 10 `android-libtomcrypt-4.19.0-wave10-20261216-r1`, `generate-dependency-notices.py --check --assets android=...` & `verify-distribution-notices.py --layout android-apk` OK (`821,257` B `96dd35b7...`), `libe_sqlcipher.so` (`1,902,736` B `b4797809e5f57031d34ab5a7ed4ce518bd7d155f592dcede19eeb21b76ac9483` with `DT_NEEDED liblog.so` and dynamic `__android_log_write`/`__android_log_print`), `libinnvt_android_profile_io.so` (`13,304` B `2abe26fa87f3d5fbd46a7ad0bc379789681c3fcab2bcb5bf2b45102bf4c41274`), historical Wave 15 pre-rename Ava FFI (`libava_mobile_ffi.so` in Wave 18), `152/152` `arm64-v8a` ELF 16 KB LOAD+RELRO alignment passed; solo cold launch on `Tapal_Resume_API36` (`TotalTime: 1951` ms, `ALIVE_14S_PID='4679'`) logged `KanakkupillaStartup` `initialization-started`, `database-ready`, `settings-ready`, `routing-setup` (`KANAKKUPILLA_AVC_COUNT=0`, `0` `errno=13`/`dlopen`/`__android_log_write`/`DllNotFoundException`) and rendered live Onboarding UI (`"Local quick start — Base currency 1 of 4"`), cleanly shut down (`QEMU_RUNNING=0`, `ADB_DEVICES_REMAINING=0`) | Multi-ABI (`x86_64` + `arm64-v8a`) alignment with `android-x64` Ava native (`libava_mobile_ffi.so`), Debug/Development channel runtime test, interactive Dashboard traversal, physical Android/Foldable hardware, Play signing |
| macOS App (`net10.0-macos`, `osx-arm64`) | **Wave 14/27:** Built `0w/0e` `Kanakkupilla.app` (`v0.5.1` in Wave 27 against Framework Wave 18 `libava_mobile_ffi.dylib` `21,329,600` B `1bc533e572c03147e621a1e2f0e2568d5d4170aad8f100d3ab69794f5eedfbb4`), verifying Framework `Ava.Native.MacosPrune.targets` paired with App-side `ExcludeStaticSqliteReferenceSymbolsOnMacos` target in `Kanakkupilla.Platform.Desktop.csproj`: `NON_MACOS_LEAK_COUNT=0`, `arm64` Mach-O verified (`libinnvt_profile_darwin.dylib` `59,120` B `8ad177d77bcb1423b12a2b9af5d5dfd16919e918f0fc7d110b77188001f6bec1`, `libe_sqlcipher.dylib`, `libava_mobile_ffi.dylib`), `verify-distribution-notices.py --layout macos` & `generate-dependency-notices.py --check --assets macos=...` OK (`rc=0`) | Non-sandboxed WindowServer GUI launch, Developer ID signing & notarization, `osx-x64` bundle |
| Desktop (`net10.0`, `osx-arm64`) | **Wave 14:** `ProtectedProfileAdmissionAdapter` wired via `DarwinProtectedProfileAdmissionFactory` (`Program.cs`); Release `net10.0 osx-arm64` publish `0w/0e` (`verify-distribution-notices.py --layout desktop` OK `dc21e56b...`, `Kanakkupilla` `124,720` B `03020803...`, `libinnvt_profile_darwin.dylib` `8ad177d7...`, `libe_sqlcipher.dylib` `1,693,880` B `aa06f516...`, pre-rename Ava FFI -> superseded by `libava_mobile_ffi.dylib` in Wave 18) + ephemeral headless `DeskProbe` `SYMLINK_REFUSAL_PASSED=1`, `CHILD_ALREADY_OWNED=1`, `DARWIN_LIVE_PROBE_PASSED=1` (`AppStartupCoordinator.InitializeAsync()` `database-ready`, encrypted SQLCipher DB, clean `lease.Dispose()` & re-acquire) | Live Desktop GUI launch, Windows (`win-x64`/`win-arm64`) native DLL/GUI/MSIX validation (Linux desktop scoped out of v1 per Decision D5) |

See also the [Multi-Device Decision Matrix](./multi-device-decision-matrix.md) (`C1480` / `G065.02.03` & `G065.03.16–.17`). Check the [current review record](../audits/2026-09-30-development-readiness.md) for historical readiness notes.

## Historical R12 Evidence

The table below preserves the R12 snapshot and its original exact-source claims. They apply to
that dated source/artifact set, not the current working tree, and are not final release approval.

| Platform | Latest verified evidence | Remaining release evidence |
| --- | --- | --- |
| Android phone | Android 17/API 37.1 16 KB arm64 emulator; exact-current Release APK passes strict 16 KB packaging, quick start, encrypted cold relaunch, R11 masking, and R12 file/notification/biometric rationale cancellation, retry, native prompt, denial, and settings-recovery flows | Physical baseline/current device, full accessibility/performance matrix, store signing |
| Android tablet | Fresh isolated Android 17/API 37.1 16 KB Pixel Tablet emulator; exact-current Release APK passes expanded rail layout, R11 masking, and R12 centered rationale plus native notification and DocumentsUI flows | Physical tablet, rotation/multi-window/full accessibility matrix |
| iPhone | Exact-current iOS 26.5 (`23F77`) simulator Release passes compact safe-area layout, encrypted persistence, R11 masking, and R12 notification rationale/cancellation/native prompt/denial recovery plus backup-restore rationale | Future-dated notification delivery/cancellation/tap, remaining accessibility workflows, physical iOS 18/current devices, distribution archive |
| iPad | Exact-current iPadOS 26.5 (`23F77`) simulator Release passes expanded rail layout, encrypted persistence, R11 masking, and R12 centered notification/backup rationales, denial recovery, and native Files picker | Future-dated notification delivery/cancellation/tap, remaining secondary/accessibility workflows and window modes, physical iPadOS 18/current devices, distribution archive |
| macOS | Exact-current arm64 Release bundle validates as version `0.2.0` build `100200000`, minimum macOS 14, arm64, and deep-valid ad-hoc signed; prior source retains Keychain, balance, notification, and adaptive-layout runtime evidence | Current-source human launch/R11/R12 acceptance requires owner approval of the existing Keychain ACL prompt; delivery/cancellation/tap, Intel, accessibility, Developer ID/notarization/Gatekeeper |
| Windows | Exact-current source publishes natively as a validated ARM64 GUI payload in Windows 11 ARM and passes isolated-profile R12 wide layout, open/save rationales, native dialogs, cancellation, truthful unavailable notification/biometric states, and preservation/restoration of the pre-existing DPAPI/encrypted profile | Native notification and biometric support, MSIX install/update/uninstall, native x64, Windows 10 baseline, signing/certification |

Artifact hashes, exact toolchain builds, screenshots, and limitations belong in the dated release
evidence record. Successful newest-OS testing never substitutes for minimum-baseline evidence.

The final R12 artifact identifiers are Android APK
`5f181a7c90b3ab3dae51101669ea07b983c44147aadf7f2fb86766be92bce4fc`, Android AAB
`02577b5a15243d3df78ae85242abc2b4117d4a87552f6049cd8b7b539ccb7c96`, iOS executable
`b0b30cf47acf1eaaea7b5c3b092863f1c5d3d8028e4438983443ad901ce96e48`, macOS executable
`28a2d21d2f20c34bec5a2c93672396f0cf8bc1652e139b41cc4a6b5e8b9439e6`, Windows ARM64
executable `fb736409399ecb2c4697b193caa1c30fbdd2deb4212100e51bd0234a9e8942d5`, and Windows
payload ZIP `8b624ddeefebf9b717189f27a3f888de83ebc6166b753df4deb44d5fce850c29`. See the
[R12 evidence record](../audits/2026-08-02-r12-contextual-native-access.md).

## UI Expectations

- Same product features across all supported platforms.
- Shared view models and application services.
- Phone layouts prioritize single-column flows and bottom navigation.
- Tablet and iPad layouts use wider content, split views, and larger touch targets.
- Desktop layouts support window resizing, keyboard-friendly navigation, and denser information display.

### Wave 17 Batch 1 Source & Build Status (`2026-12-17`)

- **Foldable Android (`G065.03.16`):** `AndroidFoldableWindowHelper`, `MultiDeviceViewportProjection`, `DashboardView` visual-tree/continuity propagation (`TransactionListView` / `ReportsView`), and `MainActivity` (`OnConfigurationChanged`, `OnMultiWindowModeChanged`, state preservation) verified via offline `Kanakkupilla.Platform.Android` (`Release`, `android-arm64`, `0` warnings / `0` errors) and targeted `UI.Tests`. Live foldable emulator/hardware runs remain under `G065.04.*`.
- **Foldable iOS (`G065.03.17`):** `Info.plist` (`UIApplicationSupportsMultipleScenes = true`) and `IosAdaptiveViewportObserver` (`MultiDeviceViewportProjection.FromIosSceneMetrics`) verified via `Kanakkupilla.Platform.iOS` (`Release` managed/ILLink `0` warnings / `0` errors; `Debug` `iossimulator-arm64` native link `0` warnings / `0` errors with `InnvtPackageProfileIosNative=true` + `InnvtPackageAvaIosNative=true`, full Release AOT re-link deferred to `G065.04.02` due to shared-host disk/swap capacity) and targeted `UI.Tests`.
- **watchOS (`G065.03.18`) & visionOS (`G065.03.20`) Native Hosts:** Standalone SwiftUI targets (`Kanakkupilla.Companion.WatchOS`, `Kanakkupilla.Spatial.VisionOS`) paired with portable `ICompanionExperienceService` / `CompanionExperienceService` privacy-masked continuity DTOs; both Swift targets typechecked (`watchsimulator` & `xrsimulator`, `0` errors) and portable contracts passed `Application.Tests`. Physical/simulator app packaging and runtime journeys remain under `G065.04.*`.
- **Wear OS (`G065.03.19`) & Android XR (`G065.03.21`) Source Adapters:** Portable contracts plus `WearOsCompanionAdapter` and `AndroidXrSpatialAdapter` (explicitly distinguishing spatial panels from lightweight eyewear) compiled into `Kanakkupilla.Platform.Android` (`0` errors); native Wear OS Tiles / Jetpack XR runtime binding remains open until offline NuGet/Gradle SDK packs are admitted.
- **SkiaSharp `4.153.1` / HarfBuzzSharp `14.2.1.301` (`G063.02.03`) & Opt-In Offline AI (`G063.12`):** `SkiaHarfBuzzReportPdfRenderer` (PDF + Indic shaper + 24px glass card preview) and disabled-by-default `OfflineOnly` `IFinanceAiIntelligenceService` wiring (`LocalAssistant`, `Reports`, `StatementReview`) verified by `SkiaHarfBuzzCompatibilityTests` and `FinanceAiUiOptInTests`; cross-target visual QA and live native Chat/Ava inference remain open.
