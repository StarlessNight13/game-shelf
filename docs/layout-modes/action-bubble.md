# Action Bubble — radial floating launcher

![Layout reference](images/action-bubble.svg)

**Status:** implemented as an opt-in layout (automated smoke checks pass on Windows; desktop acceptance pending). This mode is a new interaction model, not a variant of the DVD shelf.

## Implementation status

Implemented files: `src/GameShelf.App/Views/ActionBubbleView.xaml(.cs)`, `src/GameShelf.App/Presentation/BubbleLayout.cs`, `src/GameShelf.App/Presentation/BubbleMetrics.cs`, `src/GameShelf.App/Views/BubbleOutsideClick.cs`, `src/GameShelf.App/Hosting/IDesktopContentView.cs` plus shelf/bubble adapters. Shared services (library discovery, ordering/visibility, artwork cache, validated launch, repeat protection, launch feedback, metadata/artwork dialogs, settings save) are reused, not forked. Demo games remain inert: the view only raises a launch request; existing launch validation decides what may start.

Geometry: a 48-DIP launcher and 48-DIP cells use four-DIP gutters. **Circle** uses close stationary concentric rings; **Hexagon** uses stationary flat-top axial honeycomb shells, with the launcher at the center and six first-shell neighbors as in the user's reference. More games add outer rings/shells without rotating or moving existing entries. Cells have light rims, clipped cover artwork and small shadows. Preferred bounds follow content, capped at 640 DIP per dimension and further constrained by the monitor work area. Two-axis scrolling retains every game, focus brings a game into view, and collapsing recenters on the launcher. Paging is removed. Native input bounds include scrollbars and intersect the viewport; native regions still use inflated rectangular face envelopes, with shape hit testing supplied by WPF clipping.

Settings → Appearance saves `BubbleAppearance.Circle = 0` (default) or `Hexagon = 1`, independently of `LayoutMode.ActionBubble = 1` and position. Shelf remains the default. Existing v0/v1 files without the new field default to Circle while preserving saved layout/positions; invalid enum values are rejected. Dock/Carousel remain disabled and cannot be saved as active.

Interactions implemented in the view: drag the main button (threshold = system drag distance; dragging past the window edge is clamped by the window/host layer); single click on a game icon selects and shows a label (no launch); double click launches; Enter/Space on a focused icon launches; arrow keys move selection; per-icon context menu (Play, Edit metadata, Artwork, Move left/right, Remove) with editing actions disabled when the library is not editable; two-axis scrolling for larger libraries; Escape collapses the ring only while expanded; Apps/Shift+F10 opens actions. `BubbleOutsideClick` installs a non-consuming `WH_MOUSE_LL` observer only while the ring is expanded and not suspended; it collapses on an outside button-down and never swallows the click.

Hosting: the desktop host hosts either layout through `IDesktopContentView` (shelf/bubble adapters). Explorer child attachment, transparency, click-through region, icon exclusions, monitor selection, DPI handling, fullscreen suspend/resume, tray and preview fallback are shared. The bubble window is clamped fully inside the work area (taskbar included); the saved normalized position is restored on restart.

Tests: `tests/GameShelf.App.SmokeTests/BubbleChecks.cs` covers geometry, hover/click pinning, drag capture cancellation, selection, keyboard launch, Escape collapse, appearance replacement, all-game scrolling and selection stability. Before the stationary-layout revision, on 2026-11-16 the shared Windows runner passed restore, Release build (zero warnings/errors) and all seven full interactive suites, including App, Hosting and Settings. Raw log: `artifacts/bubble-drag-fix/full-interactive-final.log`. Hosting's ordinary suite uses owned windows; its separate `--desktop` path is not part of that runner.

**Implemented interaction:** hovering reveals the games; leaving a hover-only ring collapses it; clicking pins the ring open; clicking again collapses it. Dragging beyond the system threshold moves without clicking or resetting the pointer. Capture loss finishes a drag once, the hidden preview preserves the desktop drag baseline, native pointer monitoring spans transparent hover gaps, and animation completion refreshes the native region.

**Focused Windows desktop evidence:** `artifacts/bubble-drag-fix/evidence.json`, `coordinates.json` and screenshots record 1920×1080, 96 DPI (100%) inert-demo checks. A physical (-50,+50) drag moves the button from (1740,124) to (1690,174); edge stop/reversal, release without pinning, hover across transparent gaps, icon selection, click pin/collapse and local-disk restart at window (1556,60) pass. These before/after screenshots show movement on the fixed build; no pre-edit build screenshot baseline exists. On the tested WSL UNC share, `File.Replace` is not supported when replacing existing settings; Windows-local persistence passes. This is specific to that tested share, not all UNC paths.

Comparison with [the mode reference](images/action-bubble.svg) supports upper-right placement, a round central button, a full radial ring. The selected-icon capture shows a selection outline; the title-label presentation still needs explicit visual review. Captures use colored circular `?` placeholders rather than the reference's rounded-square illustrated icons; glow, styling, typography and final artwork are not accepted. The incidental Shelf visible in worker captures is not proof of a second resident layout in the tested process.

