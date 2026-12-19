# Visual and behavior reference

**Original post:** [Gaming Focused Desktop – r/desktops](https://www.reddit.com/r/desktops/s/z3bRaxvbXV)  
**Direct post URL:** https://www.reddit.com/r/desktops/comments/1x1h15n/gaming_focused_desktop/

## Design contract

- Recreate the **same look**, not merely a similar widget.
- Idle cases read like physical DVD/game cases standing beside each other: **narrow spines** with near-contiguous spacing.
- Hovered/selected case expands smoothly to display its **front cover** while surrounding spines retain shelf continuity.
- Preserve the original palette, case borders, shelf line, width proportions, placement and hover timing as observed from the image, subject to the user's flat-face and fixed-height preference below.
- The game shelf is a desktop element, not a fullscreen launcher or dashboard.
- Use the linked post as the source of truth; do not use the unrelated game-shelf examples in search results as substitutes.

## Visual changes

1. Open the reference image at its highest available resolution and record the screenshot dimensions.
2. Record case width/height at rest and while expanded, spacing, shelf offset, location on screen, case top/bottom treatment, cover crop, easing and hover duration. Keep estimates clearly labeled until measured.
3. Update the measurement table below and link comparison screenshots in the release checklist. Do not commit someone else's photograph or game cover without permission.
4. Match at least one selected/expanded and one idle state side-by-side. Repeat at 100% and 150% Windows scaling.
5. Cover art must eventually come from the user's game library and SteamGridDB (with API terms respected), not invented screenshots.

## Features described by the author

- Installed game sources: Steam, Epic Games, Xbox.
- Manual executable entries.
- SteamGridDB for cover selection and overrides.
- Desktop integration rather than a heavy foreground launcher.

Source: the author's description in the linked Reddit post. Current implementation and coverage limits are described in the [README](../README.md) and [release checklist](releases/MANUAL_REGRESSION.md).

On 2026-10-11 the user requested flat case faces and equal idle/hover height. Cases and the shelf menu now omit inset edge shading and background gradients, retain a thin outline and exterior contact shadow, and expand only horizontally. At 100% item size both states are 430 units tall, without vertical lift. This deliberately overrides the reference's shaded edges and taller, lifted cover; the artwork editor uses the same face dimensions.

On 2026-11-22 the user replaced the left-hand menu spine with a shelf board under the cases that opens a dropdown instead of expanding, with customizable height, width, background color/image and text. The board and opt-in board styles deliberately depart from the reference, which has no visible board; the case spines, covers, gaps, hover expansion and timing are unchanged, but the cases now sit higher by the board's height.

On 2026-12-18 the user removed the board beneath the cases and moved application commands into each game’s context menu. Case proportions and hover expansion are retained. Board widgets and dragging are unavailable; stored board settings do not affect the displayed shelf. Actual Windows before/after comparison remains pending.

The opt-in Dock (not the Shelf reference above) gained a **Dock Background** selector in 2026-12-19: Transparent, Solid, Mica, Mica Alt, Acrylic, Acrylic Thin, Custom Color and Custom Acrylic, with swatches and conditional custom controls; the selector/sliders update the in-dialog illustrative preview immediately, changes apply to the live Dock on Apply/Save without restart (the existing Settings pattern — Apply previews in memory, Save persists, Cancel rolls back), and legacy `DockFrostedGlass` migrates (true → Mica, false → Solid). Editing a Dock custom color or tint normalizes it to `#RRGGBB`. The opacity slider controls transparency for edited colors. Preview and Save preserve the alpha of untouched `#AARRGGBB` settings. Both Connected and Separated share the material; shape/radius/layout/animations and icon/text rendering are unchanged, and high contrast overrides the choice — the Settings preview and swatches likewise respect high contrast and refresh live if it toggles while Settings is open. Live system blur is unavailable in the Explorer-child layered WPF host (see the [recorded investigation](releases/MANUAL_REGRESSION.md#dock-live-backdrop-investigation-2026-12-19-authorized-desktop-session)), so the Mica/Acrylic options are distinct frozen WPF fallback tints — Custom Acrylic luminosity adjusts that fallback tint/lightness — not live wallpaper blur, and no Windows App SDK dependency was added. Offscreen/background validation is recorded in the [release checklist](releases/MANUAL_REGRESSION.md#dock-background-selector-2026-12-19); actual Windows desktop visual acceptance of all eight materials remains pending.

The opt-in Dock also gained **Launch Animation** options in 2026-12-19: a 12-option selector (Spring Bounce default, Pulse, Ripple, Lift & Glow, Energy Charge, Ignition, Spotlight, Ghost Trail, Elastic Pop, Progress Orbit, Shimmer, None), later expanded with **Aurora — Liquid Morph** and **Aurora — Dissolve** (14 options; existing numeric values unchanged), Speed 0.5–2.0 (default 1.0) for every non-None kind including Aurora, Intensity 0.5–1.5 (default 1.0) only for non-Aurora non-None kinds (hidden for Aurora and None), and Effect color (default `#E11421`) only for Ripple, Lift & Glow, Energy Charge, Ignition, Spotlight, Ghost Trail, Progress Orbit and Shimmer — Settings normalizes color text/picker to `#RRGGBB` (typed alpha ignored, like Dock Background) while Core accepts `#AARRGGBB` and validates (additive schema v1, missing fields default). Both Aurora kinds share persisted Color mode (RGB default, Game icon colors, System accent, Custom colors), Brightness 0.5–1.5 (default 1.0), Glow height 40–140 DIP (default 80, initial 60–100 range), Color movement (Static, Flowing default, Breathing), three custom colors and Liquid Morph's Morph intensity 0.5–1.5 (default 1.0) in place of Intensity; shared ignition is a slight compress plus one damped spring jump, followed by overlapping dock transition and Aurora emergence, ambient flow while the launched window is awaited, a bounded completion fade that runs only when a new fullscreen window is detected, and immediate dock restore without that fade on failure/cancel/the 60 s timeout/suspension (the host LiveDeadline is 60 s plus the fade because it includes the possible fade window, while the watcher itself times out at 60 s). Dissolve uses a lightweight downward translation+opacity fade; Liquid Morph adds bounded whole-dock scale/skew/translation, staggered per-icon melt (selected icon last), soft merging liquid blobs, and falls back to Dissolve only when full WPF GPU acceleration is unavailable without changing the saved kind. The shared ambient layer uses frozen radial-gradient lobes and retained transform/opacity clocks (no real-time blur or per-pixel CPU work); the live overlay is a bounded, click-through, non-activating, non-topmost window positioned from the selected monitor's physical work area/taskbar edge (taskbar top/left/right and auto-hide fallback included), and the Settings preview embeds the same ambient layer. Aurora checks every 200 ms after dispatch is accepted for an application window that has started covering a display since launch. A window that was already open can trigger the completion fade when it goes fullscreen. Existing fullscreen windows are excluded, and the 60 s watcher wait ends at its deadline without the completion fade if no fullscreen window appears. One shared WPF `Presentation/LaunchAnimations` system (native WinUI/Composition not adopted, no Windows App SDK dependency — it cannot reach the Explorer-child host) drives the live Dock and the animated Settings preview identically in Connected and Separated (per-icon kinds add via a definition class + catalog metadata + registry entry without editing the core host/view; scene-level kinds like Aurora also need host/view/presenter wiring): the center preview icon auto-plays on visibility/selection/Replay/reset/relevant edits (~140 ms debounce), Spotlight dims neighbours, Apply updates the live Dock without restart, Save persists, Cancel rolls back and Reset restores the defaults; reduced motion suppresses preview/Replay and high contrast resolves effect/system colors. Launch feedback is per-game (different games may launch simultaneously; duplicate same-game requests and the 2 s repeat suppression remain) under a 15 s watchdog whose late stale completions are reported timed out; Aurora ambient sessions are reference-counted across overlapping launches and stop at their bounded deadline. Offscreen/background validation is recorded in the [release checklist](releases/MANUAL_REGRESSION.md#dock-launch-animation-2026-12-19) and [Aurora section](releases/MANUAL_REGRESSION.md#aurora-launch-animations-2026-12-19); actual Windows desktop per-kind visual/motion acceptance in both styles, multi-monitor/DPI behavior and performance measurement remain explicitly pending.

Left-click and Enter/Space request a validated launch directly. Right-click, the context-menu key and Shift+F10 open game actions, including Play and the artwork editor. Opening the menu does not request a launch; demo cases remain inert.

Launch feedback adds a transient cyan outline, spinner, moving progress line and **Launching…** label inside the selected cover, without changing its height, position or permanent face shading. The cover stays expanded until the request finishes, then briefly shows green **Launch requested** or red **Launch failed**. Reduced-motion settings retain static text and outline. Outside clicks dismiss game actions even when the shelf is an Explorer child. These are user-requested interaction additions; placeholder captures still do not establish final artwork or reference acceptance.

## Reference measurements

Inspection recorded on 2026-10-09: the linked post contains a 19.52-second video (`6y1m9rehweuh1`), with a highest exposed rendition of 1920 × 1036 at 30 fps. No source video, wallpaper or game artwork is redistributed. The recording does not establish the author's Windows scaling or monitor resolution.

| Property | Observation in source pixels | Current implementation / uncertainty |
| --- | --- | --- |
| Idle case | Approximately 50 wide × 430 high; top y≈594, bottom y≈1024 | 50 × 430 device-independent units; source Windows DPI is unknown |
| Expanded case | Approximately 294 wide × 442 high; selected cover at x≈626–920, y≈575–1017 at 3 s | 294 × 430 with the same top/bottom as idle, per user preference |
| Gaps | Approximately 1–2 pixels between idle cases | 2 units |
| Alignment / displacement | Bottom-aligned row; expansion pushes following cases right; no visible tilt | Horizontal layout with animated occupied width; no height change or lift |
| Location / row extent | Row centered horizontally (x≈266–1638 in expanded frame); bottom clearance ≈12; approximately 22 cases | Bottom-centered work-area placement; eight demo cases do not establish full row extent |
| Corners / depth | Nearly square, ≈2 px rounding; dark hairline edges, subtle edge light | 2-unit corners and 1-unit border; flat faces without edge light/shading |
| Artwork | Full cover without a uniform PC/DVD header/footer; full-height spine artwork and vertical title | Aspect-preserving crop/fit, custom spines and derived titles; artwork/palette acceptance pending |
| Shadows / rail | Soft dark case shadows; no distinct thick rail visible at the lower edge | Subtle contact shadow; shadow strength needs final comparison |
| Animation | Width, cover visibility and lift change together; transition ≈0.2–0.3 s by frame inspection | Width and face visibility use 240 ms cubic ease-out with reversal from current values; no vertical motion |
| Idle state | Most cases idle throughout; completely idle row requires locating a transition frame | Full idle-row comparison remains pending |

Pixel estimates have ±2 px edge uncertainty from video compression. Geometry comparison at 100% targets ±2 units for widths, heights and gaps; timing remains provisional. The implementation metrics are in [ShelfMetrics.cs](../src/GameShelf.App/Presentation/ShelfMetrics.cs).

The saved Item size preference uniformly scales the current dimensions, artwork, gaps and the shelf board from 50% to 150%. It defaults to 100%, retaining reference widths and the 240 ms transition with fixed height. Item size is independent of Windows display scaling; changing it does not establish higher-DPI acceptance.

## Recorded comparisons and remaining differences

The original Windows 11 100% comparison changed 49 × 250 spines and 174 × 250 covers to the measured 50 × 430 and 294 × 442 proportions, reduced gaps from 6 to 2 and removed the prominent rail. Retained [baseline](phases/evidence/phase-01/before-evidence.json) and [updated geometry/interaction results](phases/evidence/phase-01/after-evidence.json) record that change. The historical captures below precede the user's flat-face/fixed-height change; current comparisons are recorded in the [release checklist](releases/MANUAL_REGRESSION.md).

| State | Original scaffold | Central Settings implementation |
| --- | --- | --- |
| Idle | [Baseline idle](phases/evidence/phase-01/before-idle.png) | [Owned artwork fixtures](phases/evidence/phase-09/cached-idle.png) |
| Expanded cover | [Baseline hover](phases/evidence/phase-01/before-hover.png) | [Front cover](phases/evidence/phase-09/cached-hover.png) |
| Shelf controls | — | [Quick menu](phases/evidence/phase-09/quick-menu.png) |

These are actual Windows captures with inert placeholders or owned synthetic artwork. They establish geometry and interaction observations. Final comparison still needs permitted authentic/custom cover and spine artwork, source palette/typography, crop and shadow strength, exact easing/fade, full idle-row extent and desktop placement. Generic derived spine titles do not reproduce the reference's individual game logos. Actual 125%/150% and mixed-DPI comparisons, high contrast and reviewer acceptance remain pending in the [release checklist](releases/MANUAL_REGRESSION.md).
