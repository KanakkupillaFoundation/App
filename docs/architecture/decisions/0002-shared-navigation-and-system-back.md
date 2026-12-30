# ADR 0002: Shared Navigation And System Back

- Status: Accepted
- Date: 2026-07-19
- Owners: App maintainers

## Context

Kanakkupilla has one product surface across phone, tablet, and desktop hosts. Recreating navigation
state in each native host would produce inconsistent Back behavior, duplicate feature logic, and
make adaptive layouts harder to preserve. Mobile system Back must still follow platform behavior,
including Android predictive Back, while desktop and tablet layouts may expose different controls.

## Decision

- `Kanakkupilla.UI` owns route creation, current view-model state, and a shared navigation history.
- Product view models navigate through `INavigationService`; they do not call Android, UIKit,
  AppKit, or Win32 navigation APIs.
- Platform hosts forward native Back requests to `IBackNavigationHandler`. The shared service pops
  one prior route when possible and reports whether it handled the request.
- A form or destructive workflow may intercept Back only through an explicit shared leave/confirm
  contract. A platform host must not silently discard shared state.
- Bottom navigation, a navigation rail, and desktop controls are presentations of the same route
  model. Changing width must not create a second navigation stack.
- Future deep links resolve to typed shared routes after startup, database, and app-lock gates have
  completed. Deep links may not bypass authorization or inject platform-specific product logic.
- Native predictive or interactive transition visuals remain host responsibilities, but the final
  commit/pop decision remains consistent with shared history.

## Consequences

- Shared route behavior can be unit-tested without a device.
- Every native host must connect its system Back/lifecycle entry point to the shared handler.
- Multi-window support will require one navigation scope per window instead of a process-global
  stack.
- New workflows must include forward, Back, cancellation, process-death, and resize acceptance.

## Verification

- UI tests cover route history and state restoration.
- Android runtime evidence covers system Back and must be extended to predictive gestures and the
  complete cross-screen matrix.
- iOS/iPadOS, macOS, and Windows release evidence must cover their native dismissal, keyboard, and
  window-navigation conventions.
