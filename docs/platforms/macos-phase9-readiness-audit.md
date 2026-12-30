# macOS Phase 9 Packaging, Install, Update & Uninstall Readiness Audit

Status: **Wave 20 Static Readiness Audit Only (Runtime Packaging & Visual QA Pending)**  
Figma Source of Truth: `MQZMwj40dCqJ507jWyczeQ` (Phase 1 Human-Approved `2026-12-08`)  
Framework Baseline: Wave 12I (`PublicSource.json` SHA-256 `efa3e611323add626deb628ffaa168d68b0f25f22be58d93ddc8db3bcc6382bc`)

## 1. Audited Desktop Bundle & Metadata Inputs

- **`Directory.Build.props`**: Declares shared `AppDisplayVersion` = `0.2.0` and `AppVersionCode` = `100200000`.
- **`packaging/macos/Info.plist`**: Preserves template placeholders (`CFBundleIdentifier` = `com.kanakkupilla.kanakkupilla`, `CFBundleShortVersionString` = `0.0.0`, `CFBundleVersion` = `0`, `LSMinimumSystemVersion` = `14.0`, `LSMultipleInstancesProhibited` = `true`), verified by `scripts/release/validate-release-metadata.py`.
- **`packaging/macos/Kanakkupilla.entitlements`**: Declares `com.apple.security.cs.allow-jit = true` without App Sandbox (`com.apple.security.app-sandbox` omitted, consistent with non-sandboxed desktop DB/Keychain layout).
- **`scripts/release/desktop/build-macos-app.sh`**: Compiles `Kanakkupilla.Platform.Desktop.csproj` (`DesktopPlatform=macos`, `net10.0-macos`, `osx-arm64` / `osx-x64`) via `scripts/build/framework-sdk-phase.py` and populates `Kanakkupilla.app` (`Contents/MacOS`, `Contents/MonoBundle/Kanakkupilla.dll`, `Contents/Resources/dependency-licenses/THIRD-PARTY-NOTICES.txt`, hardened runtime `--options runtime --timestamp`).
- **`scripts/release/desktop/validate-macos-app.sh`**: Validates `plutil`, `codesign --verify --deep --strict`, hardened runtime + `allow-jit` entitlement presence, exact `THIRD-PARTY-NOTICES.txt` parity, and absence of leaked workstation paths inside the `.app` bundle.

## 2. Software Contracts Wired in Wave 20

1. **Offline Update, Transition Gate, Rollback & Clean Uninstall Planning**:
   - `Kanakkupilla.Application.Interfaces.Lifecycle.IKanakkupillaReleaseLifecycleService` (`KanakkupillaReleaseIdentity`)
   - `Kanakkupilla.Infrastructure.Services.Lifecycle.KanakkupillaReleaseLifecycleService` composing `AppUpdateManifestEvaluator`, `AppLifecycleTransitionCoordinator`, and `AppUninstallPlanner`.
   - Default macOS inventory covers `/Applications/Kanakkupilla.app`, user data under Application Support (`kanakkupilla.db`), optional caches/logs, Keychain service `com.kanakkupilla.desktop`, and preferences domain `com.kanakkupilla.kanakkupilla`.
2. **Design Token & High-Contrast Parity**:
   - `Kanakkupilla.UI.Tokens.KanakkupillaDesignTokenBridge` (`brand-overlay-v1` contrast verified >= 4.5:1 in Light and Dark; Figma variable bridge validated against canonical `Framework/design/tokens.json` SHA-256 `0a3c0b728708e78b3ee6d716e0d1b15b67a8ccc8837afef4282099db9dfad7df`).
   - `Kanakkupilla.UI.Services.HighContrastPresentationPolicyAdapter` delegating to `HighContrastPolicyEvaluator`.
3. **Acquisition-Free Desktop Diagnostic Root**:
   - `Kanakkupilla.Platform.Desktop.Services.DesktopPrivateDiagnosticReadAdapter` wrapping `ExistingOnlyPrivateDiagnosticRootFactory`.

## 3. Open Phase 9A / 9B Sign-Off Items for Coordinator

1. **Version Progression Decision (Phase 9A)**: `Directory.Build.props` currently stands at `0.2.0` (`100200000`), ahead of `0.1.0`. Phase 9A `Install -> Update -> Uninstall` testing should either exercise `0.2.0 -> 0.2.1` (`100200000 -> 100200100`, recommended to keep monotonic SemVer aligned with `Directory.Build.props`) or pass explicit isolated MSBuild property overrides (`-p:AppDisplayVersion=0.1.0 -p:AppVersionCode=100100000` -> `0.1.1` / `100100100`).
2. **`.dmg` Packaging & Signed Release Manifest Generation (Phase 9A)**: `build-macos-app.sh` produces `Kanakkupilla.app` only. `.dmg` creation (`hdiutil` outside restricted sandboxes) and emitting/signing `AppReleaseManifest` JSON payloads remain Phase 9A packaging work.
3. **Live Host Install -> Update -> Uninstall & Notarization (Phase 9A)**: End-to-end execution against `/Applications/Kanakkupilla.app`, SQLCipher DB preservation across upgrades, Keychain `com.kanakkupilla.desktop` continuity, Developer ID signing, and Apple notarization require live Phase 9A macOS host runs.
4. **Visual Polish vs Figma `MQZMwj40dCqJ507jWyczeQ` (Phase 9B)**: Token contrast and role mappings are covered by automated UI tests; side-by-side desktop screenshot visual review remains Phase 9B QA.
