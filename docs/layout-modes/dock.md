# Dock — implementation plan

**Status:** Dock is implemented as an opt-in layout as of 2026-12-19. Independent source review is complete and focused Windows background checks pass; the default App background suite fails a board assertion, and physical acceptance remains pending. The sections below retain the implementation plan and acceptance requirements.

## Current implementation

The view, desktop hosting and application wiring are present, with a dedicated **Dock options** page (shown only while Dock is the selected layout) for display selection, the **Dock Background** selector, tray shadow toggle with an opacity slider when enabled, icon size, horizontal position and bottom offset. **Dock Background** offers Transparent, Solid, Mica, Mica Alt, Acrylic, Acrylic Thin, Custom Color (color + opacity) and Custom Acrylic (tint color + tint opacity + luminosity); options carry visual swatches, customization controls appear only for the relevant custom option, selector/slider edits update the in-dialog illustrative preview immediately, changes apply to the live Dock on Apply/Save without restart (the existing Settings pattern — Apply previews in memory, Save persists, Cancel rolls back), and legacy `DockFrostedGlass` migrates (true → Mica, false → Solid) when no new value is present. For Dock custom color/tint fields the color picker and typed hex are normalized to `#RRGGBB` (typed alpha ignored) so the opacity/tint-opacity slider is the sole transparency control; Core/the resolver still accept `#AARRGGBB` in stored/external settings. Connected and Separated share the same material implementation — only geometry/shadow differ — high contrast overrides the selected material, and the Settings preview/swatches likewise respect high contrast and refresh live if it toggles while Settings is open; icons/text, shape/radius, layout and animations are unaffected (no effect/blur on content). Honest material limit: live wallpaper blur is not available to this Explorer-child layered WPF host — an authorized secondary-display test showed a composition backdrop brush samples only same-parent sibling content (an empty backdrop behind the dock), native WinUI/Composition Mica/Acrylic controllers and `DWMWA_USE_HOSTBACKDROPBRUSH` cannot reach that host, `DwmEnableBlurBehindWindow` is refused for child windows, and the WCA accent policy is ignored on them (see the [recorded investigation](../releases/MANUAL_REGRESSION.md#dock-live-backdrop-investigation-2026-12-19-authorized-desktop-session)). The Mica/Mica Alt/Acrylic/Acrylic Thin options therefore use lightweight frozen WPF fallback materials tuned to look distinct (Mica the former translucent obsidian tint, Mica Alt more opaque/bluer, Acrylic lighter/more transparent, Acrylic Thin lighter still) — not live wallpaper blur, and no Windows App SDK dependency was added. Custom Acrylic luminosity darkens/lightens its fallback tint. The tray shadow defaults off and is omitted while Connected is selected. Proximity targets 225% magnification with outward neighbors; the view includes a rendered overlap guard, bounded realization and overflow, keyboard and menu actions, status and suspension. It uses square crops of cached cover artwork with a fallback. Direct dragging and click bounce are not implemented. Shelf remains the default. These implementation details do not establish visual or motion acceptance; the settings-page reorganization, Dock tray and shadow options still require Windows visual validation.

## Reference and decisions

The [Build UI Magnified Dock](https://buildui.com/recipes/magnified-dock) is the new Dock motion and appearance reference. The user explicitly selected **225% maximum magnification with neighboring icons moving outward**, replacing the previous 120% requirement.

The reference uses pointer distance to icon centers, bottom-origin scaling, spring-smoothed transforms, a reacting rounded background and name tooltips. Starting source constants are 40-pixel icons, 12-pixel gaps, 110-pixel influence distance, 40-pixel neighbor nudge and spring mass/stiffness/damping of 0.1/170/12. Its click demonstration bounces the icon; our click requests a validated launch.

Treat those values as initial WPF DIP tuning values, not proof of identical physical size or spring behavior. Implement in C#/WPF without React, Framer Motion or a web view. Do not copy third-party artwork. Match proportions and motion through actual Windows review.

The [older diagram](images/dock.svg) is historical: its 120% caption and static geometry no longer specify motion. Its fictional images are not acceptance assets. The [shared layout contract](README.md#shared-product-contract-for-future-implementation) still applies. Shelf remains the default with its existing DVD-case geometry; Action Bubble has been removed.

## First-version behavior

- Compact horizontal game icons on a dark rounded tray, centered above the selected monitor's taskbar work area by default. Use rounded-square game images; the reference's white circles are not final artwork.
- Continuous distance-based magnification: center target 2.25×, neighbors progressively smaller and pushed outward. Bottom-center transform origin supplies the rise naturally. Remove the old proposed additional fixed 12-DIP lift.
- Spring motion follows sweeps and reverses from current position/velocity. Leaving returns to rest. No perpetual animation at idle.
- Readable, work-area-clamped title above the hovered or focused icon; accessible name/status available without hovering.
- Click, Enter/Space and menu Play use existing validated launch; demos remain inert. Right-click and Apps/Shift+F10 open actions without launching.
- Shared library ordering/visibility, metadata, artwork changes, refresh/cancel, manual additions and tray commands remain available.
- Horizontal scrolling for large libraries, with visible navigation controls and keyboard access to every entry. No silently dropped entries or indefinitely shrinking icons.
- Empty libraries show a small Settings/add-game affordance and useful text; tray Settings remains reachable.
- Defer direct dragging, vertical docks, auto-hide, running-game indicators, reflections, public spring controls and the reference's repeated click bounce. Existing pending/success/failure/demo feedback takes priority.

## Architecture and integration

The following table records the original integration targets; implementation is present and review remains pending. Keep changes at current service boundaries; avoid a broad layout framework refactor.

| Area | Work |
| --- | --- |
| `Presentation/DockMetrics.cs`, `DockLayout.cs` | Centralize dimensions; calculate stable centers, proximity targets, displacements, scroll extent and full motion envelope. Calculations must be testable without a visible window. |
| `Presentation/DockMotion.cs` | Own spring state, retargeting, settling and suspension, independently of pointer event frequency. |
| `Views/DockView.xaml` / `.xaml.cs` | Tray, icons, title, focus/status, overflow and empty state. Expose game/action/app-command events, artwork updates, preferred size, suspension and interactive bounds. |
| `Hosting/DockDesktopContentView.cs` | Implement existing `IDesktopContentView`; share Explorer attachment, fullscreen detection, desktop-icon exclusions and fallback. |
| `Hosting/WindowsDesktopHost.cs` | Add Dock factory/placement. Audit Bubble-specific factory and position branches; Dock uses bottom-work-area placement rather than Bubble anchor/drag semantics. |
| `Hosting/DesktopShelfWindow.cs` | Extend coalesced region scheduling, for transform-animated views, for Dock transform updates. Preserve Shelf's existing update path. |
| `MainWindow.xaml.cs` | Integrate preview/desktop construction, effective mode, library/artwork updates, edit availability, commands, launch/status, show-controls/tray, switching and shutdown. Audit every layout branch: some current `else` branches assume Bubble. |
| Core settings and Settings UI | Reuse existing `LayoutMode.Dock = 2`; add bounded independent preferences, transactional preview and mode-specific controls. Carousel remains unavailable. |

Reuse `GameCasePresentation` for cover images, title and launch status where its contract suffices; do not copy Shelf geometry. Its current image contract has cover/spine images, not dedicated icons. First version square-crops the existing cached cover deterministically, with marked fallback artwork. A dedicated square-icon provider/cache extension is separate work, not an assumed capability. Respect existing artwork override/fit choices where applicable and verify the chosen crop in review.

Keep validation, cancellation, duplicate suppression and feedback timing in the existing launch coordinator. Extract a small shared menu/event helper only if needed for parity. Suspend the inactive preview/desktop counterpart; never introduce extra active resident launchers.

## Geometry, input and motion

### Stable coordinates and moving visuals

1. Calculate untransformed icon centers from size, gap, padding, viewport and scroll offset. Pointer and centers use the same local DIP space. Recalculate for library/size/DPI/scroll changes, never from animated positions.
2. Derive scale and outward displacement from distance to stable centers. Begin with the reference's influence/displacement profile; verify center, between-icon and endpoint behavior. Preserve icon order and prevent neighboring faces from obscuring activation targets.
3. Animate render transforms rather than Width/margins or repeated layout passes. React tray endpoints to the motion model. Reserve a worst-case swept envelope, including bounded spring overshoot, shadow, label and controls, before animation. Do not resize/recenter the HWND each frame.
4. Provide a stable activation surface over the tray and connected visible icon area so gaps do not collapse the wave. Transparent padding outside that surface passes through. The tray has no launch action.
5. Hit-test current transformed icon faces in visual stacking order, rather than activating an old slot. Capture the game ID on press and activate only on a valid release for that game. Scroll, removal, suspension, switching and lost capture cancel the gesture; collection changes must never redirect a launch.
6. Hold menu target identity and settle/hold its presentation while open. Labels/menus must not cause hover oscillation. Reuse non-consuming outside-click dismissal; do not install a permanent global pointer hook for magnification.

### Spring lifecycle

- One shared frame callback while targets change or motion remains unsettled, not one timer per icon. Integrate elapsed time with bounded substeps; a long stall must not create unstable values or a large jump.
- Retarget from current position/velocity. Define settling tolerances, snap to exact endpoints and unsubscribe at rest. Bound overshoot within the reserved envelope.
- Stop callbacks and feedback clocks on suspension, hidden views, unload and disposal. Reset safely on library replacement; resume without stale pointer/press state.
- Honor changing Windows reduced-motion settings: static transforms, focus, titles and status without spring/bounce. High contrast uses system colors and a visible focus outline.
- Terminal feedback must distinguish Windows accepting a launch request from the game actually loading. Do not add a bounce that implies success before validation.

### Overflow, focus and placement

- Available width is the selected monitor's work area minus the full magnification/neighbor envelope and control gutters. Clamp title and enlarged first/last icons, including negative-origin monitors and side/top taskbars.
- Use horizontal wheel/trackpad scrolling plus previous/next controls when overflowing. Settle/retarget motion during scrolling so a stationary pointer cannot activate the wrong game. Keep enlarged icons/title outside an inappropriate viewport clip.
- Realize visible entries plus overscan sufficient for influence, displacement and focus movement. Recycle by stable game ID; do not create thousands of controls or decode images on pointer events.
- Left/Right moves focus; Home/End reaches endpoints and scrolls into view. Tab leaves normally. Keyboard focus drives magnification when pointer input is inactive; keyboard navigation takes control again on use.
- Escape dismisses a menu first, then clears transient Dock presentation; it must not unexpectedly quit. Keep Exit available through app/tray commands.
- Use a stable bottom-center design anchor for placement. Animation must not shift desktop location. Preview and Explorer share placement calculations and fallback rules.
- If even one icon and its envelope/controls cannot fit, reduce base size within supported bounds; if still impossible, report the limitation and use safe preview fallback rather than silently clip controls.

## Preferences and Settings

Independent preferences are `DockIconSize`, `DockHorizontalPosition`, `DockBottomOffset` and the **Dock Background** fields (`DockBackground`, `DockBackgroundCustomColor`, `DockBackgroundCustomOpacity`, `DockBackgroundCustomTintColor`, `DockBackgroundCustomTintOpacity`, `DockBackgroundCustomLuminosity`), initially 40 DIP, 0.5, 12 DIP and Mica (custom color/tint `#101214` at 0.72 opacity, luminosity 0.5). Bounds: icon size 32–64 DIP, normalized horizontal position 0–1, bottom offset 0–200 DIP, custom opacities/luminosity 0–1, hex `#RRGGBB`/`#AARRGGBB` colors in stored/external settings (Core/the resolver accept both; the Dock Settings color-picker and typed-hex fields normalize to `#RRGGBB`, ignoring typed alpha, so the opacity/tint-opacity slider is the sole transparency control). Validate finite values and reject malformed/out-of-range input consistently with existing storage. Spacing, influence and nudge scale with base size; peak magnification remains 2.25×. The retired `DockFrostedGlass` boolean migrates only when `DockBackground` is absent: true → Mica, false → Solid; an explicit new value always wins.

Share monitor selection and library preferences. Do not reuse Shelf item scale/placement, Bubble position or legacy board preferences. Missing Dock fields receive defaults without changing existing preferences. Keep the current schema version only if additive-field migration tests establish compatibility; no gratuitous bump. Carousel remains disabled and unavailable modes retain safe fallback. Older binaries may show Shelf for saved Dock settings; do not promise downgrade feature parity.

The selector is enabled; verify preview, hosting, rollback and application events in Windows validation. Provide a meaningful preview and correctly labeled Dock controls. Background/selector (and slider) changes update the in-dialog illustrative preview immediately; they apply to the live Dock on Apply/Save without restart (the existing Settings pattern — Apply changes memory only, Save persists); Cancel/close rolls back and restores previous layout, placement, background and host state. The Settings preview and swatches respect Windows high contrast and refresh live if high contrast toggles while Settings is open. Preview must not change startup or trigger automatic artwork requests. Repeated switching must retire old views, regions, subscriptions, timers and gestures.

## Delivery sequence

| Step | Deliverable and gate |
| --- | --- |
| 1. Geometry and motion | Pure target/envelope calculations and spring state. Check symmetry, 1× rest, 2.25× center target, ordered non-obscuring neighbors, reversals, finite values, settling and bounded stall handling. |
| 2. Preview Dock | View, tray, images/fallbacks, label, focus, motion, transformed hit testing, overflow and empty state with inert/owned fixtures. No Settings enablement yet. Prove reachability and game identity. |
| 3. Application services | Wire MainWindow actions/commands, launch/status, artwork deltas, refresh, metadata/order/hide and show-controls/tray. Verify inactive-view suspension. |
| 4. Explorer integration | Adapter, construction, bottom-center placement and coalesced transformed regions. Preserve icon exclusions, recovery/fullscreen, click-through and preview fallback. |
| 5. Settings and switching | Preferences, migration, roundtrip, rollback and preview. Enable selector after steps 2–4 work; verify Shelf defaults and independent Bubble settings. |
| 6. Validation and review | Focused safe Windows checks followed separately by authorized interactive comparisons. Update current-behavior docs only for delivered behavior; retain pending acceptance. |

Each step is a focused reviewable change on the current branch. Geometry precedes view work; service and hosting integration precede public enablement. No new branch or standalone prototype app is required.

## Validation plan

The foundation evidence and its limits are recorded in the [release checklist](../releases/MANUAL_REGRESSION.md#dock-layout-plan-2026-12-19). The following Windows integration and acceptance gates remain pending.

On Windows, run `dotnet restore GameShelf.slnx` and `dotnet build GameShelf.slnx -c Release` once per validation pass; rebuild after changes. Subsequent suite runs use `-c Release --no-build --no-restore`, passing program flags after `--`.

| Suite/environment | Coverage |
| --- | --- |
| Core smoke | Dock defaults/bounds, malformed values, additive migration, saved layout and preserved Shelf/Bubble settings. |
| App smoke `--background` | Extend the actual background entry point with Dock geometry/motion/state contracts, identity-safe activation, overflow/focus targeting, artwork deltas and cleanup. Existing Bubble checks have a different path; do not assume future Dock visual checks execute here. Separate foreground-dependent checks. |
| Settings smoke `--background` | Storage/roundtrip, Apply/Cancel contracts, independent placement and startup/artwork preview isolation. This subset skips dialogs; real selector/dialog input remains pending. |
| Hosting smoke `--background --monitor 1` | Only with a verified secondary display. Add Dock adapter, animated-region scheduling/coverage, exclusion, placement and lifecycle checks to the safe subset. Existing Shelf fixtures alone do not cover Dock. No interactive fallback. |
| Affected consumers | Include Shelf/Bubble background contracts for shared coordinator/host edits. Run Artwork or Launching suites if their implementations/contracts change. Discovery is outside scope unless provider behavior changes. |

Assert product invariants rather than copying formulas into tests. Use isolated temporary settings/artwork and inert entries or owned process fixtures. Do not run every suite by default. Missing Windows, secondary hardware or safe subsets are reported as not run, never as acceptance.

An **explicitly authorized interactive desktop session** is required for physical input, focus/dialog checks and actual Windows screenshots. Capture a pre-change Shelf baseline, then unchanged Shelf and new Dock on the same host/settings; compare Dock to Build UI. Record intended differences: game artwork, launch feedback and omitted bounce. Cover idle, center/between-icon/end states, sweeps/reversal, gap crossing, click targets during motion, overflow and menu dismissal. Screenshots alone cannot establish spring feel: retain an authorized short recording or timed frame observations. Record build SHA, OS, DPI, monitor/work area, metrics and fixture rights.

Pending physical acceptance includes Windows 10/11; actual 100/125/150% and mixed DPI; negative origins/topology; taskbar positions; desktop-icon priority/click-through; ordinary-window coverage; fullscreen pause/resume; Explorer recovery; real keyboard input; reduced motion/high contrast; empty/large libraries; settings restart; per-platform real-game dispatch; resource cleanup and idle animation shutdown. These require relevant hardware/authorization. No FPS or performance improvement is claimed without measurement.

## Acceptance tracking

Dock icon artwork fills a square viewport with aspect-preserving center crop. Its real geometry clip is circular at rest and eases toward rounded-square corners with the live spring scale, including reversal; reduced motion uses the same static resting shape. Focused WPF checks cover the production template's reused viewport sizing and synchronized face/launch-ring radii, plus an offscreen crop/clip fixture. Actual Windows desktop visual comparison remains pending.

Game context menus also append the shared application actions (Settings, library refresh or cancellation, Add games, Preview, and Exit) after the per-game actions, matching Shelf command wiring. Physical menu presentation and command activation remain pending Windows desktop acceptance.

All rows remain **pending acceptance**; implementation and foundation checks alone do not close them. Record future evidence in the [release checklist](../releases/MANUAL_REGRESSION.md#dock-layout-plan-2026-12-19). Background success cannot close physical/visual acceptance.

| ID | Required result |
| --- | --- |
| DOCK-01 | Opt-in selector, defaults, migration, Apply/Save/Cancel and restart preserve independent settings; Shelf default and Bubble behavior stay intact. |
| DOCK-02 | 2.25× center target, graded neighbor growth/displacement, bottom alignment and spring reversal match the reference; no overlap, clipping or gap oscillation. |
| DOCK-03 | Physical click/keyboard/menu activation addresses the intended game once, with validated status and inert demos; moving/removed entries cannot redirect activation. |
| DOCK-04 | Every entry is reachable through overflow/keyboard; empty state and app commands remain accessible. |
| DOCK-05 | Explorer region follows transformed controls, preserves desktop-icon priority and outside click-through during motion/menu/scroll. |
| DOCK-06 | Placement/envelope/title stay inside work areas across sizes, DPI and monitor/taskbar changes; fallback is usable. |
| DOCK-07 | Fullscreen, recovery, mode switching, suspension and shutdown leave no stale callbacks, hooks, HWNDs, regions or gestures. |
| DOCK-08 | Accessible labels/status/focus, high contrast and reduced motion work with real keyboard input. |
| DOCK-09 | Actual Windows before/after evidence and reference comparison record visual/motion differences; placeholders do not establish final artwork acceptance. |
| DOCK-10 | Measured idle shutdown, bounded visible-item work and repeated lifecycle/resource checks; no unmeasured FPS/CPU claim. |
| DOCK-11 | Dock Background: all eight materials render as labelled (Transparent shows the desktop through the tray; Solid is opaque; Mica/Mica Alt/Acrylic/Acrylic Thin are distinct frozen fallbacks, not live blur), swatches match the applied material, custom controls appear only for Custom Color/Custom Acrylic, selector/slider edits update the in-dialog preview immediately and changes apply to the live Dock on Apply/Save without restart, Save/restart persists and Cancel rolls back, legacy `DockFrostedGlass` migrates (true → Mica, false → Solid), both Connected and Separated use the material, high contrast overrides it (including the Settings preview/swatches refreshing live on a high-contrast toggle with Settings open), Dock custom picker/typed hex normalizes to `#RRGGBB` with the slider as sole transparency control (Core/resolver still accept stored `#AARRGGBB`), and icons/text/shape/animations are unchanged. Verify visually on Windows in both styles. |


Dock Style offers **Separate** (default, existing detached finish) and **Connected** in Dock options. Connected ignores the saved bottom offset and tray shadow, removes the shadow and bottom border, squares the bottom corners and aligns the tray with the bottom work-area edge; the **Dock Background** material applies in both styles. Switching back restores the detached preferences. The separate tray shadow defaults off; enabling **Tray shadow** reveals an opacity slider. Exact Explorer taskbar blur/transparency, border and third-party custom themes are not implemented. Side/top taskbars and auto-hide taskbar seams are not accepted.

- [ ] Dock Style, tray shadow and Dock Background: recorded Linux/Windows Release builds (0 warnings/0 errors), Core persistence checks, focused Windows Settings/App (`--background --dock-only`) background suites, and an offscreen detached WPF harness (42 PNG renders pixel-validated for transparency/opacity/material distinctness/custom controls/shared background/corner geometry/no blur, plus cached-resolution/render performance sanity with no timers, frame subscriptions or background animations) now pass — see the [release checklist](../releases/MANUAL_REGRESSION.md#dock-background-selector-2026-12-19); these are offscreen/background verification, not real-desktop screenshot acceptance. Before/after actual Windows desktop screenshots of all eight materials (with swatches, preview and conditional custom controls) in both Connected and Separated modes over real wallpaper, live Apply/Save/Cancel/reset/restart and legacy migration on the real desktop, shadow on/off/opacity, light/dark/accent changes, a live high-contrast toggle with Settings open, DPI/magnification and secondary-monitor seams, pointer/hover animations over the real desktop, full interactive App smoke, Separate regression and on-desktop lightweight rendering/performance sanity remain pending. Screenshots and interactive checks require an authorized Windows desktop session; none was authorized for this change.
