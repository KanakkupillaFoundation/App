# Development Guide

## Build

Before Framework-dependent builds, quality gates, native commands or tests,
export the explicit normalized absolute owner-admitted Framework checkout:

```bash
export InnvtFrameworkRoot="/absolute/admitted/Framework"
```

MSBuild's development path defaults are not exported into Python. Local callers
must authenticate the checkout; command availability alone is not source or
native-output acceptance. CI instead uses the shared local checkout action with
required `INNVT_FRAMEWORK_REPOSITORY` and full40hex `INNVT_FRAMEWORK_COMMIT`
repository variables, an exact clean commit, and the admitted finite source-hash
list. Neither a remote/ref nor runnable CI is claimed before those owner operands
and the separate graph/native/toolchain execution prerequisites are admitted.

The central source tuple is .NET SDK `10.0.401` with workload set `10.0.401.1`.
`global.json` selects only the running SDK host (`$host$`). Select an explicit absolute
owner-admitted SDK executable in `DOTNET_EXE`, including the current shared installation when
provided by its owner. The optional `scripts/dev/bootstrap-dotnet.sh` provisioner requires
`--install-dir /absolute/user-selected/dotnet`; invoking it installs the pinned SDK and restores
workloads in that chosen directory. It does not discover a private registry or replace the
canonical owned-feed/cache policy, and a shared installation remains its owner's operation.

The custom owned SQLitePCLRaw.Core package is `3.0.6-innvt.owned2` from upstream 3.0.5. Its actual
source identity, canonical feed/configuration, admitted native run root and matched host RID are
execution prerequisites; public NuGet fallback is refused. No ready feed, restored production
graph, public source availability or native output is claimed by these source instructions.

For host commands, supply `KANAKKUPILLA_HOST_RID` and `KanakkupillaSqlCipherNativeRoot` alongside
`InnvtFrameworkRoot` and `DOTNET_EXE`. Use the thin typed caller rather than forwarding arbitrary
SDK arguments or borrowing a cache from a completed phase:

```bash
python3 scripts/build/framework-sdk-phase.py build \
  --project src/Kanakkupilla.Platform.Desktop/Kanakkupilla.Platform.Desktop.csproj \
  --configuration Release --runtime-identifier "$KANAKKUPILLA_HOST_RID"
```

When the canonical host-cache selector is admitted, this caller accepts
`--host-cache-root "$HOST_CACHE_ROOT"` for a fresh, separately owned namespace.
An external selection must name an existing normalized absolute ordinary directory
on the consumer's filesystem, physically disjoint from the consumer checkout,
Framework checkout and selected SDK directory. The shared bootstrap validates the
selection; this caller only forwards it before the phase command separator.
Omitting the option keeps the original cache location. No existing cache is moved,
and choosing a directory grants no cache readiness or SDK execution permission.
The selected namespace still needs separate ownership and preparation under the
current source, root, toolchain, graph and coding-gate requirements.

## Physical ownership

UI screens and direct models live together in `Features/<Feature>`; host destination/navigation
composition lives in `Shell`, cross-feature base/choice models in `Presentation`, and compiled
dictionaries plus host loaders in `Localization`. `Views/MainView` remains the native root.
Explicit Link metadata preserves the previous compiled `Views/...` and `Strings/...` URLs.
Namespaces, project/assembly names and domain storage IDs do not follow physical folder moves.

The five test projects retain all existing cases under `tests/architecture`, `tests/unit`,
`tests/integration` and `tests/ui`. Infrastructure.Tests is a mixed adapter-boundary project,
including real storage integration and fake/unit cases. Script-side Python fixtures remain with
the owning script; no empty contract/helpers project is created.

## Test

```bash
scripts/quality/check-core.sh
```

The cross-platform gate runs every test project, verifies formatting, builds the desktop host, and
tests the Android native-alignment verifier. It also rejects unapproved or unsafe financial-
literacy manifest changes. On a fully provisioned macOS release machine,
`scripts/quality/check.sh` adds the complete mobile solution build and whitespace gate.

Financial-literacy changes follow the ownership, citation, localization, and review workflow in
`docs/content/financial-literacy.md`.

UI text follows [localization scope](localization.md); font distribution follows the
[bundled-font notices](bundled-fonts.md).

## Persistence Model

The root `dotnet-tools.json` pins the EF tool. Its restore and compiled-model activation occur
inside one canonical prepared phase, after hand-written coding closes and the generation/native
prerequisites are admitted. Do not restore or activate a local tool against a borrowed phase cache.

The source-only generation entrypoint requires an ordinary disposable copy outside Git, matched
host RID, admitted native run root and explicit Framework root. Supply its declared absolute
`KANAKKUPILLA_DOTNET_EXECUTABLE`, `InnvtOwnedSqliteCoreFeed` and absent fresh `NUGET_PACKAGES`
operands; the shared owner mints the actual command feed/cache.

