# Kanakkupilla Wave 44 Mobile Polish & AlarmManager Smoke Build Evidence (`0.2.2` / `100202000`)

Date: 2026-12-30 IST
Slot: Coordinator `SLOT-1` (`100% BypassSandbox: false`, `-m:1 -nr:false --disable-build-servers`, `InnvtBuildArtifactsBase=Repositories/App/artifacts/framework-build`)

## 1. Responsive Welcome Phone Layout Fix (Portable Shared XAML)

- **Root Cause Observed (`kanakkupilla-wave43-android-home.png`):**
  1. In [`OnboardingView.axaml`](../../src/Kanakkupilla.UI/Features/Onboarding/OnboardingView.axaml), the fixed 3-column `PhilosophyGrid` inside outer margins/padding squeezed cards to `< 85px` (`~57px` inner) on `~412dp` phones, clipping `"01 · CLARITY"`, `"02 · RHYTHM"`, and `"03 · SOVEREIGNTY"`.
  2. The financial tip `<Grid ColumnDefinitions="Auto,*,Auto">` placed the `~145px` `"₹ INR · $ USD · € EUR"` badge inline next to the tip text column, causing `"SMART MONEY TIP"` -> `"SMART MC"` and `"Track Your Spending"` -> mid-word wrapping.
- **Portable Fix (zero platform hacks):**
  - Updated [`OnboardingView.axaml`](../../src/Kanakkupilla.UI/Features/Onboarding/OnboardingView.axaml) and [`OnboardingView.axaml.cs`](../../src/Kanakkupilla.UI/Features/Onboarding/OnboardingView.axaml.cs) with a shared `CompactLayoutBreakpoint = 600` (`ApplyResponsiveLayout`):
    - `< 600dp`: stacks `PhilosophyGrid` into 1 column x 3 rows with balanced spacing (`Margin(12,20,12,24)` / `Padding(18)`), wraps `CurrencyBadge` onto row `1` column `1` under `ColumnDefinitions="Auto,*"`, enables `TextWrapping="Wrap"`, and changes `LoadingFeedback` to `HorizontalAlignment="Stretch"` `MaxWidth="320"`.
    - `>= 600dp`: restores the 3-column `PhilosophyGrid` and 3-column `FinancialTipGrid` layout identically for tablet/desktop viewports.
  - Added headless unit test `OnboardingView_ReflowsPhilosophyCardsAndTipBadge_AtCompactPhoneWidth` in [`Wave35UiParityTests.cs`](../../tests/ui/Kanakkupilla.UI.Tests/Wave35UiParityTests.cs).

## 2. Wave 44.1 Shared `PlanViewModel` Crash Fix (Caught on API 36 Smoke)

- **Root Cause Observed:** Onboarding via `"Start empty"` leaves `0` active accounts. Tapping `Add EMI` runs `PlanViewModel.AddLoanEmiAsync()` -> `PhaseOneSetupService.AddLoanEmiAsync()` -> `AccountAssignmentPolicy.ResolveRequiredAsync()`, which throws `InvalidOperationException("Create an active account before saving a cash-moving item.")`. Unlike `AddGoalAsync()`, `AddLoanEmiAsync()`, `AddSubscriptionAsync()`, `AddRecurringExpenseAsync()`, and their `Delete*`/`Archive*`/`Toggle*` siblings lacked `try/catch`, letting `AsyncRelayCommand` propagate the exception onto the main UI thread and crash Kanakkupilla.
- **Portable Shared Fix ([`PlanViewModel.cs`](../../src/Kanakkupilla.UI/Features/Plans/PlanViewModel.cs)):**
  - Added `RunDomainMutationAsync` catching `ArgumentException | InvalidOperationException | KeyNotFoundException` uniformly across all `PlanViewModel` add/update/delete/archive/toggle commands (`LoanStatus`, `SubscriptionStatus`, `RecurringExpenseStatus`, `GoalStatus`) while preserving exact `_navigationVersion` and notification-refresh ordering.
  - Guarded `RefreshLocalNotificationsAsync` against `OperationCanceledException | ArgumentException | InvalidOperationException | KeyNotFoundException` so reminder scheduler failures after a committed save never crash the UI.
