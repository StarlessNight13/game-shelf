# Game Shelf — alternate layout modes (design reference)

**Status:** **Dock is implemented as an opt-in layout; focused Windows background checks pass for pre-Aurora behavior (Aurora Windows background suites remain pending); the default App background suite has a board assertion failure and desktop acceptance remains pending. Carousel remains a specification only.**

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

Linux and Windows Release solution builds (0 warnings/0 errors), Core migration/persistence, Settings background and focused Dock (`--background --dock-only`) background checks pass for pre-Aurora behavior (Aurora Windows background suites remain pending); the default App background suite stops at the known board assertion. The settings navigation uses mode-specific **Shelf options** and **Dock options** pages, with the eight-option **Dock Background** selector (Transparent, Solid, Mica, Mica Alt, Acrylic, Acrylic Thin, Custom Color, Custom Acrylic — frozen WPF fallback tints, not live wallpaper blur and no Windows App SDK dependency, because native backdrop materials cannot reach the Explorer-child layered host). Selector/slider edits update the in-dialog illustrative preview immediately and apply to the live Dock on Apply/Save without restart (Cancel rolls back); the preview/swatches respect high contrast and refresh live if it toggles while Settings is open, and Dock custom fields normalize picker/typed hex to `#RRGGBB` (typed alpha ignored, slider is the sole transparency control; Core/the resolver still accept `#AARRGGBB` in stored/external settings). An offscreen detached WPF harness also passed pixel/performance sanity checks recorded in the [release checklist](../releases/MANUAL_REGRESSION.md#dock-background-selector-2026-12-19) — offscreen/background evidence only, not desktop acceptance. Dock options also expose the 14-option **Launch Animation** selector (Spring Bounce default … Shimmer, None, Aurora — Liquid Morph, Aurora — Dissolve) with conditional Speed/Intensity/Effect color or shared Aurora controls (Color mode, Brightness, Glow height, Color movement, custom colors, Liquid Morph Morph intensity) and an animated shared-host preview/Replay (WPF retained clocks/keyframes; native WinUI/Composition not adopted and no WASDK dependency added, for the same Explorer-child host reason) — see [DOCK-12/DOCK-13](dock.md#acceptance-tracking) and the [release checklist](../releases/MANUAL_REGRESSION.md#dock-launch-animation-2026-12-19) / [Aurora section](../releases/MANUAL_REGRESSION.md#aurora-launch-animations-2026-12-19); real-desktop visual/motion and performance acceptance remain pending. Hosting and actual-desktop acceptance remain pending. Historical Bubble evidence is retained in the [retired specification](action-bubble.md) and release checklist; it does not describe current behavior.

Keep the [Shelf visual reference](../REFERENCE.md) and [release acceptance matrix](../releases/MANUAL_REGRESSION.md) as the acceptance gates.
