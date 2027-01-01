# Kanakkupilla (കണക്കുപ്പിള്ള)

**The One Who Does Accounts** — a cross-platform personal finance app built for India.

Kanakkupilla helps you track expenses, manage budgets, plan savings, and stay on top of your finances — all with support for Indian financial conventions (₹, fiscal year April–March, UPI, and more).

## Status

Kanakkupilla App is an open-source (`MIT`), local-first Avalonia application. Kanakkupilla Website (`KanakkupillaFoundation/Website`, `Apache-2.0` Next.js `16.5.3` showcase) is also open-source, while Kanakkupilla Server and Tools (`KanakkupillaFoundation/{Server,Tools}`) remain strictly private; none of those companion repositories are required to build, test, or use the offline App.

Official platform support starts at:

| Platform | Baseline |
| --- | --- |
| Android | Android 12 / API 31 |
| iOS | iOS 18 |
| iPadOS | iPadOS 18 |
| Windows | Windows 10 22H2 |
| macOS | macOS 14 Sonoma |

The offline goal workflow provides optional localized name/icon examples, explicit manual opening
progress, immutable linked contribution evidence, append-only target revisions, and transparent
linear required-pace arithmetic. It never infers progress from account or asset balances and does
not create transactions, transfers, forecasts, or advice from a template.

The optional [ExchangeRate-API integration](docs/architecture/decisions/0038-optional-cached-exchange-rates.md)
uses a user-owned replaceable key and is disabled by default. One shared, dated cache supplies current
indicative conversions; manual rates and all local workflows remain available offline. Provider
updates do not rewrite financial records. Platform acceptance remains pending in the current release
record; this source description is not a release-readiness claim.

The optional [service connection foundation](docs/architecture/decisions/0039-optional-gateway-capability-connections.md)
is separate from exchange rates and disabled by default. An explicit connection check sends one
authenticated HTTPS capability request to an owner-configured gateway, with no financial records.
Saving settings starts no request; local workflows need neither connection. This foundation adds
no inference, synchronization, model weights or downloads. Its source implementation and security
boundaries require final automated and platform acceptance before release claims.

## Tech Stack

| Layer | Technology |
|-------|------------|
| **Framework** | .NET 10 |
| **UI** | Avalonia UI 12.1 + FluentAvalonia |
| **Architecture** | Domain invariants, Application ports/use cases, Infrastructure adapters, UI presentation; platform heads compose |
| **Database** | EF Core + SQLCipher (encrypted SQLite) |
| **MVVM** | CommunityToolkit.Mvvm |
| **Platforms** | Android, iOS, iPadOS, Windows, macOS |

## Architecture

The eight project identities remain stable. `Domain` owns financial invariants and interfaces;
`Application` uses those invariants and declares host/persistence ports. `Infrastructure`
implements those ports. `UI` consumes Domain/Application presentation contracts; the platform
heads compose Infrastructure and UI with native adapters, rather than making UI depend on
Infrastructure. `Platform.iOS` and the macOS target in `Platform.Desktop` reuse narrowly scoped
native adapters from `Platform.Apple`; Android does not depend on that project.

## Project Structure

```text
src/
  Kanakkupilla.Domain/              Invariants/entities; cohesive Features/<Feature> subset
  Kanakkupilla.Application/         Use cases/DTOs; cross-feature ports stay Interfaces/Services
  Kanakkupilla.Infrastructure/      Adapters/persistence; Data/Repositories/DI stay named
  Kanakkupilla.UI/
    Features/<Feature>/            View, view model and direct feature presentation together
    Shell/                         Dashboard/navigation/composition and typed ViewLocator
    Presentation/                  Cross-feature base and accessible choice models
    Localization/                  Compiled dictionaries and host localization loaders
    Views/                         Retained MainView native root
    Controls/ Styles/ Assets/      Reusable controls, app theme and owned assets
  Kanakkupilla.Platform.Apple/      Shared iOS/macOS native adapters
  Kanakkupilla.Platform.Android/    Android entry point + platform services
  Kanakkupilla.Platform.iOS/        iOS/iPadOS entry point + platform services
  Kanakkupilla.Platform.Desktop/    Windows/macOS entry point + platform services
tests/
  architecture/Kanakkupilla.Architecture.Tests/
  unit/Kanakkupilla.Domain.Tests/
  unit/Kanakkupilla.Application.Tests/
  integration/Kanakkupilla.Infrastructure.Tests/
  ui/Kanakkupilla.UI.Tests/
```

