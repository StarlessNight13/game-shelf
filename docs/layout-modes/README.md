# Game Shelf — alternate layout modes (design reference)

**Status:** **Dock is implemented as an opt-in layout; focused Windows background checks pass; the default App background suite has a board assertion failure and desktop acceptance remains pending. Carousel remains a specification only.**

**Owner decision: 2026-11-16.** The existing **Shelf** stays supported and remains the default. Alternative layouts are different interface structures and interaction models, **not palette/theme skins**.

| Mode | Structure | Activation | Reference |
| --- | --- | --- | --- |
| **Shelf** (existing) | Vertical physical DVD spines, widening to front covers | Current validated click/keyboard launch | [Existing visual contract](../REFERENCE.md) |
| **Dock** (opt-in) | Horizontal desktop dock of game icons | Pointer proximity magnifies to **225%**, with spring motion and outward neighbor movement; click launches | [Implementation plan](dock.md) · [Build UI reference](https://buildui.com/recipes/magnified-dock) |
| **Carousel** (planned) | Center-dominant layered landscape artwork cards, side cards behind and faded | Navigate focus; activate centered game | [Spec](carousel.md) · [image](images/carousel.svg) |

## Visual references

The vector compositions below are **new layout diagrams**, not screenshots of the running app. Their artwork and game titles are fictional. Layout, overlap, position, and interaction are the intended design cues. Do not treat the placeholder art, wallpaper, colors, or title styles as final acceptance.


[Dock's current appearance and motion reference is Build UI's Magnified Dock](https://buildui.com/recipes/magnified-dock). The [implementation plan](dock.md) records the confirmed 225% target and integration sequence. The older [Dock diagram](images/dock.svg) is historical; its 120% caption is superseded.

[![Carousel reference](images/carousel.svg)](carousel.md)

## Shared product contract for future implementation

1. Add a **Layout mode** selector to central Settings → Appearance (or an equivalent clearly labeled page) with **Shelf / Dock / Carousel**. A layout is a full view mode, not a color variant. Preserve **Shelf** as the default for existing and new users unless explicitly changed.
2. Save the selected layout in existing per-user preferences, and restore it on restart. Migration from older settings must select Shelf without disrupting existing preferences. Settings should provide a meaningful visual preview and mode-specific options without mixing incompatible settings.
3. Use **one active layout** at a time. Do not create two extra permanently resident launchers. Reuse the same installed/manual library, ordering/visibility, artwork cache, game metadata, and validated launch service as Shelf. Do not derive launch commands from images or titles.
4. Preserve desktop hosting: behave as an Explorer desktop element, remain behind normal windows, hide/pause for fullscreen on the selected monitor and resume safely. Keep preview fallback, tray controls, monitor selection and DPI handling. Modes must avoid intercepting clicks over unrelated desktop icons.
5. Keep settings, management, refresh, accessibility labels, and context actions reachable even when a layout has no visible menu spine. Keyboard navigation, focus indicators, high contrast, and reduced-motion support are required.
6. Respect work-area bounds (including taskbar) and multi-monitor changes. Clamp user-adjusted positions so active controls stay reachable; handle small displays and large libraries without clipping.
7. Reserve modest CPU/GPU budgets. Use event-driven animation, stop motion when obscured/fullscreen, virtualize or page large libraries when needed, and avoid constant background polling.
8. Artwork selection should use the same cache: Dock favor square icons where available, with a deterministic crop/placeholder fallback from existing art; Carousel uses wider artwork when available, with safe crop/fit for portrait assets. Do not introduce unlicensed bundled covers.

## Implementation and review boundaries

Dock reuses shared discovery, artwork, launch validation, hosting and settings services. Carousel remains planned. Action Bubble was removed; saved selections (numeric value 1) fall back to Shelf while preserving other preferences. Dock and Carousel retain their persisted values 2 and 3.

Windows Release build, Core migration, Settings background and focused Dock view checks previously passed; the App background suite stops at the known board assertion. The settings navigation now uses mode-specific **Shelf options** and **Dock options** pages, with the Dock tray's frosted-glass finish, and those latest UI changes await Windows checks. Hosting and actual-desktop acceptance remain pending. Historical Bubble evidence is retained in the [retired specification](action-bubble.md) and release checklist; it does not describe current behavior.

Keep the [Shelf visual reference](../REFERENCE.md) and [release acceptance matrix](../releases/MANUAL_REGRESSION.md) as the acceptance gates.
