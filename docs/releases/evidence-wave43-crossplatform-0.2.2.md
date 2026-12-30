# Kanakkupilla Wave 43 Release Evidence — Cross-Platform & Framework Wave 32 Lockstep

## Identity

| Field | Value |
| --- | --- |
| Version/build | `0.2.2` / `100202000` (development mode) |
| Evidence date (UTC) | `2026-12-29` |
| Framework Lockstep | Wave 32 (`eng/PublicSource.json` SHA-256 `0da1a76cbfd971b203cf6b143b21f2d7d5954d8fb25f5809e702941031da0dc9`, `871` files, `168,575` B; `design/tokens.json` SHA-256 `75f6e6a4ae973c4622d500d299fe78c7809448becfc717072b198aa8029176dd`) |
| Corresponding Source | `packaging/licenses/corresponding-source/snapshot-wave43-20261229` + `kanakkupilla-wave43-20261229-corresponding-source.zip` (`3,119,718` B, SHA-256 `0ffe606f5489b07867bb046ab52d3165482f0a65dd51c2b6f3373b64ec2227a3`) |
| Distribution Notices | `packaging/licenses/THIRD-PARTY-NOTICES.txt` (`872,703` B, SHA-256 `c25cd03bf233fc1e62385f4b927d15d3335cf725e5498f345b7c0025175f0e05`) |
| Readiness Manifest | `eng/PublicSourceReadiness.json` (`consumerControlSha256=5e58ced67d771046d564373cb2068cce0165e91b35ec50f32e9fd69cd4a6613c`, `codingComplete=false`, `publicationApproved=false`, `frameworkRepository=null`) |

## Toolchains

- `.NET SDK`: `10.0.401` (workload set `10.0.405.1`) at `<InnvtToolchains>/dotnet/dotnet`
- `Xcode`: `27.2` (build `27B52`, macOS `osx-arm64` / `iossimulator-arm64` fast interpreter profile)
- `JDK`: OpenJDK `17.0.21.0.3` + Android SDK build-tools `36.0.0` (`zipalign`, `target_sdk=36`)
- `SQLCipher` admitted native roots:
  - macOS: `macos-default-commoncrypto-4.19.0-wave10-20261216-r1`
  - Android: `android-libtomcrypt-4.19.0-wave10-20261216-r1`
  - iOS Simulator: `ios-simulator-commoncrypto-4.19.0-wave10-20261216-r1` (`InnvtSqlCipherIosMinimumVersion=15.0`)
- `Website`: TypeScript (`tsc.js --noEmit`), Node test runner (`node:test`), Next.js `15.5.26` (`nextBuild`)

## Staged Artifacts (`artifacts/release-wave43`)

