# Game Shelf — alternate layout modes (design reference)

**Status: approved design direction / specification only. Not implemented.**  
**Owner decision: 2026-11-16.** The existing **Shelf** stays supported and remains the default. Three radically different, opt-in layouts are planned. These are different interface structures and interaction models, **not palette/theme skins**.

| Mode | Structure | Activation | Reference |
| --- | --- | --- | --- |
| **Shelf** (existing) | Vertical physical DVD spines, widening to front covers | Current validated click/keyboard launch | [Existing visual contract](../REFERENCE.md) |
| **Action Bubble** (planned) | Draggable floating circular button with a radial ring of game icons | Single click game icon shows label; **double-click launches** | [Spec](action-bubble.md) · [image](images/action-bubble.svg) |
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

This documentation does **not** add the mode selector or views to the executable. Implement them as separately testable UI components over shared services, one mode at a time, with the existing Shelf regression suite remaining green. A future task should verify animation, drag/resize, hit-testing, monitor changes, preview/Desktop hosting, 100%/125%/150% DPI, Windows 10/11, fullscreen behavior, input, reduced motion, and launch validation. Any ambiguous gestures or layout parameters not explicitly chosen in the individual spec remain adjustable design choices, not shipped behavior.

Keep the [Shelf-specific visual reference](../REFERENCE.md) and [release acceptance matrix](../releases/MANUAL_REGRESSION.md) intact. Add mode-specific desktop captures and acceptance evidence before calling new layouts complete.
