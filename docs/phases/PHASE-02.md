# Phase 2 — Windows desktop hosting

**Status:** In progress; desktop hosting baseline implemented and verified on Windows 11 at 100%. Cross-version, actual display/power lifecycle and checklist review remain pending.
**Branch:** `phase-02/desktop-hosting`
**Baseline:** `53da49e` (merged Phase 1 PR #1).

The user explicitly requested Phase 2 after merging Phase 1. This authorizes proceeding past the earlier sequence gate; it does not resolve Phase 1's outstanding artwork, timing and actual 125%/150% DPI acceptance. Preserve those limitations.

## Small implementation plan

1. Inspect Explorer's actual Progman/WorkerW/icon-view hierarchy and documented parenting/DPI rules. Keep all interop in the app hosting services. Do not inject into Explorer, alter its settings, or repeatedly request WorkerW creation.
2. Add `IDesktopHost`, Preview/Desktop modes and a runtime switch. Keep a separate normal control window available to return to Preview or exit. Desktop mode uses the existing shelf view with inert sample data and no preview chrome.
3. Parent a disposable shelf window into the visible Explorer icon view (observed under Progman on Windows 11; search WorkerW too). An empty wallpaper WorkerW alone cannot provide ordinary pointer interaction because the icon view sits above it. Do not request creation of additional WorkerW surfaces. Bound the native region to visible cases, their existing shadow/focus decoration and the scrollbar; subtract desktop icon rectangles obtained through UI Automation. Transparent space must route directly to Explorer across process boundaries; `HTTRANSPARENT` alone is insufficient.
4. Position in the selected monitor's work area using physical screen/client coordinates and the window's observed DPI. Observe shell/display/power changes; recover with bounded retries and recreate a destroyed child window. Always retain a usable Preview fallback and release hooks/windows on exit.
5. Add focused Windows hosting checks for real parenting, input regions, window ordering, mode switching, monitor placement, recovery and forced failure. Run Windows restore/build/core/WPF checks and collect before/after actual desktop evidence. Document untested OS/display/lifecycle cases rather than marking the phase complete.
6. Prepare one Phase 2 PR for review; do not start Phase 3.

**Affected files:** app startup/main window, new `Hosting/` services and desktop window, shelf hit-area reporting, Windows hosting smoke checks/capture script, existing WPF smoke fixture, solution/CI, README and phase status docs. Core catalog contracts and case geometry stay unchanged.

**Ownership:** One implementation owner; sequential inspection, implementation and verification. No delegated agent work.

## Acceptance checklist

- [x] Windows solution restore and Release build (zero warnings/errors); core, existing WPF and new hosting smoke checks pass.
- [x] Runtime Desktop/Preview switching, unavailable-shell fallback, explicit retry and disposal work without orphan shelf windows.
- [x] Actual Explorer parenting puts cases behind normal windows; the shell's Show desktop command works in both directions. Physical Win+D keyboard regression remains in the manual matrix.
- [x] Actual stationary hover, full sweep, exit collapse, physical inert demo click, native transparent-space input and normal-window occlusion pass on both monitors.
- [x] Desktop icon enumeration agrees with the native list count (one icon on this desktop); native exclusion geometry is checked with a controlled overlapping rectangle. No actual icon overlaps the shelf in these captures.
- [x] Actual before/after desktop screenshots and reference differences recorded below.
- [x] Destruction of the app's own shelf HWND recreates a new Explorer child. Failed recovery stops after three attempts; no idle retry loop remains. Display/work-area/resume/TaskbarCreated notification paths are exercised with test messages.
- [x] Selected-monitor placement checked on both available monitors at 96 DPI. Both have positive screen origins.
- [x] Active desktop-host disposal destroys the child, releases notifications/hooks and leaves Explorer intact.
- [ ] Actual Explorer process restart and shell refresh/icon movement/hiding verified.
- [ ] Actual negative monitor origin, disconnect, taskbar movement, mixed DPI and sleep/resume verified.
- [ ] Windows 10 acceptance and physical Win+D keyboard checks recorded; Windows 11 baseline is linked below.
- [ ] Reviewer acceptance obtained; remaining Phase 1 limitations retained.

## Risks and rollback

- Explorer desktop internals are undocumented and change between Windows releases. Validate the hierarchy/parent relationship and fail to Preview for unsupported arrangements. No global mouse hooks or synthetic input forwarding in the product.
- Cross-process parenting can reset DPI awareness. Compare parent/child contexts before parenting and use a compatible context for the disposable child. Test observed scaling; actual mixed DPI evidence remains mandatory.
- Explorer can destroy child HWNDs. Keep the normal controller independent and recreate only the disposable shelf. Retry only during a bounded recovery interval; no idle polling loop or repeated WorkerW creation.
- An attached shelf must not create an invisible input rectangle or cover icons unexpectedly. Verify native regions and icon priority on the actual desktop.
- Verification should not terminate Explorer or change monitor/scaling/sleep settings without explicit user authorization; provide manual checks for disruptive scenarios.
- Roll back the feature commit(s) to `53da49e`; Preview remains the default, and no persistence, startup registration, artwork downloads, discovery or launch targets are introduced.

## Implementation decisions

- `IDesktopHost` and `WindowsDesktopHost` belong to the WPF app; Core records and `IGameLibrarySource` are unchanged. Preview is the default. `--desktop` and the controller's mode button opt into hosting; `--monitor` and the picker choose a monitor. The independent normal controller remains reachable through the taskbar. A tray menu/settings persistence still belong to Phase 6.
- Detection accepts a visible Progman or WorkerW owned by Explorer, containing `SHELLDLL_DefView` and its `SysListView32`. Parenting into the icon view permits ordinary WPF input without global hooks or forwarding synthetic input. The native parent must cover the selected shelf bounds. The product never creates, hides, closes or repositions an Explorer surface.
- A disposable window is created with the parent's DPI awareness context, checked before `SetParent`. Its WS_POPUP style is replaced by WS_CHILD. Placement uses physical work-area coordinates mapped with `ScreenToClient`, re-reading the window DPI after moving. See [Microsoft's parenting/style and DPI requirements](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setparent). This implementation has **not** established mixed-DPI correctness.
- Native regions track the clipped case faces/scrollbar and allow an 8-DIP drawing gutter for the existing shadows and focus ring. Zero-alpha pixels in a layered window pass input through; empty areas outside the regions are excluded entirely. Desktop icon rectangles, with a small guard, are subtracted and can trim overlapping cover art. This avoids relying on [HTTRANSPARENT's same-thread behavior](https://learn.microsoft.com/en-us/windows/win32/inputdev/wm-nchittest). Region ownership follows [SetWindowRgn's documented transfer](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowrgn); transparency follows [layered-window hit testing](https://learn.microsoft.com/en-us/windows/win32/winmsg/window-features).
- The .NET Win32 client-side automation providers are explicitly registered through their public table. An incomplete enumeration, missing visible icon bounds or timeout returns to Preview. UI Automation item count must match the scalar [LVM_GETITEMCOUNT](https://learn.microsoft.com/en-us/windows/win32/controls/lvm-getitemcount) result; the app does not read/write Explorer memory itself. UI Automation runs off the WPF dispatcher, with a three-second wait limit and at most one outstanding query, including after timeout.
- A hidden top-level notification HWND receives shell/display/work-area/resume broadcasts. Explorer-scoped out-of-context WinEvents update icon exclusions and detect surface changes. A one-shot 300 ms timer coalesces events; it does not poll while idle. Recovery makes at most three attempts, then returns to Preview. Generation checks let Preview/exit cancel stale attachment work. Child windows and hooks are disposed without altering Explorer.

## Windows evidence and reference comparison

Host: Windows 11 Pro **10.0.26200**, x64, .NET SDK **10.0.401**, invoked natively through WSL. Two 1920 × 1080 monitors report **96 DPI / 100%**, at x=0 and x=1920. Both captures observe a 1032-pixel-high work area. Explorer's visible hierarchy is `Progman → SHELLDLL_DefView → SysListView32`.

Automated animation/native-region fixtures drive geometry with mouse hit testing disabled so a runner's pointer cannot change the active case. Animation endpoints use bounded waits for their original geometry assertions. Physical mouse input remains enabled in the product and is checked by the actual capture helpers below.

Screenshots are actual `CopyFromScreen` captures of the normal preview/Explorer child. A temporary neutral backdrop hides unrelated wallpaper and desktop content; it is removed for transparent-space/click checks. The capture helper temporarily minimizes/restores other windows, closes its own probe/backdrop/app and restores the pointer. All shown art is the repository's demo placeholder graphics; no reference artwork is redistributed.

| State | Before (normal preview) | After (actual desktop child) |
| --- | --- | --- |
| Idle | [Preview idle](evidence/phase-02/before-idle.png) | [Desktop idle](evidence/phase-02/after-desktop-idle.png) |
| First cover | [Preview hover](evidence/phase-02/before-hover.png) | [Desktop hover](evidence/phase-02/after-desktop-hover.png) |
| Last cover | — | [Desktop last cover](evidence/phase-02/after-desktop-last-hover.png) |
| Normal-window occlusion | — | [Normal window above the shelf](evidence/phase-02/after-desktop-occluded.png) |
| Secondary monitor | — | [Idle](evidence/phase-02/secondary-idle.png), [hover](evidence/phase-02/secondary-hover.png) |

Recorded geometry/interaction: [before](evidence/phase-02/before-evidence.json), [primary desktop](evidence/phase-02/after-evidence.json), [secondary desktop](evidence/phase-02/secondary-evidence.json).

| Property at 100% | Before | After | Reference / remaining difference |
| --- | --- | --- | --- |
| Idle case | 50 × 430 | 50 × 430 | ≈50 × 430; no case geometry change |
| Expanded case | 294 × 442 | 294 × 442 | ≈294 × 442; same 8-DIP lift and provisional 240 ms easing |
| Gap / arrangement | 2; centered packed row | 2; centered packed row | ≈1–2 px; eight demos still do not match the reference's full row extent |
| Host / preview chrome | Normal 1040 × 544 window with header/footer | Actual 1040 × 486 Explorer child; no header/footer in the shelf | Separate normal controller; extra 8 pixels preserve shadow drawing |
| Case baseline | Preview footer takes space below cases | Idle case bottom y=1020, 12 px above the work-area bottom | Source bottom ≈1024 in a 1036-high cropped recording; source DPI/taskbar conditions remain unknown |
| Monitor placement | Primary preview | Child x=440 and x=2360, y=542 | Physically centered in each work area; actual negative origins/mixed DPI untested |
| Input / layering | Foreground preview | Case hover/click works behind normal windows; transparent padding reaches Explorer | Physical interaction and an owned normal-window probe pass; actual icon-overlap rearrangement still needs manual evidence |
| Artwork / palette / exact shadow match | Demo art | Demo art, same case template and shadows | **Not visually accepted**; all Phase 1 artwork/timing/DPI limitations remain |

## Compatibility and remaining manual checks

| Scenario | Current evidence | Required before Phase 2 acceptance |
| --- | --- | --- |
| Windows 11 build 26200, two same-DPI monitors | Native build/checks and actual captures pass | Checklist review; test other supported Windows 11 versions |
| Windows 10 | None | Repeat restore/build/checks and desktop captures on Windows 10 |
| Show desktop / Win+D | Both directions of `Shell.ToggleDesktop` pass | Physical Win+D during hover, after minimize/restore and repeated toggles |
| Explorer restart | Own-child destruction and TaskbarCreated signal path pass | Restart Explorer in a disposable/test session; verify controller survives and shelf reattaches or reports Preview fallback |
| Icon movement / refresh / hidden icons | One actual icon enumerated; controlled overlapping exclusion passes | Move an icon into/out of the shelf area, refresh the desktop and toggle icon visibility; verify icon priority or explicit fallback |
| Monitor selection | Both positive-origin 96-DPI monitors pass | Left/above-primary negative origins; disconnect/reconnect selected monitor |
| DPI / work area | Matching awareness contexts and notification paths checked | Actual 125%/150%, mixed-DPI placement/moves, scale changes and taskbar movement/auto-hide |
| Sleep/resume | Resume message path checked | Actual sleep/resume, lock/unlock and reconnect after sleep |
| Exit / fallback | Native disposal, cancellation, bounded failure and explicit retry pass | Repeat on Windows 10 and after actual Explorer restart |

Simulated notification/own-window destruction checks are **not** evidence of an actual Explorer restart, monitor disconnect or sleep/resume. No Windows settings, monitor topology or power state was changed in this run. Phase 2 remains **in progress**. After PR #2 was merged, the user explicitly requested [Phase 3 discovery](PHASE-03.md); the acceptance gaps above remain open.