| Platform/artifact | Architecture / Bundle ID | Size | SHA-256 | Validator result |
| --- | --- | --- | --- | --- |
| macOS Release (`Kanakkupilla.app`) | `osx-arm64` (`com.kanakkupilla.kanakkupilla`) | `196M` (`2,124,912` B binary) | `962bcaebeee5b44b63f53bf19d07f92c8c02a5ebcc347bb74841857703b761b0` | `validate-macos-app.sh` PASS (`local-ad-hoc`), `generate-dependency-notices.py --check --assets macos=...` PASS, clean + Wave 42 upgrade `CFFIXED_USER_HOME` smoke PASS |
| macOS Debug build | `osx-arm64` (`net10.0-macos`) | — | — | `framework-sdk-phase.py build --configuration Debug` PASS (`0w/0e`) |
| Android Release AAB (`com.kanakkupilla.kanakkupilla.aab`) | `arm64-v8a, x86_64` | `75,371,482` B | `095d53393c453bdaa44f40524172961e0f5751624a5c13b048af10a3ac8628e0` | `verify-native-page-alignment.py` (`304` libs `16384` B) PASS, `verify-distribution-notices.py --layout android-aab` PASS, `inspect-aab.py` (`target_sdk=36`, `predictive_back_enabled=true`) PASS |
| Android Release APK (`com.kanakkupilla.kanakkupilla-Signed.apk`) | `arm64-v8a, x86_64` (`AndroidKeyStore=false`) | `75,399,102` B | `68eeda45e1c2e13f8989ee05446b82e52beae72c291d0cc31427c347ee714a2e` | `verify-native-page-alignment.py` (`304` libs `16384` B) PASS, `zipalign -c -P 16 -v 4` PASS, `verify-distribution-notices.py --layout android-apk` PASS |
| Android Debug APK (`com.kanakkupilla.kanakkupilla.development-Signed.apk`) | `arm64-v8a, x86_64` | `120,448,344` B | `d8e44ea2da64d5f4890c84bc173357808a339f9bdeb580c6052632f6cdc39b37` | `verify-native-page-alignment.py` (`824` libs `16384` B) PASS, `zipalign -c -P 16 -v 4` PASS |
| iOS Simulator Release (`Release-Kanakkupilla.Platform.iOS.app`) | `iossimulator-arm64` (fast interpreter, `com.kanakkupilla.kanakkupilla`) | `120M` (`21,374,656` B binary) | `ac73868efeaa571385c536bbee81d0e404e091449d2004f0613783abb6a269d3` | `validate-simulator-app.sh` PASS, `verify-simulator-symbols.py` (`firstPartyDLLs=6 files=273 vendorHomeOnlyFiles=0`) PASS, `verify-distribution-notices.py --layout ios` PASS |
| iOS Simulator Debug (`Debug-Kanakkupilla.Platform.iOS.app`) | `iossimulator-arm64` (`com.kanakkupilla.kanakkupilla.development`) | `28,624,336` B binary | `3b937e1f01e8c0fff1417d8714f163bb384b5c6c04c308d559e7fe3f4e728ad8` | `framework-sdk-phase.py build --configuration Debug` PASS |

## Pre-Release Test Sweep Summary (`5,139/5,139` `.NET` + `136/136` Python + `7/7` Website + `5/5` Next.js)

- `Kanakkupilla.Architecture.Tests`: `81/81` PASS (`Release`, `osx-arm64`, `framework-sdk-phase.py core-test`)
- `Kanakkupilla.Domain.Tests`: `290/290` PASS (`Release`, `osx-arm64`, `framework-sdk-phase.py core-test`)
- `Kanakkupilla.Application.Tests`: `728/728` PASS (`Release`, `osx-arm64`, `framework-sdk-phase.py core-test`)
- `Kanakkupilla.Infrastructure.Tests`: `1,509/1,509` PASS (`Release`, `osx-arm64`, `framework-sdk-phase.py core-test`)
- `Kanakkupilla.UI.Tests`: `2,472/2,472` PASS (`Release`, `osx-arm64`, `-p:TreatWarningsAsErrors=false` on pre-existing untouched test analyzer/async warnings; `0` warnings in modified `Wave35UiParityTests.cs`; `dotnet format whitespace --verify-no-changes` PASS)
- `Kanakkupilla.Server.slnx`: `59/59` PASS (`23` Api + `20` Application + `4` Architecture + `12` Infrastructure, `-c Release -p:KanakkupillaServerMicrosoftVersion=10.0.16`)
- `Repositories/App` Python suites: `136/136` PASS (`8` android + `78` release + `14` dev + `7` quality + `19` build + `10` native), plus `validate-release-metadata.py` (`0.2.2`/`100202000`), `validate-literacy-content.py` (`2026.7.1`, `en-IN`), `generate-dependency-notices.py --check` (`872,703` B `c25cd03b...`)
- `Repositories/Website`: `tsc.js --noEmit` (`0` errors) + `web-surfaces.test.mjs` (`7/7` PASS against Wave 32 `design-tokens.css` & `source-manifest.json`) + `nextBuild` (`5/5` static pages: `/`, `/_not-found`, `/privacy`)

## Host Smoke Verification (Coordinator Execution, 2026-12-29)