- **Added Unit Tests ([`PlanLifetimeTests.cs`](../../tests/ui/Kanakkupilla.UI.Tests/PlanLifetimeTests.cs)):**
  - `CashMovingMutations_SurfaceDomainErrorsWithoutCrashingUiCommand`
  - `LoanEmiSave_SurvivesNotificationCoordinatorRefreshFailure`

## 3. Targeted UI Verification

- Hygiene check (`OnboardingView.axaml`, `OnboardingView.axaml.cs`, `PlanViewModel.cs`, `PlanLifetimeTests.cs`, `Wave35UiParityTests.cs`, `wave44_android_host_smoke.py`): `crlf=False`, `final_nl=True`, `trailing=[]`.
- `Kanakkupilla.UI.Tests` Release (`osx-arm64`, `-p:TreatWarningsAsErrors=false` on pre-existing untouched test files, `0` warnings in modified files):
  - Filter: `FullyQualifiedName~PlanLifetimeTests|FullyQualifiedName~Wave35UiParityTests|FullyQualifiedName~Onboarding`
  - Result: **Passed `56/56`** (`Failed: 0, Skipped: 0, Duration: 3s`).

## 4. Validated Wave 44.1 App Bundles (`artifacts/release-wave44/`)

- **Android Release APK** (`artifacts/release-wave44/android/com.kanakkupilla.kanakkupilla-Signed.apk`):
  - Bytes: `75,407,294` | `SHA256`: `58bb07a487b1c1d3332a174b61ee70f83e0c8091a5d62424c0c99ab1272bf6db`
  - `zipalign -c -P 16 -v 4` PASS, `verify-native-page-alignment.py` (`304` libraries, `arm64-v8a,x86_64`, `minimum=16384`) PASS, `verify-distribution-notices.py --layout android-apk` PASS (`872,703` B `c25cd03bf233fc1e62385f4b927d15d3335cf725e5498f345b7c0025175f0e05`).
- **Android Release AAB** (`artifacts/release-wave44/android/com.kanakkupilla.kanakkupilla.aab`):
  - Bytes: `75,276,977` | `SHA256`: `6d13e44194e719f731d99b9eb98b3f95e335554e63a492197297c535270a3269`
  - `verify-native-page-alignment.py` (`304` libraries, `arm64-v8a,x86_64`, `minimum=16384`) PASS, `inspect-aab.py` (`package_name=com.kanakkupilla.kanakkupilla version_code=100202000 version_name=0.2.2 target_sdk=36 predictive_back_enabled=true`) PASS, `verify-distribution-notices.py --layout android-aab` PASS.
- **Android Debug APK** (`artifacts/release-wave44/android/com.kanakkupilla.kanakkupilla.development-Signed.apk`):
  - Bytes: `120,452,440` | `SHA256`: `66f5424d2fc3522331f92bea6f0e5c2a84a0a8cfa532b4c8e836bbcb4b890651`
  - `zipalign -c -P 16 -v 4` PASS, `verify-native-page-alignment.py` (`824` libraries, `arm64-v8a,x86_64`, `minimum=16384`) PASS, `verify-distribution-notices.py --layout android-apk` PASS.
- **macOS Release App** (`artifacts/release-wave44/Kanakkupilla.app`):
  - Size: `196M` | Executable `SHA256`: `7897aa29ffd45dca7df22b17795cc64f610cf6a5cfdfc11834405da51407d7ff`
  - `validate-macos-app.sh` PASS (`bundle=com.kanakkupilla.kanakkupilla version=0.2.2 build=100202000 minimumOS=14.0 architecture=arm64 signing=local-ad-hoc`), isolated `CFFIXED_USER_HOME` launch smoke (`MAC_SMOKE_ALIVE=True`, `ERR_BYTES=0`).
