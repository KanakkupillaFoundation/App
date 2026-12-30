# Apple Release Toolchain

Kanakkupilla validates Apple builds against one exact toolchain tuple. The machine-readable sources
are `global.json` for .NET and workload versions and `eng/apple-toolchain.json` for Xcode and the
Apple SDK tuple.

## Apple 27 source preparation — 6 October 2026

The shared Framework's `eng/Versions.props` now owns the .NET SDK and workload-set versions;
Kanakkupilla's `global.json` is their checked projection. The current values are SDK `10.0.401` and
workload set `10.0.401.1`. Microsoft's [Apple workload release](https://github.com/dotnet/macios/releases/tag/dotnet-10.0.1xx-xcode27.0-10722)
specifies iOS and macOS manifests `27.0.10722` and requires Xcode 27.0.

Apple's [system requirements](https://developer.apple.com/xcode/system-requirements) list stable
Xcode 27 with macOS 26.6 or later. Later Xcode prereleases are not selected by this tuple. The official
[runner image inventory](https://raw.githubusercontent.com/actions/runner-images/main/images/macos/xcode-27-arm64-Readme.md)
lists Xcode `27.0` build `27A266a`, `/Applications/Xcode_27.app` and its `Xcode_27.0.app` symlink,
the `iphonesimulator27.0` SDK and an iPhone 18 Pro simulator. The `xcode-27` hosted runner is
[Public Preview](https://github.com/actions/runner-images/issues/14404); that runner qualification
does not turn the selected stable Xcode into a beta or establish a successful Kanakkupilla build.

Apple's [simulator catalog](https://devimages-cdn.apple.com/downloads/xcode/simulators/index2.dvtdownloadableindex)
publishes the stable iOS `27.0` simulator runtime as build `24A434`. Its `24A430` SDK mapping is
explicitly labeled `iphoneos27.0`; that catalog mapping alone does not identify the simulator SDK.
The simulator build `24A430` is now separately source-admitted from the named installed
`iPhoneSimulator.sdk/SDKSettings.plist` (`CanonicalName=iphonesimulator27.0`, `Version=27.0`)
and the same SDK's `System/Library/CoreServices/SystemVersion.plist`
(`ProductVersion=27.0`, `ProductBuildVersion=24A430`). This is a direct simulator-SDK association,
not a device SDK or runtime-build substitution.

The local bundle observed on 6 October is `/Applications/Xcode-26.1.app`; its folder name is
historical. `Contents/version.plist` advertises `27.0` / `27A266a`, while the distinct
`Info.plist` build-tool field is `DTXcodeBuild=27A266`. The metadata-only local selection is
`/Applications/Xcode-26.1.app/Contents/Developer`; the official hosted alias below is unchanged.
The named `/Library/Developer/CoreSimulator/Profiles/DeviceTypes/iPhone 18 Pro.simdevicetype/Contents/Info.plist`
supplies `CFBundleIdentifier=com.apple.CoreSimulator.SimDeviceType.iPhone-18-Pro`. Its
`Contents/Resources/profile.plist` declares minimum runtime `27.0`, model `iPhone19,2` and
`arm64` / `x86_64`. These are static installed primary metadata facts. They do not establish
an available simulator runtime/device, vendor-signature validation, a tool-query pass or a smoke pass.

The source tuple and workflow select the target configuration below. Both literal metadata
operands have finite installed-primary source admission. The four files must remain coherently
source-reviewed and recaptured; source configuration alone does not establish toolchain
compatibility or a successful build. The schema, exact validator and disposable smoke
implementation stay intact.

### Target configuration after final metadata admission

| Component | Exact target |
| --- | --- |
| Hosted runner | `xcode-27` (Public Preview image; stable selected Xcode) |
| Xcode | `27.0` (`27A266a`) |
| Hosted developer directory | `/Applications/Xcode_27.0.app/Contents/Developer` |
| iOS simulator SDK build | `24A430` |
| iOS simulator runtime | `27.0` (`24A434`) |
| Smoke device type identifier | `com.apple.CoreSimulator.SimDeviceType.iPhone-18-Pro` |
| .NET iOS and macOS manifests | `27.0.10722` |

All handwritten mechanisms and known substitutions are reviewed before the first coding closure.
Private preparation does not close G063.02.04. Root admitted the two values above solely as
installed-primary source data. Different literal review and coherent source recapture are required
for every four-file update. No source admission substitutes for actual toolchain validation.
The six planned `xcodebuild` / `xcrun` metadata queries remain held until handwritten
coding closes; they do not boot a simulator, launch an app or run the old tuple validator as a
collector. Their real version, SDK, runtime and device-type results must agree with the source
tuple before later Apple execution. Apple 27 workload compatibility, build, signature, simulator,
smoke and distribution acceptance remain separate pending work.

## Retained pre-migration tuple

| Component | Version |
| --- | --- |
| GitHub runner | `macos-26` (Apple silicon) |
| .NET SDK at the original tuple capture | `10.0.302` |
| .NET workload set at the original tuple capture | `10.0.302.0` |
| .NET iOS manifest | `26.5.10301` |
| .NET macOS manifest | `26.5.10301` |
| Xcode | `26.6` (`17F113`) |
| iOS simulator SDK build | `23F81a` |
| iOS simulator runtime | `26.5` (`23F77`) |
| CI launch device | iPhone 17 Pro |
| Simulator runtime identifier | `iossimulator-arm64` |

`global.json` disables SDK roll-forward. This is intentional: changing the shared SDK, workload set, Xcode,
or SDK build requires an explicit pull request and a new clean Release validation.

## Local Setup

Select the explicit owner-admitted SDK host, including a shared installation when its owner
has admitted it. The selected host's pinned SDK/workloads must be admitted before validation:

```bash
export DOTNET_EXE="/absolute/owner-admitted/dotnet/dotnet"
export DOTNET_ROOT="$(dirname "$DOTNET_EXE")"
export PATH="$DOTNET_ROOT:$PATH"
```

The optional provisioner is opt-in: `scripts/dev/bootstrap-dotnet.sh --install-dir
/absolute/user-selected/dotnet` installs the pinned SDK and restores workloads in the chosen
directory. Provisioning the shared managed installation remains its owner's operation.

After complete Apple 27 metadata and source admission, select the authenticated Xcode 27.0
using `DEVELOPER_DIR`. The hosted alias is `/Applications/Xcode_27.0.app/Contents/Developer`.
Bundle names can differ between local machines, so the validator checks the selected Xcode's
actual version and build rather than assuming the hosted-runner path:

```bash
scripts/release/apple/validate-toolchain.sh
```

## Simulator Release

```bash
dotnet restore src/Kanakkupilla.Platform.iOS/Kanakkupilla.Platform.iOS.csproj \
  --runtime iossimulator-arm64
dotnet build src/Kanakkupilla.Platform.iOS/Kanakkupilla.Platform.iOS.csproj \
  --framework net10.0-ios \
  --configuration Release \
  --runtime iossimulator-arm64 \
  --no-restore \
  -m:1 \
  /nodeReuse:false \
  -p:AotCompileMaxDegreeOfParallelism=1
scripts/release/apple/validate-simulator-app.sh \
  src/Kanakkupilla.Platform.iOS/bin/Release/net10.0-ios/iossimulator-arm64/Kanakkupilla.Platform.iOS.app
scripts/release/apple/smoke-simulator-app.sh \
  src/Kanakkupilla.Platform.iOS/bin/Release/net10.0-ios/iossimulator-arm64/Kanakkupilla.Platform.iOS.app
```

The Release project fixes AOT concurrency at one worker. LLVM optimization for the shared AOT image
and large framework assemblies has a high peak-memory footprint; serial execution avoids intermittent
native-compiler exits on local and hosted builders without changing the generated app semantics.

The validator checks the bundle identifier, shared version/build metadata, minimum OS, simulator
platform, strict deep code signature, arm64 executable, bundle size, and executable SHA-256.
The smoke gate then creates a disposable pinned iPhone simulator, boots it, installs the app, verifies
that its process survives launch stabilization, and deletes the simulator. This runtime check catches
native-link or code-signing failures that static signature validation cannot detect.

Never reuse Apple native intermediates after an AOT/link build is interrupted or exhausts disk space.
Delete only that target's generated `bin` and `obj` directories, restore, and rebuild from a clean
state before accepting the artifact. A bundle assembled from contaminated intermediates can pass
`codesign --verify` but still be rejected by the simulator kernel.

The simulator gate does not replace a distribution-signed device archive. App Store signing,
notarization/upload validation, thinning, and physical-device acceptance remain release gates.

## macOS Native Release

```bash
DOTNET="$DOTNET_EXE" scripts/release/desktop/build-macos-app.sh osx-arm64
scripts/release/desktop/validate-macos-app.sh \
  artifacts/desktop/macos/osx-arm64/Kanakkupilla.app osx-arm64
```

This builds the native `net10.0-macos` host, embeds the shared Apple notification adapter, creates
the signed app-bundle layout, and validates its identity, deployment baseline, architecture, and
signature. Local ad-hoc signing proves bundle integrity only; Developer ID signing, notarization,
stapling, and Gatekeeper acceptance remain production distribution gates.

## CI

The coherently admitted Apple 27 workflow selects the `xcode-27` Public Preview hosted image and
stable Xcode 27.0 explicitly for both Release jobs. Native validators and the pinned disposable
smoke remain unchanged; the iOS notice check retains
`--source-components packaging/licenses/shared-source-components.json`. The owned Framework/feed
and native graph must also be admitted before execution. A source workflow or earlier native
artifact does not establish Apple 27 build, signature, simulator or distribution acceptance.
