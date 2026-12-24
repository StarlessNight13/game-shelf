# Game Shelf

Game Shelf is a Windows desktop library for installed and manually added games. Its default **Shelf** layout recreates the physical DVD-case display from the [original Reddit post](https://www.reddit.com/r/desktops/s/z3bRaxvbXV): narrow spines at rest expand to front covers on hover. It sits behind ordinary windows on the Explorer desktop, or runs in a normal preview window when requested or when desktop hosting is unavailable.

The same library, artwork cache, settings and validated launch service also power the opt-in **Dock** layout.

- [Shelf visual reference and measurements](docs/REFERENCE.md)
- [Layout modes overview](docs/layout-modes/README.md)
- [Release checklist and recorded evidence](docs/releases/MANUAL_REGRESSION.md)

## Layout modes

### Shelf (default)

- Flat-faced cases sit bottom-centered in the monitor work area with packed spines, 2-unit gaps and horizontal-only expansion. At 100% item size, idle spines and expanded covers are both 430 units tall.
- The shelf widens to fit all spines plus one expanded cover, up to the work-area width; larger libraries scroll horizontally.
- Left-click or **Enter/Space** requests a validated launch. **Ctrl or Shift + left-click** opens [Game details](#game-details). Right-click, the context-menu key or **Shift+F10** opens the game menu without launching.
- **Settings → Shelf options** controls the display, item size (50–150%, default 100%) and placement. There is no board beneath the cases, and board widgets/dragging are unavailable.
- A failed Explorer attachment falls back to the preview window and reports the reason in its menu.

### Dock (opt-in)

Select **Settings → Appearance → Dock**. The current Dock surface is the **Surface-Tension Liquid Dock**: a shaped horizontal **Liquid Bleed** dock with **Anchor** — **Edge-Connected** (default, flush to the selected work-area bottom) or **Floating** (scaled clearance above the bottom edge). It includes hover/accordion morphing and wave motion, keyboard navigation, horizontal scrolling, the shared game menus and launch validation, and running/focus indicators where supported. **Shelf** remains the default and unchanged.

The running indicator is checked every 2 seconds while a tracked game is running and for 60 seconds after a launch, otherwise every 6 seconds, so a game started outside Game Shelf can take about 6 seconds to show.

**Settings → Dock options** appears only in Dock mode and provides:

- Display, **Anchor** (Floating/Edge-Connected), Dock width (25–100% of the screen work area, default 100%), height, floating corner radius (shown only for **Floating**), horizontal position (shown only when Dock width is below 100%) and reset. Height scales icons and proportions together and includes the hover/animation envelope. Liquid Bleed covers fill the width, with larger hovered covers and smaller distant covers; in **Floating** anchor mode, the wave bulges symmetrically both upward and downward (with 42-DIP scaled clearance in responsive mode) while keeping **Edge-Connected** flush and upward-only. Very large libraries scroll at a minimum cover width. Edge-connected covers retain height at the ends for clicking. The separate icon-size control is removed; legacy absolute width is retained in storage but superseded by screen percentage.
- **Launch Animation**: 8 curated Liquid Bleed–native choices — **Liquid Surge** (default, damped spring crest surge and surface wave), **Liquid Ripple** (splash-rebound wave and silhouette-clipped shockwaves), **Energy Charge** (dual-layer glowing trace orbiting the cover silhouette while loading), **Spotlight** (neighbor dimming, lifted crest and silhouette highlight), **Shimmer** (glossy diagonal light sweep across the live cover silhouette), **None**, **Aurora — Liquid Morph** and **Aurora — Dissolve** — with conditional speed, intensity, effect color or Aurora controls. Retired circle-icon options (**Pulse**, **Lift & Glow**, **Ignition**, **Ghost Trail**, **Elastic Pop**, **Progress Orbit**) are removed and migrate cleanly to **Liquid Surge** on load. Overlays and crest impulses live-track the Liquid Bleed silhouette (including outer flanks) across **Edge-Connected** and **Floating** modes without shrinking cover artwork below `1.0`. Aurora — Liquid Morph deforms the Dock with one shared Aurora glow above the taskbar; it adds no separate decorative blob overlay.
- **Visibility animation**: 8 Appearance choices (**Unfold** default unfolding outward from the Dock's actual content center, **Glide**, **Spring Rise**, **Cascade**, redesigned surface-tension **Liquid Formation** without blur or Aurora blobs, **Aurora Formation**, **Curtain Reveal**, and **None**), an independent Disappearance choice (**Match Appearance** default with intentional hide choreography, or any of the same 8 choices including None), speed 50–200%, intensity 50–150%, reduced-motion preference. Retired options (**Magnetic Assembly**, **Bloom**, **Glass Formation**, **Materialize**, **Wave**) are removed from selectors and safely migrated on load (**Unfold** for Appearance, **Match Appearance** for Disappearance).
- **Smart Auto-Hide** (in the Visibility animation group, off by default): the desktop-hosted Dock plays Disappearance while another window overlaps its resting area and Appearance after the space clears. See [Dock details](docs/layout-modes/dock.md#smart-auto-hide-opt-in-2026-12-24).
- **Idle animation**: **None** (default), **Liquid** (continuous surface waves), **Surface Sheen** (a soft highlight that sweeps across the Dock), **Ripples** (short pulses along the top edge with still intervals), and **Breathing Tide** (a slow, symmetric swell along the top edge). The effects keep covers, titles and hit targets in place. Idle animation pauses during launch and visibility transitions, while [Game details](#game-details) are open, while the Dock is hidden or suspended, and under Windows reduced motion or High Contrast. The animation runs on a timer of about 30 fps instead of at display rate (Surface Sheen and the Aurora ambient loops are capped at 30 fps), and also pauses while one solid window of another program fully covers the Dock, the session is locked or the display is off. A translucent DWM/acrylic window covering the Dock also pauses it, and Aero Peek may too.

Legacy **Dock Style** (Separate/Connected), **Dock Background**, **Tray shadow** and **Bottom offset** values are preserved in storage, but their controls are hidden/disabled and they no longer drive the Liquid Dock surface or placement. No live wallpaper blur or Windows App SDK dependency was added for those preserved legacy fields. Narrow viewports clip/scroll at the selected height rather than shrinking icons; title/pill sizing scales with icon size and DPI, and large libraries simulate/render only a bounded visible window plus six overscan items each side.

Settings has no embedded Shelf/Dock illustrations. Animation selectors ignore mouse-wheel selection changes (scrolling the popup list when open or forwarding scroll to the page when closed), keep the active option highlighted, commit clicks reliably, and apply/preview the selected option immediately alongside explicit **Preview animation** (play) buttons beside Launch, Appearance and Disappearance. Launch previews animate a visible game icon without launching it; visibility previews restore the Dock after playback (Disappearance holds briefly hidden before reappearing). The Dock must be visible, unpaused and idle. No preferences are saved; Windows reduced motion is respected. Dock options uses the same grouped cards as Library and Artwork: Position and size, Launch animation, Visibility animation, Idle animation and, for Aurora styles, Aurora lighting. Each section has one Reset; a slider shows its own reset only while it differs from the default. **Preview** shows unsaved changes on the live Dock without restart; **Save** persists, and **Cancel/close** rolls back. Visibility-animation sheen is positioned over and clipped to the rendered Dock silhouette, including Aurora Formation and Liquid Formation. High contrast and reduced motion are respected. **Running/focus limitation:** indicators detect validated manual/user-selected executables and owned processes with matching start time; Steam/Epic protocol launches, already-running Store games without an owned identity, and protected/unreadable processes are not detected. Disjoint-window rebase reconstructs the simulation and loses the wave. See [Dock details](docs/layout-modes/dock.md) and the [recorded Dock evidence](docs/releases/MANUAL_REGRESSION.md#surface-tension-liquid-dock-2026-12-21).

## Current capabilities and status

Implemented on Windows 10/11 with C#/.NET 10/WPF:

- Shelf desktop hosting with preview fallback, ordinary-window coverage, fullscreen pause/resume, tray controls and optional logon startup.
- Opt-in **Liquid Dock** (Liquid Bleed) with Edge-Connected/Floating anchors, hover/accordion morph and wave motion, bounded large-library windowing, running/focus indicators with documented identity limits, Launch Animation and Visibility animation options; Shelf remains the default.
- Local Steam, Epic and limited Store/GDK discovery, plus validated manual `.exe` entries and per-game launch executable overrides.
- Fresh launch-identity validation for Steam, Epic, Store/GDK and manual targets; direct play, game actions, per-game launch feedback and a 15-second attempt watchdog.
- One shared SteamGridDB connection, automatic artwork fetching, derived spines, manual cover/spine overrides, optional per-game Dock heroes and logos, and offline-cached artwork.
- Central Settings with General, mode-specific Shelf/Dock options, Library & sources, Artwork and Appearance pages; transactional Preview/Save/Cancel plus explicit reset.
- Self-contained Windows x64 installer and portable packages, automatic patch releases from `main`, and an optional user-initiated stable-release update check/download for standard per-user installs.

Demo cases are inert placeholders in both preview and desktop modes. Synthetic/offline checks, background suites, offscreen QA and placeholder captures do not establish final visual, real-game or clean-machine acceptance. Final background/offscreen checks passed for the current Dock source, while actual Windows desktop acceptance remains pending. Remaining gates are tracked in [MANUAL_REGRESSION.md](docs/releases/MANUAL_REGRESSION.md) and summarized under [Validation and limitations](#validation-and-limitations).

## Feature TODO

- [x] Dynamic Ambient Lighting — opt-in **Settings → Appearance** section (off by default) with intensity 25–150%, radius 40–240 px and transition speed 50–200%. The glow samples the active game's locally displayed cover. Demo, missing and placeholder artwork stay unlit. Explorer-hosted desktop glow is clipped to the layout's existing native window region. Preview/save/rollback and layout/mode switches apply current settings to preview and desktop Shelf/Dock views without rebuilding them. The Windows Release build and focused smoke checks passed. Desktop visual acceptance remains pending.
- [x] Game Details — **Ctrl or Shift + left-click** a game in Shelf or Dock. See [Game details](#game-details). Focused noninteractive checks passed; desktop acceptance remains pending.
- [x] Smart Auto-Hide — opt-in **Settings → Dock options → Visibility animation** toggle (off by default) for the desktop-hosted Dock. Focused noninteractive checks passed; desktop acceptance remains pending.
- [x] Sound Effects — opt-in **Settings → General → Sound** (off by default) for Shelf and Dock: short sounds when you move to another game, launch one, or a launch fails, with a volume, a **Test** button and a separate hover switch. Sounds pause with the desktop layout during fullscreen apps. Focused noninteractive checks passed; listening acceptance remains pending.
- [x] Playtime Tracking — play sessions and totals per game, on by default under **Settings → Library & sources**. See [Playtime](#playtime). Real-game and visual acceptance remain pending.

## Requirements

- Windows 10 or 11 (x64 for packaged downloads)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) to build or run from source
- Optional: Visual Studio with .NET desktop development support
- Optional: [Inno Setup 6](https://jrsoftware.org/isdl.php) to build the installer locally

## Download and update

Successful pushes to `main` publish stable [GitHub Releases](https://github.com/StarlessNight13/game-shelf/releases), starting at **v1.0.0** and incrementing the patch version. Each release provides two downloads plus SHA-256 sidecars:

- **Installer:** `GameShelf-<version>-win-x64-Setup.exe` installs per-user under `%LOCALAPPDATA%\Programs\GameShelf` with Start menu and uninstall entries; a desktop shortcut is optional.
- **Portable:** `GameShelf-<version>-win-x64.zip` contains the complete application folder; extract it and run `GameShelf.App.exe`.

Both bundle the .NET runtime, so no SDK or Desktop Runtime is required to run them. Startup is opt-in and no service is installed. Packages are unsigned; checksums detect corruption but do not authenticate the publisher.

**Settings → General** can explicitly check for a newer stable release. For the standard per-user install using the normal data folder, it can download the update, verify its SHA-256 sidecar and offer **Update and restart** to install silently and reopen Game Shelf. If a release package does not declare silent-update support, the app opens its verified installer normally instead. Unsaved settings edits/previews are discarded after confirmation. The updater does not request a PC reboot; portable and nonstandard installs are upgraded manually. Unsaved Settings previews are discarded before installer handoff.

Installer removal preserves settings, artwork and credentials by default. For installation, upgrades, rollback, complete removal and credential cleanup, see [PORTABLE.md](docs/releases/PORTABLE.md).

## Quick start

On Windows, double-click `Start-App.cmd` or run it from a PowerShell terminal:

```powershell
.\Start-App.cmd
```

The script builds the current source in Debug using temporary build output and starts a development instance with its own saved settings/library in `%LOCALAPPDATA%\GameShelf-Development`. It pauses a compatible running desktop instance using the normal data folder, then resumes it when you quit the script. An already manually paused instance stays paused. Use `-NoPause` to leave the desktop instance alone, or `-DataDirectory` to choose another isolated development profile. Development runs show invented play sessions (`--sample-playtime`) so that Game details and **Play history…** have something to review; they are marked **Sample data**, include demo games and are never saved. Use `-RealPlaytime` for the profile's real history. Keep the console open: in an interactive console, the script polls `src/GameShelf.App`, `src/GameShelf.Core`, and root build files (including edits made from WSL/Linux as well as Windows), debounces changes (`-WatchDebounceMs`, default 600 ms), cleanly stops the owned development copy (closing open dialogs and the hidden desktop window before the 5-second kill fallback), rebuilds incrementally, and restarts it automatically. XAML/project edits, retries after failed builds, and manual **R** automatically clear WPF's temporary markup cache so `.g.cs` files regenerate cleanly (including across WSL/Windows clock skew). Pass `-NoWatch` to disable auto-reload and use manual reloads only. Focus the console and press **R** to rebuild and restart immediately, **W** to pause or resume auto-reload, or **Q** to quit and resume the normal desktop shelf. Unsaved Settings previews are discarded on reload; saved preferences are reused. Build/start failures and app exits leave the interactive console ready for the next save or **R**. With redirected input, the script runs once and exits when the app exits. Closing the console forcibly can bypass resume; use the desktop tray switch to recover. Older running versions need one restart into this version before they support pause control. With `-NoWatch` (or watch paused), running `scripts\Request-Rebuild.ps1` once edits are finished requests a rebuild without console focus: Start-App polls `artifacts\rebuild.request`, consumes it and rebuilds like `R`; `-RebuildSignalPath` on both scripts overrides that file. The `manual-dev-rebuild` skill (`.opencode/skills/manual-dev-rebuild/SKILL.md`) and `/rebuild` command (`.opencode/command/rebuild.md`) tell agents to signal only once at the end of a task, never per save, so unfinished edits do not trigger failing builds.

Common options (also available through `scripts/Start-App.ps1`):

```powershell
# Start with discovered installed games instead of demos.
.\Start-App.cmd -Installed

# Force the diagnostic preview window.
.\Start-App.cmd -Preview

# Use the recorded play history instead of sample sessions.
.\Start-App.cmd -RealPlaytime

# Disable automatic reload on save (manual R reload only).
.\Start-App.cmd -NoWatch

# Keep testing separate from normal settings, manual entries and artwork.
.\Start-App.cmd -Demo -DataDirectory "$env:LOCALAPPDATA\GameShelf-Testing"

# Use Release or a specific SDK.
.\Start-App.cmd -Configuration Release -DotnetPath "C:\Tools\dotnet\dotnet.exe"
```

`scripts/Start-App.ps1` works with Windows PowerShell 5.1 and PowerShell 7. It requires the .NET 10 SDK and reuses `%LOCALAPPDATA%\GameShelf\dotnet-sdk` when present. Relative data/artwork paths resolve from the terminal's current directory.

Equivalent manual commands:

```powershell
dotnet restore GameShelf.slnx
dotnet build GameShelf.slnx -c Debug
dotnet run --project src/GameShelf.App
```

## Using Game Shelf

### Library and discovery

Enable **Show installed games** under **Settings → Library & sources → Sources** and Save, or start with `--installed`. The Sources tab shows detected Steam, Epic, Xbox and manual entries, with counts and expandable details where available. **Refresh** rescans the current library and **Cancel** keeps the previous results. Installed libraries can be empty. On the first load only, sources that have finished after about 200 ms are shown and the rest are merged in one later update; shown games can be launched, but editing stays disabled until loading completes.

- **Steam:** current-user/machine roots plus `libraryfolders.vdf`.
- **Epic:** common-application-data manifests; requires game-category metadata and excludes identifiable DLC/engine entries.
- **Xbox/Store:** current-user registered packages with readable `MicrosoftGame.config` and matching application IDs. Legacy, protected or unregistered Game Pass titles may be missing.
- **Manual games:** **Add game (.exe)…** validates the selected executable header and stores it in `%LOCALAPPDATA%\GameShelf\manual-games.json` via atomic replacement. In Library & sources, **Add game…** saves the entry immediately, and **Remove from library…** on its Games row removes it immediately without deleting its files. When adding from demo mode in Settings, Preview or Save **Show installed games** to see it. Shortcuts, scripts, DLLs, network paths, alternate data streams and paths through links/junctions are rejected.

Override discovery roots for a session (repeat options for multiple roots):

```powershell
dotnet run --project src/GameShelf.App -- --installed --steam-root "D:\Steam" --epic-manifests "D:\EpicData\Manifests"
```

Discovery records remain neutral metadata; the app revalidates launch identities separately.

### Launching and game actions

Left-click an installed case, or focus it and press **Enter/Space**, to launch directly in preview or desktop mode. Right-click, the context-menu key or **Shift+F10** opens actions: **Play**, **Details**, **Edit metadata…**, **Artwork…**, **Play history…**, **Open folder**, **Move left/right** and **Remove from shelf**, followed by application commands (**Refresh library/Cancel refresh**, **Add game (.exe)…**, **Settings**, **Preview mode** and **Exit Game Shelf**). Demo cases never launch. Clicking outside an open game menu dismisses it and passes the click through.

- **Launch validation:** the selected source is read again locally. Steam requires a positive numeric app ID; Epic requires namespace, catalog item and artifact IDs; supported Store/GDK games require a registered AUMID. Manifest launch commands, artwork URLs and generic launch targets are never executed.
- **Open folder:** shows the installation folder in Explorer after checking that it is an existing local folder. It never runs a file and is unavailable for demo cases and missing installations. Windows may restrict the folders of Store games.
- **Feedback:** the selected cover stays expanded with a cyan outline, spinner, progress line and **Launching…**, then shows green **Launch requested** or red **Launch failed**. Demos show **Demo only**. Terminal feedback clears after 2.4 seconds. Windows motion preferences and accessibility status are respected.
- **Repeat protection:** the same game cannot dispatch while a launch is in flight or within two seconds after completion; different games can launch simultaneously with independent feedback. Each attempt has a 15-second watchdog; late completions from a timed-out attempt are reported as timed out.
- **Executable override:** **Edit metadata… → Launch executable → Browse…** saves a trusted local `.exe` for a game; **Use default** restores the original method. The original installation must still pass discovery/validation. Overrides run directly with no arguments and with their containing folder as the working directory.
- **Usage sorting:** **Library & sources → Games → Sort by** defaults to **Most used, center out**. Successful launch requests through Game Shelf increment saved counts, including while sorting is off. RTL places most-used games at the right, LTR at the left; Center out alternates from the middle (left middle first for even counts). Ties retain saved manual/catalog ranking. Hidden games do not occupy slots. Manual movement is disabled while enabled; choosing **Manual order** restores the saved order. External launches and play duration are not tracked; demo cases do not accrue usage. The re-sort after a launch waits until launch feedback/animation and open action menus end, and nothing is rebuilt if the order is unchanged.
- **Metadata/order:** local title/notes survive refresh and restart; **Use original metadata** restores the discovered title and clears notes. Right-click a game in Shelf or Dock and choose **Remove from shelf** to hide it. To restore it, open **Settings → Library & sources → Games**, click the game's visibility icon and save. Hidden games retain their artwork and manual library entries.
- **Safety limits:** executable-header checks are not signature verification; Game Shelf does not request elevation or bypass launcher updates, login or ownership checks. A successful status means Windows accepted the dispatch, not that the game loaded.

Closing Game Shelf cancels pending validation but leaves already launched programs running.

### Desktop hosting, tray and tray menu

Fresh preferences open on the Explorer desktop. From preview, enable **Settings → General → Open on the desktop** and Save, or start with `--desktop --monitor 0`. Monitor indices start at zero (primary first).

- The shelf moves with its menu, stays behind ordinary windows, and allows desktop icons to take priority where they overlap.
- A visible fullscreen application on the selected monitor pauses/hides the shelf and stops its animation/launch-feedback work; minimizing, closing or leaving fullscreen resumes it without activation.
- **Follow primary display** is the default monitor setting for Shelf and Dock. An unavailable pinned monitor is retained and labeled unavailable, using the primary display meanwhile.
- If Explorer attachment or bounded recovery fails, the preview window returns with the reason shown in its menu.

The tray menu includes a checked **Pause Game Shelf** switch for manually suspending the desktop shelf without exiting. Clear it to resume; fullscreen suppression still takes priority. Pause is session-only and uses the existing desktop suspension path, including animation and artwork suspension; it does not stop launched games or unload the process. Preview windows are not hidden by this desktop pause.

The tray menu provides **Show controls**, **Settings**, **Refresh library**, **Preview mode**, **Hide desktop controls** and **Exit**. Show controls opens Settings for an empty shelf. A second launch with the same data directory opens Settings in desktop Shelf mode (or restores preview) and exits; command-line options are not forwarded. The instance guard is per user and interactive Windows session.

**Launch at Windows logon** defaults off. Enabling it writes only Game Shelf's `GameShelf` value under the current user's Windows Run key, pointing to the local `GameShelf.App.exe` with `--logon`. UNC paths and `dotnet`-hosted launches cannot register startup. Place the app in a stable folder, disable startup before moving/removing it, then re-enable from the new location. Isolated `--data-directory` sessions cannot enable startup.

### Settings

**Settings** edits a draft: **Preview** previews in memory while the dialog remains open, **Save** persists while keeping Settings open and becomes disabled until another edit, and **Cancel** (including Escape/window close) restores the most recent saved state. Sliders have individual **Reset** buttons. General, Shelf, source, artwork-fetching, layout and Dock appearance/placement/animation/lighting groups have draft reset actions. These use default values and require Preview or Save; Cancel restores the latest save. **Reset settings…** remains the separate broader reset. Credential actions apply immediately. Preview does not enable startup or start automatic artwork fetching.

Pages:

- **General:** desktop/preview hosting, logon startup, Update check/download controls.
- **Shelf options** (Shelf mode only): display, item size 50–150% with reset, horizontal position and bottom offset.
- **Dock options** (Dock mode only): Dock style, background, shadow, placement, launch animation and visibility animation controls in collapsible animation sections.
- **Library & sources:** Sources shows discovery status and offers refresh and add-game actions. Games has search, a hidden-only filter, visibility and ordering controls, and a per-game menu for details, artwork and manual-game removal. Games that are no longer installed or whose source could not be read are not listed; their saved place, visibility and details return with them. Visibility, order and detail edits stay in the draft until Save.
- **Artwork:** shared SteamGridDB connection, automatic fetching, and a searchable list with cached cover thumbnails, status filters and per-game editor access. Hidden games are left out of the list and its counts, following unsaved visibility changes. The default **Attention first** sort puts games needing review and failed jobs near the top.
- **Appearance:** layout choice (Shelf or Dock), shown as two picture tiles, the game title **Font** (any installed font; **Default** keeps each layout's own) and **Size** (75–200%), and the opt-in **Dynamic Ambient Lighting** section. Title and lighting settings apply to both layouts.

Appearance-only edits update existing views and keep a desktop attachment in place; same-display placement edits reposition in place. Layout, hosting or monitor changes rebuild/switch as needed. **Reset settings** archives existing files with `.preserved-<id>` suffixes before writing defaults; it keeps artwork, manual executables and the actual Windows startup registration. If reset succeeds on disk but live refresh fails, the dialog closes committed and tells you to restart Game Shelf. Windows setting-change notifications re-attach the desktop view only when a monitor, its bounds, work area or DPI changed (or the desktop surface was lost). Settings file reads and writes run off the UI thread, and scrolling the dialog does not recompute the draft.

### Game details

**Ctrl or Shift + left-click** a game in Shelf or Dock (or press **Ctrl/Shift+Enter**, or choose **Details** in its menu). The whole cover lights up in a color from its artwork (preferably a cool one), with a thin bright line along its top edge, and a faint beam in a muted tone of that color rises from its top edge to reveal the details above it. They float in the light without a card, next to a see-through picture of the game with faded edges. A plain click still launches.

- **Contents:** title or saved logo, source, status and notes; total time, last played, sessions, average and longest session, last 7 days, and a chart of the last 14 days. Playing and **Play history…** stay in the game's menu. Demo games show no figures, except with development sample data.
- **Figures** come from [Playtime](#playtime), including Steam's own total for its games. A Steam game without recorded sessions shows its total, last played and last two weeks only. Average uses all recorded play; longest session and the chart use the sessions still kept.
- **Long notes** start at about three lines; **Show more** opens them fully. When the details are taller than the screen, scroll with the wheel, arrow keys, **Page Up/Down**, **Home** or **End**.
- **Closing:** **Esc**, **✕**, a click elsewhere, the same gesture again, or launching the game.
- **Light:** games without usable artwork glow warm gold, and gray covers give slate. Only the area around the beam is darkened. With Windows animations off the light is still; in High Contrast there is no light or picture, and the details stand on a solid panel.
- On a short screen the details overlap the top of the cover instead of leaving the screen.

### Playtime

While Game Shelf runs, it checks every 10 seconds which library games are running, in both layouts, behind fullscreen games and while the desktop view is paused. **Play history…** in a game's menu shows its total time, last played date and sessions, and can delete one session or all of them. **Settings → Library & sources → Playtime** has the **Track playtime** switch (on by default; takes effect on Save) and **Clear all history…**, which acts immediately. Turning tracking off keeps the history.

For Steam games, **Use Steam playtime** (same place, on by default) also reads the total and last played date that the Steam client keeps on this PC, so they do not start from zero. The higher total and the later date are shown; the two are never added together.

| Source | How a running game is recognized |
| --- | --- |
| Manual games, and any game with a launch executable | The exact executable path |
| Steam | Steam's own running mark for the app, while the Steam client is alive |
| Xbox/Store | The process's registered application ID |
| Epic | Not recognized unless a launch executable is set under **Edit metadata…** |

- Sleep is not counted; idling or pausing inside a running game is. Sessions under a minute are not recorded.
- A game that disappears for less than a minute (a launcher handing over) keeps its session. Restarting Game Shelf continues the session of a process that is still running; for Steam only within 10 minutes.
- Open sessions are saved every minute. A session that ended while Game Shelf was closed ends at its last sighting and is marked in the list.
- Steam games started while Game Shelf was closed count from when it first sees them; the other sources use the process start.
- The newest 5,000 sessions are kept; totals still include older ones. A damaged file is kept and replaced by its backup. Without a usable backup, or with a file from a newer version, recording stops until **Clear all history…**, which keeps the unreadable file.
- Steam's figures come from `userdata/<account>/config/localconfig.vdf` of the signed-in account, or the one signed in last. The file is only read, checked about once a minute and never copied into `playtime.json`, so clearing the history does not remove them. Steam decides when it updates the file, and its format is not documented: if it cannot be read, only recorded figures are shown.
- Steam keeps no single sessions there. Sessions, average, longest and the daily chart always come from what Game Shelf recorded. Epic and Xbox/Store hours are not read.
- This does not add Dock running indicators.

### Data, preferences and command line

Default data lives under `%LOCALAPPDATA%\GameShelf`:

- `settings.json` (1 MiB limit), written atomically with a last-good `.bak`.
- `manual-games.json` for manually added executables.
- `playtime.json` for play sessions and totals (with a `.bak`): game identity, title, times and durations, no paths. It never leaves this PC.
- `artwork/` for cached images and selection metadata.
- SteamGridDB credentials in Windows Credential Manager under `GameShelf/SteamGridDB` (never in JSON).

Invalid, inaccessible or newer primary/backup settings are preserved read-only until an explicit reset. Isolated `--data-directory` sessions use a separate hashed credential target and cannot touch logon startup.

Session options override saved preferences for that run:

```text
--installed | --demo
--desktop | --preview
--monitor <index>
--steam-root <folder>          (repeatable)
--epic-manifests <folder>       (repeatable)
--sample-artwork <folder>
--sample-playtime
--artwork-cache <folder>
--data-directory <folder>
--logon                        (registered startup entry)
```

There is no periodic library polling or artwork scanning. Automatic artwork runs after key validation or library changes and pauses while Settings is open or the desktop widget is suspended. Cancelling a fetch keeps saved artwork. To retry, choose **Fetch missing** and close Settings so queued jobs can run.

## Artwork

Open **Settings → Artwork** to save, test or remove a shared SteamGridDB key from [account preferences](https://www.steamgriddb.com/profile/preferences). A saved key is shown as a fixed asterisk mask without revealing it; validation states are shown as Connected, Connection failed or neutral checking/unverified.

Without an artwork key, startup and refresh make no artwork network requests. With **Fetch missing artwork automatically** on (default) and a saved key, successful connection checks and startup/refresh fill missing artwork for real games, including hidden cases. Demo cases never trigger downloads.

Automatic matching prefers installed Steam app IDs, then unique normalized exact titles and conservative spelling matches. Ambiguous titles/editions and missing covers appear for review. Requests are limited to two in flight (shared with manual requests), rate limits are honored up to one hour, and complete caches need no downloads.

To override artwork, open **Artwork…** from a game menu. In **Settings → Artwork**, use the game’s edit button, double-click the row, or select it and press Enter. In the editor, search SteamGridDB and choose a cover from the thumbnail grid. The preview shows the selected cover or spine before you save. **Fill** crops to fill the case and **Fit** displays the entire image. On the **Spine** tab in **Fill** mode, drag the preview (or use arrow keys, with **Shift** for fine steps) and zoom with the mouse wheel, **Zoom** slider or **+**/**−** keys to pick which edge or region of the cover or custom spine appears; **Reset** (or **Home**/**0**) recenters it, and the crop persists offline. Covers supply a derived narrow spine with a vertical title, and **Choose image…** saves a local cover or custom spine immediately. The more-actions menu offers **Refresh saved cover** for remote covers and **Reset this face** for the selected face. Manual selections take precedence over background downloads.

The **Hero** tab picks a wide banner that the **Dock** shows instead of the portrait cover; it suits the Dock's height better than a tall cover. It lists SteamGridDB heroes for the matched game, or use **Choose image…** for a local one. Opening **Artwork…** from a game in the Dock starts on this tab. Each Dock slot shows the center of the hero, always filled, and reveals more as the slot widens; **Fit** and cropping are unavailable. The Shelf never uses heroes, and a game without one keeps its cover in the Dock. Heroes are chosen manually and are not fetched automatically. **Reset this face** on this tab returns the Dock to the cover.

The **Logo** tab picks a transparent logo that the **Dock** shows instead of the game's title text when you point at or focus its cover. It lists static PNG logos from SteamGridDB for the matched game, or use **Choose image…** for a local one. The logo keeps its own shape and follows **Game titles → Size**, but not the font. Windows High Contrast shows the title text instead. The Shelf never uses logos, and they are not fetched automatically. **Reset this face** on this tab brings the title text back.

Artwork storage and limits:

- Cache lives under `%LOCALAPPDATA%\GameShelf\artwork` (or `--artwork-cache`), separately from secrets; selected images load offline after restart.
- Maximum download size 8 MiB per image, 1 MiB metadata, 4096 pixels per side / 12 million pixels decoded, 20 seconds per request.
- Cases decode artwork at the size needed for the layout, item/Dock size and highest monitor DPI; the artwork editor decodes at full size.
- Redirects and unsupported image hosts/formats are rejected; rate limits stop requests until the indicated delay. There is no global disk quota or whole-library purge.
- Unreadable cache entries fall back with an error; corrupt selection JSON is preserved and blocks edits until repaired or moved aside. Artwork data never changes discovery identity or launch instructions.

**Service terms:** read the [SteamGridDB API documentation](https://www.steamgriddb.com/api/v2), [terms](https://www.steamgriddb.com/terms) and [privacy policy](https://www.steamgriddb.com/privacy) before using it. Terms restrict personal/non-commercial use, redistribution and automated access; use the API within your account permissions without scraping or bulk harvesting. Community uploads do not grant redistribution rights to underlying game artwork. This repository ships no third-party game covers. Automatic matching sends the discovered title or Steam app ID; manual search sends the entered title to SteamGridDB; refresh/preview contacts its image CDN.

For offline demo artwork, place `demo-01.cover.png` and `demo-01.spine.png` (or `.jpg`) for `demo-01` through `demo-08` in a folder you have permission to use, then pass `--sample-artwork "<folder>"`. Missing, corrupt, oversized or inaccessible files fall back to marked placeholders.

## Development and validation

### Tests

For documentation-only changes, verify changed links and `git diff --check`; no build or app launch is needed.

For code changes on Windows, restore/build the solution, then run only relevant suites using `--no-build --no-restore` for subsequent runs. The full shared runner restores/builds Release and runs the seven core smoke projects:

```powershell
./scripts/Test-Windows.ps1
```

Individual suites:

```powershell
dotnet run --project tests/GameShelf.Core.SmokeTests -c Release
dotnet run --project tests/GameShelf.Discovery.SmokeTests -c Release
dotnet run --project tests/GameShelf.Artwork.SmokeTests -c Release
dotnet run --project tests/GameShelf.Launching.SmokeTests -c Release
dotnet run --project tests/GameShelf.App.SmokeTests -c Release
dotnet run --project tests/GameShelf.Hosting.SmokeTests -c Release
dotnet run --project tests/GameShelf.Settings.SmokeTests -c Release
```

Additional focused suites in the solution include `GameShelf.Dock.SmokeTests` (pure Dock contract checks) and projects for filtering and update selection.

Safe noninteractive subsets:

```powershell
# No secondary display required:
dotnet run --project tests/GameShelf.Artwork.SmokeTests -c Release -- --background
dotnet run --project tests/GameShelf.App.SmokeTests -c Release -- --background
dotnet run --project tests/GameShelf.Settings.SmokeTests -c Release -- --background

# Requires a verified secondary display (monitor 1):
dotnet run --project tests/GameShelf.Hosting.SmokeTests -c Release -- --background --monitor 1
./scripts/Test-Windows.ps1 -MonitorIndex 1 -Background
```

Background suites skip dialogs, physical input, focus and some desktop checks; they are not full interactive acceptance. Do not run pointer/capture/interactive helpers unless an interactive Windows desktop session is explicitly authorized. Do not launch the user's games or alter their normal settings/startup for routine checks; use isolated data and inert/owned fixtures.

Hosting diagnostics for native-region issues:

```powershell
dotnet run --project tests/GameShelf.Hosting.SmokeTests -c Release -- --check-region-invalidation --repetitions 20
dotnet run --project tests/GameShelf.Hosting.SmokeTests -c Release -- --check-region-query --query-count 500000
dotnet run --project tests/GameShelf.Hosting.SmokeTests -c Release -- --background --monitor 1 --check-resident-resources --resource-cycles 90 --resource-diagnostics
```

The first two require an interactive desktop; passing retries do not close previously recorded intermittent failures.

### Desktop capture and performance helpers

These scripts are for authorized interactive Windows sessions and write to ignored folders under `artifacts/`:

- `scripts/Capture-Preview.ps1` — preview idle/hover/focus, keyboard, menu and optional game-action checks (`-CheckInteraction -CheckRapidHover -CheckMenu -CheckGameActions`).
- `scripts/Capture-Desktop.ps1` — Explorer-hosted screenshots, input and runtime mode switching.
- `scripts/Capture-Settings.ps1` — isolated Settings/restart captures and native tray menu actions.
- `scripts/Capture-Artwork.ps1` — owned synthetic artwork and picker checks (`-CheckUpdates` for fit/reset).
- `scripts/Capture-Discovery.ps1` — synthetic discovery fixture captures and refresh/source checks.
- `scripts/Capture-Launching.ps1` — missing-target launch input and error-dialog checks.
- `scripts/Capture-Widget.ps1` — desktop startup, window coverage, fullscreen pause/resume and short CPU samples.
- `scripts/Measure-Performance.ps1` — repeatable isolated idle/resource samples for `Preview`, `Desktop`, `Occluded`, `Fullscreen` and `Resumed`.

Most capture helpers temporarily minimize or activate windows and restore the pointer afterward; they use isolated data and inert fixtures. `Measure-Performance.ps1` starts fresh demo processes per scenario, warms for ten seconds and samples for sixty seconds; it does not measure presented frames, GPU time or network traffic. See the [recorded results and remaining acceptance](docs/releases/MANUAL_REGRESSION.md) before treating any sample as performance acceptance.

### Packaging and releases

After committing source, create and verify packages on Windows:

```powershell
./scripts/Publish-Portable.ps1
./scripts/Test-Portable.ps1 -ArchivePath artifacts/packages/GameShelf-1.0.0-win-x64.zip
./scripts/Publish-Installer.ps1 -ArchivePath artifacts/packages/GameShelf-1.0.0-win-x64.zip
./scripts/Test-Installer.ps1 -InstallerPath artifacts/packages/GameShelf-1.0.0-win-x64-Setup.exe -ArchivePath artifacts/packages/GameShelf-1.0.0-win-x64.zip
```

Packaging uses an untrimmed self-contained `win-x64` payload with version/source/runtime manifest, per-file hashes, ZIP checksum, runtime licenses and notices. `-AllowDirty` explicitly marks an uncommitted candidate; existing archives are never overwritten. `Test-Portable.ps1 -VerifyOnly` checks integrity/rejection without starting the app. `Test-Installer.ps1` checks installed payload hashes, startup/exit/uninstall and preserves foreign startup commands; `-CheckStartupCleanup` is limited to disposable accounts.

The [Windows workflow](.github/workflows/windows-build.yml) runs version checks, a Release build, the dependency-free Core/Discovery smoke checks, portable packaging/verification and installer packaging on pushes, pull requests and manual runs; non-publishing runs retain packages as 14-day artifacts. Only successful pushes to `main` publish, using queued concurrency and the built-in `GITHUB_TOKEN`; no extra publishing secret is required. Release numbering starts at `1.0.0` and chooses the next unused stable patch. See [RELEASE_NOTES.md](docs/releases/RELEASE_NOTES.md) and [THIRD_PARTY_NOTICES.md](docs/releases/THIRD_PARTY_NOTICES.md).

## Repository map

- `src/GameShelf.Core/` — neutral game records, discovery/artwork contracts, library filtering and bounded atomic settings storage.
- `src/GameShelf.App/` — WPF views, layouts, Explorer hosting, launching, artwork services, discovery adapters, settings, tray/startup, updates and diagnostics.
- `tests/` — independent smoke and contract checks (Core, Discovery, Artwork, Launching, App, Hosting, Settings, Dock and focused projects).
- `scripts/` — launcher, test runner, packaging/release, capture and performance helpers.
- `docs/REFERENCE.md` — Shelf visual contract, source measurements and comparison limits.
- `docs/layout-modes/` — shared layout contract and Shelf and Dock references.
- `docs/releases/` — portable guide, release notes, notices and acceptance evidence.
- `packaging/` — installer and portable package support files.
- `AGENTS.md` — repository instructions for coding agents.

## Validation and limitations

This README describes implemented behavior only. Recorded automated checks and background suites do not replace the manual Windows acceptance matrix. Current pending areas include:

- Final Shelf visual comparison with permitted authentic artwork, exact crop/palette/shadow/easing, Windows 10 and actual 125%/150% or mixed DPI.
- Real Steam/Epic/GDK discovery and per-platform game launches, live SteamGridDB compatibility and real-library matching.
- Explorer restart/power/display topology changes, physical tray activation, real exclusive games and reboot/logon behavior.
- Dock actual Windows desktop acceptance: before/after screenshots of all 8 Liquid Dock mode/idle/hover states and morphs, physical input/focus/menu, real games and running/focus identity limits, multi-monitor/mixed DPI/topology/taskbar, live reduced-motion/high-contrast toggles, disjoint-window rebase wave continuity, fullscreen/hosting and presented GPU/frame measurements; background/offscreen passes do not replace them.
- Dynamic Ambient Lighting actual Windows acceptance for both layouts (glow appearance, native-region clipping at supported DPI, High Contrast/reduced motion and desktop interaction). The background App suite covers general layout contracts. The live glow still needs visual acceptance.
- Game details on an actual desktop: Ctrl/Shift+click in the Explorer-hosted Shelf and Dock, appearance on dark and bright wallpapers, closing by an outside click, mixed DPI and animation smoothness.
- Playtime against real Steam, Xbox/Store and manual games, sleep/resume, and the appearance of the history window and settings.
- Clean-machine installation/security prompts, unsigned-publisher behavior, actual installer handoff/restart and complete removal.
- Repository source/binary redistribution licensing, recorded in [THIRD_PARTY_NOTICES.md](docs/releases/THIRD_PARTY_NOTICES.md).

Check the [Windows release acceptance checklist](docs/releases/MANUAL_REGRESSION.md) for evidence, exact snapshot details and every open row before making release or visual claims. For the Shelf design contract and measured differences from the reference, read [docs/REFERENCE.md](docs/REFERENCE.md).