- **iOS Simulator Bundles (`iossimulator-arm64`):**
  - Release (`artifacts/release-wave44/ios/Release-Kanakkupilla.Platform.iOS.app`): `120M` | Executable `SHA256`: `c48c7899591a7d3d2385c41297eb32732da8bc5768da36bdfeac01160b2acddd` | `validate-simulator-app.sh` PASS (`firstPartyDLLs=6 files=273 vendorHomeOnlyFiles=0`, `minimumOS=18.0`, `platform=iPhoneSimulator`).
  - Debug (`artifacts/release-wave44/ios/Debug-Kanakkupilla.Platform.iOS.app`): Executable `SHA256`: `90361463e5b84c41004b71e22587a66dd5363d8e693d8218fc90429b67e2d9e2` | `verify-distribution-notices.py --layout ios` PASS (`872,703` B), `codesign --verify --deep --strict` PASS.

## 5. Executed Coordinator Host Smoke & Live `AlarmManager` Closure (`KAN_W441_RC=0`)

Coordinator executed [`scripts/dev/wave44_android_host_smoke.py`](../../scripts/dev/wave44_android_host_smoke.py) live on `Tapal_Resume_API36` (`emulator-5554`, API 36) and verified strict-signed `/Applications/Kanakkupilla.app` (`7897aa29ffd45dca7df22b17795cc64f610cf6a5cfdfc11834405da51407d7ff`):

- **Debug + Release Coexistence:** `DEBUG_COEXIST_PID=3997` + `com.kanakkupilla.kanakkupilla` (`COEXISTING_PACKAGES` verified).
- **Zero-Account `Add EMI` Crash Fix Verified Live:** After `"Start empty"` onboarding, tapping `Add EMI` with `0` accounts kept Kanakkupilla alive (`ADD_EMI_PID=4204`) and surfaced `"Create an active account"`, followed by `"Wave44Checking"` account creation and `"Wave44Loan"` EMI save (`"EMI added locally."`).
- **Live `AlarmManager` & `ACTION_MY_PACKAGE_REPLACED` Reschedule (`G064.02.08.02.05` `[x]`):**
  - `ALARMS_BEFORE_COUNT=3`: `RTC_WAKEUP`, `origWhen=1798774200000`, `*walarm*:com.kanakkupilla.kanakkupilla.SHOW_REMINDER`.
  - Non-destructive `adb install -r` triggered `LocalNotificationReceiver` cold wakeup (`proc 6846` -> `initialization-started -> database-ready -> settings-ready -> routing-dashboard -> dashboard-data-ready`).
  - `ALARMS_AFTER_COUNT=4`: `RTC_WAKEUP`, `origWhen=1798774200000`, `*walarm*:com.kanakkupilla.kanakkupilla.SHOW_REMINDER`.
- **Verified Android Host Captures (`artifacts/release-wave44/android-host-smoke/`):**
  - `kanakkupilla-wave44-android-welcome.png` (`152,592` B, `SHA256` `cac2f32b835674fd10c0f254aa320b4ac5195c456ac0a70b4c4db14d7792386b`)
  - `kanakkupilla-wave44-android-home.png` (`182,774` B, `SHA256` `73bca2a71331ffbb9013c3103a28762af741a35e01bb17aeaba9f6010c8fbde2`)
  - `kanakkupilla-wave44-android-settings.png` (`284,497` B, `SHA256` `ab63aaa5baf40f2086df9e078f0b988ae56817b017072fd05d8d32de79e03661`)
  - `kanakkupilla-wave44-android-plan-agenda.png` (`137,932` B, `SHA256` `261d87784d098861c0029f9827b36bc17e7298d15df8d4a1c35a54a79e4170fc`)
  - `kanakkupilla-wave44-android-accounts.png` (`180,759` B, `SHA256` `2be9a5c776826457f54bb6d24770006b95b24d0835239c4ddd52341d6dd9c104`)
  - `kanakkupilla-wave44-android-after-emi.png` (`174,846` B, `SHA256` `5529a6e1a0c30eacf99877b152ddd4b489fc381ad15782e4c0e7c6ffba9e4a29`)
