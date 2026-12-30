# R12 Contextual Native-Access Audit

Date: 2026-08-02

Status: Source, automated, package, and available-platform human acceptance complete. macOS human
acceptance remains owner-gated by the existing Keychain ACL prompt.

## Scope

This snapshot covers the working-tree implementation of R12 for every native-access capability
currently exposed by the offline App:

- Local notification authorization and recovery.
- Biometric-unlock opt-in.
- Backup open/save and restore selection.
- Statement import.
- Personal-data and report export.
- Generic file open/save entry points.

Camera, photos, location, broad storage, network, and telemetry capabilities are not exposed and no
permission for them was added.

## Implemented Boundary

`NativeAccessRationaleState` owns one shared, accessible rationale state machine and root modal.
`RationaleGatedUserFileService` prevents native file dialogs from opening until that rationale is
accepted. Notification and biometric flows use the same contract. The state machine distinguishes
cancellation, not-determined status, retryable denial, settings-required denial, unavailable
capability, and success. It cancels on Back/background transitions and restores focus without
prompting at app launch. [ADR 0024](../architecture/decisions/0024-contextual-native-access-rationale.md)
records the decision.

Human testing found and fixed two regressions before the final packages:

- Notification denial could leave the Settings toggle visually On and could report a profile error
  when disabling without a profile. Disable is now idempotent and denial repaints the toggle Off.
- Canceling the biometric rationale could leave Settings or Setup visually checked. Both surfaces
  now repaint Off.

Focused Application, Infrastructure, and UI tests cover the repaired behavior.

## Automated Gate

| Gate | Result |
| --- | --- |
| Architecture | 54 passed |
| Domain | 194 passed |
| Application | 172 passed |
| Infrastructure | 368 passed |
| UI | 166 passed |
| Total .NET | 954 passed, 0 failed, 0 skipped |
| Python verifier suites | 26 passed |
| Format | Repository-wide `dotnet format --verify-no-changes` passed |
| Desktop composition | Release build passed with 0 warnings and 0 errors |
| Dependencies | Direct/transitive NuGet audit passed for all 8 source projects |
| Metadata/content | Release metadata and financial-literacy validators passed |
| Working-tree hygiene | `git diff --check` passed; existing CRLF conversion notices only |

## Native Acceptance

| Target | Human result |
| --- | --- |
| Android phone | API 37.1/Android 17, 16 KB pages: file rationale cancellation/retry, DocumentsUI, notification rationale/native permission/first and second denial recovery, enrolled biometric rationale cancellation, and toggle repaint passed |
| Android tablet | API 37.1/Android 17, 16 KB pages: expanded layout, centered rationale, native notification prompt, denial recovery, backup rationale, and DocumentsUI passed |
| iPhone | iOS 26.5 build `23F77`: compact rationale, cancellation before native access, native notification prompt only after Continue, denial/settings recovery, and backup-restore rationale passed |
| iPad | iPadOS 26.5 build `23F77`: expanded layout, centered rationale, native notification prompt, denial/settings recovery, backup rationale, and native Files picker passed |
| Windows | Windows 11 ARM: wide layout, open/save rationales, native Open/Save dialogs, cancellation with unchanged local data, truthful unavailable notification/biometric states, and owner-profile preservation/restoration passed |
| macOS | Static arm64 package validation passed; current human launch remains owner-gated by the existing Keychain ACL prompt |

The dedicated Android and Apple audit devices were shut down after acceptance. The unrelated
default Android emulator and the original default Apple simulator were not repurposed. The Windows
source medium was disconnected, the original DPAPI/encrypted profile was restored and verified at
its lock screen, and the VM was suspended.

## Exact Artifacts

| Artifact | SHA-256 |
| --- | --- |
| Android signed APK | `5f181a7c90b3ab3dae51101669ea07b983c44147aadf7f2fb86766be92bce4fc` |
| Android signed AAB | `02577b5a15243d3df78ae85242abc2b4117d4a87552f6049cd8b7b539ccb7c96` |
| iOS simulator executable | `b0b30cf47acf1eaaea7b5c3b092863f1c5d3d8028e4438983443ad901ce96e48` |
| macOS arm64 executable | `28a2d21d2f20c34bec5a2c93672396f0cf8bc1652e139b41cc4a6b5e8b9439e6` |
| Windows ARM64 source ZIP | `2a7170b4463e4fabcc16cab856d93e4e930f86b5b46f3c7e56ed96099825c87a` |
| Windows ARM64 executable | `fb736409399ecb2c4697b193caa1c30fbdd2deb4212100e51bd0234a9e8942d5` |
| Windows ARM64 payload ZIP | `8b624ddeefebf9b717189f27a3f888de83ebc6166b753df4deb44d5fce850c29` |

The Android APK/AAB contain 266 native libraries across `arm64-v8a` and `x86_64`; strict ELF/RELRO
validation and the official 16 KB ZIP-alignment check pass. The iOS bundle validates as version
`0.2.0`, build `100200000`, minimum iOS 18. The macOS bundle validates as version `0.2.0`, build
`100200000`, minimum macOS 14, arm64, with deep-valid local ad-hoc signing. Windows was published
natively inside the ARM64 guest after the source ZIP hash matched.

## Evidence Index

Local screenshots and Android accessibility hierarchies are under
`artifacts/ui-audit/2026-08-02/r12-permissions/`:

- `android-phone/`: first launch, backup rationale/picker, notification rationale/native prompt,
  retryable and settings-required denial states, biometric rationale, and corrected cancellation.
- `android-tablet/`: expanded Settings, centered notification/backup rationales, native permission,
  denial recovery, and DocumentsUI.
- `ios-iphone/`: compact first launch, notification rationale/native prompt/settings recovery, and
  backup rationale.
- `ios-ipad/`: expanded Settings, centered rationales, native notification prompt, settings
  recovery, and Files picker.
- `windows/`: wide first launch/Settings, backup and export rationales, native Open/Save dialogs,
  cancellation, platform capability state, and owner-profile restoration.
- `windows-build-hashes.png`: native Windows publish result and artifact hashes.

`android-phone/06-notification-denied-retryable.*` records the defect found during acceptance;
`07-fixed-notification-denied-retryable.*` and all later final artifacts supersede it.

## Remaining Release Work

- Physical Android/iOS/iPadOS baseline and current-device acceptance.
- Current macOS human acceptance after the owner approves the existing Keychain prompt.
- Native Windows notification and biometric support; the current build disables both truthfully.
- Apple future-dated notification delivery, cancellation, and tap routing.
- Distribution-signed Apple archives, notarized macOS packaging, signed MSIX lifecycle, complete
  accessibility, and full minimum-baseline matrices.
