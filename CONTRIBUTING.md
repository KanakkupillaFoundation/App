# Contributing to Kanakkupilla

Thank you for helping improve Kanakkupilla. The App repository is the public open-source home for the Avalonia application.

## Repository Boundaries

- App code, tests, public docs, and release scripts belong in this repository.
- Server, Website, Tools, Requirements, signing keys, credentials, and private operational notes do not belong in this repository.
- If private requirements need to become public work, convert them into public-safe issues or documentation first.

## Prerequisites

- Central .NET SDK `10.0.401` and workload set `10.0.401.1`, projected by `global.json` with existing host paths
- Android SDK Platform 36, Build Tools 36.0.0, and JDK 17 for Android work
- The pinned Apple tuple in `eng/apple-toolchain.json` and `docs/platforms/apple-toolchain.md`; local availability and compatibility remain separate gates
- macOS for iOS/iPadOS builds
- Python 3 for package-verification tests

## Local Setup

Supply the explicit admitted Framework root, selected absolute SDK executable and native/host
operands described in `docs/contributing/development.md`. The canonical prepared-SDK policy owns
each fresh feed/cache and command phase. Provisioning a local SDK does not admit the owned Core
source graph, native outputs or platform tuple.

For optional local provisioning, run `scripts/dev/bootstrap-dotnet.sh --install-dir /absolute/user-selected/dotnet`.
This installs the pinned SDK and restores workloads in that explicitly selected directory.
Otherwise select an existing owner-admitted SDK; shared installations remain their owner's operation.
Provisioning does not replace the canonical prepared feed/cache policy or establish source,
native-output or toolchain readiness.

```bash
scripts/quality/check.sh
```

Run gates only after their source/toolchain/native prerequisites are accepted. This guide records
source conventions and commands; it does not assert that tests or platform builds have run.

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

## Architecture Expectations

- Keep domain rules in `Domain`.
- Keep use cases, DTOs, validation, and platform abstraction interfaces in `Application`.
- Keep persistence, local storage, export, encryption, and shared infrastructure adapters in `Infrastructure`.
- Co-locate views, view models and direct presentation in `UI/Features/<Feature>`; keep root navigation/composition in `Shell`, cross-feature choices/base models in `Presentation`, and dictionaries/host loaders in `Localization`.
- Preserve public namespaces, assemblies, `x:Class`, `x:DataType`, typed commands and existing logical resource URLs. The retained `Views/MainView` owns native root/lifecycle attachment.
- Use genuine cohesive `Features/<Feature>` subsets within Domain/Application/Infrastructure; keep cross-feature ports/policy, DI, repositories, path/key storage and generated data in their named roles.
- Categorize the five existing test projects as shown without dropping cases or splitting their identities. Infrastructure.Tests deliberately retains mixed integration/fake-unit scope; script fixtures stay with their script owner.
- Keep platform heads thin: Android, iOS, and Desktop own composition, startup, packaging, lifecycle, permissions and native services; Platform.Apple retains shared Apple adapters.
- Do not duplicate product behavior per platform.

## Pull Request Checklist

- Build succeeds.
- Tests pass.
- New major behavior includes tests.
- Public documentation is updated when user-facing behavior changes.
- Platform impact is called out for Android, iOS/iPadOS, Windows, and macOS.
- No keys, tokens, private requirements, or generated packages are committed.

## Developer Certificate of Origin

Contributions use the [Developer Certificate of Origin 1.1](https://developercertificate.org/) rather than a contributor license agreement. Sign every commit to certify that you have the right to submit the contribution under this repository's license:

```bash
git commit --signoff
```

The sign-off must use your real name and an email address you are authorized to use. Maintainers may ask contributors to amend commits that lack the `Signed-off-by` trailer.

## Security

Do not open public issues for suspected vulnerabilities. Follow `SECURITY.md`.

## Governance And Decisions

Maintainer authority, decision making, conflicts, and succession follow `GOVERNANCE.md` and
`MAINTAINERS.md`. Changes to trust boundaries, persistence formats, networking, supported platform
baselines, or project dependencies require a new or superseding ADR under
`docs/architecture/decisions/`.
