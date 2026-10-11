# Phase 8 — Shelf menus, hover cleanup and Fluent controls

**Status:** Implemented and verified on Windows 11 at 100%; reviewer acceptance, Windows 10 and actual higher-DPI checks remain pending.
**Branch:** `phase-08/shelf-menu`
**Baseline:** `873c720` (merged Phase 7 PR #7).

The user requested moving the pictured toolbar into the shelf, fixing covers stuck after fast hover, opening game actions on click and using Fluent controls/dialogs. This is a focused visual/interaction follow-up, not completion of the earlier artwork, platform or release acceptance gates.

## Small implementation plan

1. Replace the separate toolbar with a narrow Game Shelf menu spine in the same bottom-aligned row as the cases. Expand it to the existing cover proportions and reveal the library, refresh/cancel, add executable, artwork, sources, monitor, settings, hosting and exit controls. Keep status inside this menu.
2. Share shelf hover ownership so the menu and game covers behave consistently. Keep the menu available during keyboard navigation and open selector popups; return to the narrow spine after interaction ends. Preserve preview dragging through the menu title.
3. Move the same menu between the preview and disposable desktop shelf; include its visible bounds in the native input region. Keep the independent owner/tray available for fallback, dialogs and exit, without a persistent external toolbar.
4. Run native Windows restore/Release build and the seven existing suites. Add focused WPF/native checks for hidden menu input, focus, animation reversal, placement and input regions. Capture before/after Windows idle, menu-hover and game-hover states, plus physical menu interactions and desktop/preview round trips using isolated inert demo data.
5. Record evidence and limitations here, update usage documentation and prepare one focused PR. Await review before further dependent work.

**Affected files:** `MainWindow.xaml[.cs]`, `Views/ShelfView.xaml[.cs]`, a reusable `Controls/ShelfMenu.xaml[.cs]`, relevant WPF/hosting tests and Windows capture helpers, README, this plan and owned evidence. Core game/discovery/launch contracts remain unchanged.

**Ownership:** One owner; sequential implementation and verification.

## Tests and acceptance

- [x] Native Windows restore and Release build; all seven smoke suites.
- [x] Packed menu spine at rest; hover reveals all existing controls and preserves case dimensions/gaps.
- [x] Stationary hover, reverse/sweep, menu-to-game transitions, keyboard navigation and selector popups.
- [x] Menu bounds included in desktop regions without intercepting transparent space or overriding desktop icons.
- [x] Desktop/preview round trip, empty shelf, refresh, dialogs, tray access and full exit remain usable.
- [x] Before/after actual Windows screenshots compared with the reference; differences and actual DPI recorded.
- [ ] Reviewer acceptance; Windows 10 and actual 125%/150% DPI remain unverified unless captured.

## Risks and rollback

- Animated centered rows move beneath the pointer. Keep a single shelf-level hover owner and ignore layout-only pointer events; check the menu's edge and stationary pointer physically.
- Focus and selector popups must not collapse the menu mid-interaction or expose invisible buttons. Test tab traversal and leaving a selector with the pointer outside the shelf.
- Reparenting a menu across disposable desktop views must recover when hosting fails/rebuilds. Keep the independent owner and tray, and check fallback and repeated mode switches.
- Placeholder cases prove geometry and menu behavior only; they do not satisfy artwork/reference acceptance. Do not redistribute reference media.
- Roll back this phase's commit(s) to `873c720`. Preserve the current settings file and backup before downgrading: older builds ignore the optional display-metadata field and may drop it when saving. No installation-data migration is introduced.

## Implementation and evidence

Validation host: Windows 11 **10.0.26200**, x64, .NET SDK **10.0.401**, actual **96 DPI / 100%**. Native .NET/WPF and screenshot helpers ran through Windows interop from WSL. Screenshots use `CopyFromScreen` on the real desktop with an owned neutral backdrop; all case graphics are repository placeholders. Reference frame `reference-03.png` and the Phase 1 source measurements were inspected locally; reference media is not redistributed.

The owner keeps the existing controls/event handlers in its WPF namescope and moves one menu control into the active shelf. The normal owner is hidden in desktop mode and restored if hosting returns to preview. The shelf includes the menu face in its bounded native region, so the existing desktop-icon exclusions still apply. Tray Show controls/duplicate activation reveal the desktop menu; it remains behind normal windows, and tray Preview mode provides foreground access. Selector popups and keyboard focus keep the menu open; hidden actions cannot take clicks or enter Tab navigation. Animation reverses from the current value and repeated pointer motion does not restart an opening transition.

| State | Before | After |
| --- | --- | --- |
| Preview idle | [External toolbar](evidence/phase-08/before-idle.png) | [Packed menu spine](evidence/phase-08/after-idle.png) |
| Game cover | [Previous game hover](evidence/phase-08/before-hover.png) | [Game hover beside menu spine](evidence/phase-08/after-hover.png) |
| Menu hover / focus | — | [Hover controls](evidence/phase-08/after-menu-hover.png), [keyboard focus](evidence/phase-08/after-menu-focus.png) |
| Desktop idle / menu | — | [Desktop spines](evidence/phase-08/desktop-idle.png), [desktop menu](evidence/phase-08/desktop-menu-hover.png) |
| All games hidden | — | [Menu with empty-shelf notice](evidence/phase-08/empty-shelf-menu.png) |

| Comparison at 100% | Before | After / reference difference |
| --- | --- | --- |
| Game spine / cover | 50 × 430 / 294 × 442 | Unchanged; within the source's estimated ±2 px dimensions |
| Menu spine / front face | Separate 32 px-high toolbar | 50 × 430 / 294 × 442, with the same 2 px gap and 8 px lift as the cases |
| Preview bounds | 1040 × 544 | 1040 × 486; toolbar/footer removed, 8 px drawing gutter retained for shadows |
| Idle row | Eight demo spines | Eight demo spines plus one menu spine; idle extent grows by 52 px and remains centered |
| Source fidelity | Placeholder art and separate controls | Menu integration is the requested addition; placeholder palette/art, source DPI, complete row extent and exact easing acceptance remain open |

Required restore/Release build passed with zero warnings/errors, and all seven suites passed. The WPF suite checks hidden action focus, animation reversal, packed spacing, selector/focus retention and the existing case overflow/artwork behavior. Native-region checks cover idle/expanded menu bounds and desktop-icon priority.

Recorded desktop interactions: [preview/menu/artwork](evidence/phase-08/after-evidence.json), [baseline](evidence/phase-08/before-evidence.json), [Explorer hosting](evidence/phase-08/desktop-evidence.json), [settings/tray/empty shelf](evidence/phase-08/settings-evidence.json), [inert click/Enter/Space](evidence/phase-08/invocation-evidence.json) and [fixture refresh/Sources](evidence/phase-08/discovery-evidence.json). Physical checks cover stationary hover, full case sweep, menu control visibility, a monitor dropdown with the pointer outside the shelf, Tab entry, runtime Preview switching, saved settings/restart, duplicate activation, hidden refresh and complete exit. Startup registration and real games were untouched. An empty-shelf capture exposed a notice overlapping the title; the notice now appears inside the expanded menu. One combined capture lost foreground focus before an invocation check and stopped without sending input; the separate owned-window click/Enter/Space run passed.

Remaining acceptance: reviewer checklist, actual Windows 10/125%/150% scaling, actual Explorer restart/logon and earlier artwork/platform/release gates. Current evidence proves this menu change and its tested interactions, not final reference or release acceptance.

## User-requested follow-up plan — hover, game actions and Fluent controls

**Status:** Implemented on the existing `phase-08/shelf-menu` branch and PR #8. The following plan was recorded before code changes; validation and remaining acceptance follow below. The user reported stuck covers after fast pointer sweeps, requested a left-click game action menu (including metadata editing/removal) and Fluent styling for buttons, dialogs and inputs. This extends the current review candidate; prior evidence describes the earlier iteration.

1. Reproduce rapid pointer sweeps on Windows before changing hover ownership. Fix interrupted animation/state cleanup and distinguish pointer hover from keyboard focus. Keep selectors and action popups usable without leaving a cover stuck after they close. Add a regression that physically sweeps faster than the 240 ms transition.
2. Change game click/Enter/Space to open an action menu. Provide explicit Play, Edit metadata, Artwork, Move left/right and Remove from shelf actions. Removal changes shelf preferences and is restorable through Settings; it never deletes installed game files. Persist bounded display metadata independently of launch identities and verify restart/rejection behavior.
3. Apply Microsoft's built-in .NET 10 WPF Fluent theme to standard controls and shared dialogs. Preserve custom DVD-case faces, shelf metrics and transparent desktop windows. Replace the application's classic message boxes with Fluent-styled owned dialogs and keep native file pickers.
4. Run native Windows restore/Release build and the seven suites, update physical menu/launch capture checks and collect rapid-hover, game-menu, metadata and settings/artwork screenshots. Record actual DPI and limits, then update PR #8 around the final behavior.

**Additional affected files:** neutral settings metadata/projection, app action/metadata/dialog UI, app resources/theme configuration, existing dialog XAML and relevant settings/visual/capture checks. No provider launch fields become editable.

**Tests:** rapid sweeps followed by exit/settle; stale animation completion/reversal; pointer versus keyboard focus; action-menu dismissal; explicit Play routing; metadata persistence/validation and launch-identity preservation; reversible removal/order actions; Fluent controls and dialogs on the actual desktop; all existing suites.

**Risks/rollback:** native region changes can hide mouse-leave events; bounded pointer reconciliation must stop when the shelf is idle. Fluent minimum sizes can clip compact controls, and window backdrops must not destroy shelf transparency. Metadata saves must preserve unreadable settings and startup preferences. Revert the follow-up commit(s) to `e34d1de` to restore the prior menu candidate; existing display metadata must be documented if older builds ignore it.


## Follow-up implementation and verification

The baseline `e34d1de` failed an actual 20 ms alternating pointer sweep: pass 1 left PORTAL 2 at its full 294 px cover width after the cursor exited. The animation owners now reject superseded completion callbacks. A 50 ms native cursor check reconciles active pointer interactions when WPF mouse events are coalesced during layout/region changes; it stops outside the shelf, in empty space, during action popups and when the view unloads. Mouse-acquired/restored focus does not pin a cover open. Keyboard navigation still expands and scrolls the selected case. An open game menu holds its cover until dismissal.

Left-click, right-click, Enter and Space open a standard Fluent context menu. Play is a separate explicit action routed through the existing fresh-source launcher. Edit metadata saves bounded local title/notes by immutable game ID; the projected record changes only its display title. Artwork selects the clicked game. Neighbor moves persist case order; Remove from shelf persists visibility and is reversible in Settings. Metadata, ordering and removal use the existing atomic settings/backup store without changing startup registration. Corrupt/future settings remain read-only. The optional `metadata` field extends version 1; there is no installation or command editor.

Buttons, selectors, text/password inputs, checkboxes, lists, sliders, expanders, context menus and owned dialogs now use Microsoft's [built-in WPF Fluent dark resource dictionary](https://github.com/dotnet/wpf/blob/main/Documentation/docs/using-fluent.md). A shared owned Fluent dialog replaces classic message boxes, while file selection uses Windows' native picker. The window-backdrop switch is disabled and both transparent shelf windows keep their custom surface. DVD faces retain their own button template and original geometry. Menu controls fit in the 294 × 442 face. Settings uses a scrollable content area with fixed footer actions and a bounded virtualized game list; rows have stable automation identities. Its capture helper realizes and scrolls each row rather than assuming all games fit onscreen. Input and popup focus checks remain valid.

The physical click helper waits for stable item bounds: Fluent context menus animate their content for 167 ms, and using initial automation coordinates clicked above Play during that transition. Popup screenshots preserve menu capture by avoiding foreground activation of the popup HWND. These helper fixes prevent empty popup captures and make the physical action checks repeatable.

CI exposed a fixed-delay assumption in the WPF reversal smoke check: sampling after a 70 ms delay did not observe an intermediate value on the runner. The check now verifies that opening installs an animation clock, then injects a held partial clock to test replacement and continuity deterministically. Actual pointer timing and geometry remain covered by the desktop captures; production animation timing is unchanged.

Validation uses the same Windows 11 10.0.26200 / SDK 10.0.401 / 96 DPI host and owned neutral desktop backdrops. Placeholder cases are interaction evidence only. The follow-up preserves the reference-derived 50 × 430 spines, 294 × 442 covers, 2 px gap, 8 px lift and 240 ms case transition; Fluent styling changes the utility UI. Final artwork/palette, Windows 10, actual 125%/150% scaling, high contrast and reviewer acceptance remain pending.

| Follow-up state | Before | After |
| --- | --- | --- |
| Fast pointer exit | [Stuck cover](evidence/phase-08/followup/before-rapid-hover-failure.png) | [Packed row after rapid sweeps](evidence/phase-08/followup/after-rapid-hover-idle.png) |
| Shelf utility controls | [Previous menu styling](evidence/phase-08/after-menu-hover.png) | [Fluent shelf menu](evidence/phase-08/followup/after-menu-hover.png) |
| Game actions / metadata | Click immediately invoked the game | [Action menu](evidence/phase-08/followup/game-actions.png), [metadata editor](evidence/phase-08/followup/metadata-editor.png), [restart](evidence/phase-08/followup/metadata-restarted.png) |
| Play result | [Classic dialog](evidence/phase-05/demo-invocation.png) | [Fluent dialog](evidence/phase-08/followup/demo-invocation.png) |
| Artwork / settings | [Previous artwork](evidence/phase-04/cached-artwork-picker.png), [settings](evidence/phase-06/settings-dialog.png) | [Fluent artwork picker](evidence/phase-08/followup/artwork-picker.png), [Fluent settings](evidence/phase-08/followup/settings-dialog.png) |
| Explorer shelf | [Previous desktop menu](evidence/phase-08/desktop-menu-hover.png) | [Fluent desktop menu](evidence/phase-08/followup/desktop-menu-hover.png) |

Follow-up acceptance on this host:

- [x] Native Windows restore / Release build: zero warnings/errors; all seven smoke suites passed on the final implementation.
- [x] Twelve alternating 20 ms pointer sweeps in preview and Explorer attachment; every exit restored packed spines. Stationary hover, ordinary sweep, keyboard focus/overflow and dropdown retention passed.
- [x] Physical left/right click and Enter/Space open actions; separate physical Play produces inert demo or missing-target Fluent dialogs. Mouse-menu dismissal restores a spine; popup focus retains its cover while open.
- [x] Local title/notes validation, identity preservation, atomic save/reset and actual process/editor restart. Reorder, remove and restore through Settings passed.
- [x] Fluent artwork/Sources/settings/tray UI, virtualized row ordering/hiding, minimum-size footer visibility, empty shelf, hidden refresh, duplicate activation, logon-style restoration and full exit passed.
- [x] Actual before/after desktop images recorded and compared; physical DVD metrics and transparent desktop input behavior retained.
- [ ] Reviewer acceptance; Windows 10, actual higher DPI/high contrast and earlier real-game/artwork/release/lifecycle gates remain open.

Records: [preview and rapid hover](evidence/phase-08/followup/preview-evidence.json), [game actions/restart](evidence/phase-08/followup/actions-evidence.json), [demo Play](evidence/phase-08/followup/invocation-evidence.json), [missing Play](evidence/phase-08/followup/missing-evidence.json), [Explorer attachment](evidence/phase-08/followup/desktop-evidence.json), [settings/tray/lifecycle](evidence/phase-08/followup/settings-evidence.json) and [fixture refresh/Sources](evidence/phase-08/followup/discovery-evidence.json). Additional images: [minimum-size Settings](evidence/phase-08/followup/settings-minimum.png), [Fluent Sources](evidence/phase-08/followup/sources-dialog.png), [missing-game guidance](evidence/phase-08/followup/missing-invocation.png) and [empty-shelf controls](evidence/phase-08/followup/empty-shelf-menu.png). Only isolated demos/missing synthetic installations were invoked; user startup registration and real games were not changed.

## User-requested follow-up plan — bounded, opt-in shelf movement

**Status:** Implemented and verified on PR #8; this plan was recorded before code changes. The user requested stopping the shelf at screen edges and making it stationary until movement is explicitly enabled.

1. Add a persisted **Enable shelf dragging** preference, default off (including existing settings that omit it). Expose it in the Fluent settings dialog and indicate the title grip's state. Preserve intentional placement through Settings.
2. Replace unrestricted preview dragging with a shared pointer-captured drag for the active preview or Explorer child. Bound the whole shelf window, including drawing gutters, to its current monitor's physical work area. Stop at all four edges, respond immediately when reversing from an edge and release capture on mouse-up, capture loss, menu transfer or shutdown. Keep desktop icon/input exclusions correct after moving.
3. Add settings default/save/restart and boundary regressions (negative monitor origins, scaling, oversized bounds), plus native window drag checks. Collect actual Windows before/after images and physical locked/enabled/edge checks with isolated demo data; run restore, Release build and all seven suites.
4. Update usage, evidence, risks and PR #8. Preserve reviewer and cross-version/DPI acceptance gates.

**Affected files:** neutral user preferences; Fluent settings UI; shared app-side drag/placement helper; owner/title grip and desktop input-region refresh; hosting/settings tests; Windows capture helper; README and this plan.

**Risks:** native child coordinates differ from physical screen coordinates; use the actual parent mapping. Animated menu geometry must not drop capture. A monitor's work area excludes its taskbar; negative origins and physical DPI must be honored. Movement is temporary, as preview dragging was previously; Settings remains the saved placement mechanism. No launch, startup or discovery changes.

**Rollback:** revert this follow-up to `d3d25e1`; older version-1 settings ignore the optional movement flag. Preserve settings and backup before downgrade because older saves may drop optional fields.


## Bounded movement implementation and evidence

The shelf position is locked by default, including existing version-1 settings without the optional `enableShelfDragging` field. **Settings → Enable shelf dragging → Save** enables the title grip in both preview and the actual Explorer child. The saved option survives restart; disabling it releases any active capture and restores the locked cursor/tooltip. Drag placement remains temporary, as preview dragging was before this change; the placement sliders remain the mechanism for a saved position.

A shared captured-pointer controller replaces unrestricted `DragMove`. It reads physical cursor/window coordinates, clamps the complete 1040 × 486 drawing surface to the selected monitor's work area and maps screen coordinates into the actual native parent for the desktop child. Motion is consumed even while stopped at an edge, so reversing has no dead zone. Mouse-up, lost capture, unloading, menu transfer and shutdown end movement. The menu stays open during title capture. Native window-position updates refresh screen-relative desktop icon exclusions; moving away from/back over a fixture icon verifies that exclusions follow the correct screen location. No polling timer or animation changes are introduced for dragging.

Actual desktop validation: Windows 11 **10.0.26200**, **96 DPI / 100%**, primary **1920 × 1080** with **1920 × 1032** work area. On baseline `d3d25e1`, a physical title drag moved the preview from `(440, 534)` to `(-310, 0)`, clipping its left end. The new default stayed at `(440, 534)` after the same gesture. After enabling movement, all four corners stopped inside the work area in both preview and Explorer attachment. Reversing moved immediately; releasing the mouse stopped further motion; disabling locked it again; a fresh process retained enabled movement. Captures use actual `CopyFromScreen`, owned neutral backdrops and isolated inert demos. The helper restores normal windows and the pointer, rejects unrelated overlays and does not change startup or launch games.

| Movement state | Actual Windows evidence |
| --- | --- |
| Prior unrestricted drag | [Clipped shelf at the left edge](evidence/phase-08/movement/before-unrestricted-edge.png) |
| Default lock | [Preview](evidence/phase-08/movement/preview-locked.png), [Explorer child](evidence/phase-08/movement/desktop-locked.png) |
| Explicit Fluent setting | [Enable shelf dragging](evidence/phase-08/movement/preview-movement-setting.png) |
| Left/top stop | [Preview](evidence/phase-08/movement/preview-top-left.png), [Explorer child](evidence/phase-08/movement/desktop-top-left.png) |
| Right/bottom stop | [Preview](evidence/phase-08/movement/preview-bottom-right.png), [Explorer child](evidence/phase-08/movement/desktop-bottom-right.png) |

The reference-derived physical DVD geometry remains **50 × 430** spines, **294 × 442** covers, **2 px** gaps, **8 px** lift and **240 ms** expansion. The new utility setting and movement boundaries change interaction only. Placeholder artwork/palette and earlier reference acceptance remain open; movement images do not establish final artwork fidelity.

- [x] Native Windows restore and Release build: zero warnings/errors; all seven suites passed on the final implementation.
- [x] Defaults and older settings are locked; the actual Fluent checkbox saves and survives restart.
- [x] Native preview/child movement stops at left, right, top and bottom, reverses immediately and releases capture when disabled.
- [x] Negative monitor origins, synthetic 100%/125%/150% geometry and oversized bounds are contained; these are geometry tests, not actual higher-DPI acceptance.
- [x] Desktop input/icon exclusions refresh after movement and restore correctly when moving back.
- [x] Physical preview and Explorer gestures verify default lock, all four stops, reversal, mouse-up, relock and process restart; before/after actual desktop images compared.
- [ ] Reviewer acceptance, Windows 10, actual higher-DPI/multiple-monitor checks and earlier release gates remain pending.

Machine-readable movement checks: [baseline](evidence/phase-08/movement/before-evidence.json), [preview](evidence/phase-08/movement/preview-evidence.json), [Explorer attachment](evidence/phase-08/movement/desktop-evidence.json). The work area is snapshotted for each gesture; display/topology change recovery retains its earlier lifecycle acceptance limits.

## User-requested follow-up plan — desktop widget and fullscreen pause

**Status:** Planned before implementation on PR #8; implemented and checked on Windows 11 at 100%. Reviewer acceptance and the remaining platform/lifecycle matrix are pending. The user requested desktop-only stacking and pausing the shelf when a fullscreen app exists, then returning after that app is closed/minimized.

1. Make the development launcher start the real Explorer widget by default, with an explicit Preview option. Make fresh app preferences choose desktop hosting; preserve saved explicit mode choices and the safe preview fallback. Initialize the desktop owner without showing/activating a foreground preview, including startup while another app is fullscreen. Normal windows continue covering the Explorer child; tray/duplicate activation must not raise it above them.
2. Observe top-level window foreground/geometry/visibility/minimize changes through out-of-context Windows events. Coalesce bounded checks, with no idle fullscreen polling. Pause for visible fullscreen windows on the shelf's monitor (even after they lose foreground); exclude minimized, cloaked, desktop and owned windows. Consider the Windows exclusive-Direct3D notification signal as a conservative fallback. Resume automatically without activation after fullscreen coverage ends.
3. When paused, close shelf popups, release dragging/focus, stop pointer reconciliation, cancel expansion clocks and hide/remove native shelf input. Keep the resident event listener/tray/settings so automatic resume and full exit remain possible. Defer nonessential Explorer icon refresh while paused; perform pending work after resume. Do not claim the process is terminated or promise zero CPU/memory use.
4. Add actual Windows native hook/geometry/lifecycle and WPF paused-state tests, run restore/Release build/all seven suites, and collect before/after desktop stacking/fullscreen/startup/resume captures and measured idle CPU samples with isolated inert demos. Update default-mode capture/package checks explicitly to retain preview verification in CI.
5. Record measured behavior, reference comparison, limitations and rollback, then update PR #8. Earlier reviewer, Windows 10, real exclusive games, actual mixed-DPI/topology/lifecycle acceptance remains open.

**Affected files:** app startup/launcher/default preference; app-side window-activity observer and host lifecycle; shelf interaction/animation suspension; native APIs; hosting/app/settings tests and capture/package helpers; README/manual matrix/this plan and owned evidence.

**Risks:** foreground-only detection misses fullscreen windows behind another app; monitor bounds differ from taskbar work areas and DPI-virtualized window frames. Global accessibility events need cheap filtering/coalescing and safe hook disposal. Hidden startup must preserve dialogs, fallback and complete exit. Resume must not activate or reposition a manually moved shelf. Explorer refresh and newly loaded game views must remain consistent while paused. OS exclusive-mode signals are not a complete graphics/game detector.

**Rollback:** revert this follow-up to `9023964`. Existing version-1 settings remain compatible; preserve the settings/backup before downgrade as earlier optional fields may be discarded by older saves. No game, artwork, launch identity or startup registration migration is introduced.

## Desktop widget implementation and evidence

`Start-App.cmd` now starts the desktop widget; `-Preview` explicitly selects the diagnostic window (`-Desktop` remains compatible). Fresh executable preferences also choose Desktop, while an explicit saved `desktopMode: false` remains Preview. The owner is initialized through its hidden HWND and never shown during successful desktop startup. Bounded shell fallback still opens the preview. Tray/duplicate Show controls reveals the desktop menu without focus/activation; during fullscreen pause it leaves the shelf hidden. Explicit Preview and owned utility dialogs remain available through the tray.

`FullscreenActivityMonitor` uses rooted, disposable out-of-context WinEvent hooks and coalesces foreground, top-level frame/visibility/minimize/cloak changes into one 100 ms check. It has no recurring idle timer. It checks visible nonminimized, noncloaked external top-level windows against the selected monitor's **full physical bounds**, preferring DWM frame bounds; a maximized taskbar work area is not fullscreen. Fullscreen coverage remains paused after another ordinary app becomes foreground. The shell's exclusive-Direct3D notification state is a conservative global fallback; it does not identify the occupied monitor. Presentation/busy notification state alone does not pause the shelf.

Pause hides the native child, clears its input region, closes shelf menus/selectors, releases capture/focus, stops pointer reconciliation and removes all expansion clocks. It defers event-triggered Explorer icon refresh until resume. The process, tray and native listeners stay resident to resume automatically; normal resume preserves the existing HWND/position and does not activate it. Recovery/topology changes retain their bounded rebuild path. Fresh game views begin collapsed while the shelf is suspended. The pause tests also exposed and fixed stale menu-hover input preventing expansion after resume.

Native restore/Release build and all seven suites pass with **zero warnings/errors**. New WPF checks cover active timer cancellation, partial animation removal, popup closure, stale input and resumed interaction. Native checks exercise actual global hooks with fullscreen geometry, minimize/restore/hide/show/destroy, one transition per state, no idle check timer and safe disposal. A real native child hides/removes its region and resumes without movement or foreground changes. Settings checks cover fresh Desktop defaults, omitted fields and explicit saved Preview.

The optional Hosting `--desktop` suite also passes actual Explorer attachment, owned-child loss/recovery, bounded fallback and disposal. Rerun [settings/tray evidence](evidence/phase-08/widget/settings-evidence.json) confirms saved Preview/placement/order, desktop round trip, duplicate menu reveal, hidden refresh, saved logon-style Desktop startup, an empty usable shelf and physical full exit. This uses native tray callbacks and physical menu clicks; a real tray-icon click, reboot/logon and actual Explorer restart remain pending.

Local self-contained package integrity, tamper rejection, bundled-runtime startup, saved preferences and clean exit pass on the existing Windows host. Package verification now waits up to 10 seconds for nonempty rendered UIA bounds and the exact expected visual case sequence; item count alone could arrive before layout coordinates in CI. It verifies all eight default IDs and all seven reordered/visible IDs after restart, and still checks unchanged settings/startup/payload hashes. Fresh-machine acceptance remains pending.

Actual desktop evidence uses Windows 11 **10.0.26200**, **96 DPI / 100%**, primary **1920 × 1080** with **1920 × 1032** work area. The helper uses isolated inert demos, owned neutral Explorer backdrops and ordinary/fullscreen probe windows; it restores other windows, pointer and foreground and does not change startup or launch games. It checks default startup without a mode flag, startup during fullscreen, normal-window occlusion/input and minimize exposure, fullscreen behind another foreground window, leaving/restoring/minimizing/closing fullscreen, duplicate activation while paused and unchanged placement. All pass.

| State | Actual Windows capture |
| --- | --- |
| Baseline `9023964` normal preview | [Before](evidence/phase-08/widget/before-preview.png) |
| Default Explorer widget | [Idle](evidence/phase-08/widget/after-desktop-idle.png) |
| Ordinary window receives input over the cases | [Covered](evidence/phase-08/widget/after-ordinary-window.png) |
| Native shelf hidden during fullscreen | [Paused](evidence/phase-08/widget/after-fullscreen-paused.png) |
| Fullscreen minimized / closed | [Resumed](evidence/phase-08/widget/after-resumed.png), [closed](evidence/phase-08/widget/after-fullscreen-closed.png) |

The [machine-readable checks and CPU samples](evidence/phase-08/widget/evidence.json) record 10-second process samples: baseline idle **0 ms**, widget idle **15.625 ms / 0.156% of one core**, paused **46.875 ms / 0.468% of one core**. Windows quantizes these short samples; the baseline was already idle and these figures do **not** establish a CPU speedup or zero activity. The suspended-state tests establish that animation clocks, pointer polling and native shelf input stop. Working set remains approximately **157–160 MiB** in this run because resume keeps the app resident; no memory reduction is claimed.

Reference comparison: rechecked the local, unredistributed Reddit frame and the before/after actual desktop captures. Packed 50 × 430 spines, 294 × 442 cover expansion, 2-DIP gaps and bottom alignment are preserved. Startup now follows the reference's desktop placement/stacking rather than showing a normal preview by default. Marked placeholder art, the eight-game library, depth/crop details and actual higher-DPI acceptance still differ from the reference and retain Phase 1's open gates.

**Remaining acceptance:** reviewer checklist, Windows 10, real exclusive Direct3D games (the OS signal is supplementary), virtual desktops/cloaking and actual mixed-DPI/multiple-monitor/fullscreen behavior, Explorer restart/power/topology lifecycle and prior platform/artwork/release gates. Fullscreen recognition is event driven and may take approximately the 100 ms coalescing interval plus dispatcher delivery. A tiny resident event listener/tray remains active; this does not terminate or restart the app process.

API choices follow Microsoft's [WinEvent hook contract](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwineventhook), [event constants](https://learn.microsoft.com/en-us/windows/win32/winauto/event-constants), [DWM frame/cloak attributes](https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/ne-dwmapi-dwmwindowattribute) and [shell notification-state contract](https://learn.microsoft.com/en-us/windows/win32/api/shellapi/nf-shellapi-shqueryusernotificationstate). The latter is not a general fullscreen start/stop notification, which is why window events and geometry are required.
