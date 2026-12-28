# Windows release acceptance checklist

## Taskbar replacements and monitor-sized overlays (2026-12-28)

[Smooth](https://github.com/fursonek/smooth) draws its bar in a click-through window the size of the monitor. Game Shelf took that for a fullscreen program and hid the Shelf or Dock while the bar was visible. Click-through windows, and layered tool or non-activating windows, no longer trigger the fullscreen pause; a fullscreen program below one still does.

- Release solution build passed with zero warnings and errors in an isolated copy. The new offscreen Hosting check passed on Windows and fails without the fix. A read-only look at the running Smooth confirmed the window's size and styles.
- The rest of Hosting `--background --monitor 1 --overlap-only` did not complete: a maximized window covered the secondary display. The unchanged code stops at the same check.
- [ ] Pending an authorized Windows desktop session with Smooth running, from Shelf and Dock: the desktop layout stays while the bar, Start and panels are open, with the bar always shown and hiding by itself; a real fullscreen game still pauses it; starting and quitting Smooth leaves it attached and correctly placed.
- Follow-up: **Settings → Dock options → Position and size → Space below** (0–200, default 0) keeps free space under the Dock for bars that do not reserve room. The desktop Dock, its preview window and a bottom launch glow rise together, and the Dock never leaves the work area. Release solution build had zero warnings and errors in an isolated copy; Core, Settings `--background` and App `--background --dock-only` passed on Windows, as did the Hosting placement decisions. The rest of Hosting stopped at the covered secondary display described above, so placement on the real desktop is untested.
- [ ] Pending an authorized Windows desktop session: with Smooth's bar at the bottom, raise **Space below** in both anchors until covers, titles and hover clear the bar; check Preview, Save, Cancel and Reset, 125%/150% scaling, how the flat lower edge of Edge-Connected looks when raised, and the Aurora launch glow.

## Games that need administrator rights (2026-12-25)

When Windows reports that a manual game or launch executable requires elevation, Game Shelf retries the same validated file through the Windows permission prompt. The 15-second launch timeout stops while the prompt is open.

- Release solution build passed with zero warnings and errors in an isolated copy. Launching and App `--background` passed on Windows. They cover the single retry, a declined prompt, plain access denial and platform protocols with a recording executor; no real permission prompt was shown.
- [ ] Pending an authorized Windows desktop session, from Shelf and Dock: launch a game that needs administrator rights and choose **Yes**, then **No**; leave the prompt open for more than 15 seconds; confirm the prompt comes to the front, and check the running indicator, playtime and focusing the running elevated game.

## Steam playtime (2026-12-24)

Steam games show the total and last played date from the local Steam client next to Game Shelf's own sessions. **Settings → Library & sources → Playtime → Use Steam playtime** turns it off.

- Release solution build passed with zero warnings and errors in an isolated copy. Core, Discovery, Settings `--background`, App `--background` and App `--background --dock-only` passed on Windows. They use invented Steam folders: account choice, ambiguous accounts, damaged and unknown files, placeholder dates, refresh, the switch, and never adding both totals.
- One read-only look at a real Steam client's file on the development PC parsed all of its games with playtime. The figures were not compared with Steam's own window.
- [ ] Pending an authorized Windows desktop session: compare several games with Steam's library page, before and after playing one; switch Steam accounts; check Game details, **Play history…** and the Games list in Settings.

## Game details (2026-12-24)

**Ctrl or Shift + left-click** on a game in Shelf or Dock lights its cover and shows its details above it, floating in the light without a card, beside a see-through picture of the game. The default Shelf and Dock are unchanged until the gesture is used.

- Release solution build passed with zero warnings and errors in an isolated copy. Core, App `--background` and App `--background --dock-only` passed on Windows. They cover the figures, panel placement at several scales, the light following a curved Dock cover, the gesture and Enter equivalents, holding the cover open, toggling, and closing for a launch. They also cover the development sample history (`--sample-playtime`), which is never saved. They never open the light or panel windows.
- Offscreen renders of the real views, light and panel were reviewed with placeholder artwork, and once with locally cached covers and logos: Shelf on dark and bright backgrounds and on a 1280×680 screen, and Dock in the middle and at the right end. These are not desktop captures.
- [ ] Pending an authorized Windows desktop session, in preview and Explorer-hosted Shelf and Dock: Ctrl+click, Shift+click, Ctrl/Shift+Enter and menu **Details** open the panel without launching; a plain click still launches. **Esc**, **✕**, an outside click, the same gesture and launching the game close it, and the cover returns to rest. The panel takes focus above other windows, and clicks pass through the light.
- Follow-up: long notes open with **Show more** and scroll by keyboard, game menus have **Open folder**, and **Play history…** also opens for demo games with development sample data. The Release solution build had zero warnings and errors in an isolated copy; App `--background`, App `--background --dock-only` and Settings `--background` passed on Windows. Folder checks cover rejected files, network, device, stream and missing paths without starting Explorer. The visible menu check was extended but not run.
- [ ] Pending an authorized Windows desktop session: **Show more/less** in the lit panel, including on a short screen; **Open folder** for Steam, Epic, Store and manual games and after a folder was removed; **Play history…** for a demo game with sample data, and still unavailable without it.
- Follow-up: the lines around the lit game now follow its size, place and upper edge until it stops moving, and the soft light is then redrawn to match. Before, a cover that kept growing by up to 24 DIPs after the light came on stayed outlined in its old shape. The new check moves a game under a light that is never shown.
- [ ] Pending an authorized Windows desktop session: open details on a Dock cover while it is still growing, and right after sweeping over its neighbors; the lines must stay on its edges and the soft light must match once it rests, without a visible jump.
- [ ] Pending an authorized Windows desktop session: the light is now drawn in the background and kept while nothing about it changed. Check that ignition and the panel still start together, that a late logo or a playtime update replaces the light without a flash or stretching, and that closing at once leaves nothing behind.
- [ ] Pending visual acceptance: before/after captures on dark and bright wallpapers with permitted artwork; text legibility without a card, especially small captions on bright wallpapers; the faded game picture; ignition, beam, dust and fade smoothness and CPU/GPU use; alignment with the cover while the Shelf expands and the Dock morphs; animations off and High Contrast.
- [ ] Pending hardware: 125%/150% and mixed DPI, a secondary monitor with a negative origin, and all taskbar edges.

## Sound packs (2026-12-25)

While **Settings → General → Sound effects** is on, a **Sounds** page offers 13 built-in packs, the user's own packs, volume, and a sound and switch for each of nine events. Menu, Game details and Dock (Smart Auto-Hide) sounds are new; the Dock ones start off. This replaces the General page's volume, **Test** and hover rows.

- Core, Settings `--background` and App `--background` passed on Windows from an isolated copy, and the solution built in Release. They cover pack storage and naming, custom sounds, picker filtering, Save/Cancel/Reset, one sound per action, and decoding every bundled clip. The decoded clips were also compared with ffmpeg's output. Nothing was played or heard.
- The Sounds page, picker and name dialog were rendered off-screen only.
- [ ] Pending an authorized Windows desktop session: listen to every pack at several volumes and judge loudness against the Game Shelf pack, hover latency on first use, and the default cue for each event. Browse the picker by mouse and arrow keys, click a selected sound again, search, and use Enter, Escape and double-click.
- [ ] Pending an authorized Windows desktop session: in Shelf and Dock, open and close game menus, choose Play, Details and Settings from them, open details on another game while one is lit, and close details by Escape and by clicking elsewhere. Each action must play one sound. Turn on the Dock sounds and cover and uncover the Dock.
- [ ] Pending: a Windows "N" edition without the Media Feature Pack. The Game Shelf pack must play, the other packs stay silent, and the page must say why.
- [ ] Not run: Hosting checks need a secondary display, so the new Smart Auto-Hide notification is only compiled.

## Sound effects (2026-12-24)

**Settings → General → Sound** adds opt-in hover, launch and failure sounds for Shelf and Dock, off by default.

- Release solution build passed with zero warnings and errors in an isolated copy. Core, Settings `--background` and App `--background` passed on Windows. They use a silent recorder and a nonexistent audio device, so no sound has been played or heard.
- [ ] Pending an authorized Windows desktop session: listen to all three sounds and **Test** at several volumes. In preview and Explorer-hosted Shelf and Dock, sweep the pointer, use arrows/Tab, open and close a game menu, launch an inert fixture and force a failure. Check loudness, latency, one sound per action, and none after a refresh, menu close or window activation. Confirm silence during a fullscreen app.
- [ ] Pending audio hardware: switch the default device, unplug or disconnect one mid-sound, and run with no device. The app must stay responsive, and the next sound must use the current device.

## Edge-Connected Dock side gap (2026-12-24)

At 100% Dock width, the Edge-Connected shape stopped 6 DIPs (scaled with Dock height) short of each side of the work area. It now fills the full width, as Floating already did.

- LiquidDock and Windows App `--background --dock-only` passed. The new side-contact check fails without the fix.
- [ ] Pending an authorized Windows desktop session: capture the Edge-Connected Dock before/after at 100% width and confirm both sides touch the screen edges at rest, with an end cover hovered, and at both ends of a scrolling library.

## Dock hero artwork (2026-12-24)

The artwork editor has a **Hero** tab. A saved hero replaces the cover in the Dock only.

- Windows Release restore/build passed with zero warnings and errors in an isolated copy. Artwork `--background`, LiquidDock, App `--background` and App `--background --dock-only` passed. Offscreen renders with synthetic images filled every Dock slot in Edge-Connected and Floating with 4 and 30 games; these are not desktop acceptance. SteamGridDB heroes were checked against fixtures only, not the live service.
- [ ] Pending an authorized Windows desktop session and a SteamGridDB key: list heroes for a real match, save one, and capture the Dock before/after in Edge-Connected and Floating with few and many games, at rest, hovered and during a launch animation. Confirm the hero fills each slot without gaps, the Shelf is unchanged, and **Reset this face** returns the cover.

## Desktop game menu input

The Explorer-hosted Dock uses the same temporary foreground window as Shelf to receive game-menu clicks. **Remove from shelf** saves the selected game's hidden state.

- Windows restore and Release solution build passed with zero warnings and errors. The App background suite stopped at the Shelf expanded-preview assertion. The Dock-only background suite stopped at the Liquid Formation material transition assertion. Both failures also reproduced in a comparison build without the menu change.
- [ ] Pending an authorized Windows desktop session. In preview and Explorer-hosted Shelf and Dock, right-click an inert fixture and select **Remove from shelf**. Verify that only the selected case disappears, stays hidden after restart, and returns after toggling its visibility in **Settings → Library & sources → Games** and saving. Capture the menu and before/after desktop state, then verify keyboard invocation and outside-click dismissal. The Hosting background subset was skipped because a secondary display was not verified.

## Action Bubble removal (2026-12-19)

Current scope is Shelf and Dock. Bubble views, controls and host adapters are removed; stored layout values 1 (Action Bubble) and 3 (retired Carousel) migrate to Shelf with other preferences retained. Bubble sections below are historical evidence, not current acceptance requirements.

Recorded validation: Windows-local isolated copy, .NET 10 Release solution restore/build pass with zero warnings/errors; Core (including v0/v1 retired-layout migration), Settings `--background`, and App `--dock-only --background` pass. App `--background` fails at the previously recorded board assertion: “The clear action is not hit-testable in the narrow viewport.” Initial build through the WSL UNC share failed with missing Core metadata assemblies; Windows-local compilation passes.

Hosting background checks were not run because a secondary display was not established. Settings dialogs, actual desktop before/after screenshots, input and visual acceptance remain pending; no interactive session was authorized.

Use the **installed or extracted candidate** on an actual Windows desktop. Record version, source commit, package SHA-256, OS build, display resolution/scaling, monitor topology, reviewer/date and evidence per row. Mark Pass/Fail/Blocked; leave unexercised rows Pending. Test with isolated data first. Real game launch/startup/Explorer/power tests are deliberate owner actions, separate from synthetic CI tests. Redact private paths, keys and unlicensed artwork from evidence.

Minimum matrix: Windows 10 x64 and Windows 11 x64, each at actual 100%, 125% and 150% display scaling; primary/secondary monitors including negative origins and mixed DPI. Changing a screenshot size is not a DPI test. Fresh-machine tests use a VM/physical account with no .NET SDK or Desktop Runtime installed; an existing developer desktop is insufficient.

| ID | Action and required result | Current evidence / status |
| --- | --- | --- |
| PKG-01 | Verify trusted archive hash, extract whole folder under a user path containing spaces; no admin prompt, installer, service or unwanted startup entry. Corrupt archive fails verification. | Automated candidate integrity checks; actual clean-machine security prompts pending |
| PKG-02 | On a fresh offline machine without .NET, run the executable from another current directory. Eight demo spines appear; no framework-install prompt/network request. Exit fully. | Bundled runtime observed on existing Windows 11 host; fresh machine pending |
| PKG-03 | Run Setup as a normal user; verify install folder, Start menu/optional desktop shortcut, upgrade and Apps & features uninstall. Preserve user data and foreign startup entries; remove only this installation's opt-in logon command. | Existing Windows 11 host: payload/startup/uninstall and owned/foreign startup fixtures pass; shortcut UI, fresh-machine/upgrade/security-prompt acceptance pending |
| VIS-01 | Capture idle, first/last hover, pointer sweep and keyboard focus at each actual DPI. Compare with the Reddit reference and [recorded measurements](../REFERENCE.md) using permitted art, honoring the user's flat-face/fixed-height preference. Packed spines, width expansion, constant height/alignment, exterior shadows, crop and desktop placement meet documented tolerances. | Placeholder/owned fixture screenshots; final visual comparison pending |
| HOST-01 | Attach on each monitor, keep normal apps above shelf, click empty desktop/icons/taskbar, Win+D twice, move taskbar where supported; controller stays accessible. | Windows 11 100% attachment plus Phase 3 native/physical icon-input checks below; full matrix pending |
| HOST-02 | Restart Explorer through Windows; tray/shelf recover or preview visibly reports failure within bounded attempts. Repeat sleep/resume, display removal/reconnect, primary-monitor change and mixed-DPI move. Exit leaves no owned child/notification icon. | Actual restart/power/topology changes pending |
| HOST-03 | Fresh/default startup creates only the Explorer widget, without flashing/activating its preview owner. Normal windows cover it and receive input; minimizing exposes it. Visible fullscreen on its monitor hides the child, closes popups/capture and cancels pointer/animation work. Restore, minimize, close and leave fullscreen; resume without activation or placement changes. Fullscreen behind another foreground window still pauses. Repeat startup during fullscreen and duplicate activation. Check exclusive graphics, virtual desktops and actual monitor/DPI matrix. | Windows 11 100% native events/WPF checks and physical owned-window captures; real exclusive games, Windows 10 and matrix pending |
| LIB-01 | Empty library stays empty; real Steam/Epic/supported GDK libraries agree with launcher installations. One unavailable source preserves others; Refresh/Cancel preserve the prior snapshot. Repeated refresh does not duplicate games. | Fixtures and local Steam coverage; real Epic/GDK/matrix pending |
| ART-01 | Choose permitted local cover/spine, crop/fit, refresh/reset one face. Restart offline: chosen images persist. Bad/missing image falls back without layout failure. Live SteamGridDB search/selection/cancel/rate errors preserve prior art and never reveal credentials. | Synthetic HTTP/cache and owned artwork evidence, including Phase 5 stable-case fit/reset checks below; live account/matrix pending |
| ART-02 | In Settings → Artwork save one key, close/reopen/restart, switch editor faces: shared saved connection, no per-game credential entry. Default automatic fetching fills confident real-game matches and derived spines, retains custom art, reports ambiguous matches, respects cooldown/auth failures, cancels/retries, and pauses/resumes with fullscreen. Hidden real games are included; demos never trigger downloads. Complete caches work offline without repeated downloads. | Native isolated credential/restart, mocked HTTP/jobs/cache and actual owned cover/derived-spine captures; live account/real-library match review pending |
| SET-03 | General, mode-specific Shelf options or Dock options, Library & sources, Artwork and Appearance categories use rounded navigation with visible keyboard focus, scroll at minimum size and retain footer Save/Cancel and bottom content padding. Shelf options appears only in Shelf mode; Dock options appears only in Dock mode and includes display selection, the eight-option **Dock Background** selector (Transparent, Solid, Mica, Mica Alt, Acrylic, Acrylic Thin, Custom Color, Custom Acrylic) with swatches and conditional custom controls (Mica/Acrylic options are frozen WPF fallback tints, not live blur — see Dock Background section below), and the 14-option **Launch Animation** selector with conditional Speed/Intensity/Effect color or shared Aurora controls and an animated preview/Replay (see Dock Launch Animation section below / DOCK-12 in [dock.md](../layout-modes/dock.md#acceptance-tracking)); it also has the **Visibility animation** controls — 13 Appearance choices (Unfold default), independent Disappearance (Reverse Appearance default or the same 13 choices), Speed/Intensity, Respect system reduced motion and explicit Preview Appearance/Disappearance buttons (see [Dock visibility animations](#dock-visibility-animations-2026-12-20) / DOCK-15). Normal Shelf options contain no obsolete board/widget/style/drag controls (size, placement and the illustrative demo preview remain; ordinary Apply/Save preserves stored legacy values unchanged); the display selector defaults explicitly to **Follow primary display**, shared by Shelf/Dock, and retains an unavailable pinned device; Dock color normalization to `#RRGGBB` applies only to edited fields (untouched stored `#AARRGGBB` keeps its appearance); appearance-only edits keep existing game views/attached desktop and same-display placement updates in place (see the preferences-review pending section below). Artwork shows a masked saved key, green Connected after successful validation and red Connection failed after rejection; double-click/Enter opens the selected game's editor. Only Refresh/Add/Settings/Exit remain in the shelf quick menu; tray Settings and an empty shelf stay usable. Key actions apply immediately; Cancel discards preference edits. | Earlier Windows 11 100% native dialog/menu/tray captures and synthetic connection states; the renamed mode-specific pages and Dock tray UI still require Windows visual/dialog acceptance; live account/actual DPI/monitor matrix pending |
| SET-04 | Set Item size to 50%, 75%, 100% and 150%, Save and restart in preview/desktop. Spines, covers, gaps and menu scale uniformly; default/reset is 100%. Hover reversal, native input, first/last keyboard focus and horizontal scrolling remain usable without clipped covers. Cancel retains the previous size; unsupported settings are preserved. Check short work areas and the actual DPI/monitor matrix. | Windows storage/dialog and WPF geometry/focus checks pass; actual desktop evidence recorded below. Actual higher/mixed DPI and short-work-area matrix pending |
| SET-05 | With a library wider than 1040 units but narrower than the work area, hover/focus the first and last cases in preview and desktop at 50%, 75%, 100% and 150%: the shelf widens to fit every spine plus one cover (and a wider fixed board) and no horizontal scrollbar appears; it stays at horizontal-position placement after library refresh/add/remove or board changes. A library wider than the work area still scrolls with every cover reachable. | WPF preferred-width check (30 cases at all four sizes, fixed 3000-unit board) passes in the App suite on Windows 11, 96 DPI, built with SDK 10.0.404 on Linux and run on runtime 10.0.12. Actual desktop/Explorer hover, real large library and higher-DPI evidence pending |
| SET-06 | The shelf board sits under the cases (no menu spine in the row) and never expands. Mouse click, right-click and Tab then Enter/Space/Down open its dropdown, centered on the board; Escape, another board click, a case click (no launch) or an outside click close it, in preview and **desktop** modes. With dragging enabled, dragging the board moves the shelf and a still press opens the dropdown. Tray Show controls and duplicate launch open it in desktop mode. Settings → Shelf board text, text color, height, fit/fixed width, four separate corner radii, color and PNG/JPEG image, and the separate dropdown text size (unchanged by Item size) apply on Save, survive restart, scale with Item size and resize/reposition the desktop shelf; invalid colors are refused; a missing image falls back to the color with a status note. | App/Hosting/Settings/Core suites pass on Windows 11 (96 DPI; fixture-level board geometry, keyboard open/Escape, suspension, native region, saved dialog values, validation). Isolated preview captures, 100% DPI, demo data: before menu spine vs after board at rest, case hover, mouse-opened dropdown (2 of 3 automated runs clean; the third showed keyboard input reaching the self-activating preview), case press closing without launch, board toggle, custom color/text/size and image board, and uneven corner radii on color and image boards (local, ignored `artifacts/shelf-board/`). The dropdown shadow is rendered on a separate background layer from its content. Windows 11 10.0.26200 at 96 DPI: an isolated HEAD plus dropdown change passed the seven Windows suites; actual desktop preview captures of the open menu before/after (`artifacts/dropdown-text/`) show the same action bounds, with a subtle text difference. The board deliberately differs from the original reference; placeholder cases do not establish VIS-01. Text clarity and shadow appearance at higher/mixed DPI remain pending. Desktop/Explorer mode, drag gesture, tray/duplicate paths and visual acceptance pending |
| SET-07 | In Settings, Apply appearance/layout edits repeatedly while the dialog stays open; verify the selected runtime layout changes, settings storage and logon startup remain unchanged, and automatic artwork is not started. Save persists the final draft. Cancel, Escape and window close restore the original runtime configuration after one or more Apply operations. A failed preview or failed save leaves the dialog usable and Cancel still restores the original runtime state. Credential actions remain immediate. | Windows restore and Release build pass with zero warnings/errors. Settings, App and Artwork background subsets pass; Settings checks nondurable preview, rejects ordinary saves during preview, retains failed preview saves for rollback, and serializes preview start with an in-flight save. An ordinary save paused inside startup registration confirms async preview start waits and captures the post-save state. Dialog close/Save interaction, automatic queue timing on the actual runtime, and desktop Apply/rollback captures remain pending because this pass did not use the interactive desktop. |
| RUN-01 | Left-click or press Enter/Space to play directly in preview/desktop. Right-click or use the context-menu key/Shift+F10 to open actions without launching; menu Play uses the same launch path. Outside clicks close actions and reach the target. Selected cover shows animated Launching…, then green Launch requested or red Launch failed; fixed height, motion preferences and suspension cleanup preserved. Exercise one owned real game per Steam/Epic/GDK/manual source. Working directory correct; duplicates/held keys suppressed; missing game/launcher/registration gives actionable guidance. Demo never launches. | Validation, owned native fixture and physical demo/missing/outside-click checks recorded below; real game acceptance pending |
| SET-01 | Reorder/hide cases, move shelf/monitor, restart; preferences persist, newly discovered games append, absent games retain preferences. Corrupt/newer primary/backup remains protected until explicit reset; denied/interrupted save preserves last-good data. A reset whose on-disk write succeeds closes as committed even if live refresh then fails, in which case it directs the user to restart Game Shelf to apply the defaults. | Automated storage/dialog/restart checks; interruption/matrix pending |
| SET-02 | Historical requirement, superseded for the normal UI by removal of the drag control from Shelf Settings (stored legacy dragging preference is preserved unchanged on ordinary Apply/Save; see the preferences-review pending section below). Shelf title dragging is locked initially and for existing preferences. Enable shelf dragging explicitly in Settings; preview/desktop stop at all four monitor work-area edges, reverse immediately and release on mouse-up/capture loss. Disable to lock again; enabled option survives restart. Use placement sliders for saved position. | Native fixtures and physical Windows 11 100% movement captures; Windows 10/actual DPI/monitor matrix pending |
| BOARD-01 | Exercise widget enablement, zone/order changes, mouse, keyboard, drag and overflow; search, source, favorites, clear and restart with stable shelf width. | Pending Windows interactive acceptance |
| BOARD-02 | Exercise Classic and alternative surfaces, advanced controls, picker, inert preview and menu approximation; custom style operations and image bundles. Verify Apply/Cancel rollback, effective session mode and atomic updates. | Pending Windows App/Settings background and BoardStyles image decode checks; interactive acceptance pending |
| BOARD-03 | Compare before/after actual desktop screenshots and reference at supported DPI and displays. | Pending authorized interactive session; placeholder art is not visual acceptance |
| TRAY-01 | Physically activate tray icon via mouse and keyboard including overflow area. Show/Hide controls, Settings, hidden Refresh, Preview and Exit work. Duplicate launch restores controller. Tray failure/fallback cannot strand hidden controls. | Native callbacks/menu actions and duplicate process checked; physical activation pending |
| START-01 | From stable local folder enable startup explicitly, reboot/logon and observe saved desktop/tray behavior. Windows Startup-app disable/delay behaves sensibly. Disable before relocation; re-enable from new folder; no stale entry. Isolated data cannot enable startup. | Unique registry fixture and `--logon` checks; actual reboot/relocation pending |
| OFF-01 | With network disconnected, startup/refresh/settings/cached art and manual/local discovery remain usable. Optional platform launcher may need its own login/network; app reports failures without losing the shelf. No idle scan/download/polling. | Offline fixture behavior; full offline scenario pending |
| UPG-01 | Exit/disable startup, deliberately request private data backup, extract new candidate to empty folder. Preferences/manual records/artwork persist. Roll back whole folder/compatible backup; unsupported schemas remain protected. No mixed runtime files. | Procedure documented; real deployed upgrade/downgrade pending |
| UPG-02 | With an isolated standard per-user installation and suitable release fixtures, explicitly check, cancel and retry a stable release check/download; verify progress, checksum rejection and unsigned disclosure. Confirm Setup handoff, exit, upgrade, settings retention and restart (including manual fallback for an installer without restart support); test offline/errors and portable/nonstandard manual guidance. Confirm unsaved Settings previews are restored before handoff. | Linux source-linked update smoke passes with HTTP/process fixtures, including checksum/tamper rejection and restart capability selection. Windows background checks, actual installer handoff, upgrade/restart and interactive Settings acceptance pending. Checksums do not establish publisher identity. |
| REMOVE-01 | Complete removal per PORTABLE: disable owned startup, remove only app credential, exit, delete app and assigned data. No app process/tray/owned Run entry remains; game files and unrelated registry/credentials unchanged. Reinstall is default inert desktop shelf. | Fresh-machine removal pending |
| REMOVE-02 | Repeat with an **explicit request** to keep private data/credential. Remove binaries/startup only; reinstall restores intended preferences/artwork/manual entries without enabling startup from saved JSON. | Preservation/removal pending |
| REL-01 | Check package inventory/notices, source-license decision, runtime servicing version, redacted evidence and every acceptance item above. Reviewer signs off with no critical open lifecycle issue before a stable release. | Runtime notices/inventory automated; owner licensing and final release review pending; v1.0 numbering does not close these checks |

## CI resident-feedback check (2026-10-16)

The [main workflow at `bb82ef2`](https://github.com/StarlessNight13/game-shelf/actions/runs/38763763974) compiled successfully, then failed in the App suite while waiting three seconds for the restored preview menu's rendered expansion endpoint. That lifecycle assertion is intended to check suspension cleanup. It now verifies an expansion clock is installed, suspends within the same dispatcher turn, and requires both the terminal-feedback timer and menu clock to stop, with expansion reset to zero. It no longer waits for rendering to finish before testing cancellation. Existing visible animation, focus and geometry checks remain in the App suite; all seven suites and both package checks still gate publication.

On the existing Windows 11 developer host, SDK `10.0.401` / runtime `10.0.12`, `scripts/Test-Windows.ps1` passes restore, Release build (zero warnings/errors) and all seven full suites for the corrected `bb82ef2`-based working tree. Raw logs remain ignored at `artifacts/windows-ci-baseline.log` and `artifacts/windows-ci-fixed.log`. The original runner also passes on this desktop, so the exact hosted-runner conditions have not been reproduced locally. A new GitHub run is needed after the correction is pushed; manual visual, platform, lifecycle and performance acceptance remains pending.

## v1.0.0 and automatic patch releases (2026-10-15)

The owner selected **v1.0.0** for the first release and automatic patch increments for subsequent main pushes. The project/local publisher default is `1.0.0`. The workflow selects the next stable `1.0.x` version from GitHub tags/releases, packages the same version into both formats, and publishes a stable release for the exact source commit. Main workflows use [GitHub's queued concurrency](https://docs.github.com/en/actions/how-tos/write-workflows/choose-when-workflows-run/control-workflow-concurrency) through version selection, build and publication; PR/manual checks do not publish. Tested tags are reserved only in the write-enabled release job. Interrupted publication reuses that commit's reserved version; existing complete releases retain their assets. Older resumed releases do not replace a newer Latest release. Reserved versions can leave gaps after a publication failure.

Read-only live history currently contains no tags/releases, and the actual selector returns `1.0.0`, unpublished. Windows restore/Release build completes with zero warnings/errors and all seven suites pass. The local `1.0.0` portable/installer pair, explicitly labelled `sourceDirty: true` on the `5f9c3ca`-based working tree, passes payload/version/provenance/runtime checks, portable startup/preferences restart, installed startup/exit/uninstall, data preservation and owned/foreign startup cleanup. No GitHub release/tag has been created in this session. Raw logs/packages remain ignored under `artifacts/release-versioning/`.

Version contract checks pass for initial/numeric next patches, series filtering, version floors, exact-commit reruns, reserved drafts, incomplete/prerelease rejection, paginated API history and API failures. Nine Bash dry-run cases use the real package/checksum files and an owned mock GitHub CLI: first publication, reserved tag, resumed draft, older resumed draft, already-published matching assets, conflicting tag/draft, changed published assets and corrupt checksum. They verify stable flags, exact commit/tag and attachment identity, preserve a newer Latest release and reject unsafe mutations. No dry-run command contacts GitHub. PowerShell syntax and workflow checks pass; `actionlint` 1.7.12 requires a narrow exception for the documented `concurrency.queue` keyword it does not yet recognize, while the queue/cancellation settings are checked separately. Actual GitHub execution still requires committing/pushing this configuration. All untested manual/platform/performance acceptance remains pending.

## Installer and automatic preview releases (2026-10-15)

The initial configuration built both a self-contained portable ZIP and a per-user Inno Setup installer from the **same verified payload**, with `0.1.0-preview.<run>.<attempt>` release numbering. That numbering is superseded by the owner's v1.0.0/automatic-patch choice above. All seven regression suites, the portable integrity/startup/preferences checks and installed-payload/startup/uninstall checks gate publication. A separate job with `contents: write` publishes only successful pushes to `main`, using the built-in GitHub token and the exact pushed SHA. Pull requests and manual runs retain fourteen-day artifacts without publishing. Release assets are the ZIP, `Setup.exe` and their two SHA-256 sidecars.

Local validation uses the uncommitted working tree based on `5f9c3ca`, Windows 11 `10.0.26200`, SDK `10.0.401` and .NET/Desktop runtime `10.0.12`. Restore/Release build completes with zero warnings/errors and all seven full suites pass. The `0.1.0-preview.20261015.1` local package is explicitly labelled `sourceDirty: true`; it is not a GitHub release. The 409-file portable payload passes hashes/inventory/runtime notices, tamper/path rejection, bundled-runtime startup, saved-order restart and clean exit. Inno Setup 6.7.3 compiles the installer from that archive. The compiler is extracted in portable mode from an official download verified by its GitHub asset digest and Windows Authenticode signature; no compiler installation is registered.

Normal installer checks and the extended startup fixtures pass in owned temporary install/data folders. Installed file sizes/hashes match the portable payload, the per-user uninstall registration records the expected version/location, the app loads its bundled `coreclr.dll`, and the inert preview starts/exits cleanly. Uninstall removes the executable/registration, preserves an isolated profile sentinel and a foreign GameShelf Run command, removes its own exact quoted `--logon` command, and restores the original startup state. The default test does not create startup fixtures; the explicit extended check refuses an existing GameShelf Run entry. No user game, normal profile data or saved credential is modified. Raw logs, package/check JSON and hashes remain ignored under `artifacts/release-automation/`.

`actionlint` and PowerShell syntax checks pass. The actual Bash release step passes both local artifact checksums and a command dry run verifies the exact source SHA, preview tag/flags and four attachments without contacting GitHub. GitHub token/release execution, installer shortcut UI, real deployed upgrades, clean-machine security prompts, Windows 10 and final release acceptance remain pending. Automatic preview publication does not close the performance plan or the existing manual gates.

## Action Bubble layout (implemented, pending Windows acceptance)

Action Bubble remains opt-in and only partially accepted. Before the stationary-layout revision, on 2026-11-16 the shared dirty checkout based on `615993f` passes Windows restore, Release build (zero warnings/errors) and all seven **full interactive** suites using SDK `10.0.401` / runtime `10.0.12` on Windows 11 `10.0.26200`, session 4, 1920×1080 / 96 DPI. The runner was invoked through Windows PowerShell against the WSL UNC checkout with `%LOCALAPPDATA%\GameShelf\dotnet-sdk\dotnet.exe`. Raw log: `artifacts/bubble-drag-fix/full-interactive-final.log`. This includes Core, Discovery, Artwork, Launching, App (Bubble geometry, hover/click and capture cancellation), Hosting and Settings; Hosting's separate `--desktop` recovery/resource path is not included. Tests use isolated stores/inert demos or owned fixtures; no user game or normal settings are used.

Focused physical Bubble evidence from the implementation worker remains at `artifacts/bubble-drag-fix/evidence.json`, `coordinates.json`, `physical-final.log` and the PNGs. The physical (-50,+50) drag moves the 56×56 button from (1740,124) to (1690,174), with intermediate coordinates retained. Edge stop/reversal, release without pinning, transparent hover gaps, icon selection, click pin/collapse and local-disk restart at window (1556,60) pass at 100%. `before-drag.png` / `after-drag.png` are before/after **movement on the fixed build**, not pre-fix build comparisons. On the tested WSL UNC share, replacing existing settings fails because `File.Replace` is not supported; Windows-local persistence passes. This does not generalize to all UNC paths.

Reviewed `before-drag.png`, `hover-icon.png` and `selected-icon.png` against [the Bubble diagram](../layout-modes/images/action-bubble.svg): upper-right round button and full circular arrangement agree structurally; circular colored `?` placeholders differ from the reference's illustrated rounded-square icons. Selected state shows an outline; the title-label presentation still needs explicit visual review. Styling/glow, animation feel, permitted final artwork and full visual acceptance remain pending. The separate Shelf visible in worker captures is incidental desktop context, not evidence about the tested process's layout count.

Fresh default Shelf checks also pass: `Capture-Preview.ps1 -CheckRapidHover -CheckInteraction -CheckMenu -IsolateDesktop` and `Capture-Desktop.ps1`, using isolated inert data. Logs/captures are at `artifacts/bubble-drag-fix/shelf-preview-final.log`, `shelf-preview/`, `shelf-desktop-final.log`, `shelf-desktop/`. Preview and actual `SHELLDLL_DefView` Explorer child retain 50×430 spines, 294×430 covers, 2-unit gaps and equal case/menu top and bottom. Actual desktop checks cover hover/sweeps/reversal, normal-window coverage, transparent padding, non-consuming outside-click dismissal, inert play, Settings and saved Preview switch. Comparison with retained `artifacts/performance/final/{preview,desktop}/` captures and [reference measurements](../REFERENCE.md) checks continuity of packed spines and horizontal expansion, with the user's flat-face/fixed-height override. These retained historical captures are not a matched immediate pre-fix build baseline. Final reference acceptance, authentic artwork, Windows 10 and higher/mixed DPI remain pending.

Stationary-layout revision: [current implementation and focused results](../layout-modes/action-bubble.md#stationary-layout-validation-2026-11-16) describe Circle rings, flat-top Hexagon shells, saved appearance and scrolling with no paging. `artifacts/bubble-orbits/build.log` records zero warnings/errors; `targeted-checks.log` passes geometry for 0/1/6/7/19/100/500 games and WPF interactions including all 200 games in a bounded viewport. The focused Settings-only Release run passes choice/visibility/save/restore after rebuilding only the stale Settings test project against existing dependencies (zero warnings/errors). Its initial stale binary ignored the flag and passed the ordinary Settings suite; migration is not executed by the focused path. No solution rebuild or full regression was run in this integration.

Current worker captures in `artifacts/bubble-orbits/` use 100% DPI placeholders, without a new pre-edit-build baseline. Hexagon follows the user reference's central flat-top hex plus six close neighbors. An earlier physical drag-delta assertion fails in `desktop-retry-failure.log`; passing retries remain in `desktop-checks.log`, and independent physical diagnosis is unresolved. This integration uses only synthetic Settings dialog events, with no pointer input or desktop app launch. Keep physical drag rerun, large-library scrolling, actual higher/mixed DPI and final visual acceptance pending.

Final bounded animation/host integration (2026-11-16): [behavior, evidence and limitations](../layout-modes/action-bubble.md#bounded-animation-and-host-integration-2026-11-16). One shared Windows Release solution build passes with zero warnings/errors, followed by one passing `--bubble-only` run (`artifacts/bubble-final-integration/build.log`, `bubble-checks.log`). No full suites rerun. Circle outward pop and Hexagon in-place scaling open in 240 ms / close in 160 ms; focused reversal, visible-only clocks, endpoint/suspension cleanup, retained buttons and scrollbar cache checks pass. Work elimination is established; FPS/CPU/baseline speedup is unmeasured. Prior isolated host native-region checks pass after the coalesced scheduler fix; retained actual-desktop before/after captures were inspected with unmatched timing and uncertain baseline-source provenance. One actual-desktop physical hover/icon-input probe per shape also delivered clicks during opening, after opening and during closing, using isolated inert local stores. Circle final coverage remained nine bounds after input; Hexagon emitted one inert-demo request during the repeated click sequence. Those observations limit endpoint and isolated-single-click acceptance; details and raw logs are in the linked evidence. No real game launched. No final visual or broad manual acceptance row is closed.

| ID | Action and required result | Current evidence / status |
| --- | --- | --- |
| BUB-01 | Opt-in selector in Settings → Appearance and persistence: choose Action Bubble and Circle/Hexagon, Save, restart restores both; Shelf remains default for existing/new users; v1 migration selects Shelf; Dock/Carousel cannot be saved as active. | Focused Settings-only check passes Circle default, option visibility, Hexagon save/reopen and retained preferences; earlier Core checks cover v0/v1 migration; physical selector round trip pending |
| BUB-02 | Restart restores layout and saved normalized bubble position; window clamped fully inside work area (taskbar included). | Local-disk physical restart restores window (1556,60) at 100%; `File.Replace` unsupported on tested WSL UNC share; Windows-local persistence passes; full placement matrix pending |
| BUB-03 | Stationary Circle rings or flat-top Hexagon honeycomb shells, central launcher plus six first-shell hex neighbors; 48-DIP cells, four-DIP gutters; content-sized viewport capped at 640 DIP per dimension with scrolling; no unreachable games. | Fresh geometry checks pass; physical top/right edge stop and reversal recorded at 100%; full boundary/multi-monitor matrix pending |
| BUB-04 | Single-click selects and shows label (no launch); double-click launches via validated launch service; demo games inert. | Fresh synthetic selection/no-launch check passes; physical selection outline captured; label review and real double-click launch pending |
| BUB-05 | Keyboard launch and arrow navigation: Enter/Space on focused icon launches; arrow keys move selection; Escape collapses ring only while expanded; Apps/Shift+F10 opens actions. | Synthetic preview-key checks pass (Enter/Space launch once, Escape collapse); real keyboard input and arrows/Apps pending |
| BUB-06 | No paging: two-axis scrolling retains all games; selection/game IDs preserved through refreshes; removal/reorder does not launch next icon. | Targeted synthetic 200-game scroll/focus and selection-stability checks pass; real input and removal/reorder pending |
| BUB-07 | Outside-click collapse still delivers the desktop click: non-consuming WH_MOUSE_LL observer only while expanded and not suspended; collapses on outside button-down; never swallows click. | Compile-verified only; Windows run pending |
| BUB-08 | Drag and position persistence: threshold = system drag distance; drag does not misread as click; a drag beyond the work area is clamped by the window/host layer; position saved and restored. | Physical (-50,+50), edge stop/reversal, release without pinning and local-disk restart pass at 100%; fresh capture-cancellation WPF check passes; `File.Replace` unsupported on tested WSL UNC share; Windows-local persistence passes |
| BUB-09 | Explorer attachment and click-through over desktop icons: shared hosting (IDesktopContentView adapters); desktop icons take priority where they overlap. | Worker desktop pointer/hover-gap checks recorded at 100%; shared Hosting and fresh Shelf Explorer checks pass; Bubble desktop-icon overlap matrix pending |
| BUB-10 | Fullscreen suspend/resume shared with Shelf: hides/pauses and resumes without activation or placement changes. | Shared Hosting fullscreen/suspension checks pass; Bubble-specific physical fullscreen matrix pending |
| BUB-11 | DPI 100/125/150 and multi-monitor/negative origin: geometry, clamping, monitor selection. | 100% physical placement/drag recorded; actual 125%/150%, mixed DPI and multi-monitor/negative-origin acceptance pending |
| BUB-12 | Reduced motion/high contrast support. | Compile-verified only; Windows run pending |
| BUB-13 | Real-game launch acceptance per platform (Steam/Epic/GDK/manual) identical to Shelf. | Compile-verified only; Windows run pending |
| BUB-14 | Run App and Hosting smoke suites on Windows; re-run Shelf regression rows to prove no default-layout change. | Historical seven-suite and Shelf captures pass; current targeted App/Settings checks pass; historical capture comparison recorded above; full visual/matrix acceptance pending |

## Launch feedback and outside-click dismissal (2026-10-11)

Checked the working tree based on `ace5612` on Windows 11 `10.0.26200`, SDK `10.0.401`, at 1920 × 1080 and 96 DPI. Windows restore, Release build (zero warnings/errors) and all seven smoke suites passed. WPF checks cover selected-case status/accessibility, unchanged vertical bounds, retained cover during focus changes, pending/terminal animation cleanup, Windows motion preferences, automatic clearing, replacement of an earlier terminal timer and suspension. The outside-click observer exists only while game actions are open and is removed on close or suspension.

Actual [preview results](../evidence/launch-feedback/preview-evidence.json) verify a single outside click dismisses actions and reaches an ordinary button once, while right-click/Play, direct activation, metadata, ordering/removal and restart retain their behavior. Actual [Explorer-hosted results](../evidence/launch-feedback/desktop-evidence.json) verify dismissal on empty desktop space and on a nonactivating ordinary window's button, without consuming the click. [Missing-target results](../evidence/launch-feedback/missing-evidence.json) verify physical click, Enter, Space and menu Play report **Launch failed** on the selected case alongside the existing actionable dialog; the inert demo checks report **Demo only**.

The [before cover](../evidence/launch-feedback/before-hover.png) and [pending frame 1](../evidence/launch-feedback/launching-frame-1.png), [pending frame 2](../evidence/launch-feedback/launching-frame-2.png), [accepted request](../evidence/launch-feedback/requested.png) and [failure](../evidence/launch-feedback/failed.png) are actual Windows screen captures of production controls. Pending/success/failure states are controlled fixture inputs, not a real game launch. [Measurements](../evidence/launch-feedback/feedback-evidence.json) record changing spinner angles and 294 × 430, 147 × 215 and 441 × 645 expanded bounds at 100%, 50% and 150% item size respectively. [Small](../evidence/launch-feedback/launching-50.png) and [large](../evidence/launch-feedback/launching-150.png) captures check the status panel at those extremes. Windows scaling remains 100% throughout.

Comparison retains the reference's narrow spines, 2-unit gaps and horizontal cover expansion, with the user's fixed 430-unit height and flat faces. The temporary outline and bottom status panel are intentional interaction additions; they introduce no vertical lift or permanent inset shading. Captures use inert placeholders, preserve normal settings/credentials and start no installed game. Permitted final artwork, real per-platform game launch, Windows 10 and actual higher/mixed-DPI acceptance remain pending.

## Direct play and right-click actions (2026-10-11)

Checked the working tree based on `ada8348` on Windows 11 `10.0.26200`, SDK `10.0.401`, at 1920 × 1080 and 96 DPI. Windows restore, Release build (zero warnings/errors) and all seven smoke suites passed. WPF checks verify that direct activation emits one launch request for the selected game without opening actions, the standard context-menu key opens actions without launching, menu Play keeps game identity, and suspended shelves ignore both activation and context-menu input. Existing launch checks retain local validation, repeat suppression and owned native process creation.

Actual [preview input results](../evidence/direct-play/preview-evidence.json) verify physical left-click, Enter and Space play directly; right-click opens actions without invoking and menu Play reaches the same result. [Direct demo result](../evidence/direct-play/direct-demo.png) and [right-click menu](../evidence/direct-play/right-click-actions.png) show the separate behaviors. Right-click actions also retain Escape/collapse, metadata editing, reorder/remove/restore and saved metadata after restart. [Missing-installation results](../evidence/direct-play/missing-evidence.json) and [error dialog](../evidence/direct-play/direct-missing.png) verify the same four inputs against an isolated absent Steam fixture. These checks launch no user game and preserve normal settings/credentials; real per-platform game acceptance remains pending.

Actual [Explorer-hosted input results](../evidence/direct-play/desktop-evidence.json) verify right-click opens actions without invoking, menu Play and direct left-click reach the inert demo result, and the Settings-to-preview switch still works. Stationary/full/rapid hover, fixed-height alignment, Show desktop, normal-window occlusion and transparent padding also passed on this host.

Earlier capture sections describe the input behavior of their recorded builds; click-to-open-actions observations precede this change.

## Flat faces and fixed-height hover (2026-10-11)

Checked the working tree based on `af14980` on the same Windows 11 host at 96 DPI. Windows restore, Release build (zero warnings/errors) and all seven smoke suites passed. WPF checks compare the same case/menu top and bottom at rest, halfway through expansion and fully expanded at 50%, 75%, 100% and 150% item sizes, including reversal and last-cover scrolling.

Actual Windows preview captures verify matching idle/hover height and vertical position: [50% results](../evidence/flat-cases/after-50-evidence.json) measure 215 px in both states, [100% results](../evidence/flat-cases/after-100-evidence.json) measure 430 px, and [150% results](../evidence/flat-cases/after-150-evidence.json) measure 645 px. Expanded menus share those bounds. At 100%, stationary hover, first/last cover, keyboard focus, a full pointer sweep and twelve rapid alternating sweeps also passed; all three sizes passed physical menu hover and keyboard navigation.

Actual [Explorer-hosted results](../evidence/flat-cases/after-desktop-evidence.json), [cover](../evidence/flat-cases/after-desktop-hover.png) and [menu](../evidence/flat-cases/after-desktop-menu.png) also verify the same 430 px height/top/bottom at 100% item size. Show desktop, stationary/full/rapid hover, normal-window occlusion, transparent padding, explicit inert Play and a Settings-to-preview switch passed. The desktop capture helper now uses the current Settings mode control instead of expecting the removed quick-menu Preview button, and checks vertical bounds directly.

| Visual change | Before | After |
| --- | --- | --- |
| Case faces and hover height | [Shaded cover, 442 px tall and lifted](../evidence/flat-cases/before-hover.png) | [Flat cover, 430 px and aligned with spines](../evidence/flat-cases/after-hover.png), [idle row](../evidence/flat-cases/after-idle.png) |
| Shelf menu | [Shaded/taller menu](../evidence/flat-cases/before-menu.png) | [Flat menu with unchanged height](../evidence/flat-cases/after-menu.png) |

[Baseline measurements](../evidence/flat-cases/before-evidence.json) record the previous 430-to-442 px growth. The updated faces remove inset edge shading and background gradients while retaining thin outlines and exterior contact shadows. Reference widths (50/294 units), 2-unit gaps and the 240 ms transition remain; flat faces, equal 430-unit heights and no lift intentionally follow the user's preference over the source's depth/height treatment. The artwork editor uses the same dimensions. These captures use inert demo artwork at 100% Windows scaling; actual higher/mixed DPI, permitted authentic art and final visual acceptance remain pending.

## Settings and item-size validation (2026-10-11)

Checked the working tree based on `af14980` on Windows 11 `10.0.26200`, SDK `10.0.401`, 1920 × 1080 at 96 DPI (100%). Windows restore, Release build (zero warnings/errors) and all seven smoke suites passed. The artwork suite was rerun after ensuring that unauthenticated CDN downloads cannot validate or reject an API key. Settings storage checks cover legacy default size, invalid/nonfinite sizes, restart and the actual dialog's saved slider value.

Actual preview/Explorer captures at [50%](../evidence/settings-updates/size-50-evidence.json), [75%](../evidence/settings-updates/size-75-evidence.json) and [150%](../evidence/settings-updates/size-150-evidence.json) verify the slider, physical spine bounds, restart size/placement, scaled menu reveal, tray actions and full exit. Separate hover checks cover [50%](../evidence/settings-updates/hover-50-evidence.json), [75%](../evidence/settings-updates/hover-75-evidence.json), [100%](../evidence/settings-updates/hover-100-evidence.json) and [150%](../evidence/settings-updates/hover-150-evidence.json): stationary pointer, full sweep, twelve rapid alternating sweeps, first/last cover, exit collapse, keyboard focus and menu navigation. These percentages are item sizes at 100% Windows scaling.

An isolated fixture window verifies the saved-key mask, automatic validation of an unverified saved connection, green success/red failure and a physical double-click into the correct actual artwork dialog; [interaction results](../evidence/settings-updates/interaction-evidence.json). Connection responses and credentials are synthetic; this does not validate a live account. Screenshot probes restore the pointer/desktop, do not launch a game and do not change normal-profile artwork credentials or startup registration.

| Surface | Before | After |
| --- | --- | --- |
| Settings navigation | [Solid selection block](../evidence/settings-updates/before-settings.png) | [Rounded rows and selection marker](../evidence/settings-updates/after-settings.png) |
| Item sizing | Fixed reference dimensions | [75% size control](../evidence/settings-updates/item-size-setting.png), [idle](../evidence/settings-updates/size-75-idle.png), [hover](../evidence/settings-updates/size-75-hover.png) |
| Saved artwork connection | Empty saved-key input and plain status text | [Masked key and green Connected](../evidence/settings-updates/connected.png), [red failure](../evidence/settings-updates/failed.png) |
| Page/footer spacing | Content reached the page edge | [Artwork page bottom padding](../evidence/settings-updates/artwork-bottom-padding.png), [minimum Settings size](../evidence/settings-updates/minimum-settings.png) |
| Artwork list activation | Edit button | [Actual editor opened by physical double-click](../evidence/settings-updates/double-click-editor.png); Enter is also supported |

These captures precede the flat-face/fixed-height change recorded above. Compared with the locally inspected source frame, their [default 100% capture](../evidence/settings-updates/size-100-hover.png) retained 50 × 430 spines, 294 × 442 covers, 2-unit gaps, synchronized lift and the 240 ms transition. At 75%, actual rounded pixel bounds were 38 × 323 and 221 × 332. Demo colors and derived titles still differ from the source artwork/logos. Windows 10, actual 125%/150% or mixed display DPI, high contrast, short-work-area behavior, live service, real games, shell/power/logon lifecycle and final reference/release review remain pending.

## Performance optimization — Phase 1 in progress (2026-10-11)

Initial source revision: `a2c025f`; the Phase 1 edits are an uncommitted working tree based on that revision. Environment: Windows 11 Pro `10.0.26200`, .NET SDK `10.0.401`, AMD Ryzen 7 5800X, AMD Radeon RX 6600, 16 logical processors, one 1920 × 1080 display at 96 DPI. The baseline and post-edit captures use isolated inert demo data. Raw captures and JSON are in the local ignored `artifacts/performance/baseline/` and `artifacts/performance/phase1/` directories.

`scripts/Test-Windows.ps1` passed before and after the edits: Release restore/build completed with zero warnings/errors, and all seven smoke suites passed. `Capture-Preview.ps1 -CheckRapidHover -CheckInteraction` passed before and after, including twelve alternating 20 ms pointer sweeps, keyboard focus, first/last cover and exit collapse. `Capture-Desktop.ps1` passed before and after on the actual Explorer child, including menu/launch input, outside-click delivery, occlusion, transparent padding and the Settings-to-preview switch. Both captures measured 50 × 430 idle spines, 294 × 430 expanded cases and a 430-unit expanded menu at 100% item size. The inert placeholder screenshots were visually compared; no geometry or alignment change was observed. They do not establish final artwork acceptance.

The existing widget capture's single 10-second process sample recorded desktop-idle CPU at 0 ms in 10,027 ms before and 0 ms in 10,025 ms after. Fullscreen-paused CPU was 46.875 ms in 10,023 ms before and 46.875 ms in 10,017 ms after: 0.468% of one core in each run, or about 0.029% of 16 logical processors. Working set was 162,607,104 bytes idle and 168,071,168 bytes paused before; 162,598,912 bytes idle and 165,875,712 bytes paused after. These are single diagnostic samples, not a repeated benchmark; the capture does not record private bytes and these idle/paused readings do not measure animation performance. No CPU or memory improvement is claimed.

The implementation now sets invariant case/menu height once, applies case/menu z-order only when the required layer changes, avoids per-frame visual-parent lookup by retaining the case's current item container, and changes menu visibility/hit testing only when those states cross their thresholds. `UpdateGeometry` call frequency and elapsed time, row Measure/Arrange counts and timing, animation frame pacing, managed allocation and interaction CPU have not been measured. Phase 0's repeatable benchmark/profiling exit gate and Phase 1's performance acceptance remain **pending**; Windows 10 and higher/mixed-DPI checks also remain pending.

## Performance optimization — Phase 2 profile (2026-10-11)

Profiled the current working tree based on `a2c025f` on the same Windows 11 Pro `10.0.26200` host: .NET SDK `10.0.401` / runtime `10.0.12`, Ryzen 7 5800X, Radeon RX 6600, 16 logical processors, 1920 × 1080 at 96 DPI, WPF render tier 2. The diagnostic WPF preview host used the production `ShelfView`, `GameCase` and `ShelfMenu`, with the normal 1040 × 544 test window. It warmed both transition directions, then ran three repetitions of ten open/close cycles at each catalog size. Eight entries came from the inert demo source; 50/200 were synthetic entries marked demo with no launch target. The pointer timer was inactive. Counters/timers compile only with `GameShelfPerformanceDiagnostics=true`; ordinary builds omit them. Raw JSON is local and ignored at `artifacts/performance/phase2/animation-layout.json`.

| Inert entries | Case width: case-panel Arrange calls / median time (range) | Menu width: shelf-row Arrange calls / median time (range) |
| ---: | ---: | ---: |
| 8 | 432 / 99.51 ms (97.74–129.87) | 432 / 10.79 ms (10.76–11.39) |
| 50 | 238 / 83.84 ms (83.37–88.99) | 239 / 6.49 ms (6.40–6.52) |
| 200 | 242 / 97.23 ms (93.12–106.54) | 243 / 6.52 ms (6.36–6.62) |

The case-panel Arrange totals cover 20 transitions over median wall runs of 5.27–5.59 seconds, about 1.5–1.9% of elapsed time. Menu expansion's shelf-row Arrange totals are about 0.12–0.20% of elapsed time. These panel timings include their child layout and must not be added to per-control timings. Median process CPU normalized across 16 logical processors was 2.37%, 2.03% and 2.35% for case expansion at 8/50/200 entries, and 2.00%, 1.71% and 1.98% for menu expansion. This is an interaction-only preview-host sample, not idle CPU or a before/after improvement. The measured layout share did not support the complexity and input-coordinate risk of a transform/clipping prototype, so the existing width animation is retained.

The test host measured WPF Measure/Arrange and animation-property callback counts, not compositor presentation or actual displayed frame pacing. Pointer-driven 50/200-case operation, 50%/75%/150% item sizes, higher/mixed Windows DPI, other displays and Windows 10 remain unmeasured. To repeat the local profile on an interactive Windows desktop:

```powershell
dotnet build tests/GameShelf.App.SmokeTests/GameShelf.App.SmokeTests.csproj -c Release -p:GameShelfPerformanceDiagnostics=true
dotnet tests/GameShelf.App.SmokeTests/bin/Release/net10.0-windows/GameShelf.App.SmokeTests.dll --measure-animation-layout --output artifacts/performance/phase2/animation-layout.json
```

After the probe-only panel wrapper change, `scripts/Test-Windows.ps1` passed Release restore/build with zero warnings/errors and all seven smoke suites. `Capture-Preview.ps1 -CheckRapidHover -CheckInteraction -IsolateDesktop` passed on the actual Windows desktop at 100% scaling: idle 50 × 430 and hover 294 × 430, unchanged top/bottom, stationary hover, full sweep, first/last cases, twelve rapid alternating sweeps, collapse and keyboard focus. `Capture-Desktop.ps1` passed on the actual Explorer child, including the 430-unit menu/case alignment, outside-click delivery, normal-window occlusion, transparent padding and inert demo actions. Phase 1 and Phase 2 screenshots were visually compared; no geometry or alignment change was observed. These placeholder captures are not final artwork acceptance.

This is a Phase 2 conditional no-change decision only. Phase 0's complete repeatable baseline, Phase 1's performance acceptance, actual monitor frame pacing, other DPI/OS configurations and full release acceptance remain open.

## Performance optimization — Phase 3 region computation (2026-10-11)

Compared the incoming working tree based on `e800b50` (including the existing Phase 2 diagnostics) with the uncommitted Phase 3 candidate on Windows 11 Pro `10.0.26200`, SDK `10.0.401` / runtime `10.0.12`, Ryzen 7 5800X, Radeon RX 6600, 16 logical processors, two 1920 × 1080 Windows displays (primary at origin 0/0; secondary at 1920/0), primary at 96 DPI, render tier 2. Both probes use the production `DesktopShelfWindow` actually parented to Explorer, inert synthetic entries, identical menu content and 100% item size. Each catalog size has three repetitions of ten case and menu open/close cycles, a two-second idle probe, 60 unrelated-window layout updates, and ten resize/scroll/one-pixel-move cycles. Warm-up exercises both animation directions; pointer polling is disabled in this diagnostic fixture. Raw reports, logs and captures are local and ignored under `artifacts/performance/phase3/`.

The shelf caches case, viewport and horizontal-scrollbar identities, with fresh transforms on every bounds computation. Size/visibility, items/generator, menu, scroll, item scale, template and load/unload changes invalidate the appropriate state. Dirty geometry still updates synchronously on `LayoutUpdated`; native position/DPI notifications queue at most one dispatcher operation, above input priority, with cancellation on suspend/release. Unchanged physical window bounds suppress the duplicate position messages caused by `SetWindowRgn`. Pixel rounding, viewport clipping, 8-DIP shadow/focus padding, separate icon exclusions, GDI ownership and preview fallback are retained. Ordinary builds omit the counters; no polling or animation throttle was added.

The table reports median calls and elapsed milliseconds per ten open/close cycles; bounds-time ranges cover all three repetitions. Update includes bounds and native Apply, so timings must **not** be added.

| Entries | Transition | Expensive Update / bounds calls, before → after | Bounds ms, median (range), before → after | Entire Update ms, before → after |
| ---: | --- | ---: | --- | ---: |
| 8 | Case | 671 → 308 | 26.34 (24.80–30.77) → 4.53 (3.74–5.00) | 159.11 → 130.92 |
| 8 | Menu | 678 → 314 | 30.93 (30.52–31.35) → 5.21 (5.18–5.22) | 185.27 → 149.04 |
| 50 | Case | 419 → 197 | 67.37 (66.19–75.03) → 6.69 (6.43–6.75) | 153.99 → 93.90 |
| 50 | Menu | 427 → 199 | 79.08 (78.32–98.39) → 11.00 (10.94–12.40) | 176.29 → 110.96 |
| 200 | Case | 411 → 197 | 292.10 (268.80–298.36) → 20.50 (20.37–21.45) | 379.24 → 105.81 |
| 200 | Menu | 423 → 200 | 318.50 (306.82–330.92) → 35.13 (34.88–38.99) | 403.47 → 132.93 |

Unrelated layout still generates exactly 60 `LayoutUpdated` callbacks per probe; expensive Update/bounds calls fall from 60 to 0, with zero native Apply calls in both builds. Median callback time at 8/50/200 entries falls from 5.18/14.95/57.95 ms to 0.04/0.04/0.05 ms. Every brief idle probe records zero layout/region calls, and median process CPU is zero at each catalog size; these are **not** the required three 60-second Phase 0 idle runs. Short unrelated-layout CPU readings are noisy and show no uniform process-CPU improvement.

At 200 entries, median case-hover process CPU normalized across 16 logical processors is 2.493% → 2.194%, and menu-hover CPU is 2.181% → 1.714%. Managed allocations for those complete workloads are 30.64 → 21.15 MB and 20.05 → 9.86 MB respectively (decimal MB; includes rendering and the fixture). Native Apply frequency remains tied to changed physical geometry: menu median 200 → 200 calls; case median 193 → 197 as callback cadence varies. The 200-entry menu Apply time rises from 80.04 ms (79.24–80.48) to 94.22 ms (92.04–98.36), triggering the plan's 10% review threshold. Inspection found unchanged native region-combination/ownership logic and correct input coverage. The extra 14.18 ms per roughly 6.5-second workload is outweighed by a 270.54 ms reduction in total Update and lower process CPU/allocations; retain the candidate without claiming a native-call latency improvement. Native call counts are not presented frames.

Private memory is not materially reduced: 200-entry hover snapshots span 266.4–270.1 MiB before and 269.5–276.6 MiB after; these are workload snapshots, not a steady-state leak study. The profile's GDI counts stay bounded at 41–43 before and 41–44 after. Dedicated native checks separately replace icon regions and suspend/resume twenty times at each of four item sizes without GDI growth beyond the two-object fixture tolerance.

Reproduce the targeted comparison on an interactive Windows desktop:

```powershell
dotnet build tests/GameShelf.Hosting.SmokeTests/GameShelf.Hosting.SmokeTests.csproj -c Release -p:GameShelfPerformanceDiagnostics=true
dotnet tests/GameShelf.Hosting.SmokeTests/bin/Release/net10.0-windows/GameShelf.Hosting.SmokeTests.dll --measure-desktop-regions --output artifacts/performance/phase3/regions.json
```

Validation: Windows `scripts/Test-Windows.ps1` passes before/after, with Release restore/build at zero warnings/errors and all seven suites. New Hosting regressions check independently derived visible-face corners and empty-space edges during contraction/reversal, replacement/reorder/remove/restore, menu replacement, overflow scroll/resize, viewport template reload, unload/reload and repeated suspension at 50%/75%/100%/150% item size. The separate Hosting `--desktop` run passes actual Explorer attachment, owned-child destruction/recovery, notification paths and disposal; it does not restart Explorer or change physical display settings.

A separate physical icon probe passed at 96 DPI: the fixture temporarily overlapped an existing desktop icon with a visible case, verified Explorer `SysListView32` owned its input, observed the case at 81 px during expansion, and confirmed one single click selected the icon without opening it. The probe restored selection, shelf placement and pointer; its report is `artifacts/performance/phase3/after/desktop/icon-click-evidence.json`.

`Capture-Preview.ps1 -CheckRapidHover -CheckInteraction -IsolateDesktop`, `Capture-Desktop.ps1` and `Capture-Widget.ps1` pass on the actual primary desktop at 96 DPI. Cases retain 50 × 430 idle / 294 × 430 expanded bounds, menu alignment, twelve rapid sweeps, keyboard/game actions, outside-click delivery and foreground-window occlusion. Fullscreen hides/stops the shelf and resumes it without activation or placement changes. First- and last-hover desktop PNGs are byte-identical to the baseline; visual inspection retains the measured reference proportions and flat/fixed-height preference. Baseline idle/menu images include small unrelated-window overlays, so those complete images are not pixel-identical comparisons. Placeholder artwork does not establish final visual acceptance. `Capture-Desktop.ps1 -MonitorIndex 1` also passes on the secondary display at 96 DPI (child left 2360/top 542, unchanged 50/294 × 430 case geometry and click-through/interaction checks).

One exploratory combined capture timed out on direct demo activation; later combined runs and both final standard desktop captures passed that check. The timeout cause was not established. Independent agent review approved the source, tests and measured improvement with the recorded native Apply tradeoff.

Final artwork/reference acceptance, Windows 10, actual higher/mixed DPI, negative-origin physical monitors, actual monitor presentation/frame pacing, shell restart/power lifecycle and the complete Phase 0/1 gates remain pending. The temporary plan is retained; the Phase 3 change included no later-phase implementation.

## Performance optimization — Phase 4 pointer candidate (2026-10-11)

Compared the incoming uncommitted Phase 2/3 working tree based on `e800b50` with the uncommitted Phase 4 candidate on the same Windows 11 `10.0.26200` host: SDK `10.0.401` / runtime `10.0.12`, Ryzen 7 5800X, Radeon RX 6600, 16 logical processors, 1920 × 1080 primary display at 96 DPI, render tier 2. Both pointer probes use a 1040 × 544 production `ShelfView` in a WPF preview window and inert 8/50/200-case fixtures. Each catalog gets 100 warm-up lookup pairs and three repetitions of 1,000 empty-row seam lookups, 1,000 visible-face seam lookups, 1,000 empty-row pointer updates and four physical 25-point sweeps at 20 ms. Native callbacks may coalesce, so sweep call counts vary. An additional unchanged-baseline run checks process-CPU variability. All reports, logs, intermediate experiments and screenshots stay ignored under `artifacts/performance/phase4/`.

Seam lookup now shares the existing case-identity cache, with its item/generator, template and load/unload invalidation. It translates the current axis-aligned row corners to reject empty space before visiting every case; points inside the row still use fresh per-face transforms in catalog order. The 2-DIP allowance is in shelf coordinates at every item size. No polling or animation throttle was added. The existing 50 ms timer remains active during pointer interaction so it can detect a covering window or missing native leave notification; it stops on empty space, popup ownership or suspension as before.

Median wall milliseconds per 1,000 calls, before → after:

| Entries | Empty-row seam | Visible-face seam | Empty-row pointer update |
| ---: | ---: | ---: | ---: |
| 8 | 7.70 → 1.41 | 4.84 → 4.31 | 12.03 → 3.15 |
| 50 | 17.50 → 0.60 | 3.94 → 3.73 | 16.44 → 1.25 |
| 200 | 68.73 → 0.60 | 3.96 → 5.78 | 70.64 → 1.82 |

Repeated descendant visits fall from 16,000/100,000/400,000 to zero for the 8/50/200 empty-row lookup workloads. Measured managed allocation for those lookup loops falls from 1.62/9.68/38.48 MB to zero (decimal MB; excludes report construction). The 200-case visible-face microbenchmark is slower by 1.82 ms per 1,000 lookups, triggering review of the plan's 10% threshold. The row rejection adds two coordinate translations; this synthetic workload deliberately calls the fallback inside faces that normal `InputHitTest` already resolves. Retain the small candidate for its empty-row savings, while recording the tradeoff and leaving independent review pending. An earlier cache-only trial showed no consistent large-catalog benefit; the retained version adds the row rejection without allocating its own transform.

In the eight-case physical sweeps, median seam time falls from 0.807 ms for 51 calls to 0.158 ms for 52 calls, and total pointer-update time from 4.440 to 3.538 ms. These timings overlap and must not be added. At 50/200 cases the seam fallback is used only about twice per sweep workload, with noise-level aggregate savings. Median whole-system sweep CPU is 5.570% → 6.029%, 2.598% → 3.103% and 2.466% → 2.753% for 8/50/200 cases. The unchanged baseline rerun records 5.768%/3.018%/2.896%; first-sweep rendering and later repetitions vary widely. The apparent >10% CPU increases against the first baseline are within that unchanged-baseline variability and are not consistently repeated. No overall process-CPU improvement is claimed. Private-memory snapshots and handle counts do not establish a leak study; handles remain in the baseline's observed 1449–1457 range. Idle CPU, steady memory after long cycles, GPU time and presented frame pacing are not measured here.

Shadow probes compare the current effect, a frozen shared effect with identical parameters, a 6-DIP blur and the existing hairline border without an exterior effect. Both opaque and transparent layered WPF windows run 8/200 inert cases, five open/close cycles per repetition and three repetitions. The layered probe is a normal window, not an Explorer-hosting acceptance check. Repeat both variant orders: with current first, eight-case CPU initially appears to improve from 4.554% to 2.574% (opaque) and 4.188% to 2.370% (layered) for shared effects. With current last, that advantage disappears. The table shows whole-system median CPU in the reversed-order runs:

| Host / entries | Current | Frozen shared | Reduced blur | Border only |
| --- | ---: | ---: | ---: | ---: |
| Opaque / 8 | 2.569% | 2.528% | 2.458% | 3.842% |
| Opaque / 200 | 2.372% | 2.359% | 2.461% | 3.457% |
| Layered / 8 | 2.123% | 2.257% | 2.109% | 3.930% |
| Layered / 200 | 2.143% | 2.166% | 2.344% | 3.573% |

All 8/200 case effects are already frozen; only the menu's effect is unfrozen. Startup/order sensitivity and the inconsistent shared/reduced-radius results do not justify production changes. Border-only worsens CPU in these reversed runs and changes the appearance. Retain the 10-DIP blur, 3-DIP depth, 0.32 opacity and current layered-window rendering. These measurements do not isolate GPU cost or compare presented frames; no shadow or bitmap caching is added.

`Capture-Preview.ps1 -CheckRapidHover -CheckInteraction -IsolateDesktop` and `Capture-Desktop.ps1` pass before/after on the actual Windows primary desktop at 96 DPI. All compared preview PNGs (idle, hover, last cover, keyboard focus, post-sweep idle) and desktop PNGs (idle, hover, last cover, menu, occlusion) are byte-identical. Measured spines remain 50 × 430 and covers 294 × 430, with fixed top/bottom and menu alignment. Comparing the retained source frame and captures preserves the measured packed-spine proportions and the user's flat/fixed-height preference; placeholder palette, typography, cover/spine art and shorter demo-row extent still differ from the source and do not establish VIS-01 acceptance. Physical sweep, leave/re-entry, keyboard focus, right-click/Play, direct inert demo activation, outside-click delivery, empty-space click-through and runtime preview switching pass. `Capture-Widget.ps1` also passes current default desktop startup, ordinary-window coverage and fullscreen hide/resume without activation or movement.

Additional physical preview captures pass at 50%/75%/150% item size with `-CheckMenu -CheckInteraction -CheckRapidHover -IsolateDesktop`. Rounded native spine/cover bounds are 25/147 × 215, 38/221 × 323 and 75/441 × 645 pixels respectively; expanded menus have matching height. Stationary hover, full/rapid sweeps, first/last cover, leave/re-entry, keyboard focus and menu Tab navigation pass at each size. These are item-size changes at 96 DPI, not higher Windows scaling or additional Explorer-hosted size captures.

The current context-menu probe runs three repetitions of ten direct production `OpenActions` calls plus actual WPF menu-item focus navigation and close at 8/50/200 inert entries. Median construction/opening time for ten calls is 116.70/99.70/101.58 ms respectively, with ranges 91.19–158.55/72.33–106.64/99.73–123.85 ms. Wall medians are 2.42/2.31/2.41 seconds, including explicit 30 ms waits and asynchronous popup-close/hook cleanup. Native key delivery and full navigation latency are not isolated by these timings. Repeatedly injecting only a context-menu KeyUp was an unreliable benchmark fixture; the retained probe invokes the production handler directly, while existing smoke/capture checks cover normal input behavior. All 90 recorded cycles retain popup ownership without pointer polling, release the outside-click hook and invoke no game. The context-menu path was not optimized and has no claimed before/after gain.

Independent source review on 2026-10-13 found no blocking correctness issue in Phase 4, verified the documented raw lookup measurements and accepted the visible-face fallback tradeoff for progression to Phase 5. The reviewer did not run additional UI probes. Steady resource/leak and GPU/presentation profiling, actual Windows 10/higher/mixed-DPI/Explorer size-matrix checks and the earlier Phase 0/1 acceptance gates remain pending. Phase 4 is a candidate, not final performance or visual acceptance; the temporary plan is retained.

Reproduce the opt-in probes on an interactive Windows desktop; ordinary builds omit their counters and benchmark entry points:

```powershell
dotnet build tests/GameShelf.App.SmokeTests/GameShelf.App.SmokeTests.csproj -c Release -p:GameShelfPerformanceDiagnostics=true
dotnet tests/GameShelf.App.SmokeTests/bin/Release/net10.0-windows/GameShelf.App.SmokeTests.dll --measure-pointer-path --output artifacts/performance/phase4/pointer.json
dotnet tests/GameShelf.App.SmokeTests/bin/Release/net10.0-windows/GameShelf.App.SmokeTests.dll --measure-context-menu --output artifacts/performance/phase4/context-menu.json
dotnet tests/GameShelf.App.SmokeTests/bin/Release/net10.0-windows/GameShelf.App.SmokeTests.dll --measure-shadow-effects --output artifacts/performance/phase4/shadows-opaque.json
dotnet tests/GameShelf.App.SmokeTests/bin/Release/net10.0-windows/GameShelf.App.SmokeTests.dll --measure-shadow-effects --layered --output artifacts/performance/phase4/shadows-layered.json
# Repeat both effect hosts with --reverse-variants to check order/startup effects.
```

Windows `scripts/Test-Windows.ps1` passes before/after, including Release restore/build with zero warnings/errors and all seven suites. New WPF checks compare seam ownership against independently sampled current face bounds in catalog order at 50%/75%/100%/150% item size, including partial expansion/reversal, reorder/remove/restore, a 50-case overflow library, scrolling, viewport template replacement and unload/reload. Mapping invalidation does not start idle pointer polling. The first test attempt incorrectly used visual z-order as catalog order; correcting that oracle made the same production candidate pass. Existing keyboard, launch-feedback, context-menu, suspension and native-region checks also pass.

## Performance optimization — Phase 5 artwork refresh (2026-10-13)

Compared source `9deb29e` with the uncommitted Phase 5 candidate on Windows 11 Pro `10.0.26200`, SDK `10.0.401` / runtime `10.0.12`, Ryzen 7 5800X, Radeon RX 6600, 16 logical processors, two 1920 × 1080 displays and a primary desktop at 96 DPI; WPF render tier 2. The opt-in probe uses two 1040 × 544 WPF preview shelves and isolated 8/50/200 inert cases with owned 300 × 450 PNG covers and derived spines. It warms the cache and refresh path, then runs three repetitions of ten single-ID notifications. The baseline probe reproduces the original serial cache loads and two `SetGames` calls; the candidate drives the production refresh controller and binding updates. Notification timing excludes editor saves, network/provider matching and fixture creation; the saved image is unchanged during these repeated notifications. `UpdateLayout` and a dispatcher delay include binding/layout work, without measuring presented frames. Reports, environment, logs and screenshots remain ignored under `artifacts/performance/phase5/`.

Manual saves and automatic completions now signal the changed game ID. One dispatcher task merges queued IDs without a polling timer. Per-ID versions reject superseded results, including an early result changed while a later ID loads; catalog generations reject canceled/replaced libraries. Fullscreen suspension cancels/requeues unfinished visible loads, and disposal drops pending work and cached images. Catalog changes still reset the row; artwork-only changes update existing presentations in both shelves, preserving focus, scroll, hover clocks, action popups and launch feedback. Images shared by a cover and spine are read/hash-checked/decoded once under the existing cache lock, with separate selection metadata and one frozen pixel source. Sample fallbacks are reused within their presentation. No global decoded-image history or virtualization was introduced.

Median wall time (range) and managed allocation per ten notifications; decimal MB, including the test fixture's refresh/binding work:

| Entries | Cache loads, before → after | Blob reads / decodes, before → after | Shelf resets, before → after | Wall ms, before → after | Managed MB, before → after |
| ---: | ---: | ---: | ---: | --- | ---: |
| 8 | 80 → 10 | 160 → 10 | 20 → 0 | 653.36 (628.69–655.96) → 156.65 (148.07–158.85) | 52.20 → 0.96 |
| 50 | 500 → 10 | 1,000 → 10 | 20 → 0 | 3,239.16 (2,132.13–3,448.46) → 144.86 (143.28–145.47) | 317.55 → 0.89 |
| 200 | 2,000 → 10 | 4,000 → 10 | 20 → 0 | 7,136.97 (7,047.16–7,576.28) → 130.37 (100.51–145.51) | 1,247.14 → 0.72 |

Presentation construction falls from 160/1,000/4,000 to zero, and the first case's identity survives every candidate repetition. The 200-case fixture's median private-memory snapshot is 872.95 → 488.16 MiB; this is an observed workload snapshot, not an application memory budget. Managed allocation excludes native bitmap/texture storage. The raw CPU-time field also includes the post-workload forced collection; its interval differs from the wall timer, so no normalized CPU improvement is claimed from it.

An initial short candidate cycle probe showed rising private bytes, so a separate extended check rebuilt both catalog views and reloaded all artwork thirty times at each size, allowing 150 ms for rendering cleanup before collection and another 150 ms afterward at checkpoints. At 200 entries, checkpoints span 504.45–516.32 MiB, ending at 506.91 MiB; GDI objects stay at 38 and handles settle at 1,477 from cycle 6 through 30. At 50 entries, later private-memory checkpoints span 372.59–381.31 MiB and handles stay at 1,476. The eight-case process warms from 207.00 to 231.98 MiB, with handles 1,463 → 1,467. These finite fixture observations support retaining the candidate; they do not establish an unlimited-duration or full application lifecycle leak guarantee.

Reproduce the current probe on an interactive Windows desktop:

```powershell
dotnet build tests/GameShelf.App.SmokeTests/GameShelf.App.SmokeTests.csproj -c Release -p:GameShelfPerformanceDiagnostics=true
dotnet tests/GameShelf.App.SmokeTests/bin/Release/net10.0-windows/GameShelf.App.SmokeTests.dll --measure-artwork-refresh --output artifacts/performance/phase5/artwork.json
# Return to an ordinary build and run all seven suites.
./scripts/Test-Windows.ps1
./scripts/Capture-Artwork.ps1 -IsolateDesktop -CheckUpdates -OutputDirectory artifacts/performance/phase5/artwork
```

Windows restore/Release build completes with zero warnings/errors, and all seven smoke suites pass. New checks cover duplicate/multi-ID bursts, changed IDs from the automatic queue and actual editor, superseded results, catalog cancellation/removal, suspend/resume and late completion after disposal, frozen shared-image integrity, repeated sample fallback, reordered/removed mappings and a scrolled 50-case library. At 50%/75%/100%/150% item size, artwork updates retain presentation/container identity, keyboard focus, scroll, launch feedback and interactive bounds. Additional checks retain an in-flight hover clock and an open actions popup without restarting pointer polling. The first baseline runner failed its existing normal-window/fullscreen timing check; isolated sequential candidate runs pass it. An early capture oracle tried to inspect decorative cover text through UI Automation; the helper now checks actual fixture pixels because the button peer does not expose that text.

Actual Windows `Capture-Preview.ps1 -CheckRapidHover -CheckInteraction -IsolateDesktop` and `Capture-Desktop.ps1` pass before/after at 96 DPI. All five compared preview PNGs and all five Explorer PNGs are byte-identical. Spines remain 50 × 430 and covers 294 × 430, with unchanged top/bottom, menu alignment, physical hover/sweeps, keyboard focus, ordinary-window occlusion and outside-click delivery. The owned artwork shelf and cover-picker PNGs are also byte-identical. The spine-dialog comparison differs in 688 pixels confined to the face selector's keyboard-focus outline; the spine preview is unchanged. An intermediate capture included an unrelated overlay in the right margin; the final comparison uses unobstructed captures. Comparing the retained source frame preserves the measured packed-spine proportions and the user's flat/fixed-height preference, while placeholder artwork, palette, typography and demo-row extent still do not close VIS-01.

`Capture-Artwork.ps1 -IsolateDesktop -CheckUpdates` passes actual editor fit/save and face reset with no network or normal-profile changes. It re-queries the current automation tree to verify every case's runtime identity survives, and samples the captured selected face's margin to verify the expected placeholder after reset. `Capture-Widget.ps1` passes fresh desktop startup, ordinary-window input/coverage, fullscreen hide/resume without activation or movement, startup behind fullscreen and duplicate activation. Its original fixed-delay input checks failed twice on the candidate and also on the retained baseline. Waiting for the same native ownership conditions with the helper's existing ten-second bound, before its unchanged assertions, makes the complete check pass; this is capture synchronization and establishes no sub-second response-time guarantee. Independent review approved this helper correction and verified the screenshot comparisons.

Independent review supports retaining the Phase 5 candidate. Live provider matching and real-library/editor latency, idle CPU, GPU/presented frame pacing, other OS/DPI/monitor configurations, earlier Phase 0/1 gates and final release acceptance remain pending. The temporary plan is retained.

## Performance optimization — Phase 6 idle/suspend lifecycle (2026-10-13/14)

Compared retained Phase 5 source `5f9c3ca` (built before that commit from the working tree based on `9deb29e`) with the uncommitted Phase 6 candidate. Environment: Windows 11 Pro `10.0.26200`, SDK `10.0.401`, installed .NET/Desktop Runtime `10.0.12`, Ryzen 7 5800X, Radeon RX 6600, 16 logical processors, two 1920 × 1080 displays at 96 DPI, AC power and Ultimate Performance power scheme. Raw CSV/JSON, binary hashes, expected negative-control failures, test logs and captures remain ignored under `artifacts/performance/phase6/`.

Hidden/waiting preview shelves now suspend interaction and feedback after the shared menu moves to the live shelf. Feedback ignores unloaded previous desktop views and closing controllers. A terminal result arriving during fullscreen cannot restart a hidden preview's clearing timer. The retained baseline fails the new controller regression on that unexpected timer; the candidate preserves visible feedback and restores preview/menu interaction. Recovery also checks its generation before handling an old failure, preserving a newer desktop attachment. An ignored negative-control build retains the test's icon-reader seam but removes this guard; its controlled failing query destroys the newer HWND, while the candidate passes. This is regression evidence, not a performance baseline. Production icon queries remain on the thread pool, with the existing single-task reuse and three-second wait.

`Measure-Performance.ps1` samples the actual app PID from locally staged Release binaries, with fresh isolated inert demos per repetition. Each state has three runs after a ten-second warm-up, with sixty seconds of samples at a nominal one-second interval. CPU is process CPU-time delta divided by actual wall time and sixteen logical processors; totals reconcile with raw intervals. Private bytes, working set, GDI/USER objects and handles are snapshots. Owned ordinary/fullscreen windows verify occlusion, hide and resume; each process exits through its controller's WM_CLOSE. Comparisons use matching states/settings, with no test-suite windows or builds during sampling.

Primary-display baseline samples completed all five states on 2026-10-13; candidate Preview/Desktop/Occluded completed before the owner's interruption. Candidate Fullscreen CSV-only output is incomplete, and primary candidate Resumed was not run. The completed preview comparison records zero CPU milliseconds in all three runs of both builds; private bytes span 116.38–117.04 MiB before and 116.06–116.69 MiB after, with 1,988–2,014 / 1,983–1,994 handles and 30 GDI objects. The primary baseline Resumed run with 1,156.25 CPU milliseconds (0.1204% whole-system CPU) remains in the evidence; its cause is unassigned. Primary results are not pooled with the secondary continuation, and no idle CPU or memory improvement is claimed.

The interactive Hosting check additionally switches desktop/preview eighteen times. Each attachment has four fullscreen hooks and one Explorer hook, with no pending fullscreen/refresh timer after settling. Every release clears those hooks, the fullscreen callback root and timers. All retired shelves are collected and disposal destroys the notification HWND. Checkpoints at cycles 6/9/12/15/18 span 2,554–2,558 handles and exactly 33 GDI objects; private bytes span 192,430,080–210,706,432, ending at 194,019,328. These finite test-host checkpoints include earlier hosting fixtures and forced collections; they establish no unlimited-duration or real-library memory guarantee.

On 2026-10-13, Windows restore/Release build completed with zero warnings/errors, all seven full suites passed, and `Hosting.SmokeTests --desktop` passed real Explorer/recovery plus the new race/resource checks. Before/after `Capture-Preview.ps1 -CheckRapidHover -CheckInteraction -CheckMenu -IsolateDesktop`, `Capture-Desktop.ps1`, `Capture-Widget.ps1` and the isolated missing-target launch capture passed on the actual primary desktop at 96 DPI. Nineteen of twenty paired PNGs are byte-identical: seven preview, five Explorer, five widget, and the launch fixture's idle/hover. The error dialog differs in six pixels at its top/bottom window edge; text and button are unchanged. Spines/covers remain 50/294 × 430, with the same top/bottom, 2-unit gaps, menu alignment, rapid sweeps, keyboard navigation, outside-click delivery, ordinary-window coverage and fullscreen resume without activation or movement. Comparing the retained source frame preserves the measured proportions and the user's flat/fixed-height preference; placeholders, palette, typography and the shorter demo row still do not establish VIS-01.

Reproduce on an uninterrupted interactive Windows desktop, using a fresh output directory per comparison:

```powershell
./scripts/Test-Windows.ps1
dotnet run --project tests/GameShelf.Hosting.SmokeTests -c Release -- --desktop
foreach ($scenario in 'Preview', 'Desktop', 'Occluded', 'Fullscreen', 'Resumed') {
    ./scripts/Measure-Performance.ps1 -Scenario $scenario -OutputDirectory artifacts/performance/phase6/current
}
# -ApplicationPath <retained GameShelf.App.exe> measures a preserved build.
```

After the owner interrupted primary-display sampling, the 2026-10-14 continuation adds `-MonitorIndex 1 -Background`. It resolves the secondary `DISPLAY2` at origin 1920/0 using primary-first/device-name ordering. The shared runner runs non-UI App/Artwork/Settings checks and dedicated nonactivating Hosting activity/recovery/resource checks; it explicitly skips focus, dialogs, dragging, physical input and cross-monitor acceptance. The background sampler uses owned nonactivating secondary probes and issues no minimization, cursor or foreground calls, including cleanup. Preview sampling remains interactive. These changes are test tooling; shipped fallback behavior is retained.

Reproduce the secondary subset while using the primary display, with fresh output directories:

```powershell
./scripts/Test-Windows.ps1 -MonitorIndex 1 -Background
foreach ($scenario in 'Desktop', 'Occluded', 'Fullscreen', 'Resumed') {
    ./scripts/Measure-Performance.ps1 -MonitorIndex 1 -Background -Scenario $scenario -OutputDirectory artifacts/performance/phase6/secondary-current
}
```

The background Windows restore/Release build has zero warnings/errors, all invoked background suites pass, and short checks pass all four desktop sampler states on the secondary. An initial eighteen-cycle secondary probe was still warming, so an extended 54-cycle probe checks later checkpoints: cycles 21–54 span 177,111,040–186,568,704 private bytes and end at 178,298,880; GDI objects remain 23, and handles settle in 2,006–2,011. All retired shelves are collected, and hooks, callback roots and timers clear on every release. Live native checks may legitimately be queued by primary user activity; disposal still requires zero pending checks. These finite observations do not establish an unlimited-duration guarantee.

Matched secondary samples completed all four desktop states, interleaving baseline then candidate per state: three warmed sixty-second runs per state/build, each in a fresh process, for 24 processes total. Every report records background mode, monitor index 1, `DISPLAY2`, 96 DPI and consistent staged binary hashes per build. Raw intervals and CPU deltas reconcile with JSON totals. GDI objects stay at 29 throughout both builds. The following CPU values are whole-system percentages; private bytes and handles are the minimum/maximum snapshots across each state's three runs.

| State | Median CPU, before → after (%) | Worst run CPU, before → after (%) | Private MiB, before / after | Handles, before / after |
| --- | --- | --- | --- | --- |
| Desktop | 0.001627 → 0.000000 | 0.008136 → 0.006508 | 114.77–127.95 / 114.20–115.41 | 2,015–2,033 / 2,016–2,034 |
| Occluded | 0.000000 → 0.000000 | 0.003253 → 0.001627 | 114.66–115.05 / 114.27–115.23 | 2,016–2,034 / 2,016–2,034 |
| Fullscreen | 0.000000 → 0.000000 | 0.000000 → 0.001627 | 112.29–114.45 / 111.88–113.64 | 2,016–2,034 / 2,016–2,034 |
| Resumed | 0.000000 → 0.000000 | 0.000000 → 0.000000 | 126.23–126.95 / 126.25–127.26 | 2,016–2,034 / 2,016–2,034 |

Baseline run CPU milliseconds are Desktop `[15.625, 78.125, 15.625]`, Occluded `[31.25, 0, 0]`, Fullscreen/Resumed `[0, 0, 0]`; candidate values are `[62.5, 0, 0]`, `[0, 15.625, 0]`, `[15.625, 0, 0]` and `[0, 0, 0]`. A zero records no CPU-time increment at the counter's resolution. Primary user activity and system load are uncontrolled; these small differences do not establish an isolated-idle CPU or memory improvement. Secondary results remain separate from primary evidence. Retain the verified lifecycle fixes without speculative polling, render or caching changes.

The final background restore/Release build and all invoked subsets pass after strengthening the foreground check to cover the entire test process. The interactive benchmark/background flag combination is rejected before creating a window. Sampler checks reject a primary/unavailable monitor and background preview, preserve existing CSV/JSON hashes, and verify that simultaneous sampling/raw-export failure removes the owned app and temporary stage without publishing complete JSON. Interrupted CSV-only output remains incomplete.

Independent source and numeric review supports retaining the candidate; all eight secondary reports reconcile with their raw intervals and counts. Source review and existing mocked artwork/cache checks retain user-triggered discovery, credential-free offline defaults, cancellation and cached refresh without repeated downloads. No continuous telemetry or extra production polling is added. Network traffic/disconnection, managed allocation, GPU work, render tier and presented frame pacing are not measured by this sampler. Actual Explorer restart/power/topology changes, real games/libraries, Windows 10, higher/mixed DPI and earlier Phase 0/1 acceptance remain pending. Overall performance/release acceptance and Phase 7 remain open; the temporary plan is retained.

## Performance optimization — results and Phase 7 review in progress (2026-10-14)

Independent source review covers the optimization commits from baseline `a2c025f` through `e800b50`, `9deb29e` and `5f9c3ca`, plus the uncommitted Phase 6/7 working tree based on `5f9c3ca`. No blocking production correctness finding was identified in animation cleanup, visual-cache invalidation, fresh bounds/native region ownership, dispatcher/thread cancellation, changed-ID artwork updates or hidden-feedback/recovery guards. There is no final source commit or completed final acceptance yet. The reviewer independently reconciled the eight Phase 6 secondary CSV/JSON reports, Phase 5 medians/counters and the nineteen byte-identical Phase 6 image pairs.

The following is a synthesis of the **phase-specific matched comparisons recorded above**, independently recomputed from retained raw reports. It is not a single original-baseline/final-build benchmark. All workloads use inert fixtures on the recorded Windows 11 host, .NET 10.0.12, Ryzen 7 5800X/Radeon RX 6600, sixteen logical processors and 96 DPI. Timings are medians of three repetitions; CPU is normalized across logical processors. Nested timings must not be added.

| Metric / matched workload | Before → candidate | Evidence and limits |
| --- | --- | --- |
| Region work, 200 cases, ten open/close cycles | Expensive updates 411 → 197; bounds 292.10 → 20.50 ms; total update 379.24 → 105.81 ms | Phase 3 real Explorer child; rendered geometry and icon exclusions preserved |
| Interaction CPU, same 200-case region workload | 2.493% → 2.194% whole-system CPU | Phase 3 targeted case animation; does not establish general interaction/idle or presented-frame gains |
| Native Apply calls, 200-case menu workload | 200 → 200; Apply time 80.04 → 94.22 ms | Recorded Phase 3 latency tradeoff retained after review; total Update falls by 270.54 ms |
| Empty-row seam lookup, 200 cases, 1,000 calls | 68.73 → 0.60 ms; allocation 38.48 → 0 MB | Phase 4 synchronous fallback microbenchmark; visible-face fallback 3.96 → 5.78 ms remains a recorded tradeoff |
| Artwork refresh, 200 cases, ten single-ID notifications | 7,136.97 → 130.37 ms; allocation 1,247.14 → 0.72 MB | Phase 5 warm synthetic cache; loads 2,000 → 10, reads/decodes 4,000 → 10, shelf resets 20 → 0 |
| Artwork private-memory snapshot, same workload | 872.95 → 488.16 MiB | Phase 5 finite workload snapshot; not a resident memory budget or unlimited-duration guarantee |
| Desktop idle CPU and GDI objects | Median 0.001627% → 0.000000%; GDI 29 throughout both builds | Phase 6 secondary, three fresh sixty-second samples/build; near-zero CPU deltas support no general idle gain |
| Frame pacing, GPU time and end-to-end layout delta | Not measured | WPF callbacks/layout counters are not presented frames; equivalent original-baseline/final protocol and Phase 1 acceptance remain pending |

The conditional layout rewrite was not justified by the Phase 2 profile; current width animation is retained. Shared/reduced shadows and bitmap caching were not adopted after order-sensitive/inconsistent results. No virtualization or new polling was introduced. Existing opt-in measurement tooling remains useful and documented. A new App smoke check inspects actual compiled diagnostic types, declared layout overrides and benchmark methods; the opt-in Windows build verifies their presence, and the ordinary Release build verifies their absence without opening a diagnostic window.

Fresh final-pass validation uses the same Windows 11 host and isolated stores; raw logs are ignored under `artifacts/performance/final/`. Windows restore/Release build completes with zero warnings/errors, and `scripts/Test-Windows.ps1` passes all seven **full interactive** suites. The initial background runner also passes. A subsequent background run fails its unchanged native-resource assertion: cycles 6/9/12 have 23 GDI objects and 2,003/2,006/2,006 handles, while cycles 15/18 have 33 GDI objects and 2,043/2,048 handles. The fresh 54-cycle follow-up passes, collects every retired shelf, releases hooks/timers and the notification HWND, retains exactly 23 GDI objects, and spans 2,003–2,013 handles. Later private-byte checkpoints span 174,096,384–181,633,024. **The earlier resource increase is unexplained**, remains part of the evidence, and is not dismissed as initialization or hidden by widening the assertion. Long-duration resource acceptance stays pending.

The final `Capture-Preview.ps1 -CheckRapidHover -CheckInteraction -CheckMenu -IsolateDesktop`, `Capture-Desktop.ps1`, `Capture-Widget.ps1`, `Capture-Settings.ps1 -IsolateDesktop`, `Capture-Artwork.ps1 -IsolateDesktop -CheckUpdates` and `Capture-Launching.ps1 -IsolateDesktop` runs all pass on the actual primary desktop at 96 DPI. Preview and Explorer bounds retain 50 × 430 spines, 294 × 430 covers, 2-unit gaps and equal case/menu top/bottom; rapid reversal, focus/navigation, ordinary-window coverage, outside-click delivery and fullscreen startup/resume are exercised. Settings checks retain saved placement/restart, menu/tray actions and full exit; owned artwork fit/reset retains case identities, and the missing launch fixture exercises physical input/error feedback without launching a user game. Nineteen of twenty Phase 6/final image pairs have identical pixels; five changed pixels in the launch-error dialog lie at its outer window edges. All five original `a2c025f` preview baseline images also have identical pixels. Comparison with the retained source frame preserves packed-spine proportions and the user's flat/fixed-height preference; placeholder palette, typography/artwork and the shorter demo row still leave VIS-01 pending.

The separate final `Hosting.SmokeTests --desktop` run initially aborts on an uncaught rendering-callback assertion, `No native shelf region exists`. The callback now retains that failure for the same scale-specific coverage assertion in the normal test report; no check or tolerance is relaxed. A fresh run passes actual Explorer attachment/owned-child recovery and eighteen resource cycles, with exactly 33 GDI objects, 2,550–2,554 handles and every retired shelf collected. **The original native-region failure remains unexplained**; a passing retry does not establish its cause or erase it from final acceptance.

After the test-reporting change, the final shared Windows runner again passes restore, Release build (zero warnings/errors) and all seven full suites. A separate physical icon probe passes at 96 DPI: during an observed 86-pixel intermediate case width, Explorer's `SysListView32` keeps input ownership and a single click selects the overlapped icon without activation; pointer, selection and owned shelf placement are restored. Final independent review supports the new build/reporting checks and verifies the five dialog-edge pixel differences. Documentation links and `git diff --check` pass; raw outputs and a relative-path source/binary hash manifest remain ignored. No production optimization or acceptance tolerance changed in this final-review pass.

The equivalent full original-baseline/final protocol, Phase 1 performance acceptance, presentation/GPU measurements and the unexplained native-resource/region observations remain open. Windows 10, actual higher/mixed DPI, negative-origin displays, Explorer restart/power/topology, live service/real games and final permitted-art/reference review remain pending. Overall performance acceptance is open; the temporary execution plan is retained under its unfinished-gate rule.

### Blocker investigation (2026-10-14/15)

The native-region failure reproduces in a fresh ten-repetition invalidation run at **150% item size, 96 DPI**: `GetWindowRgn` returns 0 with Win32 error 6 while the shelf HWND is alive, loaded, visible, unsuspended and has no attached `WindowChrome`. This is not evidence of a missing window or a specific renderer operation. On this host, deliberately clearing only an owned fixture's region returns 0 with **error 0**; an ordinary valid query returns region kind 2 and destination object type 8. A fixed, already-rendered region survives **500,000 fresh-destination queries**. Ten earlier and twenty subsequent four-size invalidation repetitions pass. These controls narrow the reproduction but do not identify its cause. The first failure remains a test failure; native-message history and failure-only source/destination/fresh-query diagnostics are retained without reapplying the region, retrying the assertion to success or widening coverage tolerances.

Three fresh 54-cycle resource probes also pass: GDI remains 23 throughout, handles span 2,006–2,020 / 2,006–2,020 / 2,004–2,020, and every retired shelf is collected. Diagnostic checkpoints report 20 USER objects, one managed window, eight owned top-level HWNDs and 20–21 threads. These runs include module/serialization inspection overhead and are separate from ordinary samples; the opt-in diagnostic path now warms inspection before measured checkpoints. They do not explain or erase the earlier 23 → 33 GDI increase. Extended resource acceptance remains open.

An ordinary-build comparison now covers original `a2c025f`, Phase 1 `e800b50`, and the current uncommitted `5f9c3ca`-based working tree in **eighteen fresh processes**: three repetitions per build and per preview/actual Explorer mode, isolated inert demo data, ten-second warm-up, two warm-up cycles and thirty physical open/close cycles with 320 ms dwell per direction. Every endpoint check passes. Captures use the primary 1920 × 1080, 96-DPI display reporting 165 Hz on the recorded Ryzen 7 5800X/Radeon RX 6600 host, .NET 10.0.12 and Ultimate Performance scheme. Desktop windows/pointer are restored afterward. Source/binary hashes and raw workload/DXGI reports remain ignored under `artifacts/performance/blockers/`.

| Metric, median of three runs | Preview original → current | Explorer original → current |
| --- | --- | --- |
| Whole-system process CPU | 1.9609% → 1.9725% | 2.0220% → 2.0258% |
| Private memory snapshot | 184.33 → 188.83 MiB | 189.36 → 192.96 MiB |
| Handles / GDI objects | 2,042 / 32 → 2,043 / 32 | 2,043 / 33 → 2,042 / 32 |
| Within-transition observed pixel-change gap, median | 12.79 → 12.73 ms | 12.05 → 12.04 ms |
| Within-transition observed pixel-change gap, p95 | 13.77 → 13.60 ms | 18.28 → 18.14 ms |
| First observed pixel change after pointer request, median | 29.87 → 29.61 ms | 20.06 → 20.60 ms |
| First observed pixel change after pointer request, p95 | 44.89 → 44.20 ms | 41.38 → 41.80 ms |

DXGI Desktop Duplication records compositor timestamps and hashes the owned shelf rectangle. Analysis excludes the first baseline image, pointer-only updates, pre-workload observations and gaps crossing transition boundaries. All eighteen captures complete with zero reported accumulated observer frames. Identical quantized pixels can hide application updates; these gaps are **observed compositor pixel changes**, not exact application presents, dropped-frame counts, photon timing or proof of 165 FPS. The capture observer copies/hashes pixels and adds work. CPU includes waits/UIA assertions; per-PID GPU counters use separate before/after snapshots. With the same driver/provider, median nonzero 3D raw units/second are 997,840 → 1,007,191 (preview) and 946,969 → 942,970 (Explorer); copy-engine values are 88,512 → 88,850 and 87,580 → 87,276. Counter numerator units have not been established, so no GPU milliseconds or utilization percentage is inferred. WPR GPU/DesktopComposition recording is blocked by the current Windows token/policy (`0xc5585011`, failed to enable the system-performance profiling policy); no recording was left running. Exact application-presentation/GPU-duration acceptance stays pending.

Phase 1 alone records preview CPU 1.9609% → 2.1156% (**+7.9%** median), with overlapping ranges 1.7649–1.9721% / 1.8812–2.2126%; Explorer records 2.0220% → 2.0024%. Phase 1 always occupies the middle position in these comparison orders, limiting causal interpretation. A source/binary fidelity audit confirms original Phase 1 inputs and matching captured ordinary hashes, with no compiled diagnostic types. Neither a JIT explanation nor measurement noise is established. Targeted geometry/layout measurements and a balanced ordinary comparison remain necessary before Phase 1 acceptance; no CPU improvement is claimed from these observations.

## Board removal (2026-12-18)

Current behavior supersedes the earlier board/dropdown requirements in SET-05/06 and BOARD-01/02: no board is attached in preview or desktop Shelf mode. Game context menus include application commands; tray Settings remains available for empty libraries. Normal Shelf Settings no longer presents those editors (board/widget/style/drag controls removed); ordinary Apply/Save preserves the stored legacy values unchanged, and they do not affect the displayed shelf. Size/placement controls and the illustrative demo preview remain. Pending: Windows restore/Release build, App background checks, hosting background checks with a secondary display, game menu commands/cancellation, keyboard and outside-click dismissal, empty-library/tray/duplicate activation, and actual before/after desktop screenshots at supported sizes/DPI. No Windows or interactive desktop validation was performed for this change. Local build was not run because no dotnet SDK is available on this Linux host.

## Retained Windows evidence

Historical captures remain under `docs/phases/evidence/`, grouped by their original capture identifiers. The central Settings implementation was checked on 2026-10-11 using Windows 11 `10.0.26200`, SDK `10.0.401`, a 1920 × 1080 display, 1920 × 1032 work area and 96 DPI (100%). The recorded local runner passed restore, Release build with zero warnings/errors and all seven suites on pre-rebase implementation `5ebd409`; [that build's Windows CI](https://github.com/StarlessNight13/game-shelf/actions/runs/38119336906) also passed packaging and extracted-package checks. These observations are tied to their recorded builds; changes need their own relevant checks.

| Coverage | Retained evidence | Practical limits |
| --- | --- | --- |
| Reference geometry | [Measurements and before/after captures](../REFERENCE.md) | Source DPI/timing, authentic artwork and final visual acceptance remain open |
| Local library discovery | [Installed-library results](../phases/evidence/phase-03/installed-evidence.json), [source reporting](../phases/evidence/phase-03/sources-only-evidence.json) | Local Steam and synthetic provider coverage; real Epic/GDK acceptance pending |
| Launch input/errors | [Demo invocation](../phases/evidence/phase-08/followup/invocation-evidence.json), [missing target](../phases/evidence/phase-08/followup/missing-evidence.json) | Inert/missing fixtures and owned native process tests; real per-platform game launches pending |
| Hover and game actions | [Interaction results](../phases/evidence/phase-09/interaction-evidence.json), [quick menu](../phases/evidence/phase-09/quick-menu.png) | Rapid sweeps, stationary hover, first/last case, keyboard focus, metadata/order/remove/restore and restart checked at 100% |
| Settings and tray | [Settings results](../phases/evidence/phase-09/settings-evidence.json), [dialog](../phases/evidence/phase-09/settings-dialog.png), [minimum size](../phases/evidence/phase-09/settings-minimum.png) | Categories, persistence, desktop round trip, duplicate activation, hidden refresh and full exit checked; actual tray-icon activation/reboot pending |
| Bounded dragging | [Movement results](../phases/evidence/phase-09/movement-evidence.json), [setting](../phases/evidence/phase-09/movement-setting.png), [edge stop](../phases/evidence/phase-09/movement-edge.png) | Default lock, all four edges, reversal/relock and enabled movement after restart checked on the developer host |
| Desktop/fullscreen | [Widget results](../phases/evidence/phase-09/widget-evidence.json), [idle](../phases/evidence/phase-09/after-desktop-idle.png), [covered](../phases/evidence/phase-09/after-ordinary-window.png), [paused](../phases/evidence/phase-09/after-fullscreen-paused.png), [resumed](../phases/evidence/phase-09/after-resumed.png) | Owned windows establish pause/resume behavior; exclusive games, virtual desktops and actual shell/power/topology matrix pending. Short CPU samples are diagnostic observations |
| Artwork | [Artwork results](../phases/evidence/phase-09/artwork-evidence.json), [cover editor](../phases/evidence/phase-09/cached-artwork-picker.png), [derived spine](../phases/evidence/phase-09/cached-artwork-spine.png), [Settings](../phases/evidence/phase-09/settings-artwork.png) | Owned local images, mocked jobs/HTTP and isolated credential checks; live account, real matches, throttling/offline transitions and authentic spine review pending |
| Portable package | [Package results](../phases/evidence/phase-09/package-evidence.json) | Clean source `35e4c73` before rebase, 409 files, bundled .NET/Desktop Runtime `10.0.12`; hashes, tamper rejection, restart and exit checked on existing developer host. Fresh machine pending |

## Dock layout plan (2026-12-19)

Dock is implemented as an opt-in layout with view, host and application integration and independent size and placement settings; Shelf remains the default. The [implementation plan](../layout-modes/dock.md) uses the [Build UI Magnified Dock reference](https://buildui.com/recipes/magnified-dock), with user-confirmed 225% magnification and outward neighbor movement, superseding the earlier 120% design. DOCK-01 through DOCK-10 remain pending acceptance.

Dock preferences (defaults 40 DIP, 0.5 and 12 DIP; bounds 32–64, 0–1 and 0–200 respectively) and pure metrics, layout and motion are implemented. An independent Linux .NET 10.0.405 invariant-globalization restore, Release build and Core smoke passed with zero warnings/errors; the source-linked Dock smoke project passed 565,755 assertions. A foundation review fixed derived metric overflow with regression checks; a temporary 300-frame rapid-reversal probe found no overlap in that sample. These checks do not establish general visual or motion acceptance. Settings controls and an illustrative preview initially passed an isolated cross-build with zero warnings/errors; subsequent Windows execution results are recorded below. Host and App/Settings cross-builds also passed with zero warnings/errors before the final selector text edits. Independent source review is complete; its stale documentation finding was addressed, and the foundation overflow fix passes. These results do not establish physical acceptance.

Windows SDK 10.0.401 local snapshot validation passed solution restore and Release build with zero warnings/errors, Core and Dock smoke (565,755 assertions), Settings `--background`, and Hosting `--background --monitor 1` on verified secondary DISPLAY2 (18 resident cycles). After subsequent App source changes, Release rebuilt with zero warnings/errors and `dotnet run --project tests/GameShelf.App.SmokeTests -c Release --no-build --no-restore -- --background --dock-only` passed. The focused pass output is in the worker transcript; no separate durable log was recorded. The default App `--background` rerun still fails the narrow viewport board clear-action hit-test assertion at line 713 before Dock checks; its pre-existence is unproven. Earlier passing suites were not repeated after the focused changes. A local Windows snapshot resolved the initial UNC build failures for this validation, without establishing the cause of all UNC issues. See [validation record](../../artifacts/dock-validation/RESULT.md). Actual Windows before/after screenshots, motion comparison, keyboard/pointer, shell lifecycle, DPI/hardware and real-game acceptance remain pending until suitable explicitly authorized testing. Earlier Bubble evidence requiring Dock to remain disabled describes its historical build.

Dock artwork now receives an actual rounded geometry clip: square `UniformToFill` crop, circular rest shape, and scale-driven morph toward rounded-square corners through the spring and reversal. Reused icons now resize their face viewport when the configured icon size changes, and face/launch/focus chrome follows the live clip. Focused WPF checks cover 40→64→32 DIP sizing and animated chrome; the crop/clip pixel check uses an isolated fixture rather than the production template. The game context menu receives the same shared application actions as Shelf after game-specific commands. On 2026-12-19, Windows SDK 10.0.401 restored and built the fresh local snapshot in Release with zero warnings/errors, and `GameShelf.App.SmokeTests --background --dock-only` passed. Logs and the source manifest are retained under `artifacts/dock-icon-shape/`; snapshot: `%LOCALAPPDATA%\Temp\GameShelf-Dock-IconShape-Final-20261219`. Windows desktop screenshots, physical menu interaction, and visual comparison remain pending. No user desktop interaction was performed.

## Automated evidence

For the update implementation, Linux SDK 10.0.100 restored and cross-built the twelve-project solution in Release with zero warnings and errors. The source-linked Updates smoke suite passed with isolated HTTP and process fixtures, covering release selection, bounded downloads, cancellation, checksum verification and installer handoff decisions. This does not exercise WPF, Windows process startup or Setup; Windows restore/build, Settings background and interactive installation/restart checks remain pending.

Run `scripts/Test-Windows.ps1` on Windows for restore, Release build and seven suites covering core contracts, provider fixtures/cancellation, artwork HTTP/cache/credentials, launch validation/native fixture, WPF interaction, hosting regions/fallback and settings/storage/startup/tray integration. `scripts/Test-Portable.ps1` additionally verifies ZIP paths/bounds/duplicates, payload hashes/inventory/runtime licenses/x64 identity and version/source provenance, rejects modified/unlisted payloads, starts the packaged demo, observes its bundled coreclr, loads saved order/visibility on restart and confirms clean exit/startup unchanged. All temporary stores are isolated. Neither test launches a user's game or changes the user's startup entry.

Use the existing `Capture-*.ps1` helpers for actual interactive screenshots. `Capture-Preview.ps1 -ApplicationPath <extracted executable> -CheckInteraction` checks packaged idle/hover/focus; each other helper's top-level parameters describe its target. Captures must be compared with the original reference; synthetic art cannot close VIS-01. Update the relevant row here and link redacted evidence; include it in the PR when one is requested. A green CI run does not sign off this manual matrix.

### Action Bubble final bounded physical input check (2026-11-16)

Current Circle and Hexagon probes pass once each on the primary 1920×1080 Windows desktop: physical (-50,+50) drag with recorded initial/intermediate/final bounds, correct bubble HWND/Button capture and release, Explorer attachment retained, 48-DIP wheel scroll, physical icon click and Left-key access to outer game 199 with a visible viewport title, then Escape collapse/recenter. Raw evidence: `artifacts/bubble-orbits/final-physical/RESULT.md`, `shape-0/result.log`, `shape-1/result.log` and actual screenshots. Existing final Release DLL was copied unchanged; only an artifact observer was compiled. The observer uses actual App/MainWindow/hosting with 200 inert records and isolated Windows-local settings; production/test code and real settings are untouched. The old drag-delta failure remains preserved and unexplained; these passes do not classify it. This bounded sample does not close all-entry reachability, hover-only scrolling paths, restart, higher/mixed-DPI, real-game or final artwork/style acceptance. User hex reference comparison supports flat-top close honeycomb geometry only.

### Board customization validation (2026-11-27)

Linux SDK 10.0.100 with invariant globalization: solution restore and Release cross-build pass for all eleven projects with zero warnings and errors. Earlier Core and Filtering Release smoke runs and isolated image-free style roundtrip/malformed-bundle checks passed. The initial 58-error diagnostic and intermediate two-warning App build were superseded by this final compilation; they did not establish runtime acceptance.

Focused checks were added for count-only defaults, viewport-fixed clear filters, atomic preference updates, unapplied Settings cancellation and artwork preview pausing. Windows restore/build verification and App, Settings and Artwork background execution, BoardStyles image decoding, actual desktop input/hosting, before/after screenshots and higher/mixed-DPI acceptance remain pending. No interactive desktop session was used for this change.

## Desktop Shelf context menu (2026-12-19)

Windows Release restore and build passed with zero warnings or errors. With isolated demo data, successive physical right-click menu selections opened Edit game metadata, Game Shelf settings, Game artwork and the inert Play dialog. A separate Preview mode selection showed Game Shelf - Preview. The desktop popup uses a temporary transparent top-level placement target while the Shelf remains attached to Explorer.

App background checks still stop at the narrow viewport clear-action hit test (also observed before the placement change). Outside-click dismissal, keyboard navigation, remaining commands, real-game launch and visual acceptance remain pending.

## Per-game executable choice (2026-12-19)

Windows restore and Release build passed with zero warnings or errors. Core, background Settings and Launching passed, including settings reload, executable selection for a Steam fixture and rejection after invalid replacement. App background checks stopped at the existing narrow viewport clear-action hit test.

Pending interactive checks include before/after dialog captures, Browse and Cancel, Save and restart, Use default, hidden picker on demo cases and real-game launch. Confirm that changing the executable preserves title, notes and artwork.

## Dock artwork edge fill (2026-12-19)

The production Dock icon face no longer draws a 1-DIP white border over its artwork viewport. A focused App background contract renders the production icon template with a generated local cover at circular rest and peak rounded-square shape, checking near-edge cover pixels and transparent pixels outside the mask. Windows SDK 10.0.401 Release restore/build passed with zero warnings/errors; focused `--background --dock-only` validation is recorded in `artifacts/dock-icon-edge/`. No interactive desktop or screenshot comparison was performed. Actual artwork appearance and Windows desktop visual acceptance remain pending.

## Dock obsidian appearance (2026-12-19)

The opt-in Dock now uses dark obsidian palette tokens, a translucent tinted tray with a half-height pill radius, a subtle vertical rim and a circular artwork mask at rest and magnification. High contrast still uses system colors. The saved frosted-glass option controls the translucent tint; its unchecked state uses opaque `#101214`. This WPF Dock is hosted in an Explorer-child layered window. WPF `BlurEffect` only processes the element's own content; it does not blur the desktop behind that host. Microsoft documents `DesktopAcrylicController.SetTarget` for a Win32 HWND/AppWindow and requires `DWMWA_USE_HOSTBACKDROPBRUSH` on the top-level HWND. A separate top-level backdrop surface and coordinated host changes would be needed for live desktop acrylic; that remains unimplemented. Windows-local SDK 10.0.401 Release build succeeded with two existing `DockView.Style` hiding warnings; focused App `--background --dock-only` passed. The WSL UNC build attempt failed to expose the App reference assembly to dependent projects, so validation used the Windows-local snapshot. Real acrylic, Windows desktop screenshots, motion and shell acceptance remain pending.

## Dock live-backdrop investigation (2026-12-19, authorized desktop session)

**Outcome: live system wallpaper blur is not available to the current Explorer-child Dock; the translucent tray stays a tinted obsidian surface and the underlay integration was reverted.** No blur code remains in the product.

A composition sibling underlay (disabled, click-through child window of Explorer's icon-view parent, immediately below the layered WPF dock) was built and integrated, and a user-authorized secondary-display session captured the production dock over the actual wallpaper:

- **Regular `CreateBackdropBrush` + Gaussian blur:** blurs same-parent sibling content — proven earlier with an owned stripe-pattern sibling (stripes smoothed, margin pixel-identical, icons sharp) — but samples **no wallpaper** behind the dock. The underlay renders its window's class background (white with `STATIC`, transparent with a null-background class), so the frosted tray turned gray instead of blurred blue. Captured as `01-frosted-blur.png` (gray tray) and `01b-underlay-only.png` (white underlay) in the fixture evidence.
- **`CreateHostBackdropBrush`:** `DWMWA_USE_HOSTBACKDROPBRUSH` refused (`0x80070006`) for the Explorer-child HWND.
- **WCA `SetWindowCompositionAttribute` (`ACCENT_ENABLE_BLURBEHIND` and `ACRYLICBLURBEHIND`):** calls return success but the effect is ignored on the child window; underlay-only captures are **pixel-identical to the wallpaper baseline** (meanDiff=0.00, max=0).
- **`DwmEnableBlurBehindWindow`:** refused (`0x80070057`) for the child window.
- **Top-level backdrop surfaces** cannot interleave with Explorer-child content in z-order (desktop-child content sits below all top-level windows), so the documented top-level acrylic route does not apply to this host.

One integration bug was found and fixed during the session before the revert: creating a native child with a mismatched DPI awareness context resets process DPI state, broadcasting `WM_DISPLAYCHANGE` and making the host rebuild itself repeatedly; creation must use the Explorer parent's context, as `WindowsDesktopHost.AttachAsync` already does for the dock child.

After the revert, the frosted tray is the obsidian tint over the desktop, and **Translucent background off** is the solid no-blur option. If actual blur is wanted later, the remaining approach is an application-rendered wallpaper-snapshot blur (capture/blur the wallpaper image behind the tray into an owned surface, refreshed on wallpaper/desktop changes) — static between refreshes, not live system blur. That is a separate feature decision, not implemented.

Validation evidence is kept under `C:\Users\Starless\AppData\Local\Temp\GameShelf-Dock-Blur-Integration-20261219\artifacts\dock-blur-visual\` and the earlier prototype at `C:\Users\Starless\AppData\Local\Temp\GameShelf-Dock-Composition-Prototype-20261219\artifacts\dock-composition-prototype\RESULT.md`.


Dock Style offers **Separate** (default, existing detached finish) and **Connected** in Dock options. Connected ignores the saved bottom offset and tray shadow, removes the shadow and bottom border, squares the bottom corners and aligns the tray with the bottom work-area edge; the **Dock Background** material applies in both styles. Switching back restores the detached preferences. Exact Explorer taskbar blur/transparency, border and third-party custom themes are not implemented. Side/top taskbars and auto-hide taskbar seams are not accepted.

- [ ] Dock Style, tray shadow and Dock Background: recorded Linux/Windows Release builds (0 warnings/0 errors), Core persistence checks, focused Windows Settings/App (`--background --dock-only`) background suites and the offscreen WPF harness now pass (see [Dock Background selector](#dock-background-selector-2026-12-19) below); before/after actual Windows desktop screenshots of all eight materials in both styles over real wallpaper, shadow on/off/opacity, light/dark/accent changes, a live high-contrast toggle with Settings open, DPI/magnification and secondary-monitor seams, pointer/hover animations over the real desktop, full interactive App smoke, Apply/Cancel/reset/restart and legacy migration on the real desktop, and Separate regression remain pending. No interactive desktop session was authorized for this change; offscreen/background results are not desktop screenshot acceptance.

Recorded Dock Style validation (2026-12-19, Linux; earlier snapshot, superseded for build/background purposes by the Dock Background section below): restore and Release cross-target build with `EnableWindowsTargeting=true` passed (0 warnings/errors); Core smoke suite passed, including Connected persistence, Separate legacy defaults and invalid enum rejection; `git diff --check` passed. The local SDK needed `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` because ICU is unavailable. These checks did not establish Windows runtime or visual acceptance. At that snapshot Windows restore/build and App/Settings background suites had not yet been run in that session; the completed Linux/Windows builds, Windows background suites and offscreen harness are recorded under [Dock Background selector](#dock-background-selector-2026-12-19). Hosting background checks (secondary display required) and exact taskbar material matching (not implemented) remain as recorded there.

## Dock tray shadow option (2026-12-19)

The detached Dock tray shadow now defaults off so no clipped shadow edge is drawn. **Dock options** exposes a **Tray shadow** toggle with a **Shadow opacity** slider (0–100%, default 50% when enabled); the slider is hidden while the toggle is off and disabled in the Connected style, which always omits the shadow. The illustrative Dock preview and saved preferences include the toggle/opacity.

Focused Core, Settings and App background checks were updated for persistence, validation, toggle/slider visibility, Connected omission and tray-effect application. The enabled shadow uses a smaller 6-DIP blur and 2-DIP depth so it stays within the bottom gutter instead of being clipped. Only `git diff --check` was run on this Linux host; restore/build and those focused suites were not run because no dotnet SDK is available here. Windows desktop screenshots with the shadow off, on and at reduced opacity remain pending visual acceptance.

## Dock Background selector (2026-12-19)

This supersedes the pre-selector “translucent/Frosted glass” toggle wording above where it describes the **current** Dock options UI (the dated investigation and validation records above remain historical evidence; the investigation outcome itself still stands). **Dock options → Dock Background** now exposes eight options with visual swatches: Transparent, Solid, Mica, Mica Alt, Acrylic, Acrylic Thin, Custom Color (color + opacity) and Custom Acrylic (tint color + tint opacity + luminosity). Customization controls appear only for the relevant custom option. The selector/sliders update the in-dialog illustrative preview immediately; changes apply to the live Dock on Apply/Save without restart (the existing Settings pattern — Apply previews in memory while Settings stays open, Save persists, and Cancel — including Escape/close — rolls back). For edited Dock custom color/tint fields, the color picker and typed hex values are normalized to `#RRGGBB` (typed alpha ignored) so the opacity/tint-opacity slider is the sole transparency control; untouched stored/external `#AARRGGBB` values keep their alpha appearance, and Core/the resolver still accept them. Legacy `DockFrostedGlass` migrates when `DockBackground` is absent (true → Mica, false → Solid); an explicit new value wins. Connected and Separated share the same material implementation (only geometry/shadow differ); high contrast overrides the selected material, and the Settings preview and swatches likewise respect high contrast and refresh live if high contrast toggles while Settings is open; icons/text, shape/radius, layout and animations are preserved, with no effect/blur applied to content.

Material honesty: the Dock runs in an Explorer-child layered WPF window; per the [live-backdrop investigation](#dock-live-backdrop-investigation-2026-12-19-authorized-desktop-session) above, native WinUI/Windows Composition Mica/Acrylic controllers and DWM host backdrops cannot reach that host, so no Windows App SDK dependency was added. Mica, Mica Alt, Acrylic and Acrylic Thin therefore resolve to lightweight frozen WPF fallback tints tuned to look distinct (Mica: former translucent obsidian tint; Mica Alt: more opaque/bluer; Acrylic: lighter/more transparent; Acrylic Thin: lighter still) — they do **not** sample or blur the live wallpaper. Custom Acrylic luminosity darkens/lightens its fallback tint. Describe these options by what users see, not as native blur.

Completed validation evidence for this change (after the final fixes):

- Linux Release full solution build: 0 warnings / 0 errors. Core smoke and Dock smoke pass.
- Windows compile-only / full solution build: 0 warnings / 0 errors.
- Windows background smoke suites pass: `GameShelf.App.SmokeTests -- --background --dock-only`, `GameShelf.Settings.SmokeTests -- --background`, and Core smoke.
- Offscreen detached WPF visual harness: 42 PNG renders (8 materials + custom variants, both Connected and Separated styles, plus Settings previews) pixel-validated for transparency, opacity, material distinctness, custom controls, shared background across modes, preserved corner geometry, and no blur effect. Performance sanity: cached resolution ~37–254 ns/op, renders ~2–5 ms after warmup, with no timers, frame subscriptions or background animations.

These are offscreen/background verification results only — not real-desktop screenshot acceptance, and they do not close any unchecked item below. Linux compilation alone likewise does not close any item below.

Pending acceptance — all require an authorized interactive Windows desktop session (screenshots/physical input); none was authorized for this change:

- [ ] All eight materials visually verified (before/after against the current Dock) with selector swatches, illustrative preview and live tray in **both** Connected and Separated modes, including actual Explorer-host appearance over real wallpaper: Transparent, Solid, Mica, Mica Alt, Acrylic, Acrylic Thin, Custom Color, Custom Acrylic.
- [ ] Conditional controls: Custom Color controls appear only for Custom Color and Custom Acrylic controls (tint color, tint opacity, luminosity) only for Custom Acrylic; swatches update with custom values; invalid hex/out-of-range values are handled as implemented.
- [ ] Settings preview updates immediately on selector/slider edits and live Dock applies on Apply/Save without restart (existing pattern), Save/restart persistence, Cancel/Escape/close rollback, and Reset-to-defaults behaviour for the background fields — verified interactively on the real desktop.
- [ ] Legacy migration: `dockFrostedGlass: true` → Mica and `false` → Solid when `dockBackground` is absent; explicit `dockBackground` wins; other preferences preserved.
- [ ] High-contrast override wins over every material, including a live high-contrast toggle with Settings open refreshing the preview/swatches; light/dark/accent system changes do not break the tray; icons/text remain sharp with no content blur.
- [ ] Shape/radius/layout/animations unchanged across materials; Connected geometry (squared bottom corners, no shadow/bottom offset) and Separated shadow behaviour unchanged.
- [ ] Lightweight rendering/performance sanity: switching materials (including custom values) causes no visible jank, repeated brush allocation churn, busy idle CPU or stale subscription/region growth in preview and Explorer-hosted modes; record commands/observations, claim no FPS improvement without measurement.
- [ ] Actual DPI (100% and, where available, 125%/150%) including magnification behaviour, secondary-monitor and taskbar-position seams with translucent/custom materials remain as recorded for Dock generally.
- [ ] Pointer/hover animations over the real desktop and the full app interactive smoke on an actual Windows desktop.

## Dock Launch Animation (2026-12-19)

**Dock options → Launch Animation** now exposes a selector populated from the shared `Presentation/LaunchAnimations` catalog with 12 options in order: Spring Bounce (default), Pulse, Ripple, Lift & Glow, Energy Charge, Ignition, Spotlight, Ghost Trail, Elastic Pop, Progress Orbit, Shimmer, None (None disables launch animations). Speed (0.5–2.0, default 1.0) and Intensity (0.5–1.5, default 1.0) show for every non-None animation in this 12-option set; Effect color (default `#E11421`) shows only for Ripple, Lift & Glow, Energy Charge, Ignition, Spotlight, Ghost Trail, Progress Orbit and Shimmer (hidden for Spring Bounce, Pulse, Elastic Pop and None). Settings color text/picker normalize to `#RRGGBB` only when edited (typed alpha ignored, like Dock Background; untouched stored `#AARRGGBB` keeps its appearance); Core accepts `#RRGGBB`/`#AARRGGBB` and validates values; the additive schema stays version 1 and missing fields default. The animated in-dialog preview uses the same shared host/definitions as the live Dock (`DockView` and `DockSettingsPreview`; Connected and Separated identical): the highlighted center icon auto-plays when the Dock options page becomes visible, on selection change, on Replay preview, and on reset/animation-relevant edits (slider/color edits debounced ~140 ms); Spotlight dims the four preview neighbours; the active preview realigns/restarts when icon size/position/style changes. Replay never launches a game. Reduced motion cancels/suppresses preview, disables Replay and shows a note; turning it off re-enables Replay in Settings (no automatic replay for unchanged settings). Windows high contrast resolves the effect color to a system highlight in both preview and the live Dock (tray/swatch behaviour unchanged). Transactional Settings: selector/controls update the preview only and play it; Apply previews in memory and updates the live Dock without restart; Save persists; Cancel/close rolls back; Reset Dock options restores Spring Bounce/speed 1.0/intensity 1.0/`#E11421`. A preview is not a real launch; demos remain inert. For per-icon kinds, adding a new animation is a definition class + catalog metadata entry + definition registry entry without editing core `DockView`/host; scene-level kinds like Aurora also need host/view/presenter wiring.

Effect behaviour: Spring Bounce upward jump/damped spring; Pulse scale up to 110%; Ripple expanding ring behind the icon; Lift & Glow slight rise + glow underneath; Energy Charge traveling border while loading; Ignition compress/expand/particles; Spotlight dims surrounding icons while the target is highlighted; Ghost Trail upward jump with fading copies behind; Elastic Pop compress/spring overshoot; Progress Orbit thin ring + orbiting dot until loading completes; Shimmer soft light sweep across the icon. Behind/front overlay layers keep effects visible around/behind the icon within a 2-DIP base halo inside the reserved Dock envelope; the launch transform applies only to an inner `LaunchContentHost` wrapper, never the 2-child magnification `TransformGroup` — no layout shifts, neighbour movement, or tray/title/hit-test/native-region changes. Spotlight dims via opacity and restores the exact prior opacity across overlap/switch.

Launch lifecycle/concurrency: `MainWindow` tracks per-game in-flight launches, so different games can launch simultaneously with independent feedback/animations and one game's terminal/clear does not wipe another's; duplicate in-flight same-game requests stay blocked and GameLauncher's 2 s repeat suppression remains. Each attempt has a 15 s watchdog: on timeout it detaches the attempt, cancels its token, and shows failed feedback/status/dialog once; late completions from the timed-out attempt are stale (inherent limitation: a launcher that ignores cancellation and dispatches late is still reported timed out). Aurora sessions instead run the completion fade when a new visible non-shell top-level fullscreen window appears on any monitor (any app; windows already fullscreen before launch are excluded, while a window already open windowed at launch counts if it later goes fullscreen), while the 60 s window-wait timeout ends them immediately without that fade. Loading-dependent animations (Energy Charge, Progress Orbit) stop immediately on any terminal state or host deadline (6–12 s scaled); finite kinds settle naturally and are capped to finish within the 2.4 s terminal-feedback clear even at minimum speed; the host has bounded preview (~1.4–3.0 s scaled) and finite deadlines and cleans up clocks/overlays/transforms when idle. Turning reduced motion off resumes animations for games still Launching, while failed/cleared games do not restart. Suspension and unload cancel everything and clear launch feedback, with no replay on resume; a same-games rebuild (`SetGames`) cancels the old sessions but restarts retained games still recorded as Launching on re-registration, while a stranded Aurora `Requested` game instead gets the normal bounded feedback clear and does not restart.

Platform/API honesty: the repo remains .NET 10 WPF with no Windows App SDK/WinUI package. The recorded host investigation showed native WinUI/Composition backdrops cannot reach the layered Explorer-child WPF host and adding WASDK would risk host regressions, so native WinUI/Composition was not adopted and no WASDK dependency was added. Launch animations therefore use WPF retained clocks/keyframes for transforms, opacity and brushes and a single shared `CompositionTarget.Rendering` subscription only while spring-physics sessions (Spring Bounce, Elastic Pop and Aurora ignition) are active; there is no idle polling.

Completed noninteractive evidence (recorded; none of it closes the pending items below):

- Linux Release solution build: 0 warnings / 0 errors (local .NET 10 SDK with InvariantGlobalization). `GameShelf.Core.SmokeTests` PASS; `GameShelf.Dock.SmokeTests` PASS (566,117 assertions), including catalog/order/spec normalization, bounds/envelope checks (base 32/40/64 × intensity 0.5/1.0/1.5 × 2.25× peak), layer-assignment contracts, spotlight tracker, duration/loading/preview timeout checks, and persistence validation. The Dock smoke suite is pure/no-window.
- Windows (isolated temporary snapshot, Windows .NET SDK 10.0.401, noninteractive; snapshot deleted after the runs): `GameShelf.App.SmokeTests -- --background --dock-only` PASS, including all 12 kinds × Connected/Separated matrix, actual back/front overlay child counts, geometry/outer `TransformGroup` stability, rapid replacement/interruption, terminal states, overlapping Spotlights, reduced-motion suppress/resume, suspension/rebuild/unload cleanup, finite Pulse completion during a bounded dispatcher pump (observed), and 120 start/stop cycles in 46 ms (observed — not generalized to FPS/CPU claims). `GameShelf.Settings.SmokeTests -- --background` PASS, including selector order/names, conditional visibility, preview play/replay/auto-play counts, debounced controls, color validation/normalization, reset, session Preview/Save/Cancel round-trip, reduced-motion override handling, and unload cleanup.
- Snapshot-only, uncommitted offscreen harness re-rendered PNG frames for all 11 non-None kinds in both styles (22 frames), no exceptions, effects bounded in the dock image, cleanup OK. This is offscreen synthetic/placeholder-art illustration only — not a real-desktop screenshot and not visual acceptance.

These are offscreen/background verification results only — not real-desktop screenshot acceptance, and they do not close any unchecked item below or DOCK-12 in [dock.md](../layout-modes/dock.md#acceptance-tracking).

Pending acceptance — all require an authorized interactive Windows desktop session (screenshots/physical input); none was authorized for this change:

- [ ] Before/after actual Windows desktop screenshots and per-kind visual/motion review for all 12 options (including None) in both Connected and Separated over real wallpaper, against the selected animation intent; placeholder/offscreen frames do not close this.
- [ ] Settings dialog selector/preview/Replay visuals at real DPI and minimum window size, including conditional Speed/Intensity/Effect-color visibility, debounced preview updates, Spotlight neighbour dimming, and realign/restart on icon size/position/style changes.
- [ ] Physical click/keyboard (Enter/Space/menu Play) launches and launch feedback for each kind, with demos inert; pointer magnification/hover/selection/menu interplay while animations play.
- [ ] Real simultaneous launches of different games with independent feedback/animations, duplicate same-game blocking, and real failed launches.
- [ ] The 15 s watchdog end-to-end with a real/hung launcher: single failed feedback/status/dialog, stale late completion ignored, and loading-dependent animations stopping immediately.
- [ ] Live Windows reduced-motion toggle during an in-flight launch (still-Launching resume; failed/cleared do not restart) and with Settings open (preview suppression, Replay disabled with note, re-enable on turning it off), plus a live high-contrast toggle resolving effect color to a system highlight.
- [ ] DPI/multi-monitor seams, Explorer host/region behaviour during animation, and repeated switching/suspension cleanup on the real desktop.
- [ ] Real-game launches per platform and desktop idle/resource/performance measurement (no FPS/CPU claim without measurement).

## Aurora Launch Animations (2026-12-19)

Implemented the two additional Dock launch animations on the existing framework: **Aurora — Liquid Morph** (`AuroraLiquidMorph = 12`) and **Aurora — Dissolve** (`AuroraDissolve = 13`), appended after the preserved existing options/values (`None` remains 11); selector order now has 14 entries. Both reuse the existing icon ignition, animation host life-cycle, preview and launch feedback paths and share `AuroraAnimationBase`, `DockAuroraScene`, `AuroraAmbientLayer`, `AuroraAmbientOverlay`, the pure timing/palette/placement helpers and `GameWindowWatcher`.

Current behavior implemented:

- **Shared icon ignition**: selected game icon compresses slightly and performs one upward damped-spring jump (`AuroraIgnition`, ~0.30 s nominal); other icons are stationary (Liquid Morph later applies its own staggered melt to non-selected icons). Game dispatch is never delayed by the animation.
- **Liquid Morph**: bounded scene scale/skew/translation + staggered per-icon melt (selected icon melts last) + soft radial-gradient liquid blobs merging toward the taskbar, overlapping shared ambient emergence. Uses ~0.70 s nominal transition.
- **Dissolve**: lightweight downward translation + opacity fade (~0.50 s nominal), no deformation/blobs, overlapping shared ambient emergence (~0.65 s nominal, 0.50 s completion fade).
- **Shared ambient lighting**: frozen radial-gradient lobes with no real-time blur or per-pixel CPU work; color modes RGB (default), Game icon colors (derived from the selected cover tint), System accent (system color with safe fallback), Custom colors (three persisted colors); Brightness 0.5–1.5, Glow height 40–140 DIP (default 80), Color movement Static/Flowing(default)/Breathing. Live rendering uses a bounded top-level transparent overlay sized to the monitor work area × glow height, placed adjacent to the detected taskbar edge in physical pixels (bottom/top/left/right and auto-hide fallback, negative origins, DPI scaling). The overlay is click-through (`WS_EX_TRANSPARENT`), non-activating (`WS_EX_NOACTIVATE`/`ShowActivated=false`), tool-window, non-topmost and has bounds/position applied with `SWP_NOACTIVATE`; it is not a fullscreen overlay. The Settings preview embeds the same ambient renderer instead of creating a desktop window.
- **Lifecycle**: shared `GameWindowWatcher` snapshots visible top-level windows before dispatch and polls only at 200 ms while awaiting an accepted launch; it ends the session when a new visible non-shell top-level window covering any monitor fullscreen appears (any app, independent of process tree, so Steam/Epic/Store/intermediary launchers are covered; the pre-dispatch snapshot excludes windows already fullscreen before launch, while a window already open windowed at launch counts if it later goes fullscreen). On detection the shared completion fade runs; failure, cancel, the 60 s watcher timeout, suspension, unload, close or reduced-motion change removes light/clocks/overlays and restores the dock immediately without that fade. The watcher itself times out at 60 s (the host LiveDeadline is 60 s plus the completion fade only because that deadline includes the possible fade window after detection); overlaid launches share one ambient session; host completion metadata preserves dock visibility restoration. Liquid Morph falls back to Dissolve only if WPF reports less than full GPU acceleration (tier < 2), without changing saved preference.
- **Settings**: Speed (0.5–2.0, default 1.0) shows for Aurora kinds as for every non-None kind, while Intensity is hidden for Aurora (and None) and shown only for non-Aurora non-None kinds; shared Aurora controls appear only for Aurora kinds; Morph intensity only for Liquid Morph; custom color fields only for Custom colors; Dock/Aurora color fields normalize to `#RRGGBB` only when edited (typed alpha ignored; untouched stored `#AARRGGBB` keeps its appearance); validation blocks invalid custom colors on Apply/Save; settings persist in additive schema v1; Apply updates live Dock/preview without restart, Cancel rolls back, Reset restores defaults; previews run the full sequence and clean up on stop/unload/reduced motion.
- **Architecture**: both kinds are independently registered in `DockLaunchAnimationCatalog`/`DockLaunchAnimationDefinitions`; shared code is reused rather than a second animation framework. No Windows App SDK/WebView2/React dependency was introduced.

Completed noninteractive evidence (2026-12-19, Linux environment with local .NET 10 SDK + InvariantGlobalization):

- `dotnet build GameShelf.slnx -c Release`: **PASS**, 0 warnings / 0 errors (all projects including Windows-targeted WPF assemblies compile).
- `GameShelf.Core.SmokeTests`: **PASS**, including new Aurora defaults/bounds/enum values/JSON validation/persistence and preserved legacy defaults.
- `GameShelf.Dock.SmokeTests`: **PASS** (566,117 assertions), including Aurora catalog/spec normalization, timing ranges/overlap, ignition spring simulation and bounds, palette modes, physical placement (bottom/top/left/right/auto-hide, DPI, negative origins), morph deformation bounds/monotonic intensity, Liquid Morph fallback rule, and game-window candidate filtering.
- Source review only for the WPF-definition/window/overlay/preview/scene integration (`AuroraAmbientLayer`, `AuroraDockScene`, `AuroraAmbientOverlay`, `DockView`/`DockSettingsPreview`/`MainWindow`/`SettingsWindow`, `GameWindowWatcher`).

Not run / pending acceptance (no Windows desktop/runtime, interactive session, or GPU benchmark environment was available here; this is not acceptance):

- [ ] Windows Release build and focused Windows background suites (`GameShelf.App.SmokeTests -- --background --dock-only`, `GameShelf.Settings.SmokeTests -- --background`) including new Aurora scene/preview checks; `GameShelf.Hosting.SmokeTests` only with a verified secondary display.
- [ ] Actual Windows desktop visual/motion review of both Aurora variants in Connected and Separated over real wallpaper, including Gooey-inspired liquid cohesion/selected-last melt, Aurora softness/no hard edges or rectangle boundaries, brightness/saturation restraint, and comparison with the CSS-Tricks Gooey Effect and React Bits Aurora references.
- [ ] Settings selector/preview/Replay visuals at real DPI/minimum window size, conditional shared/morph/custom-color controls, live Apply/Save/Cancel/Reset/restart copy, and preview cleanup when closing/stopping.
- [ ] Physical launches from Dock in preview and Explorer-hosted desktop modes: no artificial dispatch delay, icon jump, ambient flow while waiting, completion fade only when a new fullscreen non-shell top-level window appears (Steam, Epic, Xbox/Store, manual executables, intermediary launchers; existing fullscreen excluded, windowed window later going fullscreen included), with the 60 s bounded timeout (and failure/cancel/suspension) instead removing the lighting and restoring the dock immediately without that fade, simultaneous launches, repeated/interrupted launches, failures/cancel/timeout/watchdog cleanup, no residual overlay or dock transform.
- [ ] Multi-monitor/negative-origin/mixed-DPI/taskbar bottom/top/left/right/auto-hide placement, overlay clicks pass through to desktop/taskbar/apps, no focus stealing, overlay never remains above the launched game; high-contrast and reduced-motion live toggles.
- [ ] GPU-fallback behavior on an unsupported/less-powerful GPU (Liquid Morph switches to Dissolve without changing saved preference; normal GPU keeps both visually distinct).
- [ ] Performance validation for both variants independently: CPU, GPU, memory, frame consistency/dropped frames, idle resource consumption before/after, cleanup after repeated sequences, and less-powerful-GPU behavior. No FPS/CPU/GPU claims are made from Linux compilation/source review.

## Preferences review fixes (2026-12-19)

Documentation update for the approved preferences-review fixes. The noninteractive Windows build/suites below now have recorded snapshot evidence, refreshed after the post-review production retry and Aurora cleanup fix; the physical/interactive items below remain pending acceptance in an authorized interactive Windows desktop session (see DOCK-14 in [dock.md](../layout-modes/dock.md#acceptance-tracking)). This snapshot evidence only covers the code as snapshotted: if review requires new code changes later, the affected Windows build/suites would need to be re-run before claiming them for the changed code.

Recorded noninteractive evidence (2026-12-19):

- Previous root Linux validation supplied to this pass and deliberately not repeated here (final build reserved for review): `dotnet restore` / full Release cross-target build 0 warnings / 0 errors and pure Core/Dock smoke suites passed (Dock 566,117 assertions), using `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` with `/home/starless/.local/share/game-shelf-dotnet/dotnet` and `-p:EnableWindowsTargeting=true`. This pass records that as prior evidence only; it does not re-claim it as a Windows run.
- Latest Windows snapshot verification after the post-review production retry and Aurora cleanup fix (including the updated Settings regression test): Windows 11 `10.0.26200`, Windows .NET SDK `10.0.405`; `dotnet restore GameShelf.slnx` and the full Release build passed with 0 warnings / 0 errors. `GameShelf.Settings.SmokeTests -- --background` and the pure Dock suite (566,117 assertions) passed. The Settings run included the removed board control/preservation, monitor default/shared selection and alpha preservation regressions.
- Focused App verification was corrected after an initial failure: the focused `GameShelf.App.SmokeTests -- --background --dock-only` run first failed in the detached synthetic `KeyEventArgs` check with a null `PresentationSource`. A test-only fixture fix uses a hidden nonactivating HWND source and sets `PreviewKeyDownEvent`, preserving the assertions. A fresh scoped App project Release build then succeeded with 0 warnings / 0 errors, and the focused App run passed after the fixture fix, verifying detached Dock views and the launch-animation matrix.
- Latest focused Hosting snapshot (snapshot evidence only): on Windows 11 `10.0.26200` with Windows .NET SDK `10.0.405`, the focused Hosting project restore and Release build passed with 0 warnings / errors. `GameShelf.Hosting.SmokeTests -- --background --monitor 1 --check-resident-resources --resource-cycles 9` passed on a confirmed secondary display, including the detached Dock host adapter width/motion/subscription checks and 9 desktop/preview resource-release cycles. This excludes fullscreen/recovery and drag/focus/input/cross-monitor checks; those remain pending below together with actual desktop/screenshot/real-game acceptance.
- Documentation links/diff verified in this pass: `git diff --check` passes. Every local relative link in the edited docs (`README.md`, `docs/REFERENCE.md`, `docs/layout-modes/README.md`, `docs/layout-modes/dock.md`, this file) resolves to an existing file, including the new anchors `#dock-launch-animation-2026-12-19`, `#aurora-launch-animations-2026-12-19`, `#preferences-review-fixes-2026-12-19`, `#dock-background-selector-2026-12-19`, and `dock.md#acceptance-tracking`.
- Earlier documentation pass in this Linux on WSL2 (`microsoft-standard-WSL2`) session established no Windows run of its own; the Windows evidence above is from the latest verification above, not that session. Filesystem presence alone is not Windows acceptance, and no interactive session or secondary display was authorized/verified in that pass.

Windows noninteractive suites (latest snapshot verification after the post-review production retry and Aurora cleanup fix; use `--no-build --no-restore` after the one restore/build for subsequent runs):

- [x] **Windows Release build:** `dotnet restore GameShelf.slnx` and `dotnet build GameShelf.slnx -c Release` passed on Windows 11 `10.0.26200` with Windows .NET SDK `10.0.405`, 0 warnings / 0 errors.
- [x] **Windows pure Dock:** 566,117 assertions passed.
- [x] **Windows App background:** the initial focused `GameShelf.App.SmokeTests -- --background --dock-only` run failed in the detached synthetic `KeyEventArgs` check with a null `PresentationSource`; after the test-only fixture fix (hidden nonactivating HWND source, `PreviewKeyDownEvent` set, assertions preserved), a fresh scoped App project Release build succeeded with 0 warnings / 0 errors and the focused App run passed, verifying detached Dock views and the launch-animation matrix.
- [x] **Windows Settings background:** `GameShelf.Settings.SmokeTests -- --background` passed, including the updated Settings regression test for removed board control/preservation, monitor default/shared selection and alpha preservation.
- [x] **Windows Hosting background (snapshot):** `GameShelf.Hosting.SmokeTests -- --background --monitor 1 --check-resident-resources --resource-cycles 9` passed on a confirmed secondary display in the latest focused Hosting snapshot (focused Hosting project restore and Release build first passed with 0 warnings / errors on Windows .NET SDK `10.0.405` on Windows 11 `10.0.26200`), including the detached Dock host adapter width/motion/subscription checks and 9 desktop/preview resource-release cycles. Snapshot evidence only: it excludes fullscreen/recovery and drag/focus/input/cross-monitor checks, and actual desktop/screenshot/real-game acceptance remains pending below.

Pending physical/interactive acceptance:

- [ ] **Hosting exclusions from the snapshot:** fullscreen/recovery and drag/focus/input/cross-monitor hosting checks remain pending; the Hosting snapshot evidence above does not cover them, and actual desktop/screenshot/real-game acceptance also remains pending.
- [ ] **Aurora completion:** launch an owned/real game whose window opens windowed and then goes fullscreen (same monitor and a different monitor) — the Aurora effect ends on that transition; a different app going fullscreen on any monitor also ends it; a window already fullscreen before launch does not end it by itself; shell/own/tool windows do not count; with no fullscreen window the effect ends on the existing 60 s window-wait timeout — immediately, without the completion fade — with the dock restored and no residual overlay.
- [ ] **Shelf Settings legacy preservation:** with legacy board/widget/style/drag values present in stored settings, confirm normal Shelf Settings shows no board/widget/style/drag controls, while Item size, placement sliders and the illustrative demo shelf preview remain; ordinary Apply and Save leave the stored legacy values unchanged (inspect after restart) and the displayed shelf is unaffected by them.
- [ ] **Display default and unavailable pinned device:** fresh/default settings show **Follow primary display** in both Shelf and Dock selectors and follow a primary-display change; pin a secondary display, make it unavailable, and confirm the selector retains the pinned device (labelled unavailable, using primary meanwhile), Apply/Save does not discard it, and reconnecting restores the pinned display; switching Shelf/Dock modes keeps the same choice.
- [ ] **Edited-only Dock color normalization:** with externally stored `#AARRGGBB` values (Dock Background custom/tint, launch effect, Aurora custom colors), open Settings without touching those fields, Apply and Save, and confirm the stored alpha values and their appearance are preserved; then edit a field by picker and by typed hex and confirm it normalizes to `#RRGGBB` (typed alpha ignored) with the opacity slider as the transparency control.
- [ ] **Reset committed/restart:** confirm a successful on-disk Reset closes the dialog as committed with defaults persisted; with a controlled live-refresh failure after the disk reset succeeds, confirm the dialog still closes as committed, tells the user to restart Game Shelf to apply the defaults to the running app, and a restart shows the defaults.
- [ ] **In-place appearance and placement updates:** in the attached Explorer desktop, Apply appearance-only edits (e.g. Dock Background/animation or Shelf item size) and confirm the same game views stay attached and usable (no rebuild/reattach; focus, scroll and launch feedback preserved); change placement on the same display and confirm it repositions in place while remaining attached.
- [ ] Before/after actual Windows desktop screenshots of the Shelf options page (including minimum window size) and both display selectors, at real DPI, for the items above; placeholder/demo previews do not close them.

## Application icon replacement (2026-12-19)

Replaced `GameShelf-icon.ico` with the user-supplied disc-rack artwork, preserving its composition and transparency. Existing executable `ApplicationIcon`, tray extraction, installer `SetupIconFile` and executable-based shortcut/uninstall icon wiring use the replacement without code changes.

Recorded validation:

- ICO decoding passed for all seven RGBA frames: 16, 24, 32, 48, 64, 128 and 256 pixels; each retains transparent and opaque pixels.
- Linux .NET 10 restore and full Release solution build passed with invariant globalization, 0 warnings / 0 errors.
- Windows restore/build attempted through WSL interoperability but blocked: Windows `dotnet` reports no installed SDK. This is not a Windows build pass.
- `git diff --check` passed. No behavior suites were run for this asset-only change.

Pending acceptance:

- [ ] Windows Release build and installer compilation with the replacement icon.
- [ ] Before/after actual Windows desktop screenshots of executable/shortcut, taskbar/window, tray and installer icons at normal and higher DPI, compared with the supplied artwork. No interactive desktop test session was authorized; legibility and shell icon-cache refresh remain unverified.

## Dock visibility animations (2026-12-20)

Implementation scope (phase 1 authorized Windows snapshot evidence and targeted final retake evidence recorded below; broader visual/Hosting evidence remains intentionally from the earlier `085230` release, and remaining acceptance is pending):

Dock options now include 13 **Appearance animation** choices — Unfold (default), Glide, Spring Rise, Cascade, Magnetic Assembly, Liquid Formation, Aurora Formation, Bloom, Curtain Reveal, Glass Formation, Materialize, Wave and None — and an independent **Disappearance animation** choice of **Reverse Appearance** (default, stored as null) or any of those same 13 kinds (including None). Reverse Appearance, and an explicit disappearance matching appearance, replays the appearance timeline backward from actual current frames; mixed kinds retarget continuously from captured outer, tray, per-icon and ambient frames. Settings also expose **Animation speed** 50–200% (default 100%, labeled Normal/Fast/Slow), **Animation intensity** 50–150% (default 100%, labeled Medium/Strong/Gentle) shown when either direction animates, and **Respect system reduced motion** (default on). Explicit **Preview Appearance** / **Preview Disappearance** buttons run the shared controller on the isolated Settings illustration (no auto-play or game launch; None stays visible and reports instant; selection changes cancel; the illustration is restored visible; previews are suppressed and buttons disabled with a note when effective reduced motion applies; only one preview renderer owns the scene alongside Launch previews). Apply updates live preview/desktop DockView instances without restart, Save persists, Cancel/close rolls back, and Reset Dock options restores Unfold / Reverse Appearance / 100% / 100% / respect on; missing additive schema-v1 fields default for existing preferences and invalid persisted values fail validation. Aurora/Liquid visibility selections show the existing shared Aurora palette controls in Settings without duplicating them; Morph intensity remains specific to the Liquid Morph launch choice.

The shared native WPF `Presentation/DockVisibilityAnimations` lifecycle drives the live Dock and Settings illustration from pure progress 0 (hidden) to 1 (visible) definitions over the outer `DockVisibilityHost`, tray `TrayVisibilityHost`, per-icon `VisibilityItemHost` and a visibility-only `VisibilityAmbientHost`. `CompositionTarget.Rendering` and a bounded stall-recovery timer run only during animation and are removed on settle, cancel, unload, suspension or dispose; mid-transition settings or reduced-motion changes retarget from captured frames or snap to endpoints, and layer transforms/clips/opacity/effects are restored exactly at rest. Aurora Formation and Liquid Formation are scoped reuse of the shared Aurora palette resolver, morph math and `AuroraRenderingPrimitives`/frozen radial-gradient lobes in the visibility-only ambient layer, separate from the launch Aurora scene/overlay/window watcher, with crisp zero-blur/zero-ambient lightweight fallbacks in Windows high contrast or below full WPF GPU acceleration and no saved-preference change. Visibility animations operate on wrapper layers and never replace the real configured Dock Background material (Transparent, Solid, Mica, Mica Alt, Acrylic, Acrylic Thin, Custom Color, Custom Acrylic), its transparency or Connected/Separated geometry; the recorded native limitation remains — Mica/Acrylic are frozen WPF fallback tints rather than live wallpaper blur in the layered Explorer-child host — and no live wallpaper blur or Windows App SDK dependency was added. High contrast remains authoritative (decorative sheen/soft blur skipped and system colors used).

Explorer hosting (`IDockVisibilityAnimationHost` via `DockDesktopContentView`; `WindowsDesktopHost`/`DesktopShelfWindow`) separates reversible transient activity suppression from destructive suspension for Dock only. Active path: a visible Dock child whose layered/click-through window styles and full paint-envelope region succeed. Initial attach stages the hidden renderer frame before the child is shown, then plays appearance. Fullscreen activity pause suppresses native input with `WS_EX_TRANSPARENT`, keeps a full paint envelope with desktop-icon exclusions (`RGN_DIFF`), plays disappearance, and hides/empties the region only after the renderer reports fully hidden; the launched game, Aurora session and `GameWindowWatcher` stay alive. Resume plays appearance under click-through/full envelope until settled visible, installs selective interactive bounds while click-through still guards input, then clears and verifies click-through; reconciliation is event-driven with one slow 1 s recovery watchdog at a fixed 75 s deadline (not extended by events or frames) that escalates to the existing preview fallback through `RegionFailed`. A hide deferred by an active launch presentation keeps painting click-through and is requested once more on the renderer's deferred-clear event, never from a timer. Fallback/immediate path: Shelf/non-Dock content, never-shown children, non-layered/unsupported windows or style/region failures use destructive suspend (immediate hide, empty region); a child paused before first show stays suspended and resumes as initial attach; rebuild/teardown closes the old child immediately without a resume flash and child/native generation guards reject stale callbacks; destructive resume snaps visible immediately without exposing hidden interactive bounds. Renderer definitions expose conservative early-input thresholds and visible-geometry clipping, but native early input is limited to Glide in its trailing ≥0.90 progress tail and the host applies and confirms the selective interactive region first; all other visibility styles wait until settled visible before accepting input. Actual Windows targeted retake of this early-input path remains pending.

Pre-change idle baseline (retained for comparison): Windows 11 host with AMD Radeon RX 6600, 3 × 30 s samples: median process CPU 31.25 ms, private memory 99.04–99.52 MiB, GDI handles 47, and raw per-process GPU engine deltas zero.

Phase 1 authorized Windows snapshot evidence (`085230`): Windows 11 with SDK `10.0.401`; restore and Release build passed with 0 warnings / 0 errors. Core and pure Dock suites were unchanged and had passed earlier; Settings and App background suites passed; Hosting `--background --monitor 1` passed (18 cycles, GDI fixed at 23). On a real Explorer secondary display (1920 × 1080, 96 DPI), before/after Separate and Connected Mica matched; all 8 materials × 2 styles were captured; all 13 appearance/reverse exits and 13 mixed explicit exits settled; hover and rapid recovery were validated. The authorized review found two defects: an oversized tray in the Settings UI, and hard-edged Aurora Formation ambient endpoints/seams in real Explorer (not Settings); initial repairs were compile-only verified and the targeted retakes are recorded below.

Targeted Windows retake evidence (`101552` candidate, 96 DPI Windows 11 secondary): Aurora Formation hard endpoints/seams were fixed in real Explorer Separate attach and Connected Cascade→Aurora exit; Liquid remains soft. Three styles × 5 rapid probes plus an acknowledged ~250 ms dwell saw zero native Dock hits while click-through; fullscreen acknowledgement for the dwell probe was ~119–122 ms with a coalesced fullscreen monitor notification, so no immediate pre-acknowledgement click-through guarantee is claimed.

Final targeted Windows candidate evidence (`102925`, `ea1f4dca...` App.dll): Release solution on SDK `10.0.401` passed with 0 warnings / 0 errors; Settings background (including the detached actual Viewbox pixel regression) and App Dock background passed. The actual final Settings retake in Separate and Connected Mica verified aligned tray/corners with no overflow or stale layers at rest after Appearance, Disappearance and Aurora launch preview. Both specific defects are resolved. Broader visual/Hosting evidence intentionally remains from the earlier `085230` release; no full-suite claim is made.

Phase 1 benchmark and resource evidence: forward 15/15, reverse 15/15 and software 8/8 runs were clean with no active render hook or timer after settle. Median WPF tick was ~6.06 ms at 165 Hz reverse, with Glass p95 10.3–12.1 ms; earlier 18.18 ms median anomalies did not recur (build/order/cycle varied; no DWM claim is made). The explicit software gate reduced 8-scenario CPU time 14.70 s → 11.98 s, with no low-power hardware claim. Startup default Unfold warmed memory retained ~13.5 MiB private and ~12.9 MiB committed GPU even after the `083756` frame optimization; None matches baseline and no idle GPU engine deltas were observed. These are measured-scene results only; final combined Windows smoke/performance evidence remains pending.

This documentation update ran only changed relative-link checks and `git diff --check`; no code build, app launch, desktop session, visual capture or compositor-frame capture was run.

Pending acceptance:

- [ ] Remaining visual acceptance beyond the recorded targeted retakes: broader before/after screenshots and interactive review of all 13 appearance choices (including None) and independent disappearance choices including Reverse Appearance in wide/narrow layouts, Separated and Connected styles, configured materials/transparency, custom controls and high contrast.
- [ ] Remaining Settings controls at actual DPI/minimum window size beyond the recorded final retake: Appearance/Disappearance selectors and descriptions, explicit Preview Appearance/Disappearance, Speed/Intensity labels and visibility, shared Aurora palette control visibility, Reset defaults, Apply/Save/Cancel/restart, reduced-motion note/disabled previews, one scene owner with Launch previews, and no auto-play or game launch.
- [ ] Explorer-hosted fullscreen/attach/rebuild on actual Windows across open monitor/DPI/taskbar topology — positive/negative origins, mixed DPI, bottom/top/left/right/auto-hide taskbars and multiple monitors: remaining fullscreen pause/resume, focus/activation and region/desktop-icon-priority checks; selective input restored only after settle; Glide ≥0.90 early input after selective-region application; watchdog recovery failure reaches preview fallback; immediate destructive fallback for Shelf/non-layered/style failures; rebuild and paused-before-show paths. The targeted click-through probes above cover only their acknowledged fullscreen scenes and do not establish immediate pre-acknowledgement behavior.
- [ ] Live game/launch watcher coexistence: launch animations and Aurora sessions/watchers continue through fullscreen pause, visibility exit defers during active launch presentation and retries once after it completes, overlapping launches and real-game fullscreen transitions keep priority, and no stale visibility callbacks/overlays/hooks remain after cancellation/failure/timeout/suspension/unload.
- [ ] Live real-OS reduced-motion and high-contrast changes during in-flight appearance/disappearance and while Settings is open: transitions snap to endpoints without hooks/timers, previews suppress/disable/note, and frozen partial states stay input-gated.
- [ ] Low-power physical GPU and real compositor presented/dropped-frame metrics remain pending: WPF tick/software-gate evidence above is not a DWM, compositor-frame or low-power hardware claim. Capture real presented frames/frame pacing for every style in both Dock styles, verify Liquid Formation/Materialize/Aurora crisp fallbacks on a low-power or non-accelerated GPU and in high contrast without changing saved preferences, and complete post-change idle/active CPU, GPU, memory, GDI/USER resource and cleanup measurement. Retained idle memory from default Unfold startup (~13.5 MiB private, ~12.9 MiB committed GPU; None matching baseline) remains documented above.
- [ ] Phase 1 and targeted retake evidence above are snapshot/targeted measured-scene evidence only; do not mark full visual, compositor-frame or benchmark acceptance completed until all remaining pending items and final combined evidence exist.

## Surface-Tension Liquid Dock (2026-12-21)

**Status: production source frozen and validation passed.** Final same-source Windows SDK 10.0.401 restore/build passed 0 warnings / 0 errors with Core, Liquid Dock (91 assertions), Launching, Settings `--background` and focused App `--background --dock-only` PASS; final layout-fix responsive build/App Dock also passed 0/0 and App Dock PASS (no stale shadow failure). Offscreen actual DockView QA passed with **Findings: 0** across 8 states, morph, overlays/shadow, title/pill/DPI, narrow minimum 0.75 scale, 1050-item all-mode/global-525/nav/scroll and Loaded/Unloaded cleanup checks. Reviews are closed except explicit gaps: numeric/title/settings/runtime reviews closed; manager focused layout-diff review completed with no concrete defect; independent actual-view QA passed; **final Luna layout review FAILED due usage quota (do not claim pass)**; external independent final source review gap is explicit. These are background/offscreen results only — actual Windows desktop screenshots, physical input, real games, topology/DPI, live OS high-contrast/reduced-motion and presented FPS/GPU acceptance remain pending (no interactive desktop session was authorized), so no feature-complete claim is made. General `GameShelf.App.SmokeTests -- --background` known board assertion remains scoped out; Hosting background checks were not run (secondary display unverified).

Reference: the supplied Shape Morph Dock mockup (8 states at 1280×800: Liquid Bleed and Circles covers × Edge-Connected and Floating anchors, idle/hover; 8 sample titles). The mockup is design reference only; no third-party artwork or mockup HTML is committed. Offscreen synthetic/QA renders below are implementation fixtures, not visual acceptance.

Current opt-in Dock surface (Shelf remains the default and unchanged):

- **Core preferences:** `DockAnchorMode` (Edge-Connected default, Floating) and `DockCoverMode` (Liquid Bleed default, Circles) persist in additive schema v1; missing fields default and invalid values fail validation. Dock Settings exposes **Covers** (Liquid Bleed/Circles), **Anchor** (Floating/Edge-Connected) and **Preview hover**; legacy Dock Style, Background, tray shadow and bottom offset controls are collapsed/disabled while stored values are preserved. The host maps the Liquid stage flush to the selected work-area bottom (Floating carries a scaled 26-DIP clearance inside the stage). `Tray.Effect = null` in `DockView.xaml.cs` prevents legacy shadow leakage. Launch Animation and Visibility animation controls remain in Dock options; the earlier background/tray/225% proximity-magnification descriptions above are historical for the superseded surface.
- **Live Dock surface:** `DockView` renders the Liquid surface through the shared engine-neutral adapter (`LiquidDockRenderSnapshotAdapter` in `Presentation/LiquidDock`; Settings preview shares the sibling snapshot adapter from the same file). Small non-scrolling libraries simulate the complete row on the centered reference stage; large libraries simulate/render a bounded viewport window (`visibleCapacity + 2×6` overscan items — six each side; focus kept inside the window; global indices/scroll stable; only the rendered slice materializes buttons/launch environments). Narrow viewports clamp visual scale to **0.75** (9 DIP title font, 30 DIP effective/button size) and keep cover/title/pill/navigation clear; title/pill scale with DPI 100/125/150 and icon size 32/40/64, with no halo/endcap brightening.
- **Running/focus service:** validated manual/sessionExecutable identities and owned PID + start-time observations are detected; protocol Steam/Epic launches, already-running Store games without owned identity, and protected/unreadable processes are **not detected**. This is bounded best-effort identity matching, not universal process tracking. Runtime review corrections and regression coverage are closed.
- **Settings preview:** `DockSettingsPreview` runs the real `LiquidDockSimulation` + `LiquidDockRenderer` through the shared adapter (smooth morph/crossfade, single rendering subscription only while animating, reduced-motion snap, high-contrast refresh, one animation owner shared with launch/visibility previews). `ResumeLiquidPreview` handles Dock-page leave/re-entry suspension/resume and coexistence with active launch/visibility previews. Modes update the live preview on radio changes and Apply/Save without restart; Cancel rolls back; Reset restores defaults.
- **Numeric engine and renderer:** pure `Presentation/LiquidDock` layout/geometry/physics (stable accordion hit targets, 128-node coupled spring-damper wave field, bounded wave heights/velocities and closure handling); retained custom-drawing WPF `LiquidDockRenderer` (analytic `StreamGeometry` clipping, zero blur/metaballs, concentric floating shadow fills, running pills, title shaping cache keyed by DPI/direction/culture/width, LRU-bounded at 128 entries). Title base direction comes from explicit override, direction marks or the first strong directional letter (default LTR), not UI culture.

Final recorded noninteractive evidence (Windows 11 `10.0.26200`, SDK `10.0.401`, temporary isolated copies; normal user profiles untouched; structured details and sanitized manifest in [final-validation.json](evidence/liquid-dock/final-validation.json), [windows-evidence.json](evidence/liquid-dock/windows-evidence.json), [source-manifest.txt](evidence/liquid-dock/source-manifest.txt), [numeric-profile.json](evidence/liquid-dock/numeric-profile.json) and [commands.txt](evidence/liquid-dock/commands.txt)):

- **Final same-source Windows snapshot:** HEAD `b6b77749a369834d3291b6e6317d6cf2b63d1700`, git diff SHA-256 `02b543cb65f004bd842834740bb8c2666abbdb7f83c2eda91282774f94074b6f` (includes preexisting README edit; docs-only changes after validation do not alter frozen production code hashes in the sanitized manifest). Restore PASS; Release build 0 warnings / 0 errors; Core PASS; `GameShelf.LiquidDock.SmokeTests` **91 assertions** PASS; Launching PASS; Settings `--background` PASS (including `ResumeLiquidPreview` lifecycle/transactions/HC focus, dialogs skipped); focused App `--background --dock-only` PASS (ordinary-build omission, Dock launch/visibility matrices, bounded Liquid Dock view contracts; visible input/focus/menu popup/desktop skipped). Built Core/App DLL hashes before and after were identical.
- **Final layout-fix responsive snapshot:** Release build 0 warnings / 0 errors and focused App `--background --dock-only` PASS, with no obsolete shadow-test stop.
- **Final offscreen actual DockView QA (corrected reflection rerun, same source hash):** build 0 warnings / 0 errors; **Passed checks: 8; Findings: 0**. The combined log's initial QA step failed at compile with `CS1061` because the scratch QA program accessed internal `LaunchStateFor`; this was a QA program access issue only, fixed by reflection in scratch and rerun against the same source freeze (`source-check.txt` confirms HEAD/diff hash). Checks: 8 states (edge/floating × Liquid Bleed/Circles × idle/hover), edge flush/open-circle bottom, running pills, floating shadow dark-only with white 0; morph mid-states closed (gaps ≤ 5.68e-14 DIP); legacy focus/press/mouse synthetic overlay diff 0 and Launching/Requested/Failed/Demo/Cancelled/Suppressed use collapsed legacy rings/text plus bounded LiquidLaunchIndicator/status; `Tray.Effect=null` with exact legacy-shadow diff **0**; high-contrast dynamic trigger/system-color bindings and reduced-motion settled/frame-free; title/pill scaling 32/40/64 and DPI 100/125/150 with brightened/white/endcap-emulation artifacts 0; narrow 640/480/400 hover/focus/mode variants clamp to **0.75 scale**, 9 DIP title font, 30 DIP buttons, cover/title/pill/medallion clear; 1050-item global **525** nonblank in all four modes (non-background pixels 1625/2656/1627/3452; slice 19–21; no outer stretch), mode-switch mid-scroll 17-item nonblank, nav clear at start/mid/end, scroll keeps primary 14→14/window 514→514, focus jump 800 works, realized window ≤ 20 of 28; Loaded/Unloaded routed events clean flags/subscription/suspension/timers/launch state, cleanup after 1050 returns 8 items; allocations 39,225 B/frame (8 items) and 59,856 B/frame (1050-item window).
- **Scope limits:** QA is offscreen/in-memory production `DockView` rendering only — no real HWND, no Composition/DWM frames and no live OS settings changes. **Rebase/window shift reconstructs `LiquidDockSimulation` and loses the wave across disjoint windows**; this documented limitation remains pending actual motion acceptance.
- **Earlier harness/profile (superseded only where noted):** synthetic renderer harness passed 46 checks/10 states with closure reproduction; numeric profile recorded single-host simulation costs (0.0157–0.0572 ms/frame at 8/100 items; 0.1688–0.2500 ms at 1000) and 1000-item ripple undersampling (12 frames); the profile was not rerun after the bounded-subset change. These are numeric costs only — not rendered WPF/presented 60 fps/DWM/hardware acceptance.
- **Review status:** numeric, title, settings and runtime reviews closed; manager focused layout-diff review completed with no concrete defect; independent actual-view QA passed (0 findings); earlier live Luna review found no additional code defect beyond stale docs (already addressed). **Final Luna layout review failed on usage quota — do not claim pass.** External independent final source review remains an explicit gap.

Known limitations and remaining acceptance:

- **Running/focus detection limits:** supports validated manual/sessionExecutable identities and owned PID + start-time; protocol Steam/Epic launches, already-running Store games without owned identity, and protected/unreadable processes are not detected. Running pills/focus are best-effort identity signals, not universal process tracking.
- **Rebase/window continuity:** disjoint-window rebase reconstructs the simulation and loses the wave; actual motion acceptance remains pending.
- **Safe suite scope:** general `GameShelf.App.SmokeTests -- --background` remains stopped at the known board assertion (“The clear action is not hit-testable in the narrow viewport.”) and is scoped out; Hosting background checks were not run because a secondary display was not verified. No full-suite or full App pass is claimed.

Pending actual Windows desktop acceptance (requires an authorized interactive session; none was authorized; no feature-complete claim):

- [ ] Actual Windows before/after desktop screenshots against the Shape Morph Dock mockup for all 8 states and morph transitions over real wallpaper: floating shadow, edge-connected seam, narrow/wrap appearance, no blank high-scroll states, no legacy overlays/halo, and clipping/legibility review.
- [ ] Physical pointer/keyboard acceptance: hover/accordion targets, hover enter/leave and rapid sweeps, keyboard focus/selection, click/Enter launch and game menus (demos inert), real per-platform game launches, and running/focus indicators against real Steam/Epic/Store/manual launch/exit paths (documenting undetected protocol/Store/protected cases).
- [ ] Actual Windows multi-monitor/DPI/taskbar/topology matrix: 100%/125%/150% and mixed DPI, negative origins, taskbar positions/auto-hide seams, fullscreen pause/resume and Explorer host region/hit-test behavior during motion with launch/visibility animations.
- [ ] Live OS changes while Settings and the Dock are open: reduced-motion and high-contrast toggles, light/dark/accent changes; Settings dialog visuals at real DPI/minimum size; rebase/disjoint-window wave behavior during actual motion.
- [ ] Hardware/performance acceptance: presented FPS/target refresh, compositor presented/dropped frames, GPU/CPU/memory/GDI/USER costs and cleanup, low-power/non-accelerated GPU behavior, and large-library (1000+ items) motion/scroll resources; numeric/offscreen timings do not establish these.

Documentation-only check for this section: changed relative links verified and `git diff --check` passed; no application build, launch or desktop capture was run in this pass (Windows results above are quoted from the recorded final/responsive/QA logs summarized under `evidence/liquid-dock/`).


## Manual desktop pause and development launcher (2026-12-21)

Implemented: tray manual desktop pause composed with fullscreen suppression; per-profile registered-message control on the tray window; Start-App uses a separate development profile and temporary build output, pauses the normal desktop instance and restores its previous pause state on normal/failure exit. Existing versions require one restart to gain the control endpoint. Forced console termination requires manual tray recovery. Preview is not hidden; pause does not stop launched games.

Validation: `git diff --check` passed on Linux. Windows restore/Release build and Settings/App background suites not run: Windows and .NET SDK unavailable. No desktop interaction or screenshots performed.

- [ ] Windows restore/Release build and relevant Settings/App background suites.
- [ ] Authorized desktop before/after screenshots and tray pause/resume for Shelf and Dock, fullscreen coexistence, Explorer recovery while paused, and tray recovery after forced console termination.
- [ ] Start-App pauses an updated normal instance without stopping it; isolated development launch/build failure/normal exit restores it; prior manual pause remains; `-NoPause` leaves it alone; settings and locked production binaries remain untouched.


## Settings organization and Fluent controls (2026-12-21)

Implemented: inherited Fluent radio buttons for Dock Covers/Anchor; edge-to-edge content without the outer 20-DIP margin, page scrollbar padding or bottom spacer; Dock appearance/size/position before collapsible animation groups; removal of embedded Shelf/Dock illustrations and their hover/replay controls and Settings animation timers; Apply renamed Preview with existing runtime preview/Save/Cancel transaction behavior retained. Existing standalone preview-renderer fixtures remain for shared rendering contracts; Settings-window tests now target the controls and live preference preview rather than removed illustrations. This supersedes prior in-dialog-preview acceptance requirements.

Recorded validation: XAML XML parsing, event/control reference inspection and `git diff --check` passed on Linux. Windows restore/Release build and Settings `--background` not run because Windows/.NET are unavailable. No interactive test session, app launch or desktop capture performed.

- [ ] Windows restore/Release build and Settings smoke suite `--background`, including Fluent controls, conditional animation options, runtime Preview, Save and Cancel/close rollback.
- [ ] Authorized Windows before/after screenshots: edge-to-edge content, minimum window size, scrolling, Fluent selected/hover/focus/disabled states and real high contrast/DPI; expanded/collapsed animation sections.
- [ ] Authorized live desktop Preview/Save/Cancel checks in Shelf and Dock, preserving layout/hosting and inert demos.

## Dock Settings Preview live Anchor/Cover/position fix (2026-12-21)

**Root cause:** `DockView.AnchorMode`/`CoverMode` updated the Liquid simulation style/target and took an immediate snapshot without calling `RetargetLiquidMotion`/`StartLiquidFrames`, so the actual preview/desktop Dock stayed on the old shape and anchor until another interaction occurred. Existing isolated Dock checks masked this by manually calling `SettleLiquidForTesting`, while Settings checks only observed the callback/session draft. Horizontal position also moved only the full-width reference stage while the visible Dock stayed centered inside it; on narrow/full-width stages or at the edges the content did not traverse the work area.

**Fix:** `DockView` now retargets the Liquid motion (normal frame loop or immediate reduced-motion settle) on Anchor/Cover changes and exposes `HorizontalPosition`, applying a bounded in-stage content offset so the normalized position spans the work area together with host/window placement. `MainWindow` applies and tracks `DockHorizontalPosition` for preview and attached desktop Dock views, repositions on Preview, and captures the live value for Cancel rollback. New background regression `CheckSettingsPreviewRuntimeAsync` drives the actual detached Settings **Preview** button through `MainWindow.ApplyPreferencesAsync` with an isolated session and fake host (no `Window.Show`, focus, or OS input): it verifies live preview and desktop Dock shape/position update without Save, unsaved Preview does not persist, normal motion retargets/frames settle, Cancel restores the previous live Dock, and Save persists.

**Recorded validation:** isolated Windows temp stage (working tree copied excluding `bin`/`obj`/`.git`), SDK `10.0.401`; Release restore/build passed with **0 warnings / 0 errors**; `GameShelf.Settings.SmokeTests -- --background` **PASS**; `GameShelf.App.SmokeTests -- --background --dock-only --no-build --no-restore` **PASS**, including the new actual Settings Preview -> MainWindow Apply runtime regression. No full `Test-Windows.ps1`, general App `--background` (known board assertion), Hosting background, interactive desktop capture, physical input, focus or OS game launch was run.

Source SHA-256 manifest for this fix:
- `src/GameShelf.App/Views/DockView.Liquid.cs`: `ad4c04dbd4efcd2e9179dd735c251c8d6f266f30697bbf4a171743fa7d001124`
- `src/GameShelf.App/MainWindow.xaml.cs`: `37d50f2d6dc3e4c51fc6d9391321e257fc90821d4b65572c0b4da8851aca1b57`
- `tests/GameShelf.App.SmokeTests/ResidentLifecycleChecks.cs`: `58f0281c1cb8ef3c53b4b5a955ab3873efc927879f66994bb48ae16812c95197`

Physical/desktop acceptance remains pending: authorized Windows before/after screenshots of Preview Anchor/Cover/position updates in preview and Explorer-hosted Dock, actual pointer/keyboard interaction, multi-monitor/mixed-DPI/taskbar/topology, live OS reduced-motion/high-contrast toggles and real-game coexistence. Background regression results do not replace those checks.


## Compact Settings padding (2026-12-21)

Settings now uses an 8-DIP outer inset around navigation, content and footer, replacing the zero-inset arrangement after screenshot feedback. The existing Settings spacing assertion was updated. XAML XML parsing and `git diff --check` passed on Linux. Windows restore/build and Settings `--background` were not run because this environment lacks Windows and the .NET SDK.

- [ ] Authorized Windows before/after screenshots: small consistent inset, footer button clearance, scrolling and minimum-size/DPI layouts.


## On-demand animation previews (2026-12-21)

Implemented: Preview animation buttons for Launch, Appearance and Disappearance open an owned modal illustration window from the current unsaved Dock options. It plays on open and supports replay and close, respects reduced motion and None, uses the shared animation renderer and cancels animation work on close/unload. No game dispatch, settings save or runtime preference preview occurs. The main Settings page keeps its compact padding and has no embedded illustration.

Validation: XAML parse/event references and `git diff --check` passed on Linux. Windows restore/Release build and Settings `--background` not run: Windows and .NET SDK unavailable. Existing renderer fixtures cover animation playback; the Settings contract now checks the new buttons. No interactive desktop session or capture performed.

- [ ] Windows restore/Release build and Settings `--background`.
- [ ] Authorized desktop screenshots/input: launch, appearance and disappearance playback/replay/close, all effect families including Aurora, current Cover/Anchor/size and unsaved palette/speed/intensity, minimum window size and DPI. Confirm no game launches, no preference changes, and unchanged Preview/Save/Cancel behavior.
- [ ] Reduced motion, None, rapid replay and close mid-animation release all animation hooks/timers/overlays; owner close and repeated opening remain clean.


## Scrollable Settings spacing and headings (2026-12-21)

Implemented: 12-DIP padding inside the shared Settings page ScrollViewer and expanded animation groups. Dock options now has explicit appearance, size/position, launch and visibility section headings; animation expanders describe their triggers. Removed redundant separators between those groups. Compact 8-DIP window inset remains.

Validation: XAML XML parsing, heading/padding inspection and `git diff --check` passed on Linux. Windows restore/Release build and Settings background checks were not run because Windows/.NET are unavailable. No desktop testing or screenshots performed.

- [ ] Authorized Windows before/after screenshots: padding inside the scrollable viewport, right-edge/scrollbar clearance, expanded/collapsed sections, minimum size and DPI, and accessible heading navigation.


## Development console reload (2026-12-21)

Start-App now keeps an interactive console loop: R closes only its owned development process, rebuilds into the same isolated temporary output and restarts with the same arguments/profile; Q exits and restores the normal desktop instance’s prior pause state. A failed build/start or closed app leaves the console ready for R. Redirected input uses a single run. Reload discards unsaved runtime previews and reuses saved preferences. Close requests have a five-second timeout before terminating only the owned process; launched games are not terminated. Cleanup restores the desktop pause state even if development-process cleanup throws. Forced console termination still requires tray recovery.

Validation: source/lifecycle/argument-quoting review and `git diff --check` completed on Linux. PowerShell syntax/runtime checks and Windows build/reload exercise not run: PowerShell, Windows and .NET SDK unavailable. No app or desktop testing performed.

- [ ] Windows PowerShell 5.1 and PowerShell 7: R reloads after edits, repeated R, build failure then retry, app exit then retry, Q and Ctrl+C cleanup; normal desktop shelf stays paused across reloads and resumes on script exit, with prior manual pause preserved.
- [ ] Paths with spaces/trailing backslashes, selected SDK, Debug/Release and forwarded profile/artwork/demo/preview options; redirected-input single run and failure exit codes.
- [ ] Authorized desktop session: shutdown with Settings open/in-flight animations, reload without stale tray/windows or locked binaries, no normal-profile changes, no termination of launched games.


## Save without closing Settings (2026-12-21)

Save now persists the draft without closing Settings, then establishes the successful save as the baseline for subsequent edits/Preview/Cancel. Save is disabled for an unchanged draft, while saving/rolling back, or for preserved read-only settings; edits enable it and reverting all edits disables it. Failed saves remain retryable and retain the prior rollback baseline. Credential actions remain immediate.

Validation: source/event review and `git diff --check` completed on Linux. Added a noninteractive Settings contract for initial dirty state, save-without-close, disk persistence, edit/revert and Preview/close after Save; adapted the existing interactive dialog check. Windows restore/Release build and Settings `--background` were not run because Windows/.NET are unavailable.

- [ ] Windows restore/Release build and Settings `--background`, including save-in-place lifecycle and existing save/startup failure contracts.
- [ ] Authorized desktop acceptance: Save stays open and greys out, each preference control re-enables it, repeated saves, invalid inputs, save failures, and Cancel/window close after later previews restore the latest save.


## Individual slider and settings-group resets (2026-12-21)

Implemented adjacent Fluent Reset buttons for every Settings slider, reading defaults from UserSettings. Added draft-only resets for General, Shelf (including follow-primary display), library source selection, automatic artwork fetching, layout, Dock appearance, size/position (including follow-primary display), launch animation, visibility animation and shared Aurora lighting. Group resets preserve unrelated preferences; library/artwork resets do not delete games/artwork/credentials. Save dirty-state tracking remains active; no disk write, startup mutation or live preference application happens until Save/Preview. Existing Reset settings… retains its separate full-reset behavior.

Validation: XAML parse, unique names, reset target/default mapping and event-reference inspection, plus `git diff --check` passed on Linux. Windows restore/Release build and Settings `--background` were not run because Windows/.NET are unavailable. No app launch, physical input or desktop capture performed.

- [ ] Windows restore/Release build and Settings `--background` for draft/Save/Cancel consumers.
- [ ] Authorized desktop screenshots/input: slider Reset button spacing at minimum size/DPI; keyboard names and focus; each reset restores expected defaults, keeps unrelated settings, enables Save only when changed, and respects Preview/Save/Cancel. Full Reset settings… still has its existing separate behavior.


## Animation previews on the running Dock (2026-12-21)

Supersedes the on-demand illustration window above. Settings forwards its unsaved draft to the active Dock; no mockup window remains. Launch playback uses an existing visible game’s animation environment and the animation host’s preview-only path, without process dispatch or launch feedback. Visibility playback uses the live controller and restores the visible endpoint and previous launch/visibility specs on completion; a bounded timer handles interruption. Host appearance/disappearance, suspension/unload, real launch feedback and Settings Preview/Save/close cancel preview ownership before proceeding. No preference write or layout/placement apply occurs. None/reduced-motion and invisible/paused/busy/empty launch scenes report why playback cannot start.

Validation: source/event/lifecycle review and `git diff --check` completed on Linux. Added a Settings contract verifying draft forwarding without runtime preference application or persistence. Windows restore/Release build, Settings/App background and Hosting background checks were not run: Windows/.NET unavailable and secondary display unverified. No desktop session or screenshots performed.

- [ ] Windows restore/Release build; Settings and relevant App Dock background suites, including live preview completion/cancellation and launch-dispatch isolation. Hosting background subset only with verified secondary display.
- [ ] Authorized desktop screenshots/input: all launch kinds including Aurora on real Dock icons, appearance/disappearance completion with native input/regions restored, unsaved speed/intensity/palette, repeat preview, None/reduced motion, empty/hidden/paused Dock feedback, Settings overlap.
- [ ] Authorized lifecycle acceptance: close Settings, Preview/Save/Cancel, fullscreen/manual pause, Explorer recovery/unload and real launches during playback; no stale callbacks or restored preview state overriding host suspension; no game dispatch from preview.


## Visibility sheen alignment (2026-12-21)

Source finding: the shared white specular sweep stretched across TrayVisibilityHost, which is the full Liquid stage rather than the offset visible Dock. Fix: supply the current rendered silhouette in tray-local coordinates, anchor the sheen overlay/gradient to its bounds and translate the contour clip to overlay-local coordinates. Stage scaling/renderer placement are included. Shared Aurora Formation, Liquid Formation, Bloom and other tray sheen effects use this path; the legacy no-provider path remains for existing fixtures. Updated the legacy-transparent fixture expectation because hidden legacy fill is not the Liquid surface.

Validation: source coordinate/cleanup review and `git diff --check` completed on Linux. Added detached App regression coverage for nonzero surface offsets, silhouette clipping, geometry changes with unchanged animation frames and overlay cleanup. Windows restore/Release build and App Dock `--background --dock-only` not run: Windows/.NET unavailable. Hosting checks not run: Windows unavailable, secondary display unverified. No desktop captures/input performed.

- [ ] Windows restore/Release build and relevant App Dock background checks; Settings background for the shared no-provider applier consumer.
- [ ] Authorized before/after Windows desktop screenshots of Aurora Formation, Liquid Formation and Bloom mid-sweep in both cover/anchor modes, narrow/wide and scrolled libraries, size changes, 100/150% DPI, appearance/disappearance and live Preview animation. Verify sweep stays on the Dock contour, not above/beside it; high contrast and cleanup at settle/unload remain correct.


## Remove duplicate Liquid Morph launch decoration (2026-12-21)

User screenshots identified overlapping extra colored blobs during Aurora — Liquid Morph. Removed the independent AuroraLiquidOverlay class, creation and cleanup path. Retained scene deformation, staggered/selected-icon melt, shared reference-counted taskbar ambient session, completion fade and cancellation/restore. Both actual launches and live animation previews share this path. Visibility Formation effects are unaffected. Updated App checks to assert the root receives no additional children while the scene morph and one ambient session remain active, including overlapping launches; Settings renderer checks assert no extra effect-overlay children.

Validation: source/call-site review and `git diff --check` passed on Linux. Windows restore/Release build and relevant App Dock/Settings background suites were not run because Windows/.NET are unavailable. User screenshots are problem evidence; no new desktop captures or interactive tests were performed.

- [ ] Windows restore/Release build, App Dock `--background --dock-only` and Settings `--background` for shared animation consumers.
- [ ] Authorized before/after Windows screenshots/playback: Aurora Liquid Morph preview and real launch show Dock morphing plus only one taskbar Aurora glow, no independent overlapping blobs. Verify overlapping launches, successful completion, failure/cancellation, pause/unload, reduced motion and GPU fallback still restore cleanly.


## Dock width and height controls (2026-12-21)

Replaced the icon-size slider with width/height sliders and individual/group resets. Height scales icons/proportions and includes the reserved hover/animation envelope. Width independently sets the viewport up to the monitor work area, removing the fixed reference-stage cap; overflowing libraries scroll. Missing dimensions inherit the legacy icon-size proportions. Preview/Save/Cancel use the new persisted dimensions and reposition the live host on resize. Shelf remains unchanged.

Validation: XAML XML parsing, control-reference inspection and `git diff --check` passed on Linux. Added Core storage/range/migration, Settings draft forwarding and detached Dock sizing regressions. Windows/.NET SDK unavailable, so restore/Release build and Core, Settings `--background`, App `--background --dock-only` checks were not run. Hosting background unavailable (Windows/secondary display unverified). No interactive desktop test or captures performed.

- [ ] Windows restore/Release build; Core, Settings background and App Dock background suites.
- [ ] Authorized Windows before/after screenshots: width/height, both cover/anchor modes, small/large libraries, scrolling ends, DPI, monitor bounds and hover/animation clearance.
- [ ] Preview/Save/Cancel, individual/group reset, restart/legacy settings, physical input and desktop host regions after resizing. Hosting background only with verified secondary display.


## Dock sizing compilation fix (2026-12-21)

Fixed the four reported CS0103 errors in `DockView.xaml.cs` by importing `GameShelf.App.Presentation.LiquidDock`, where the new height property's `LiquidDockMetrics` type is declared. Imports in the sibling partial-class file do not apply to this file. Source/type-reference inspection and `git diff --check` passed on Linux. Windows restore/Release build and App Dock background checks remain pending because Windows and the .NET SDK are unavailable here. No application launch, desktop interaction or capture performed.

## Silent in-app updates (2026-12-21)

Implemented: **Update and restart** verifies the staged package again, runs Inno Setup with `/VERYSILENT /SUPPRESSMSGBOXES /SP- /NORESTART`, pins the existing installation directory, writes a sibling `*.install.log` and requests app restart after successful installation. The updater-only installer Run entry now executes in silent mode; ordinary installs retain their optional launch checkbox. A new capability marker prevents older restart-only packages (whose Run entry skips silent mode) from being offered for in-app installation; those releases use manual updating. Old app versions retain visible Setup until upgraded. Standard per-user installation/normal-profile restrictions and settings rollback before exit remain. No automatic checks or unattended update schedule added.

Validation: XAML XML parsing, updater/installer capability and restart-flag consistency, changed local documentation links and `git diff --check` passed on Linux. Added inert updater regressions for production silent arguments, exact destination/log/restart settings and rejection of older restart-only installers. No installer or app was launched. .NET SDK, Windows and Inno Setup are unavailable here, so solution restore/Release build, Updates smoke suite, Settings background checks and package verification were not run.

- [ ] Windows restore/Release build; Updates smoke suite and Settings `--background`; compile/package integrity checks using owned artifacts in a disposable account.
- [ ] Authorized Windows update from a standard per-user install: no wizard/progress, exact install location, one app restart, version updated, settings/artwork/startup/shortcuts preserved, no PC reboot; ordinary manual Setup launch choices unchanged.
- [ ] Authorized failure/cancellation checks: busy save, unsaved preview rollback, corrupted/replaced stage, unsupported old package, locked files/install failure logs and manual recovery; install failure must not imply successful update. No interactive or clean-machine acceptance claimed.


## Visible installer fallback and silent marker fix (2026-12-21)

Fixed: Inno Setup truncates `VersionInfoDescription` to 60 characters, so the original 66-character silent marker was cut off in the published v1.0.18/v1.0.19 installers and never recognized. The marker now fits, the Updates suite checks it against `packaging/GameShelf.iss`, and `Publish-Installer.ps1` rejects a built installer without the complete marker. Installed v1.0.18/v1.0.19 look for the uncut marker and need one manual installer run.

Implemented: a verified package without silent support is no longer refused. **Open installer** confirms, closes Game Shelf and opens the visible Setup wizard with the existing directory; restart is requested when the package supports it. This supersedes the manual-only behavior described above.

Validation: Release solution build (cross-targeted from Linux, 0 warnings), Updates smoke suite on Linux and Windows, and Settings `--background` on Windows passed. The truncated marker was confirmed in the published v1.0.18/v1.0.19 installers. Settings dialogs, Inno compilation and real installer runs were not exercised.

- [ ] Authorized Windows check: a package without silent support opens the wizard in the existing folder, and cancelling Setup leaves the installed version usable.
- [ ] A newly published installer passes the marker check and updates quietly from an installed build containing this fix.

## Liquid Bleed cover hit area (2026-12-21)

Fixed: hover and click used the narrow resting columns while the open Liquid Bleed cover is drawn about 2.8 times wider than distant covers, so its edges selected a neighbouring game. An open cover now keeps hover and click across its full expanded width and up to its raised top; leaving it selects the next cover containing the pointer. The open cover is carried over when a large library rebuilds its visible window. Circles are unchanged.

Validation (this change on top of `2f47e47`, isolated from other uncommitted work): Release solution build with 0 warnings, Liquid Dock and Dock numeric suites passed, with new sweep, entry, click and raised-edge checks. App `--background --dock-only` on Windows stops at two assertions that also fail on the unmodified commit: the first-item hit test uses a Y coordinate below the 224-DIP view, and the Circles + Floating clearance check. With those bypassed in a scratch copy, the remaining checks passed and results matched the unmodified commit. No physical pointer input was exercised.

- [ ] Authorized Windows pointer check: slow and fast sweeps both ways, first/last cover, raised top edge, click/right-click at cover edges, scrolled large library, both anchors.

## Screen-relative Dock and responsive Liquid Bleed (2026-12-21)

Implemented: 25–100% work-area width, default 100%, replacing absolute width; height remains independent. Liquid Bleed distributes width across covers, with a scaled 30-DIP minimum for large-library scrolling. Hover preserves the row width while expanding the primary cover and shrinking distant covers, including first/last items; stronger Bleed wave and raised edge-connected end profile improve available click area. Circles retain ordinary spacing. Floating radius slider/reset (0–60 DIP, default 20, scaled and capped at half visible height) updates the actual contour. Saved percentage/radius flow through Preview/Save/Cancel and live appearance application. Legacy absolute width remains stored but is superseded; Shelf is unchanged.

Validation: XAML XML parsing, control/type-reference inspection, changed documentation links and `git diff --check` passed on Linux. Updated Core persistence/range, Settings draft and App sizing contracts; added pure Liquid Dock regressions for conserved hover width, growing primary/shrinking opposite covers, unchanged Circle spacing and raised end profile. Windows/.NET SDK unavailable: restore/Release build and Core, Liquid Dock, Settings background/App Dock background suites not run. Hosting background not run (Windows/secondary display unavailable). No desktop interaction or new screenshots performed; user image is problem evidence only.

- [ ] Windows restore/Release build; Core and Liquid Dock smoke suites, Settings `--background`, App `--background --dock-only`.
- [ ] Authorized before/after actual Windows screenshots: screen-relative sizing, Bleed fill, Circle spacing, radius endpoints, both anchors, first/middle/last hover, few/many games, animation clearance and no crop at 100%/mixed DPI.
- [ ] Authorized pointer/keyboard, native host hit regions, menus and launch feedback; hover stability during compression, scrolling boundaries, Preview/Save/Cancel/reset/restart and monitor/work-area changes. Hosting background only with a verified secondary display.


## Usage sorting (2026-12-21)

Implemented default-on usage sorting shared by Shelf and Dock, with RTL, LTR and Center out (default). Counts reflect accepted non-demo launch requests through Game Shelf, not play duration or external launches. Counts persist even with sorting off and survive Settings Cancel without committing draft preferences. Manual ordering controls and action dispatch are disabled while enabled; disabling restores manual ordering. Added Core direction/hidden/manual-restoration/persistence contracts.

Validation: source review, XAML XML parsing and `git diff --check` on Linux. Windows/.NET SDK unavailable; no build or smoke suites run. No interactive desktop tests or captures performed.

- [ ] Windows restore/Release build; Core and Launching smoke suites, Settings and App background suites for affected consumers.
- [ ] Authorized desktop before/after screenshots and interaction: all directions with odd/even libraries, ties, hidden games, menu and Settings movement disabled, Preview/Save/Cancel/reset/restart, launch feedback/animations during reorder.
- [ ] Owned launch fixture: accepted increments once; failed/suppressed/cancelled/demo attempts do not; concurrent launches and launches during Settings preview preserve counts and draft rollback. Real-game acceptance pending.


## Dock animation overhaul and Idle animation (2026-12-22)

Implemented across the opt-in Dock (default Shelf unchanged):

- **Launch Animations:** Adapted overlays, bounds and wave impulses to **Liquid Bleed** (analytical slice silhouettes including extended outer flanks via `ComputeExtendedSlotBounds` clamped to contour bounds, soft radial glow, dashed silhouette `EnergyCharge`, tinted `Spotlight` + `DimFactor` veil, static silhouette-clipped `Ripple`/`GhostTrail`/`Shimmer`, slice-centered `ProgressOrbit`, lower-slice `Ignition` sparks) and **Circles** (medallion-centered rings/glows) across **Edge-Connected** and **Floating** anchors. Per-item transforms, opacity and Spotlight dim flow through `LiquidDockItemEffectState` and `LiquidDockRenderer`.
- **Animation Selector:** Added `AnimationSelectorComboBox` disabling mouse-wheel selection changes (scrolling the popup list when open or forwarding scroll when closed), committing clicks reliably on mouse-down (ignoring scrollbars), scrolling the selected item into view on open, highlighting the selected option (including hover and High Contrast), and triggering immediate live previews deduplicated against `SelectionChanged` alongside explicit **Preview animation** buttons.
- **Visibility Animations:** Pruned from 13 to 8 non-renumbered kinds (`Unfold = 0`, `Glide = 1`, `SpringRise = 2`, `Cascade = 3`, `LiquidFormation = 5`, `AuroraFormation = 6`, `CurtainReveal = 8`, `None = 12`). Removed `MagneticAssembly (4)`, `Bloom (7)`, `GlassFormation (9)`, `Materialize (10)` and `Wave (11)` and added load-time migration in `JsonSettingsStore` (`Unfold` for appearance, `null`/**Match Appearance** for disappearance, keeping unknown values rejected read-only). `Unfold` expands horizontally outward from actual `VisibleContentBounds` center; `LiquidFormation` is redesigned as a blur-free, ambient-free analytical 128/40-node surface-tension morph (`LiquidDockFormationMorph`) with subtle silhouette-clipped sheen; `Unfold` and `Glide` catalog descriptions match the Settings contract assertions.
- **Disappearance Animations:** Added `NominalDisappearDuration` and intentional, cohesive hide choreography across all active styles without double-multiplied outer/tray opacity; `DockView.Liquid.cs` blends contour overrides over 180 ms when interrupted mid-flight; disappearance live preview holds briefly hidden (400 ms) before smoothly reappearing.
- **Idle Animation (new category):** Added `DockIdleAnimationKind` (`None = 0` default, `Liquid = 1`), `DockIdleAnimationSettingsHelper`, `LiquidDockIdleWave` (3-harmonic subtle organic deformation, pinned flanks and flush bottom in Edge-Connected, gentle bottom wave and flank breathing in Floating, local hover attenuation, zero impact on item slots/icons/titles/hit targets), throttled ~30 FPS contour-only loop, **Settings → Dock options → Idle animation** UI with live preview, draft reset and reduced-motion note.

Recorded validation (Linux, `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` with SDK `10.0.100`):

- `dotnet restore GameShelf.slnx` and `dotnet build GameShelf.slnx -c Release --no-restore`: **0 warnings, 0 errors** across all 14 projects (including cross-targeted WPF projects).
- `GameShelf.Core.SmokeTests`: **PASS** (including 8-kind enum, retired migration `4,7,9,10,11`, non-retired rejection, `DockIdleAnimationKind` round-trip/validation/invalid-JSON handling).
- `GameShelf.Dock.SmokeTests`: **PASS** (566,117 assertions).
- `GameShelf.LiquidDock.SmokeTests`: **PASS** (80,599 assertions, including `LiquidDockIdleWave` and `LiquidDockFormationMorph` bounds, finiteness, pinning, hover attenuation and intentional disappear distinctness).
- Stray-reference grep across `src/` and `tests/` (excluding `bin`/`obj`): no remaining active references to retired animation kinds.

Pending checks (not run on Linux; Windows WPF execution and interactive desktop session not authorized/available here):

- [ ] Windows WPF runtime smoke suites: `GameShelf.App.SmokeTests --background --dock-only` (covers adaptive Launch overlays/outer flanks, 8-kind Visibility matrices, redesigned `LiquidFormation`, intentional Disappear, `IdleAnimation` contour/pause/unload checks) and `GameShelf.Settings.SmokeTests --background` (covers `AnimationSelectorComboBox`, **Match Appearance**, `Unfold`/`Glide` descriptions, `LiquidFormation` sheen, `DockIdleAnimationSelector`, immediate preview callbacks, Save/Cancel/Reset).
- [ ] `GameShelf.Hosting.SmokeTests --background --monitor 1` (requires a verified secondary display).
- [ ] Authorized actual Windows before/after screenshots and interactive visual acceptance: all Launch Animations in **Liquid Bleed** and **Circles** × **Edge-Connected** and **Floating** (including first/last outer covers with extended flanks, Spotlight dim, EnergyCharge dashed contour, Shimmer clip, ProgressOrbit backing); `AnimationSelectorComboBox` click reliability, wheel behavior (open and closed), selected highlight (including High Contrast) and live preview responsiveness; center-outward `Unfold`, redesigned `LiquidFormation` and all surviving Appearance/Disappearance styles; **Idle Animation → Liquid** organic subtlety, icon/text sharpness, hover attenuation, pause when hidden/suspended/reduced motion, and rapid visibility-change interruptions; CPU/GPU/frame pacing check across idle and active transitions.

## Library & sources and Artwork redesign (2026-12-22)

Implemented a substantial WPF redesign of **Settings → Library & sources** and **Settings → Artwork** plus the per-game artwork picker, preserving existing functionality and user data (settings draft Preview/Save/Cancel, immediate credential actions, shared SteamGridDB connection, manual artwork overrides, cache contents). Planned Carousel placeholders/spec/roadmap were removed; default Shelf is unchanged and Dock remains opt-in. The Artwork page uses in-place rows with bounded cached cover thumbnails, state filters/counts, Attention-first/Title/State sorts, pause/stop reasons and Fetch missing/Cancel; queue results distinguish Missing, and a manual save/reset re-reads one game's cache (`RefreshAsync`, including while paused or fetching) so stale Needs review/Failed/Cancelled states resolve without network work. The picker downloads the full image only for the selected cover, loads result thumbnails one at a time (preferring the provider thumbnail, falling back to the full image), scrolls a same-size replacement result set to the top before requesting visible thumbnails, keeps a downloading cover's fit choice off the saved image, and discards picks on game/face/search changes through independent Saved/Results/Preview/Write lanes. Cache thumbnail reads are read-only and share-tolerant (`FileShare.ReadWrite | Delete`) and atomic writes retry briefly while a reader holds a file, so reads no longer block replacement saves. Capture helpers were updated to the new selectors and to the save-in-place Settings flow (`Capture-Settings.ps1` Save-then-Cancel close; `Capture-Preview.ps1` Cover/Spine and Fill/Fit radios, "Apply fit", more-actions Reset menu, Games-tab visibility eye toggle).

Recorded validation on Windows (isolated restore, SDK 10.0.401): solution restore/Release build **0 warnings / 0 errors**; `GameShelf.Core.SmokeTests` and `GameShelf.Discovery.SmokeTests` passed; `GameShelf.Settings.SmokeTests --background`, `GameShelf.Artwork.SmokeTests --background` and `GameShelf.App.SmokeTests --background --artwork-only` passed. General `GameShelf.App.SmokeTests --background` stopped at the known narrow-board clear-action hit-test assertion (pre-existing, unrelated). Both changed capture scripts pass PowerShell parsing. No actual desktop/input, secondary monitor or real games were tested in this pass.

The Artwork connection and picker menus use text fonts for labels. The Games row menu and keyboard shortcut labels use the Windows menu font, with the ellipsis glyph styled separately. Windows Release build and Artwork and Settings background suites passed. The Settings check also verifies that adding to an active installed library preserves the draft **Show installed games** setting.

- [ ] Authorized Windows screenshots and interaction for both redesigned pages and the picker at normal and minimum sizes. Check both Library & sources tabs, Artwork connection and key states, the artwork picker's search and preview, and legible text in all three more-actions menus. Verify that minimum-size scrolling keeps footer actions reachable and rows usable.
- [ ] Source scan/add/remove/confirmation: Refresh rescans and Cancel preserves the prior snapshot; Add game (.exe) validates and saves immediately (invalid/shortcut/network targets rejected); removing a manual game deletes only its library entry; any confirmation dialogs behave correctly; counts/partial-failure reporting stays accurate.
- [ ] Keyboard and file dialogs: full keyboard paths on both pages and in the picker (tab order, arrows, Enter/Space, Escape semantics in search/key fields, context-menu key/Shift+F10), focus visibility and selection retention while queue states change; Choose image… PNG/JPEG picker save/cancel/invalid-file paths for cover and custom spine.
- [ ] Real SteamGridDB with a user key: save/change/test/remove key (masked, connected/failed states), automatic fetching including hidden games, manual search and cover/spine saving, Refresh saved cover, Reset this face, rate-limit/authentication stops and Fetch missing retry (including while paused), thumbnail fallback when previews fail, and offline restart persistence. Demo cases must never trigger downloads.
- [ ] Capture-helper acceptance on an authorized desktop: `Capture-Preview.ps1 -CheckArtwork` (note: its Settings entry point uses the empty-queue "Edit artwork…" button, so run it against the demo fixture) and `Capture-Settings.ps1` save-in-place, hide/move and minimum-size flows; virtualized Games-row eye-toggle clicks must land on the intended row.

## Floating Liquid Bleed bidirectional bulge (2026-12-22)

Implemented symmetric upward-and-downward water-wave bulging for **Floating + Liquid Bleed** while leaving **Edge-Connected** (flush bottom, upward-only) and **Floating + Circles** (26-DIP clearance, flat bottom, upward-only) unchanged:

- `LiquidDockGeometry`: added `FloatingClearanceBleed = 42` (responsive Liquid Bleed resting clearance so the downward crest stays cleanly above the stage bottom), `FloatingBleedBottomWaveFraction = 0.5`, and `FloatingClearanceFor(modeT, metrics)`; split top/bottom floating wave weights symmetrically at `modeT = 1` with `wave.Sample(1 - u)` on the right-to-left bottom contour and clamped endcap heights/radii so contours never cross. `BuildShape` also derives `PeakHeight` from `PeakHeight(mode, metrics)` so responsive snapshots report the `65 * scale` peak accurately.
- `LiquidDockLayout`: updated `IsPointerInDock` and `IsInClickRows` (taking `LiquidDockCoverStyle`) to use `FloatingClearanceFor`; in `LiquidDockSimulation.Snapshot()`, kept bleed artwork vertically centered inside the symmetric Floating + Bleed bulge and shifted `ScrimBounds` and `TitleY` down by the local bottom drop.
- `LiquidDockRenderModels`, `LiquidDockVisualResources`, `LiquidDockRenderer`: added `FloatingBleedBottomWaveFraction` and `BleedScrimExtensionFill` (`#F207080B` / `windowBrush` in High Contrast); shifted per-item scrim (with seamless extension down to `stageH`), title baseline/pill gap, and running pills by the local bottom drop while keeping the artwork fallback centered in Floating + Bleed.
- `DockView.Liquid.cs`: updated `GetLiquidDockBounds()` to scan visible `shape.BottomPoints` for the lower bound instead of stopping at `shape.DockBottomY`.
- Tests: added Floating + Liquid Bleed lowered-bottom hit-test/hover, bidirectional symmetry, unclipped clearance, centered artwork, scrim/title drop, non-mirrored off-center peak alignment, ripple deformation, and Floating + Circles / Edge-Connected + Bleed upward-only checks in `GameShelf.LiquidDock.SmokeTests`, plus a `DockView` contour and `GetLiquidDockBounds()` expansion check in `GameShelf.App.SmokeTests`.

Recorded validation (Linux, `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` with SDK `10.0.100`):

- `dotnet restore GameShelf.slnx` and `dotnet build GameShelf.slnx -c Release --no-restore`: **0 warnings, 0 errors** across all 14 projects.
- `GameShelf.LiquidDock.SmokeTests`: **PASS** (80,649 assertions).
- `GameShelf.Dock.SmokeTests`: **PASS** (566,117 assertions).
- `git diff --check`: **PASS** (exit 0).

Pending checks (not run on Linux; Windows WPF runtime execution and interactive desktop session unavailable/unauthorized here):

- [ ] Windows WPF runtime smoke suites: `GameShelf.App.SmokeTests --background --dock-only` (includes new `CheckFloatingBleedBidirectionalBulge`), `GameShelf.Settings.SmokeTests --background`, and `GameShelf.Hosting.SmokeTests --background --monitor 1` (requires a verified secondary display).
- [ ] Authorized actual Windows before/after screenshots and interactive checks: **Floating + Liquid Bleed** center/off-center/endcap hover and launch ripple (both upward and downward crests unclipped with visible floating gap, artwork centered, scrim/title/running pill tracking downward bulge with no cutoff seam, hit testing and Win32 interactive region covering the lower bulge), plus unchanged **Floating + Circles** and **Edge-Connected** modes across 100%/mixed DPI and High Contrast.

## Circles cover mode removal (2026-12-22)

Removed the retired **Circles** cover mode and **Covers** selector so the opt-in Liquid Dock renders **Liquid Bleed** exclusively across **Edge-Connected** and **Floating** anchors (default **Shelf** and retired `BubbleAppearance.Circle` compatibility field untouched):

- **Core settings:** deleted `src/GameShelf.Core/Settings/DockCoverMode.cs` and removed `DockCoverMode` and its validation check from `UserSettings`. Existing saved `settings.json` files holding `"dockCoverMode": 0` or `1` continue to load cleanly with `CanSave = true` (unknown JSON properties ignored on deserialize) while preserving all other preferences.
- **Liquid Dock engine & renderer:** simplified `LiquidDockGeometry`, `LiquidDockLayout`, `LiquidDockSimulation`, `LiquidDockGeometryBuilder`, `LiquidDockRenderModels`, `LiquidDockVisualResources`, `LiquidDockRenderSnapshotAdapter`, and `LiquidDockRenderer` to remove `ModeT`, `BleedMix`, `LiquidDockCoverStyle`, Circles medallion drawing/metrics/pens, open contour strokes, and Circles-only floating ambient shadow layers/constants. `FloatingClearanceBleed = 42` and bidirectional symmetric floating wave bulging remain active.
- **Launch animations & UI:** simplified `DockLaunchVisualMetrics` and `DockLaunchAnimationDefinitions` (retaining both the Liquid Bleed slice path and generic `BaseSize` fallback for detached tests); removed `CoverMode` / **Covers** radio controls from `DockView.Liquid.cs`, `MainWindow.xaml.cs`, `SettingsWindow.xaml`, `SettingsWindow.xaml.cs`, and `DockSettingsPreview.cs` (`SetLiquidAnchor`).
- **Tests:** updated `Core.SmokeTests` (including explicit legacy `"dockCoverMode": 0`/`1` load checks), `LiquidDock.SmokeTests`, `App.SmokeTests` (`DockChecks`, `DockLaunchAnimationChecks`, `ResidentLifecycleChecks`, `ArtworkRefreshChecks`), and `Settings.SmokeTests` (including negative checks that the removed radio controls are absent).

Recorded validation (Linux, `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` with SDK `10.0.100`):

- `dotnet restore GameShelf.slnx` and `dotnet build GameShelf.slnx -c Release --no-restore`: **0 warnings, 0 errors** across all 14 projects.
- `GameShelf.Core.SmokeTests`: **PASS**.
- `GameShelf.LiquidDock.SmokeTests`: **PASS** (80,648 assertions).
- `GameShelf.Dock.SmokeTests`: **PASS** (566,117 assertions).
- Stray-reference grep across `src/` and `tests/` (excluding `bin`/`obj`): only the intentional negative `FindName("DockCoverModeCircles") is null` / `FindName("DockCoverModeLiquidBleed") is null` assertions remain.
- `git diff --check`: **PASS** (exit 0).

Pending checks (not run on Linux; Windows WPF runtime execution and interactive desktop session unavailable/unauthorized here):

- [ ] Windows WPF runtime smoke suites: `GameShelf.App.SmokeTests --background --dock-only`, `GameShelf.Settings.SmokeTests --background`, and `GameShelf.Hosting.SmokeTests --background --monitor 1` (requires a verified secondary display).
- [ ] Authorized actual Windows before/after screenshots and interactive checks: **Settings → Dock options** shows no **Covers** selector and retains Fluent **Anchor** radios, Preview/Save/Cancel/reset work cleanly (including loading a saved file with legacy `"dockCoverMode"`), and **Liquid Bleed** renders cleanly across **Edge-Connected** and **Floating** (including bidirectional wave bulge, launch animations, idle wave, High Contrast, and mixed DPI).

## Cached artwork visibility in the Dock (2026-12-22)

The Dock's idle item effect now uses unit scale and full opacity, so cached covers and titles remain visible in Liquid Bleed and Circles. The Artwork cancellation message explains that stopping a fetch keeps saved artwork.

Windows SDK 10.0.401 Release restore and build passed with zero warnings and errors. Artwork background and App background artwork-only passed. The latter renders the real Dock off-screen and verifies a cached cover update changes the pixels in both modes. App background Dock-only passed its Settings Preview contract and then stopped at the previously recorded first-item hit-test assertion. Actual desktop screenshots and live SteamGridDB validation remain pending.

## Fluent Dock animation dropdowns (2026-12-22)

Launch, Appearance, Disappearance and Idle animation selectors use the standard Settings ComboBox template for their field and dropdown. Their animation-specific selection, scrolling and preview behavior continues to use the custom control. Windows SDK 10.0.401 Release restore and build passed with zero warnings and errors. Settings background passed, including a template and popup-part check for each selector.

## Interactive spine artwork cropping (2026-12-22)

Added non-destructive interactive pan, zoom and reset cropping on the **Spine** tab of `ArtworkWindow` in **Fill** mode, rendered with exact parity on the Shelf's `GameCase` spines via a shared `ImageBrush` (`Stretch = Fill`, `RelativeToBoundingBox` `Viewbox`) computed against `ShelfMetrics.SpineInnerWidth` (48) × `ShelfMetrics.CaseInnerHeight` (428):

- **Core (`src/GameShelf.Core/Artwork/ArtworkCrop.cs`):** pure `ArtworkCrop` (`OffsetX`, `OffsetY` in `[0, 1]`, `Zoom` in `[1.0, 4.0]`) and `ArtworkCropLayout` math (`ComputeLayout`, `PanBy`, `WithZoom`), normalizing default `(0.5, 0.5, 1.0)` to `null` for center-crop `UniformToFill` parity.
- **Cache (`src/GameShelf.App/Artwork/ArtworkCache.cs`):** optional nullable `Crop` property on `ArtworkSelection` (omitted from `selection.json` when null for v1 backward compatibility; out-of-range JSON rejected read-only), `SaveAsync` support for `crop` and `derivedSpineCrop` (preserving derived spine crop when refreshing the same cover blob, resetting on replacement), `DeriveSpineAsync` preserving crop for unchanged cover blobs, and atomic `SetPresentationAsync`.
- **Rendering (`ArtworkCropRenderer`, `GameCasePresentation`, `GameCase.xaml`):** frozen `SpineBrush` updated only when `Spine`, `SpineStretch` or `SpineCrop` changes; `GameCase` renders `<Border x:Name="SpineArtwork" Background="{Binding SpineBrush}"/>`.
- **Editor (`ArtworkWindow.xaml`, `ArtworkWindow.xaml.cs`):** `294 × 430` `PreviewStage` with dimmed full-image backdrop (`SpineBackdropImage`, `Opacity = 0.24`), live cropped `SpineCropSurface`, `1.5`-DIP accent `SpineCropFrame`, direct mouse left-drag panning with incremental delta and clean capture release, mouse-wheel zoom, keyboard controls (arrows, **Shift**+arrows, **+**/**−**, **Home**/**0**), and compact `SpineCropBar` (**Zoom** slider `100%–400%`, readout, **Reset**). Works for saved derived spines, saved custom spines and unsaved cover picks on the Spine tab when no custom spine exists; keeps `ArtworkPreview` synchronized and preserves existing save/status strings.
- **Tests:** added crop geometry/validation checks in `GameShelf.Core.SmokeTests`, persistence/derivation/corruption/unshown picker crop/unclipped `760×560` & `980×700` checks in `GameShelf.Artwork.SmokeTests`, and frozen `SpineBrush`/notification/fallback checks in `GameShelf.App.SmokeTests`.

Recorded validation (isolated Windows-local copy, Windows SDK `10.0.401`):

- `dotnet restore GameShelf.slnx` and `dotnet build GameShelf.slnx -c Release --no-restore`: **0 warnings, 0 errors**.
- `GameShelf.Core.SmokeTests`: **PASS** (including `PASS: artwork crop contract.`).
- `GameShelf.Artwork.SmokeTests --background`: **PASS**.
- `GameShelf.App.SmokeTests --background --artwork-only`: **PASS**.
- `GameShelf.Settings.SmokeTests --background`, `GameShelf.Hosting.SmokeTests --background` (no secondary display verified) and interactive desktop suites/capture helpers: not run (outside changed surface / interactive desktop not authorized).

Pending actual Windows desktop acceptance:

- [ ] Authorized before/after screenshots comparing cropped derived and custom spines in the `ArtworkWindow` preview (at minimum `760×560` and default `980×700`, 100%/125%/150% DPI) and on the live Shelf (`GameCase`), confirming exact edge alignment with the dimmed backdrop and zero clipping.
- [ ] Physical mouse drag (including edge clamp and immediate reversal, releasing outside the window and focus loss), mouse wheel zoom, slider drag, and keyboard pan/zoom/reset on the **Spine** tab, plus Fit/Fill toggle, Discard, Cancel download restoration, Save/restart offline persistence, and custom spine preservation.
- [ ] `GameShelf.Artwork.SmokeTests` on-screen picker checks and `Capture-Artwork.ps1 -CheckUpdates` in an authorized interactive session.

- [ ] In an authorized Windows desktop session, capture the open dropdowns and check label contrast, selected and keyboard-focused rows, and preview behavior in dark theme and high contrast.

## Liquid idle motion visibility (2026-12-22)

Liquid idle now moves the top contour farther and faster. The Edge-Connected bottom stays flush and the covers, titles and hit targets keep their positions. The top displacement stays inside the desktop region padding. Settings reports when Windows animations are off or the Dock must finish another animation before idle preview can play.

The shared Windows build was blocked by in-progress Dock cover-mode contract changes. The idle changes built on the last buildable snapshot with SDK 10.0.401, and Liquid Dock (80,651 assertions) and Settings background passed there. The added numeric regression checks movement at compact scale and bounds at large scale. Integrated Windows compilation and actual desktop motion and screenshot acceptance remain pending.

## Dock idle animation options (2026-12-22)

Added **Surface Sheen**, **Ripples**, and **Breathing Tide** to the opt-in Dock. Surface Sheen uses a retained WPF animation clipped to the silhouette. Ripples renders contour updates during bursts and schedules the next burst with a dispatcher timer. Breathing Tide shares the existing throttled contour loop and calculates its time envelope once per frame. Idle motion is suppressed by Windows reduced motion and High Contrast.

- Isolated Windows-local Windows SDK 10.0.401 restore and Release solution build passed with zero warnings and errors. Core, Liquid Dock (80,662 assertions), and Settings background passed.
- App background Dock-only passed the focused idle drawing and lifecycle checks, including the absence of Dock frame updates during Surface Sheen and the still intervals between ripple bursts. The wider run stopped at the Settings Preview horizontal-position assertion.
- [ ] Authorized Windows desktop before/after screenshots and motion review for all three effects in Floating and Edge-Connected. Check cover/title readability, pointer interaction, clipping, preview rollback, OS High Contrast and reduced motion toggles, display scaling, and pause/resume during launch and visibility transitions.
- [ ] Measure desktop idle CPU/GPU and frame delivery on representative hardware.

### Settings Preview horizontal-position regression check

The background fixture now uses a 75%-wide Dock, where Settings offers horizontal positioning. It verifies the preview window and rendered cover in work-area coordinates as the preview moves right, moves left, and returns to center on Cancel. It also checks Anchor and position propagation to the detached desktop Dock, draft isolation, and saved preferences.

Windows Release restore and build passed with zero warnings and errors. The Dock-only App run passed the idle animation and Settings Preview checks, then stopped at the previously recorded first-item hit-test assertion. Actual Explorer placement remains pending an authorized desktop session.

### First-item Dock hit-test regression check

The background fixture now lays out the Dock after resizing before testing the first rendered cover. It verifies that a point inside the silhouette selects the first game and that a point below the Dock at the same X coordinate misses.

Windows Release restore and build passed with zero warnings and errors. The Dock-only App run passed the idle, Settings Preview, Dock view, and launch-animation checks. It then stopped at the High Contrast Liquid Formation visibility assertion for the mid-transition tray frame. Physical pointer testing remains pending an authorized desktop session.

### High Contrast Liquid Formation regression check

The visibility definition tests now verify that Liquid Formation keeps the tray layer at identity in High Contrast during appearance and disappearance. They also verify that the outer and item layers continue to animate. The normal-contrast tray animation checks still apply.

Windows Release restore and build passed with zero warnings and errors. The Dock-only App run passed the visibility definition checks, including High Contrast Liquid Formation, and stopped at a separate mixed-effect handoff continuity assertion. Live High Contrast desktop review remains pending an authorized session.

### Mixed-effect handoff continuity regression check

The Aurora Formation to Curtain Reveal fixture checks that the retarget preserves the exact captured frame. It then verifies that the first blended clip starts within the existing tolerance of the full Dock bounds and begins closing. The later handoff still has to match Curtain Reveal and clean up Aurora's ambient layer.

Windows Release restore and build passed with zero warnings and errors. The Dock-only App run passed the mixed-effect handoff checks for both styles and stopped at the narrow-tray Liquid Formation assertion that expects 1:1 icon scale.

### Windows background smoke regression

The Liquid Formation checks now cover uniform item scaling that settles at 1:1, contour motion, and the sheen overlay during its active phase. The Shelf board fixtures use hidden, nonactivating WPF sources for input hit testing and the preview's Loaded callback. The Hosting fixtures verify notification forwarding with a populated Dock and check that both Explorer hooks and all five fullscreen observer hooks are released.

- Isolated Windows SDK 10.0.401 restore and Release solution build passed with zero warnings and errors.
- All 12 smoke-test projects passed their noninteractive checks. This includes App background, App background Dock-only, Artwork and Settings background, and Hosting background on DISPLAY2. Hosting completed 18 desktop/preview cycles with a steady GDI handle count of 22 at the recorded checkpoints.
- [ ] Interactive input, focus, dialogs, screenshots, and real-game or visual acceptance remain pending an authorized session.

## Development auto-reload (2026-12-22)

Implemented automatic rebuild-and-restart on source changes in [scripts/Start-App.ps1](../../scripts/Start-App.ps1) (invoked via [Start-App.cmd](../../Start-App.cmd)) without modifying application code under `src/`:

- Added a C# 5 `GameShelfDevHelper` polling watcher (via `DirectoryInfo.EnumerateFileSystemInfos`) covering `src/GameShelf.App`, `src/GameShelf.Core` (skipping `bin`, `obj`, and dot-prefixed directories) and root build files (`Directory.Build.props`, `Directory.Build.targets`, `Directory.Packages.props`, `global.json`, `GameShelf-icon.ico`), so edits saved from both Windows NTFS and WSL2 UNC paths (`\\wsl.localhost\...`) trigger reliably.
- Added `-NoWatch` (disables auto-reload for manual `R` only), `-WatchDebounceMs` (default 600 ms, range 100–10000 ms), and interactive console key **W** to pause/resume auto-reload alongside **R** (rebuild now) and **Q** (quit and resume normal desktop shelf). Snapshots are captured before `dotnet build` so edits saved during compilation trigger a follow-up reload; transient I/O errors skip the poll tick rather than mistaking partial scans for deletions.
- Improved `Stop-DevelopmentApp` to close open modal dialogs and post `WM_CLOSE` to hidden desktop `Game Shelf - ` main windows before falling back to `CloseMainWindow()` and the 5-second forced-kill timeout. Guarded `GameShelfPauseControl` and `GameShelfDevHelper` `Add-Type` blocks against repeated loads in one PowerShell session.
- Preserved isolated development profile/artifacts, desktop pause/resume, redirected-input single-run mode, and pure ASCII encoding for Windows PowerShell 5.1 compatibility.

Recorded noninteractive validation (Windows PowerShell 5.1 invoked with `-NoProfile -NonInteractive -ExecutionPolicy Bypass`; no app launch, build, or desktop pause performed):

- ASCII byte check on `scripts/Start-App.ps1`: **PASS** (23,223 bytes, no non-ASCII bytes).
- PowerShell 5.1 AST parse and parameter metadata check: **PASS** (0 parse errors; all 11 parameters present including `NoWatch` and `WatchDebounceMs`).
- Parameter validation checks: **PASS** (`-Installed -Demo -NoPause`, `-Desktop -Preview -NoPause`, and `-WatchDebounceMs 50 -NoPause` each exited with code 1 and expected errors before touching the desktop shelf).
- Extracted `GameShelfDevHelper` C# 5 `Add-Type` compilation: **PASS**.
- Isolated temp-directory `GameShelfDevHelper` checks: **PASS** (7 tracked files across `.cs`/`.xaml`/`.csproj`/root build files, missing `src\GameShelf.App` returns `null`, detects edit/add/delete, ignores `bin`/`obj`/dot-dirs/`*.tmp`/`*.pubxml`/`.git`/`README.md`).
- WSL2 UNC repository scan (`\\wsl.localhost\Ubuntu\home\starless\projects\game-shelf`): **PASS** (172 files: 152 `.cs`, 14 `.xaml`, 29 ms).

Pending acceptance (not run here; requires an authorized interactive Windows session):

- [ ] Windows PowerShell 5.1 and PowerShell 7 live auto-reload: C# and XAML edits from both Windows and WSL paths trigger automatic rebuild and restart; multi-file saves debounce into one rebuild; build failures stay idle until the next save or **R**; edits reverted during debounce cancel reload; edits made during a build trigger a follow-up reload.
- [ ] Interactive console controls and cleanup: **W** pauses/resumes auto-reload, **R** forces immediate rebuild, **Q** and Ctrl+C exit cleanly and restore normal desktop pause state (preserving prior manual pause); `-NoWatch` and custom `-WatchDebounceMs` behave as documented.
- [ ] Graceful `--desktop` shutdown on reload with and without open modal dialogs (Settings, Artwork, Metadata) leaves no ghost tray icon or 5-second kill fallback, and does not terminate launched games.

## Dialog title bar contrast (2026-12-22)

Added `WindowTitleBarChrome` (`src/GameShelf.App/Controls/WindowTitleBarChrome.cs`) to style the native DWM title bar on Fluent dark titled windows so the caption strip separates cleanly from the `#202020` `ApplicationBackgroundBrush` body in both active and inactive states (Windows 11 `DWMWA_USE_IMMERSIVE_DARK_MODE`, `DWMWA_CAPTION_COLOR`, and `DWMWA_TEXT_COLOR` using Win32 `0x00BBGGRR` `COLORREF` packing: active `#363B44` / `#F5F7FA`, inactive `#2E323A` / `#CBD0D9`):

- Attached to `SettingsWindow`, `ArtworkWindow`, `MetadataWindow`, `FluentDialog`, and `BoardColorPicker`. Frameless/transparent windows (`MainWindow`, `DesktopShelfWindow`, `AuroraAmbientOverlay`) are excluded, and `SettingsWindow`'s root `<Grid Margin="8">` layout is unchanged.
- Defers `HwndSource` hooks and `SystemParameters.StaticPropertyChanged` subscription until an HWND exists (`SourceInitialized`), re-applies on activation/theme/DWM broadcasts and `Loaded`, resets DWM caption/text colors to `DWMWA_COLOR_DEFAULT` under High Contrast, and ignores non-zero HRESULTs / missing entry points so Windows 10 fails silently without crashing.
- Added noninteractive unit/lifecycle contracts in `GameShelf.Settings.SmokeTests` (`WindowTitleBarChromeContracts` plus `SettingsWindow` attachment/detachment) and `GameShelf.Artwork.SmokeTests` (`ArtworkWindow` attachment/detachment).

Validation scope: Settings/UI chrome change applies solution restore & Release build plus `GameShelf.Settings.SmokeTests --background` and `GameShelf.Artwork.SmokeTests --background` (when Windows WPF execution is available). Pending checks below were not run on Linux and no interactive desktop session was authorized.

- [ ] Windows WPF runtime smoke suites: `GameShelf.Settings.SmokeTests --background` and `GameShelf.Artwork.SmokeTests --background`.
- [ ] Authorized actual Windows before/after screenshots and checks: `SettingsWindow`, `ArtworkWindow`, `MetadataWindow`, `FluentDialog`, and `BoardColorPicker` title bar color separation and text/caption-button readability in active and inactive states, High Contrast toggle back to system chrome, Windows 10 fallback (no error/crash), and 100%/125%/150% DPI.

## Conditional Dock corner-radius and position controls (2026-12-22)

In **Settings → Dock options → Size and position**, wrapped the two conditional controls in named `StackPanel`s (`DockCornerRadiusOptions` and `DockHorizontalPositionOptions`, both defaulting to `Visibility="Collapsed"`) and updated `SettingsWindow.UpdateDockOptions()`:

- **Floating corner radius** (label, Reset button, slider, and DIP readout) is visible only when **Anchor** is **Floating** and collapsed for **Edge-Connected**.
- **Horizontal position (left to right)** (label, Reset button, slider, and percentage readout) is visible only when **Dock width** is below `100%` (`DockWidthSlider.Value < 100 - 1e-6`) and collapsed at `100%`.
- Underlying slider/setting values are preserved while hidden so toggling back restores the user's prior choice without altering saved preferences or draft state.

Recorded validation (isolated Windows-local copy, Windows SDK `10.0.401`, noninteractive):

- `dotnet restore GameShelf.slnx` and `dotnet build GameShelf.slnx -c Release --no-restore`: **0 warnings, 0 errors**.
- `dotnet run --project tests/GameShelf.Settings.SmokeTests -c Release --no-build --no-restore -- --background`: **PASS** (`PASS: background settings storage, board preview rollback/save, projection, startup, instance and tray callbacks. SKIP: settings and metadata dialogs.`). Added assertions cover initial visibility (both default collapsed and saved `Floating`/`75%` visible with `Save` disabled), live toggling, hidden-value preservation (`36` DIP corner radius and `0.25` horizontal position), and `ResetDockPlacementOptions` / `ResetDockAppearanceOptions` collapsing.
- `GameShelf.Hosting.SmokeTests --background` (no verified secondary display) and interactive desktop captures/checks: not run.

Pending actual Windows desktop acceptance:

- [ ] Authorized before/after Windows screenshots of **Settings → Dock options** showing **Floating corner radius** hidden on **Edge-Connected** / visible on **Floating**, and **Horizontal position** hidden at **100%** width / visible below **100%**, with clean spacing and scrollbar behavior at normal and minimum window sizes and 100%/125%/150% DPI.
- [ ] Interactive verification that toggling Anchor/Width and using Preview/Save/Cancel/Reset preserves hidden slider values and updates the live Dock cleanly.

## Start-App stale WPF markup cache fix (2026-12-22)

A mid-build edit to `SettingsWindow.xaml` and `SettingsWindow.xaml.cs` (combined with WSL2/Windows timestamp skew) left `GameShelf.App_MarkupCompile.cache` and `SettingsWindow.baml` newer than the edited XAML while `SettingsWindow.g.cs` remained old, causing `MarkupCompilePass1` to skip regenerating `SettingsWindow.g.cs` and repeat stale `CS0103` errors for `DockCornerRadiusOptions` and `DockHorizontalPositionOptions` inside `Start-App.ps1`'s reused temp `--artifacts-path`. The source itself built cleanly with 0 warnings / 0 errors.

Updated [scripts/Start-App.ps1](../../scripts/Start-App.ps1) without touching `src/`:

- Added `Test-MarkupRebuildNeeded` (matches `.xaml`, `.csproj`, `.props`, `.targets`) and `Clear-WpfMarkupCache` (removes `*_MarkupCompile.cache`, `*_MarkupCompile.lref`, `*.baml`, and `*.g.cs` under `$developmentArtifacts\obj\GameShelf.App`, preserving `*.GlobalUsings.g.cs`).
- Automatically clears WPF's temporary markup cache before `dotnet build` when auto-reload detects XAML/project/build edits, when retrying after a failed build, or on manual **R** reload, while keeping pure `.cs`-only rebuilds incremental.

Recorded noninteractive validation (Windows PowerShell 5.1, Windows SDK `10.0.401`, no app launch or desktop pause performed):

- ASCII byte check on `scripts/Start-App.ps1`: **PASS** (24,383 bytes, no non-ASCII bytes).
- PowerShell 5.1 AST parse and `Test-MarkupRebuildNeeded` unit checks: **PASS** (returns `true` for `.xaml`/`.csproj`/`.props`/`.targets`, `false` for `.cs`/empty).
- Poisoned WPF markup cache end-to-end verification (isolated temp dirs): baseline Debug build succeeded (0 warnings / 0 errors); advancing `GameShelf.App_MarkupCompile.cache` and `SettingsWindow.baml` past an edited `SettingsWindow.xaml` reproduced `CS0103` (`exit 1`); `Clear-WpfMarkupCache` removed stale markup files while preserving `GameShelf.App.GlobalUsings.g.cs`; subsequent Debug rebuild passed (**0 Warning(s), 0 Error(s)**).
- Direct workspace Debug build (`src/GameShelf.App/GameShelf.App.csproj` into fresh temp `--artifacts-path`): **PASS** (**0 Warning(s), 0 Error(s)**).

Pending acceptance (not run here; requires an authorized interactive Windows session):

- [ ] Restart `.\Start-App.cmd` once (press **Q** in the old console first) and confirm XAML/code-behind edits, mid-build saves, failed-build retries, and manual **R** reload cleanly with no stale `CS0103` errors.

## Liquid-native Dock launch animations (2026-12-22)

Trimmed the opt-in Dock launch animation catalog from 14 to **8 curated Liquid Bleed–native choices** (keeping **Aurora — Liquid Morph**, **Aurora — Dissolve**, and **None** unchanged) and rebuilt the 5 surviving non-Aurora effects natively for the Surface-Tension Liquid Bleed Dock (default **Shelf** untouched):

- **Core enum & migration:** retained persisted enum values without renumbering (`SpringBounce = 0`, `Ripple = 2`, `EnergyCharge = 4`, `Spotlight = 6`, `Shimmer = 10`, `None = 11`, `AuroraLiquidMorph = 12`, `AuroraDissolve = 13`), added `UserSettings.IsRetiredDockLaunchAnimation` (`1, 3, 5, 7, 8, 9`), and migrated retired saved values cleanly to `SpringBounce` in `JsonSettingsStore.ReadAsync` (keeping invalid values `-1`, `14`, `99` rejected read-only).
- **Scaled Liquid wave impulses & contour surges:** added `LiquidDockWaveField.InjectLaunchImpulse` and `LiquidDockSimulation.InjectLaunchImpulse` (`strength`, `upwardBias`, `widthScale`), updated `DockLaunchAnimationEnvironment.LiquidSurfaceImpulse` and `Context.PulseLiquidSurface`, added `DockLaunchAnimationSessionBase.CrestLiftDip` + `DockLaunchAnimationHost.CopyActiveCrestSurges`, and applied localized contour surges in `DockView.ComputeContourOverrides` (preserving Edge-Connected flush bottoms/end pinning and leaving layout/activation bounds unchanged; `RequestLaunch` injects the legacy ripple only when `IsNone`).
- **Liquid-native effects (no `< 1.0` artwork shrink, no legacy `Ellipse` rings, live `RefreshVisualMetrics()`):** **Liquid Surge** (`SpringBounce`) drives a damped spring crest surge + subtle parallax/zoom; **Liquid Ripple** (`Ripple`) drives a damped splash-rebound wave with 2 live-clipped hollow radial shockwave bands and luminous rim `Path`; **Energy Charge** uses a gentle breathing crest lift + live-clipped dual-layer outer-glow/bright-core marching silhouette `Path`s; **Spotlight** dims neighbors, lifts the crest and applies a live-clipped top-lit sheen + dual perimeter `Path`s; **Shimmer** sweeps a glossy multi-stop diagonal sheen inside a live-clipped silhouette container. Removed retired definitions (`Pulse`, `LiftAndGlow`, `Ignition`, `GhostTrail`, `ElasticPop`, `ProgressOrbit`) and unused circle-icon bounds helpers while keeping `DockSettingsPreview` (`VisualMetrics == null`) fallbacks and safe non-contiguous catalog index mapping in `DockLaunchAnimationSettingsHelper`.
- **Tests:** added `--launch-animations-only` to `GameShelf.App.SmokeTests`; updated `Core` (8 values + retired migration `1,3,5,7,8,9`), `Dock` (8-entry catalog + `LiquidCrestLiftDip` + fallback envelope), `LiquidDock` (`InjectLaunchImpulse`), `Settings` (8-item selector + non-contiguous tag round-trip), and `App` (`DockLaunchAnimationChecks` covering crest surges, live-clipped overlays, no `< 1.0` artwork shrink, zero legacy `Ellipse` rings, settled wave baseline hygiene, and Aurora transitions/cleanup).

Recorded validation (isolated Windows-local copy, Windows SDK `10.0.401`, noninteractive):

- Stray-reference grep across `src/` and `tests/` (excluding `bin`/`obj`): **clean** (zero active references to retired enum members or animation classes).
- `dotnet restore GameShelf.slnx` and `dotnet build GameShelf.slnx -c Release --no-restore`: **0 Warning(s), 0 Error(s)**.
- `GameShelf.Core.SmokeTests`: **PASS**.
- `GameShelf.Dock.SmokeTests`: **PASS** (565,956 assertions).
- `GameShelf.LiquidDock.SmokeTests`: **PASS** (80,652 assertions).
- `GameShelf.Settings.SmokeTests --background`: **PASS**.
- `GameShelf.App.SmokeTests --background --launch-animations-only`: **PASS** (80 start/stop cycles completed in 56 ms).
- `GameShelf.Hosting.SmokeTests --background` (no verified secondary display) and interactive desktop screenshots/input: not run.

Pending actual Windows desktop acceptance:

- [ ] Authorized before/after Windows screenshots and live playback of all 8 launch animations across **Edge-Connected** and **Floating** anchors (verifying **Liquid Surge** crest height/spring settle, **Liquid Ripple** soft shockwave + splash wave, **Energy Charge** dual-layer perimeter trace, **Spotlight** neighbor dim + lifted sheen, **Shimmer** live-tracked diagonal sweep, and unchanged **Aurora — Liquid Morph** / **Dissolve** / **None**).
- [ ] Confirm zero `< 1.0` dark-bar shrinkage, zero overlay drift during rapid hover/wave motion or scrolling, clean **Settings → Dock options** 8-item selector labels/previews (including migration of a saved retired value to **Liquid Surge**), High Contrast/reduced-motion behavior, and real-game launch coexistence/frame pacing.

## Dock animation rendering work (2026-12-22)

Settled Dock layout data is reused during launch and visibility effects. Contour-only frames reuse item drawing commands and keep titles and indicators independent of the silhouette clip. Outer cover drawing is refreshed when the slot extents change. Visibility sheen uses the renderer's current silhouette, and brush movement reuses its overlay clip when the silhouette and placement stay fixed. Immediate hides stop settled idle animation through the same endpoint handling as animated hides.

- Windows restore and Release solution build passed in a Windows-local copy. The Liquid Dock numeric suite passed 80,652 assertions. Isolated WPF checks passed for settled snapshot reuse, exact equality between offscreen retained and direct idle rendering, idle cleanup, and sheen clip reuse and repositioning.
- The focused Dock App suite stopped at the Settings Preview horizontal-position assertion. The launch-only suite stopped at the Aurora Liquid Morph geometry assertion. Both failures also reproduced in a comparison copy using full snapshot updates and direct drawing.
- [ ] Pending authorized actual Windows before/after screenshots in Floating and Edge-Connected modes, visibility interruptions, hover and launch playback, and measurement of CPU, GPU and presented frame pacing. Hosting checks were skipped because a secondary display was not verified.

## Dynamic Ambient Lighting pending acceptance (2026-12-22)

Added an opt-in Dynamic Ambient Lighting glow for both layouts, exposed under **Settings → Appearance** (default **off**; intensity 25–150%, radius 40–240 px, transition speed 50–200%) with Settings controls and reset. It uses a shared `Presentation/AmbientLighting` layer and controller plus view partials (`ShelfView.AmbientLighting`, `DockView.AmbientLighting`), with persisted settings. Color is sampled from the active game's locally displayed cover; missing, demo and placeholder artwork stays dark and inert. High Contrast renders no glow, and reduced motion snaps color changes and the leave fade instead of animating. `MainWindow` now applies current previewed/saved values at initial load to the preview XAML Shelf and preview Dock, to desktop Shelf and Dock views created later, on layout/mode switches, and during Settings Preview/Save/Cancel rollback for both layouts without rebuilding views for lighting-only changes. Explorer-hosted desktop glow remains clipped by the existing native window region.

Windows verification passed on 2026-12-22 using SDK 10.0.401 and an isolated copy of the working tree at base `fa49216`, including the uncommitted ambient lighting changes. `dotnet restore GameShelf.slnx` and `dotnet build GameShelf.slnx -c Release` succeeded with zero warnings and errors. The Core, Settings (`--background`) and App (`--background`) smoke suites passed in Release using `--no-build --no-restore`. The Settings suite exercised legacy defaults, preview rollback, and save/reload. The App suite exercised general layout contracts and did not directly assert ambient rendering.

Pending interactive acceptance requires an authorized Windows desktop session.

- [ ] **Settings and enablement:** disabled by default on a clean profile. Preview shows the draft glow on the live Shelf or Dock. Cancel/close rolls back the saved values and restores the prior look. Save persists enablement and the three sliders and survives restart. Reset restores defaults.
- [ ] **Owned covers:** real box-art covers produce their own sampled color transitions between adjacent cases and a smooth fade on leave in both layouts, including the default Shelf hover expansion and Dock cover hover, with no visible gradient seams, colored halo around the wrong case or leftover light after switching.
- [ ] **Missing, demo and dark artwork:** demo cases remain inert. Demo and missing covers stay unlit in preview and desktop modes. Check that very dark covers do not produce a distracting halo.
- [ ] **Accessibility and motion:** Windows High Contrast removes the glow immediately and restores it when disabled. Reduced motion snaps color changes/leave fades while the glow itself remains visible. Verify that toggling either at runtime updates live views.
- [ ] **Scroll, layout and lifecycle:** scrolling the Shelf, resizing/reflowing, changing window size or layout, entering/leaving preview, suspending and unloading/resuming do not strand a glow, leave a stale anchor or keep timers/renders active. The glow stays anchored to its active case, and idle behavior adds no continuous animation when off or when no case is active.
- [ ] **Desktop composition:** in actual Explorer-hosted desktop Shelf and Dock, record the visible glow radius and any hard edges caused by the existing region at 100%/125%/150% DPI and multiple monitors. Verify desktop-icon click-through, pointer input and window activation.
- [ ] **Evidence:** before/after actual desktop screenshots (glow off vs on, and per layout) at supported DPI, compared against expectations with differences recorded, captured only in an explicitly authorized interactive session.
- [ ] **First-hover latency:** observe the initial color sample and subsequent cached hovers using owned covers at typical display decode sizes.

## Dock options card layout (2026-12-22)

Dock options uses grouped cards with aligned controls, one reset per section, slider resets only for changed values, play-icon animation previews and color swatches. Stored settings are unchanged.

- Windows-local copy, SDK `10.0.401`: Release solution build passed with 0 warnings/errors; `GameShelf.Settings.SmokeTests --background` passed, including new slider-reset, merged-reset and swatch checks.
- Offscreen WPF renders at the default and minimum window sizes were reviewed for default, Ripple, and Floating/custom Aurora options. They are not desktop acceptance.
- [ ] Pending authorized Windows check: before/after desktop screenshots, 100/150% DPI, high contrast, keyboard focus order (including focus moving to the slider after its reset hides), dropdowns, color picker and live animation previews.

## General, Shelf options and Appearance card layout (2026-12-22)

All Settings pages now share the card layout. Updates shows one next step (check, download or install) plus Cancel while busy; Shelf sliders show a reset only when changed; Appearance offers Shelf and Dock as picture tiles. Accessible control names and stored settings are unchanged.

- Windows-local copy, SDK `10.0.401`: Release solution build passed with 0 warnings/errors; `GameShelf.Settings.SmokeTests --background` passed, including new update-action and Shelf slider-reset checks. Its settings and metadata dialog checks were skipped because they open windows.
- Offscreen WPF renders at the default and minimum widths were reviewed, including simulated update states. They are not desktop acceptance.
- [ ] Pending authorized Windows check: before/after desktop screenshots, 100/150% DPI, high contrast, keyboard selection and focus on the layout tiles, a real update check/download/install, and `Capture-Settings.ps1`.

The Settings sidebar now has page icons, compact rows, the page accent color and a focus outline for keyboard navigation only. The same build and Settings background checks passed after this change.

- [ ] Pending Windows check: arrow-key and Tab navigation in the sidebar, and no outline after a mouse click.

## Performance pass (2026-12-22)

Launch, startup, hosting, Dock idle, running-game check, settings I/O and artwork decode changes. Nothing is committed.

Measured with a console harness on the real loading code, not the full app, with no GPU or presented frames: Ryzen 7 5800X, Windows 11 build 26200, .NET 10.0.12; 200 synthetic 600 × 900 JPEGs, a fresh process per case, median of 3, private-memory increase in MiB. Before: 443.2.

| After | 100% | 150% | 200% |
| --- | --- | --- | --- |
| Shelf | 129.7 | 250.8 | 422.0 |
| Dock | 108.2 | 202.1 | 262.7 |

Load time is unchanged at 100% and about 0.1 s longer in total at 150–200%.

Startup timing (library loading only, not window or rendering; five fresh processes per build, warm caches, 13 Steam games): first displayable snapshot 704 ms before, 226 ms after; complete library 704 ms before, 689 ms after. With one added simulated 3 s source (one run per build), first snapshot 3026 ms before, 227 ms after

- Background suites pass on the combined tree (Hosting with `--background --monitor 1`). Two independent source reviews were done.
- One accidental interactive App-suite run (4 times, inert temporary data) occurred during development and is not acceptance evidence. The interactive App path also fails on the baseline, because its test calls a removed `MoveMenuTo` method.
- [ ] Before/after Shelf and Dock screenshots at 100/150/200% and mixed DPI, comparing cover sharpness.
- [ ] Idle animation smoothness.
- [ ] Real lock, display-off and maximized-window pause and resume.
- [ ] Aurora completion fade with a real game.
- [ ] Wallpaper, scale and taskbar changes, and Explorer restart.
- [ ] Cold-boot startup.
- [ ] Full-app CPU, GPU and memory.
- [ ] Popup closing with a deferred update.

## Dock vanishing after an animation preview (2026-12-22)

A Settings animation preview passes through a fully hidden frame. The desktop host treated that as a real hide and hid the Dock window, which stayed hidden until the 75-second recovery watchdog fell back to the preview window. The Dock now keeps its window shown while a preview plays. Real hides, such as fullscreen, are unchanged.

Release build and `GameShelf.App.SmokeTests --background` passed. The new preview check fails without the fix. Hosting checks were not run because a secondary display was not confirmed.

- [ ] On the Explorer desktop, change the Appearance and Disappearance animations several times, including during playback. The Dock returns each time and accepts clicks.

## Hidden games on the Artwork page (2026-12-24)

Settings → Artwork leaves out games hidden in the current draft, from rows, filter counts, the summary and progress. Automatic fetching still covers hidden games. Release builds plus `GameShelf.Artwork.SmokeTests --background` and `GameShelf.Settings.SmokeTests --background` passed, including saved and unsaved visibility changes.

- [ ] In Settings, hide and show a game under Library & sources and confirm Artwork follows before and after Save.

## Uninstalled games in Library & sources (2026-12-24)

Settings → Library & sources lists and counts only games in the current library. Before, an uninstalled game with a saved place stayed as "Steam game <id> · Not found". Its saved place, visibility and details are kept and return on reinstall. This replaces the not-found rows and **Remove from list**. Release builds plus `GameShelf.Settings.SmokeTests --background` and `GameShelf.App.SmokeTests --background --shelf-refresh-only` passed, covering uninstall, reinstall and moving past an unlisted game.

- [ ] Uninstall a real game, refresh, and confirm it leaves the list; reinstall it and confirm it returns to its place.

## Game title font, Dock title outline and cursor (2026-12-24)

**Settings → Appearance → Game titles** picks the title font and size (75–200%) for Shelf and Dock. The Dock no longer draws a red outline around a focused title, including after a click; High Contrast keeps its outline. The hand cursor now covers the whole clickable Dock cover instead of only its center.

- [ ] Pending an authorized Windows desktop session: choose fonts and sizes, including 200%, in both layouts through Preview, Save and Cancel, launch a Dock game and return to the desktop, and confirm the hand cursor across Edge-Connected and Floating covers. Capture before/after.

## Dock logo artwork (2026-12-24)

The artwork editor has a **Logo** tab. A saved logo replaces the title text in the Dock only; High Contrast keeps the text. SteamGridDB logos were checked against its published API description and fixtures, not the live service.

- [ ] Pending an authorized Windows desktop session and a SteamGridDB key: list logos for a real match, save light, dark, wide and tall ones, and capture the Dock before/after with covers and heroes at 100% and 200% title size, at rest, hovered, at both ends and during a launch animation. Confirm **Reset this face** returns the title text and the Shelf is unchanged.

## Smart Auto-Hide pending acceptance (2026-12-24)

**Settings → Dock options → Visibility animation → Smart Auto-Hide** (off by default) lets the desktop-hosted Dock play Disappearance while another window overlaps its resting area, and Appearance after the space clears. Behaviour, ignored windows and limitations are in [Dock details](../layout-modes/dock.md#smart-auto-hide-opt-in-2026-12-24).

Worker-run checks on copies of the working tree (2026-12-24; not run on the interactive desktop):

- PASSED: `GameShelf.Core.SmokeTests`.
- PASSED: `GameShelf.Settings.SmokeTests -- --background`.
- PASSED: `GameShelf.App.SmokeTests -- --background --dock-only`, resting bounds only. This run came before the hide/show logic was added, so it does not cover auto-hide.
- PASSED: `GameShelf.Hosting.SmokeTests -- --background --monitor 1 --overlap-only`.
- PASSED: `GameShelf.Hosting.SmokeTests -- --check-resident-resources`, one run of 18 cycles: handles 1965 → 1970, GDI steady at 22.
- Earlier, a full Hosting background run before the hide/show logic existed failed resident-resource growth (handles 1984 → 2021, GDI 22 → 32). It did not reproduce in the single run above. Its cause is not established.
- NOT RUN: remaining suites, by user instruction. The `MainWindow` wiring is compiled only.

Pending an authorized Windows desktop session:

- [ ] Drag, snap and maximize windows over the Dock: the Dock hides after the delay and returns when the space clears.
- [ ] Win+D and restore: the Dock hides and returns as expected.
- [ ] Virtual desktops: the Dock follows the windows on the current desktop, hiding if one overlaps it there and showing if none does.
- [ ] Start, Search and taskbar previews: confirm they do not hide the Dock.
- [ ] Hold an open game menu, then launch a real game: confirm the hide is deferred until the menu closes and the launch animation ends.
- [ ] Fullscreen exit: the Dock returns after the ~400 ms delay.
- [ ] Explorer restart while the Dock is overlapped: confirm it re-attaches in the correct state.
- [ ] Live Settings Preview, Save and Cancel: confirm the toggle takes effect and rolls back.
- [ ] Multi-monitor and mixed DPI, reduced motion and High Contrast, and real third-party overlays.
- [ ] Before/after desktop screenshots, compared with the expected behaviour and differences recorded.

## Playtime tracking and session history (2026-12-24)

Game menus have **Play history…**; **Settings → Library & sources → Playtime** has the switch and **Clear all history…**. Playtime uses its own monitor, so Dock running indicators and Shelf clicks are unchanged. Behaviour and limits are in the [README](../../README.md#playtime).

A Release build plus `GameShelf.Core.SmokeTests`, `GameShelf.Launching.SmokeTests`, `GameShelf.Settings.SmokeTests --background` and `GameShelf.App.SmokeTests --background` passed. They use a fake clock and probe, except for one read-only native look-up of the test process. The `MainWindow` wiring and the Shelf/Dock menu entries are compiled only.

Pending an authorized Windows desktop session:

- [ ] Play a real Steam, Xbox/Store and manual game in fullscreen from both layouts; confirm time, start and end. Confirm Steam's running mark clears on exit, and that an Epic game records only with a launch executable.
- [ ] Sleep and resume during a session; quit and reopen Game Shelf during one; end the process of Game Shelf during one.
- [ ] Turn tracking off and on during a game, and clear history during a game.
- [ ] Open the history window from Shelf and Dock in desktop and preview mode, and from Settings; check keyboard use and capture it and the settings group.

## Dock hover animations (2026-12-25)

**Settings → Dock options → Hover animation** offers Liquid Swell (default), Tidal, Ripple, Accordion, Jelly, Spotlight Sweep and None, with Speed and Intensity. Behaviour is in [Dock details](../layout-modes/dock.md#preferences-and-settings). The Shelf is unchanged.

A Release build (0 warnings) plus `GameShelf.Core.SmokeTests`, `GameShelf.LiquidDock.SmokeTests`, `GameShelf.Settings.SmokeTests --background`, `GameShelf.App.SmokeTests --background` and `GameShelf.App.SmokeTests --background --dock-only` passed. A one-off numeric comparison against the previous commit gave bit-identical default motion in both anchors. Offscreen frames of every style with placeholder covers were inspected; they are not desktop acceptance. Hosting was not run: no hosting code changed.

Pending an authorized Windows desktop session:

- [ ] Before/after desktop captures of each style with real covers and heroes, in Edge-Connected and Floating, at rest, hovered and at both end covers; record differences.
- [ ] Sweep the pointer quickly and slowly, reverse, leave, and use the keyboard: no jumps, flicker or clipped crests, including at 150% intensity and 50%/200% speed.
- [ ] Choose options, move sliders, Preview, Save and Cancel with the desktop-hosted Dock; use the pointer during a preview and confirm it takes over.
- [ ] Hover while a game launches, with a scrolling library, idle animations and ambient lighting on, and in High Contrast and with Windows animations off.
