# Kanakkupilla v2 Spatial, Foldable & Wearable Roadmap (`Decision D1`)

- **Status:** Active v2 Roadmap (`Decision D1`, `2026-12-28`)
- **Coordinator Authority:** `management.human-receipt.v1` (`D1_extendedFormFactors` + `D5_kanakkupillaScope`)
- **Cross-References:**
  - [Multi-Device Decision Matrix](./multi-device-decision-matrix.md) (`G065.02.03`)
  - [Platform Support Matrix](./support-matrix.md) (`ADR 0005`)
  - [CHECKLIST.md](../../../../CHECKLIST.md) (`1,049 total / 976 [x] / 65 v1 [ ] + 8 v2-D1 [ ]`)

---

## 1. v1 vs v2 Form-Factor & Platform Boundary

Under Coordinator **Decision D1** and **Decision D5** (`2026-12-28`):

| Scope | Included Platforms / Targets | Verification Standard |
| --- | --- | --- |
| **Kanakkupilla v1 (Ship Gate)** | **iOS Phone & iPad (`iOS 18+` / `iPadOS 18+`), Android Phone & Tablet (`Android 12+ / API 31+`), macOS Desktop (`macOS 14+`), Windows Desktop (`Windows 10 22H2+`), Website (`Desktop / Tablet / Phone`)** | 100% functional, security, privacy, SQLCipher, Frosted Glass, Ava (`libava_mobile_ffi`), and pre-release UI parity rigor. |
| **Scoped OUT of v1 (`D5`)** | **Linux Desktop** (`Kanakkupilla.Platform.Desktop.csproj` targets macOS + Windows only; `G063.03`) | Not packaged or supported in v1. |
| **Deferred to v2 Roadmap (`D1`)** | **Foldable Android (`T01`), Foldable iPhone/iOS (`T02`), watchOS (`T03`), Wear OS (`T04`), visionOS (`T05`), Android XR & Companion Eyewear (`T06`)** | Re-scoped cleanly to post-v1 `v2` delivery so unreleased/specialty hardware and missing Wear/Jetpack XR SDK packs never block v1 phone, tablet, desktop, and web readiness. |

---

## 2. Preserved v1 Foundation Assets & `8` Deferred `CHECKLIST.md` Items

No portable architecture or source investment is discarded; existing verified foundations remain active in-repo as the v2 launchpad while their hardware/SDK completion gates move to v2 tracking:

| Checklist ID | Title / Target | Existing Foundation Preserved in Repo | Remaining v2 Delivery & Hardware Gate |
| --- | --- | --- | --- |
| `G065.03.19` | **Wear OS** native integration (`T04`) | `ICompanionExperienceService` + `WearOsCompanionAdapter` compiled in `Platform.Android` | Offline AndroidX Wear/Tiles NuGet/Gradle packs + standalone/companion manifest & rotary UI |
| `G065.03.21` | **Android XR** spatial integration (`T06`) | `AndroidXrSpatialAdapter` (headset vs eyewear boundary) compiled in `Platform.Android` | Offline Jetpack XR SDK/Gradle packs + spatial panel & lightweight eyewear host |
| `G065.04.01` | **Foldable Android** END hardware & emulator (`T01`) | `AndroidFoldableWindowHelper`, `MultiDeviceViewportProjection`, dual-pane `UI.Tests` | Live Jetpack `WindowLayoutInfo` / `FoldingFeature` hinge posture emulator & hardware journeys |
| `G065.04.02` | **Foldable iPhone/iOS** END hardware & simulator (`T02`) | `IosAdaptiveViewportObserver`, `UIApplicationSupportsMultipleScenes` | Unreleased foldable iPhone hardware, multi-scene safe-edge & Release AOT validation |
| `G065.04.03` | **watchOS** END hardware & simulator (`T03`) | `Kanakkupilla.Companion.WatchOS` SwiftUI (`watchsimulator` `0` errors) + `ICompanionExperienceService` | Full iPhone↔Watch connectivity, complications, AOD battery/privacy & physical Apple Watch hardware |
| `G065.04.04` | **Wear OS** END hardware & emulator (`T04`) | Portable wrist contracts + privacy-masked `DeviceContinuityEnvelope` | Wear OS emulator & round/rect physical watch journeys |
| `G065.04.05` | **visionOS** END hardware & simulator (`T05`) | `Kanakkupilla.Spatial.VisionOS` SwiftUI (`xrsimulator` `0` errors) + `SpatialWindowRadius` | Multi-window spatial workspace, ambient glass, gaze/pinch & Apple Vision Pro hardware |
| `G065.04.06` | **Android XR** END hardware & emulator (`T06`) | `AndroidXrSpatialAdapter` + `Spatial` `AdaptiveLayoutPolicy` classification (`UI.Tests`) | Android XR emulator/headset spatial multi-panel & companion eyewear hardware journeys |

---

## 3. Non-Negotiable Governance Continuity

- **Honest Checklist Accounting:** None of the `8` `v2-D1` items are marked `[x]` without genuine verification; they remain `[ ]` (`v2 Roadmap · Decision D1`) alongside `65` v1 open items (`1,049 total / 976 [x] / 73 [ ]`).
- **Figma `MQZMwj40dCqJ507jWyczeQ` Sync:** Extended foldable/watch/spatial frames on `03 · Mobile & Tablet` remain documented under `v2 Roadmap` on `06 · Visual Checklist` and `07 · Requirement Register`.