1. **macOS `/Applications/Kanakkupilla.app`:** Refreshed cleanly from `artifacts/release-wave43/Kanakkupilla.app` (`KANAKKUPILLA_W43_REFRESHED_STRICT_PASS`, `codesign --strict` PASS).
2. **iOS 27.2 Simulator (`5D7535B1-2FFC-4D4F-BF5C-A7F0355857D8`, `iPhone 18 Pro`):**
   - `IOS_DEBUG_LAUNCH: com.kanakkupilla.kanakkupilla.development: 50032` (`Data/.../370FAAB7-583D-4C64-ACD1-CB8EC94FFFD2`)
   - `IOS_RELEASE_LAUNCH: com.kanakkupilla.kanakkupilla: 50114` (`Data/.../11C52598-E68A-4F4E-9F5B-4431113AC29A`)
   - `IOS_CONTAINERS_DISTINCT=True`, live `UNUserNotificationCenter` `Getting notification settings (async)` logs, rendered UI verified in `artifacts/release-wave43/ios-host-smoke/kanakkupilla-wave43-ios-launch-10s.png` (`222,344` B — `"Local quick start"`, `"1 of 4"`, `"Base currency"`, `"INR - Indian rupee"`, `"Continue"`).
3. **Android API 36 Emulator (`Tapal_Resume_API36` / `emulator-5554`):**
   - `DEBUG_COEXIST_PID=4018` (`com.kanakkupilla.kanakkupilla.development/crc64dcf67e1aff3b233c.MainActivity`), `RELEASE_PID=4284` (`com.kanakkupilla.kanakkupilla/crc64dcf67e1aff3b233c.MainActivity`), `COEXISTING_PACKAGES: package:com.kanakkupilla.kanakkupilla.development; package:com.kanakkupilla.kanakkupilla` (`G064.02.07.02` -> `[x]`).
   - Side-by-side launcher icons verified in `artifacts/release-wave43/android-host-smoke/kanakkupilla-wave43-android-after-emi.png` (`301,104` B); Welcome UI verified in `kanakkupilla-wave43-android-home.png` (`271,778` B).
   - Non-destructive `adb install -r` cleanly woke `LocalNotificationReceiver` on `ACTION_MY_PACKAGE_REPLACED` (`Start proc 5951:com.kanakkupilla.kanakkupilla/u0a215 for broadcast {com.kanakkupilla.kanakkupilla/crc644a26481e7ae18c62.LocalNotificationReceiver}` -> `initialization-started -> database-ready -> settings-ready -> routing-setup`, zero crashes).
   - **Honest Limits Observed:** UI-automator landed on the pre-wizard Welcome page so `Settings` (`Local reminders`) and `Plan` (`Add EMI`) taps did not fire (`ALARMS_BEFORE_COUNT=0`, `ALARMS_AFTER_COUNT=0`), keeping `G064.02.08.02.05` (`AlarmManager` reschedule verification) `[ ]`. Welcome cards at narrow phone width also showed minor text-wrap clipping (`"01 · CLARIT"`, `"Spendin\ng"`) logged under `G065.02.02.06` (`[ ]`) for future mobile polish.

## Pending Sign-Off & Remaining Open Gates

1. `G064.02.08.02.05` & `G064.02.08.02`: live Android EMI `AlarmManager` schedule/reschedule (`ALARMS_BEFORE > 0 && ALARMS_AFTER > 0`) + full Apple notification delegate runtime.
2. `G065.02.02.06` & `G065.02.02.05`: Android Welcome card phone-width wrap polish + in-app `Settings`/`Plan`/`Agenda` traversal + Figma/entity publish items.
3. Human Mac-First interactive sign-off (`G064.04`), Windows packaging (`G063.18.05`), online NuGet vulnerability scan (`G063.18.04`), and Coordinator/Human source-gate closure (`G063.17`) remain `[ ]` (`1049 total / 982 completed / 67 pending`).
