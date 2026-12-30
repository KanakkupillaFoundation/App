# Responsive UI Rules

Kanakkupilla should adapt by display size and input mode, not by duplicating product behavior per platform.

## Breakpoint Intent

- Phone: single-column, touch-first, bottom navigation.
- Tablet/iPad: split views where useful, wider forms, large touch targets.
- Desktop: resizable windows, denser layouts, keyboard and pointer affordances.

Current shared breakpoints are defined in `AdaptiveLayoutPolicy`:

- 600 DIP: multi-column content becomes available.
- 720 DIP: list-and-detail workspaces, including Assets, Net Worth, Transactions (`TransactionListView.ApplyViewportProfile`), and Reports (`ReportsView.ApplyViewportProfile`), use side-by-side / foldable dual-pane geometry (`AdaptiveLayoutPolicy.GetFoldablePaneWidths`).
- 840 DIP: the shell moves from bottom navigation to a navigation rail.

Non-financial continuity geometry (`ViewportGeometry` / `DeviceContinuityEnvelope`, validated via `MultiDeviceContinuityState.Shared`) flows from Android `MainActivity` configuration/saved-state lifecycle and iOS `IosAdaptiveViewportObserver` (`UIScene` / `PreferredContentSizeCategory`) without storing secrets or financial state; see the [Multi-Device Decision Matrix](../platforms/multi-device-decision-matrix.md).

## Implementation Rules

- Use shared Avalonia views and view models by default.
- Use platform-specific AXAML only when the host requires an OS-specific surface.
- Keep display-size logic in UI services, styles, or controls.
- Keep platform API logic behind Application interfaces.
- Do not fork feature workflows per platform.
- Let page content honor the operating system's text scale and reflow vertically without overlap.
- Keep fixed navigation labels fully named for accessibility. At extreme text scales, fit only those
  constrained labels down to their available slot instead of clipping or showing an ellipsis.
