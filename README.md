# Kanakkupilla (കണക്കുപ്പിള്ള)

**The One Who Does Accounts** — A cross-platform personal finance app built for India.

Kanakkupilla helps you track expenses, manage budgets, plan savings, and stay on top of your finances — all with support for Indian financial conventions (₹, fiscal year April–March, UPI, and more).

## Tech Stack

| Layer | Technology |
|-------|------------|
| **Framework** | .NET 10 |
| **UI** | Avalonia UI 11.3 + FluentAvalonia |
| **Architecture** | Clean Architecture (Domain → Application → Infrastructure → UI) |
| **Database** | EF Core + SQLCipher (encrypted SQLite) |
| **MVVM** | CommunityToolkit.Mvvm |
| **Platforms** | Android, iOS |

## Architecture

```
┌─────────────────────────────────────────┐
│  Platform.Android  │  Platform.iOS      │
├─────────────────────────────────────────┤
│                 UI                      │
│      (Views, ViewModels, Controls)      │
├─────────────────────────────────────────┤
│             Application                 │
│        (DTOs, Service Interfaces)       │
├─────────────────────────────────────────┤
│             Infrastructure              │
│    (DbContext, Repositories, Services)  │
├─────────────────────────────────────────┤
│               Domain                    │
│   (Entities, Value Objects, Enums)      │
└─────────────────────────────────────────┘
```

## Project Structure

```
src/
  Kanakkupilla.Domain/              Entities, enums, value objects, interfaces
  Kanakkupilla.Application/         DTOs, service interfaces, platform abstractions
  Kanakkupilla.Infrastructure/      DbContext, repositories, service implementations
  Kanakkupilla.UI/                  Views, ViewModels, controls, styles, navigation
  Kanakkupilla.Platform.Android/    Android entry point + platform services
  Kanakkupilla.Platform.iOS/        iOS entry point + platform services
tests/
  Kanakkupilla.Domain.Tests/
  Kanakkupilla.Application.Tests/
  Kanakkupilla.Infrastructure.Tests/
```

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- **Android:** Android SDK (API level 35+)
- **iOS:** Xcode 16+ (macOS only)

## Build

```bash
# Build all projects
dotnet build

# Build for Android
dotnet build -r android-arm64

# Build for iOS Simulator
dotnet build -r iossimulator-arm64

# Run tests
dotnet test
```

## Color Palette

| Color | Hex | Usage |
|-------|-----|-------|
| Navy | `#1B2A4A` | Primary background |
| Royal Blue | `#2E75B6` | Accent / interactive |
| Gold | `#D4A843` | Highlights |
| Green | `#2D8F4E` | Positive amounts |
| Red | `#C0392B` | Negative amounts |
| Orange | `#E67E22` | Warnings |

## Related Repositories

| Repository | Description |
|------------|-------------|
| [Server](https://github.com/Kanakkupilla/Server) | Backend services, API gateway, AI features |
| [Tools](https://github.com/Kanakkupilla/Tools) | Desktop utilities and background services |
| [Website](https://github.com/Kanakkupilla/Website) | Public website with community roadmap |

## License

All rights reserved.
