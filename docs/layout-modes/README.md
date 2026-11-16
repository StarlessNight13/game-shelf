# Game Shelf — alternate layout modes (design reference)

**Status:** **Action Bubble is implemented as an opt-in layout** (automated smoke checks pass on Windows; desktop acceptance pending). **Dock and Carousel remain approved design direction / specification only, not implemented.**

**Owner decision: 2026-11-16.** The existing **Shelf** stays supported and remains the default. Alternative layouts are different interface structures and interaction models, **not palette/theme skins**.

| Mode | Structure | Activation | Reference |
| --- | --- | --- | --- |
| **Shelf** (existing) | Vertical physical DVD spines, widening to front covers | Current validated click/keyboard launch | [Existing visual contract](../REFERENCE.md) |
| **Action Bubble** (implemented, pending Windows acceptance) | Draggable launcher with stationary Circle rings or flat-top Hexagon honeycomb shells; scrollable viewport capped at 640 DIP per dimension | Settings → Appearance, opt-in; hover reveals the ring, click pins it open, click again collapses it, drag beyond the system threshold moves the bubble; single click selects/shows label, double-click launches | [Spec](action-bubble.md) · [image](images/action-bubble.svg) |
| **Dock** (planned) | Horizontal desktop dock of game icons | Hover enlarges icon to **120%** and raises it; click launches | [Spec](dock.md) · [image](images/dock.svg) |
| **Carousel** (planned) | Center-dominant layered landscape artwork cards, side cards behind and faded | Navigate focus; activate centered game | [Spec](carousel.md) · [image](images/carousel.svg) |

## Visual references

The vector compositions below are **new layout diagrams**, not screenshots of the running app. Their artwork and game titles are fictional. Layout, overlap, position, and interaction are the intended design cues. Do not treat the placeholder art, wallpaper, colors, or title styles as final acceptance.

[![Action Bubble reference](images/action-bubble.svg)](action-bubble.md)

[![Dock reference](images/dock.svg)](dock.md)

[![Carousel reference](images/carousel.svg)](carousel.md)

## Shared product contract for future implementation

1. Add a **Layout mode** selector to central Settings → Appearance (or an equivalent clearly labeled page) with **Shelf / Action Bubble / Dock / Carousel**. A layout is a full view mode, not a color variant. Preserve **Shelf** as the default for existing and new users unless explicitly changed.
2. Save the selected layout in existing per-user preferences, and restore it on restart. Migration from older settings must select Shelf without disrupting existing preferences. Settings should provide a meaningful visual preview and mode-specific options without mixing incompatible settings.
3. Use **one active layout** at a time. Do not create three extra permanently resident launchers. Reuse the same installed/manual library, ordering/visibility, artwork cache, game metadata, and validated launch service as Shelf. Do not derive launch commands from images or titles.
4. Preserve desktop hosting: behave as an Explorer desktop element, remain behind normal windows, hide/pause for fullscreen on the selected monitor and resume safely. Keep preview fallback, tray controls, monitor selection and DPI handling. Modes must avoid intercepting clicks over unrelated desktop icons.
5. Keep settings, management, refresh, accessibility labels, and context actions reachable even when a layout has no visible menu spine. Keyboard navigation, focus indicators, high contrast, and reduced-motion support are required.
6. Respect work-area bounds (including taskbar) and multi-monitor changes. Clamp user-adjusted positions so active controls stay reachable; handle small displays and large libraries without clipping.
7. Reserve modest CPU/GPU budgets. Use event-driven animation, stop motion when obscured/fullscreen, virtualize or page large libraries when needed, and avoid constant background polling.
8. Artwork selection should use the same cache: Dock/Bubble favor square icons where available, with a deterministic crop/placeholder fallback from existing art; Carousel uses wider artwork when available, with safe crop/fit for portrait assets. Do not introduce unlicensed bundled covers.

## Implementation and review boundaries

Action Bubble's mode selector (Settings → Appearance, opt-in), view and desktop-host adapters are implemented over shared services; Dock and Carousel are not. Before the stationary-layout change, on 2026-11-16 restore, Release build (zero warnings/errors) and all seven full interactive Windows suites pass. Focused physical desktop checks at 100% cover drag displacement/edge reversal, hover gaps, selection, click pin/collapse and local-disk position restart. Raw evidence remains under `artifacts/bubble-drag-fix/`; see [recorded results and limitations](action-bubble.md). On the tested WSL UNC share, replacement of an existing settings file fails because `File.Replace` is not supported; Windows-local persistence passes. This does not establish a failure on all UNC paths. Windows 10, actual higher/mixed DPI, multi-monitor/negative origins, bubble-specific lifecycle/input matrix, real-game launch and final visual acceptance remain pending. The shared runner's Hosting checks do not include its separate `--desktop` path. Placeholder art and synthetic checks cannot establish final desktop acceptance.

Keep the [Shelf-specific visual reference](../REFERENCE.md) and [release acceptance matrix](../releases/MANUAL_REGRESSION.md) intact. Add mode-specific desktop captures and acceptance evidence before calling new layouts complete.

The stationary-layout revision removes paging, keeps every game reachable through two-axis scrolling, and saves Circle/Hexagon in Settings → Appearance. Targeted geometry/WPF checks and a Settings-only Release check pass; the earlier seven-suite result is historical, not a full regression of this revision. Current captures and limits are recorded in [Action Bubble](action-bubble.md).