**Pending acceptance:** actual 125%/150% and mixed DPI, Windows 10, negative-origin/multi-monitor changes, complete boundary reachability, double-click timing and real-game launch, bubble-specific outside-click delivery/icon priority/fullscreen lifecycle, reduced motion/high contrast and final permitted-art/reference review. Shared Hosting and synthetic WPF passes do not close those mode-specific manual rows. See the [release evidence](../releases/MANUAL_REGRESSION.md#action-bubble-layout-implemented-pending-windows-acceptance).

## Stationary-layout validation (2026-11-16)

`artifacts/bubble-orbits/IMPLEMENTATION-EVIDENCE.md`, `build.log` and `targeted-checks.log` record a Windows Release build with zero warnings/errors and passing targeted App checks. Both appearances cover 0/1/6/7/19/100/500 games with stable, distinct, non-overlapping positions and contained content. WPF checks retain hover/pin, capture cancellation, selection, keyboard launch, Escape, appearance replacement and selection stability; a small viewport reaches the final game in a 200-game library.

The focused Settings runner passes: `GameShelf.Settings.SmokeTests.dll --bubble-settings-only` → `PASS: focused Bubble settings choice, visibility, save and restore.` It checks default Circle/Shelf, options hidden for Shelf and visible for Bubble, unsaved Hexagon retained across layout switches, Save/apply and reopened Hexagon/Bubble, placement defaults and existing item-size preferences. The existing test binary initially ignored the new flag and ran the ordinary Settings suite successfully; it was stale. Only the Settings test project was rebuilt (`--no-restore -p:BuildProjectReferences=false`, Release, zero warnings/errors) against existing dependencies before the successful focused run. No solution rebuild or full seven-suite run was performed for this integration. The focused path does not exercise legacy-file migration; v0/v1 migration checks live in the separately reported passing Core suite and were inspected, not rerun here.

Worker captures `desktop-0.png` / `desktop-1.png` show Circle/Hexagon at 1920×1080, 100% DPI with placeholder art. Hexagon follows the user's central flat-top hex plus six close neighbors, continuing in outer shells without rotation. No new pre-edit-build screenshot exists. `desktop-checks.log` records passing hover/drag retries, but `desktop-retry-failure.log` retains an earlier unchanged drag-delta assertion failure. Its cause remains unresolved under independent physical review; passing retries do not close it. This Settings integration used synthetic dialog events only, with no physical pointer input or desktop app launch. Large-library physical scrolling, mixed DPI, real games and final visual acceptance remain pending.

## Locked user requirements

- Default location: **top-right** of the selected Windows desktop work area, with enough safe inset for controls to remain visible.
- The main **floating button is draggable**; save its position independently of the Shelf position.
- Hovering the main button reveals the saved **Circle rings or Hexagon honeycomb** around it; moving the pointer away collapses a hover-only ring. Clicking the main button pins the ring open, and clicking again collapses it. Do not substitute a rectangular menu, fan, or vertical list.
- **First click on a game icon** selects/highlights it and shows a small label/tooltip with its game title. It must **not launch**.
- **Double-click on a game icon** requests a launch through the existing validated launch service. Demo games remain inert.
- Clicking the main button again, Escape, or clicking appropriate empty desktop space collapses the ring. An outside click should not eat the underlying desktop click.

## Interaction and placement details for implementation

- Prefer a round main button with a compact settings/library management access path (e.g. context menu); do not force users to switch back to Shelf to manage games.
- Dragging needs a movement threshold (the system drag distance) so a drag is not misread as a click; dragging beyond that threshold moves the bubble without triggering click or resetting the pointer. Keep drag and click semantics separate. Dragging should not accidentally activate a game.
- Keep the expanded ring reachable on all monitor edges. Default position may be inset; if dragged near a corner, reposition the ring center or intelligently adjust the icon ring while keeping the button visible. Preserve the selected geometry and use scrolling when content exceeds the viewport.
- Use stationary close rings or flat-top honeycomb shells with no paging; keep every game accessible through the bounded scrollable viewport.
- Single-click selection should have a stable label (not just a momentary hover tooltip). Double-click should follow system timing/thresholds; keyboard users need a clear equivalent through focus/Enter or an explicit Play command.
- Expand/collapse using a short, smooth radial transition; obey reduced-motion settings. Avoid obstructing desktop content while collapsed, including desktop icon click targets.
- Preserve selection/game IDs through refreshes; removal or reordering cannot cause the next icon to launch unexpectedly.

## Acceptance

User can drag the bubble, reopen it in top-right or saved position, select any displayed game without launching, see its title, and then explicitly double-click to launch; no click leaks to other game icons, no icons become unreachable near display boundaries, and game dispatch is identical to Shelf.

### Final physical input probe (2026-11-16)

`artifacts/bubble-orbits/final-physical/RESULT.md` and per-appearance logs/screenshots record one successful physical input probe for each appearance using the existing final Release DLL in an artifact observer around the actual App/MainWindow/Explorer host. Unique Windows-local settings and 200 inert demo records isolate the run. Both desktop windows move (-20,+20) then (-50,+50), retain HWND/Button capture during dragging and release it afterward. Wheel input scrolls 48 DIP; moving to an icon, clicking and pressing Left reaches outer game 199 with its title visible inside the viewport. Escape collapses and recenters both viewports. This checks icon transfer after scrolling while pinned, not every hover-only path or every outer entry. Saved isolated files retain appearance and dragged position; restart was not repeated.

Current physical probes pass independently of the preserved, unexplained earlier drag failure. No app rebuild or full suite ran; only the artifact observer was compiled. Actual hex captures preserve flat-top honeycomb geometry from the supplied user reference, but use thin rims and question-mark placeholders rather than its broad white frames and soft shadows. Final artwork/style and higher/mixed DPI remain pending. The collapsed screenshot shows only the launcher; although WPF still marks the selected label visible, the collapsed native region clips it out.