Physical co-location preserves assemblies, namespaces, compiled bindings and storage IDs.
Explicit `AvaloniaXaml` Link metadata retains the existing `Views/...` and `Strings/...`
compiled resource URLs. New physical ownership is not a new resource URI convention.
Infrastructure.Tests is an existing mixed adapter project: real storage integration and fake/unit
cases remain together. Script-side Python fixtures stay with their owning script; no empty
contract/helper test projects are introduced. The initial inner-layer feature subset is bounded:
cross-feature policy/ports, DI, repositories, database migrations and generated models stay named.

## Prerequisites

- [.NET SDK 10.0.401](https://dotnet.microsoft.com/download/dotnet/10.0), with central workload set `10.0.401.1`; `global.json` selects the running SDK host (`$host$`) and disables roll-forward
- **Android:** JDK 17, Android SDK Platform 36, and Build Tools 36.0.0 (the app supports API 31+)
- **iOS/iPadOS:** the current guarded Xcode 27.0 (build 27A266a) tuple is in `eng/apple-toolchain.json`; selected Apple metadata is admitted, while build/package/runtime compatibility remains pending (macOS only; see `docs/platforms/apple-toolchain.md`)
- **Validation scripts:** Python 3

## Build

Use an explicit absolute owner-admitted Framework root, selected SDK executable, matching host
RID and admitted native run root. The current scripts mint typed canonical prepared-SDK phases;
the shared owner controls the owned Core feed, fresh cache, command lifetime and evaluated output
identity. Select the owner-admitted SDK with an explicit absolute `DOTNET_EXE`; a shared
installation remains under its owner's provisioning authority. The optional provisioning helper
requires `--install-dir /absolute/user-selected/dotnet` and installs the pinned SDK/workloads only
when explicitly invoked. SDK selection does not permit reuse of a closed phase's feed/cache or
activation of unreviewed native output.

The owned SQLitePCLRaw.Core source derives from upstream 3.0.5 and builds exact custom package
`3.0.6-innvt.owned2`; it requires the canonical owned feed/configuration and admitted source
identity. Public NuGet fallback does not satisfy that boundary. Source adoption is not a claim
that a feed, native binary, restored graph or public source release is ready.

After those operands and final execution prerequisites are admitted:

```bash
scripts/quality/check-core.sh
scripts/dev/run-desktop.sh
```

See `docs/contributing/development.md` for current caller operands and focused commands. Native
commands are thin shared entrypoints: supply the explicit Framework root and a fresh admitted
native run root/toolchain. Android retains API 31, four ABIs and 16 KiB alignment requirements.
No live-native overwrite or obsolete SQLCipher source fetch is implied. Current CI still requires
an authentic owner repository/full commit; no invented repository/ref or runnable-CI claim is made.
SDK, generation, test, platform and release acceptance remain final validation gates.

## Android Publication

Android releases are managed from this repository through GitHub Actions.

- `.github/workflows/ci.yml` runs the complete cross-platform core quality gate.
- `.github/workflows/android-ci.yml` builds and validates Android Release packages.
- `.github/workflows/android-publish.yml` publishes a signed AAB to Google Play tracks from either manual dispatch or the `play-internal`, `play-alpha`, `play-beta`, and `play-production` stage branches.
- `scripts/release/android/` contains the version, build, validation, and Google Play edit helpers used by CI.
- `docs/android-publication-branching.md` documents the branch promotion model, environment setup, and required credentials.

Required GitHub secrets:

- `ANDROID_KEYSTORE_BASE64`
- `ANDROID_KEYSTORE_ALIAS`
- `ANDROID_KEYSTORE_STORE_PASS`
- `ANDROID_KEYSTORE_KEY_PASS`
- `GOOGLE_PLAY_SERVICE_ACCOUNT_JSON`

## Color Palette

| Color | Hex | Usage |
|-------|-----|-------|
| Ink | `#1A1A18` | Brand ink and dark surfaces |
| Cream | `#FFFCF2` | Light surfaces |
| Gold | `#D8A220` | Brand accents and highlights |
| Green | `#2D8F4E` | Positive amounts |
| Red | `#C0392B` | Negative amounts |
| Orange | `#E67E22` | Warnings |

The shared [color tokens](src/Kanakkupilla.UI/Styles/Tokens/ColorTokens.axaml) define the palette;
theme and financial token dictionaries select accessible brushes for each surface.

## Multi-Device, Vector Rendering & Opt-In Offline AI (`Wave 17 Batch 1`)

- **Portable Companion & Spatial Continuity (`ICompanionExperienceService`):** Privacy-masked wrist glance DTOs, uncommitted quick-capture handoff, and separated spatial vs lightweight eyewear workspace contracts (`Kanakkupilla.Application`), wired into native hosts for Android Foldables (`AndroidFoldableWindowHelper`), iOS Multi-Scene (`IosAdaptiveViewportObserver`), Wear OS (`WearOsCompanionAdapter`), Android XR (`AndroidXrSpatialAdapter`), watchOS (`Kanakkupilla.Companion.WatchOS`), and visionOS (`Kanakkupilla.Spatial.VisionOS`).
- **Offline Vector PDF & Indic Shaping (`ISkiaReportPdfRenderer`):** `SkiaHarfBuzzReportPdfRenderer` uses pinned `SkiaSharp` (`4.153.1`) and `HarfBuzzSharp` (`14.2.1.301`) for offline report PDF generation, Indic/Unicode shaping, and frosted-glass preview rendering without changing release package dependencies.
- **Disabled-by-Default Offline AI Opt-In:** `LocalAssistant`, `Reports`, and `StatementReview` expose opt-in, session-cleared `OfflineOnly` `IFinanceAiIntelligenceService` hooks (`ExplicitCloudOptIn = false`) without mutating ledger or review state.

## Related Repositories

| Repository | Visibility | Description |
|------------|------------|-------------|
| [Website](https://github.com/KanakkupillaFoundation/Website) | Public (`Apache-2.0`) | Next.js `16.5.3` standalone showcase & privacy surface (`dev.kanakkupilla.in`) |
| `KanakkupillaFoundation/Server` | Strictly Private | Optional `.NET 10.0.16` API gateway foundation with independent verification and release ownership |
| `KanakkupillaFoundation/Tools` | Strictly Private | Private internal developer & operations utilities |

## Contributing

Read `CONTRIBUTING.md` before opening a pull request. Project authority and succession are defined
in `GOVERNANCE.md` and `MAINTAINERS.md`. Security reports must follow `SECURITY.md`.

The candidate offline release boundary is documented in `docs/product/offline-v1-scope.md`.
Current platform evidence and its limitations are recorded in `docs/platforms/support-matrix.md`.
Published artifact identity and provenance can be checked with `docs/releases/verify-release.md`.

## License

MIT. See `LICENSE`.

Third-party components retain their own licences. Host packages include the reviewed
`dependency-licenses/THIRD-PARTY-NOTICES.txt`; macOS places it under `Contents/Resources`.
The [distribution notice guide](packaging/licenses/README.md) explains the pinned inputs,
offline regeneration and profile coverage. An SPDX inventory complements these full licence
bodies and does not replace them.

Privacy behavior for the offline App is documented in [PRIVACY.md](PRIVACY.md).

Encrypted `.kpbackup` files support disaster recovery. The separate [personal-data JSON export](docs/data/personal-data-export-v1.md) is human-readable, intentionally plaintext, excludes credential material, and is not importable as a backup. PDF/XLSX/CSV [report exports](docs/data/report-exports.md) separate recorded actuals from planned values and are presentation formats, not round-trip imports.

## Public Corresponding Source

The [public-source guide](docs/contributing/public-source.md) describes Kanakkupilla's
thin adapters to the single Innvt Framework exporter/inspector, the genuine App Git
and independently approved Framework source boundaries, and the held coding-readiness
gate. The existing security workflow's commit archive covers the App only. Shared
source integration grants neither hosted acquisition nor platform/release acceptance.