```bash
scripts/data/update-compiled-model.sh \
  "$DISPOSABLE_SOURCE_COPY" "$KANAKKUPILLA_HOST_RID" \
  "$KanakkupillaSqlCipherNativeRoot" "$InnvtFrameworkRoot"
```

Generated source first goes to `Data/CompiledModels.Generated` for literal independent admission.
The existing `Data/CompiledModels` runtime model is not replaced merely because a generator exits.
Keep the production initialization/model/native guards; final relational tests remain required.

## Android

Requires JDK 17, Android SDK Platform 36, and Build Tools 36.0.0.

Before the native checker or its tests, set `InnvtFrameworkRoot` to the explicit
absolute authenticated Innvt Framework checkout. The local checker command
forwards to its canonical script; there is no legacy or organization-path fallback.

The no-RID Android caller preserves the SDK's default arm64+x64 artifact set; it does not force
one scalar RID to fit an output reader. The two ordinary properties below preserve primary AAB
plus additional APK without property-escape forwarding:

```bash
python3 scripts/build/framework-sdk-phase.py build \
  --project src/Kanakkupilla.Platform.Android/Kanakkupilla.Platform.Android.csproj \
  --target-framework net10.0-android --configuration Release --workload \
  --artifact-profile android-ci --property AndroidKeyStore=false \
  --property AndroidPackageFormat=aab --property AndroidPackageFormats=apk
```

Use the canonical evaluated-output receipt/reader and the native-alignment checker; do not select
a package by filename glob or last-sorted file. The local debug-certificate package is for testing
only. Signed publication remains in the protected workflow described in
`docs/android-publication-branching.md`, with its original signing/notice/source-component guards.
Native production retains explicit fresh run-root/toolchain source, API 31, all four ABIs and
16 KiB alignment prerequisites. SDK/workload/package/runtime acceptance has not run here.

## iOS/iPadOS

Requires macOS and the exact Xcode/.NET iOS tuple in `docs/platforms/apple-toolchain.md`.

The admitted source tuple in `eng/apple-toolchain.json` is Xcode27.0/build27A266a, simulator
SDK24A430 and `com.apple.CoreSimulator.SimDeviceType.iPhone-18-Pro`. The thin Apple CI/macOS
callers preserve these authenticated literals and use fresh prepared phases around the validator.
Source admission proves no local SDK/device availability, workload compatibility or executed
metadata/build/native/runtime result; those stages remain separately gated.

See `docs/platforms/apple-toolchain.md` for bundle validation and CI details.

## Selected local devices

On an Apple Silicon macOS development host, select an existing shared-pool Android emulator
or iOS 27.0 simulator. Use Antigravity IDE (the standing organization IDE standard) or the repository helper scripts below to inspect devices and launch debug builds.
Enter an explicit Android serial or an already booted, available iOS 27.0 simulator UDID from the
shared pool. The launcher rejects Android below API 31 and requires the exact runtime identifier
`com.apple.CoreSimulator.SimRuntime.iOS-27-0`; the iOS/iPadOS deployment minimum remains 18.
Device metadata alone establishes neither shared-pool custody nor permission to build, install
or launch. This launcher does not create, boot, reset or delete simulators. The desktop debug
configuration launches the managed desktop host; mobile packages are launched through Tasks.

The same helper accepts one or more explicit targets from a terminal:

```bash
python3 scripts/dev/run-selected.py --android emulator-5554
python3 scripts/dev/run-selected.py --ios SIMULATOR_UDID
```

These commands build Debug packages and preserve existing app data. The optional `--clean` flag,
and the Tasks entries labeled as erasing selected app data, uninstall this app only from the
specified targets after all requested builds and artifact checks succeed. Use them with disposable
development data. No launcher selects every connected device, and no generated Android activity
class name or first-found APK is assumed. Set the admitted absolute `InnvtFrameworkRoot` and
`DOTNET_EXE`, or pass `--framework-root` and `--dotnet`. The launcher uses the existing canonical
phase caller and reads only the evaluated artifact nominated by that same process's fresh retained
receipt. Missing or mismatched captures refuse before any selected target is erased or installed,
even if an older Development package exists. Android's `android-development` profile captures only
the Debug APK and preserves the SDK's existing arm64/x64 default set; it does not select CI's AAB
output or override either runtime property. iOS keeps `iossimulator-arm64`. Receipt consistency
does not attest immutable package bytes or grant SDK/device custody. SDK resolution runs from the
App repository so its `global.json` applies. Legacy `.vscode/run-all.sh` remains only as an ignored compatibility entry point; prefer Antigravity IDE or `python3 scripts/dev/run-selected.py` with these same explicit arguments.

## Desktop

```bash
scripts/dev/run-desktop.sh
```
