# Game Shelf

> **Layout modes:** [Dock](docs/layout-modes/dock.md) is implemented as an opt-in layout with independent size, placement, **Dock Background** and tray-shadow options; its dedicated **Dock options** settings page appears only in Dock mode. **Dock Background** offers Transparent, Solid, Mica, Mica Alt, Acrylic, Acrylic Thin, Custom Color and Custom Acrylic, with visual swatches and controls shown only for the selected custom option; the selector/sliders update the in-dialog illustrative preview immediately, changes apply to the live Dock on Apply/Save without restart (the existing Settings pattern), persist on Save, and Cancel rolls back. The Settings preview and swatches respect Windows high contrast and refresh live if high contrast toggles while Settings is open. For edited custom color/tint fields, the color picker and typed hex values are normalized to `#RRGGBB` (typed alpha ignored) so the opacity/tint-opacity slider is the sole transparency control; an untouched externally stored `#AARRGGBB` value keeps its alpha appearance (Core/the resolver still accept `#AARRGGBB`). Because the Dock runs in an Explorer-child layered WPF window where native WinUI/Composition Mica/Acrylic and DWM host backdrops cannot reach ([recorded investigation](docs/releases/MANUAL_REGRESSION.md)), the Mica/Acrylic names use lightweight frozen WPF fallback tints tuned to look distinct — not live wallpaper blur — and no Windows App SDK dependency was added. The tray shadow defaults off and has an opacity slider when enabled. **Dock options** also has a **Launch Animation** selector (Spring Bounce default, Pulse, Ripple, Lift & Glow, Energy Charge, Ignition, Spotlight, Ghost Trail, Elastic Pop, Progress Orbit, Shimmer, None, Aurora — Liquid Morph, Aurora — Dissolve) sharing one WPF system between the live Dock and an animated in-dialog preview (Replay, auto-play on selection/reset/control edits, debounced ~140 ms for slider/color edits); Speed (0.5–2.0, default 1.0) shows for every non-None animation including Aurora, while Intensity (0.5–1.5, default 1.0) shows only for non-Aurora non-None animations (hidden for Aurora and None), and Effect color (default `#E11421`, normalized to `#RRGGBB` in Settings only when edited — typed alpha ignored, like Dock Background, and untouched stored `#AARRGGBB` keeps its appearance; Core still accepts `#AARRGGBB`) shows only for Ripple, Lift & Glow, Energy Charge, Ignition, Spotlight, Ghost Trail, Progress Orbit and Shimmer. Both Aurora variants share Color mode (RGB default, Game icon colors, System accent, Custom colors), Brightness, Glow height (default 80) and Color movement (Static, Flowing default, Breathing) in place of Intensity; Liquid Morph adds Morph intensity. In the live Dock and preview they play shared icon ignition and an ambient light layer above the taskbar, continue while the launched game window is awaited, run the bounded completion fade only when a new fullscreen window is detected, and restore the dock immediately without that fade on failure, cancellation, the 60 s window-wait timeout or suspension; Liquid Morph uses shared scene/icon deformation plus timed soft merging light blobs and falls back to Dissolve only when full GPU acceleration is unavailable (saved preference unchanged). Changes preview only, apply to the live Dock on Apply/Save without restart (Save persists, Cancel/close rolls back; Reset restores Spring Bounce/1.0/1.0/`#E11421` and Aurora defaults), and respect reduced motion (preview suppressed and Replay disabled with a note) and high contrast (effect color resolves to a system highlight and Aurora lighting uses system colors). Connected and Separated use the identical animation path. **Dock options** also has **Visibility animation** controls: 13 **Appearance animation** choices (Unfold default, Glide, Spring Rise, Cascade, Magnetic Assembly, Liquid Formation, Aurora Formation, Bloom, Curtain Reveal, Glass Formation, Materialize, Wave, None) and an independent **Disappearance animation** selector (Reverse Appearance default, or any of the same 13 choices including None); **Animation speed** 50–200% (default 100%, Normal) and **Animation intensity** 50–150% (default 100%, Medium) show when either direction animates, with **Respect system reduced motion** default on. Reverse Appearance replays the appearance timeline backwards; explicit **Preview Appearance** / **Preview Disappearance** buttons run the shared native WPF visibility controller (one rendering subscription and bounded stall-recovery timer only while animating; no idle polling) on the illustrative Settings preview without launching a game, leave the illustration visible, cancel on selection changes and are suppressed/disabled with a note when reduced motion applies; None stays visible. Selection/control edits update the preview only, Apply/Save update live Dock views without restart, Save persists, Cancel/close rolls back, and Reset restores Unfold / Reverse Appearance / 100% / 100% / respect on. Aurora Formation and Liquid Formation reuse shared Aurora palette/morph math and frozen radial-gradient primitives in a visibility-only ambient layer separate from launch Aurora, with crisp lightweight fallbacks below full GPU acceleration or in high contrast; they do not replace the configured Dock Background material or add live wallpaper blur. In Explorer-hosted Dock mode, initial attach and fullscreen pause/resume play these transitions through a reversible event-driven click-through/region lifecycle with a bounded recovery watchdog, while non-Dock, non-layered/unsupported or recovery-failure paths keep immediate suspend/preview fallback and Shelf behavior; native early input is limited to Glide's trailing ≥0.90 progress tail with the selective interactive region applied and confirmed first, while all other styles wait until settled visible. Phase 1 authorized Windows snapshot evidence, measured benchmark/resource results and targeted final retakes are recorded in [the release checklist](docs/releases/MANUAL_REGRESSION.md#dock-visibility-animations-2026-12-20): the Settings oversized-tray defect and real-Explorer Aurora Formation hard-edge defect were resolved by targeted retakes, and acknowledged fullscreen click-through probes saw zero native Dock hits (no immediate pre-acknowledgement claim). Low-power physical GPU, compositor presented/dropped frames, mixed DPI/topology/taskbar, live real-OS reduced-motion/high-contrast changes, real-game and launch watcher coexistence and final combined acceptance remain pending. Native WinUI/Composition was not adopted — the recorded investigation showed it cannot reach the layered Explorer-child WPF host and no Windows App SDK dependency was added — so animations use WPF retained clocks/keyframes (plus one shared `CompositionTarget.Rendering` subscription only while spring-physics sessions are active; no idle polling). Recorded Linux and Windows Release solution builds (0 warnings/0 errors), focused Windows background suites and offscreen WPF visual harnesses pass for previously recorded Dock work; phase 1 authorized Windows snapshot `085230` (SDK `10.0.401`, build 0 warnings/0 errors; Core/Dock unchanged passed earlier; Settings/App/Hosting background passed; real Explorer secondary 1920×1080 96 DPI Separate/Connected Mica, 8-material captures, 13 appearance/reverse and 13 mixed explicit exits settled, hover/rapid recovery; forward/reverse/software-gate bench and startup-memory results) and targeted retakes (`101552` fixed Aurora Formation hard endpoints/seams in real Explorer while Liquid remains soft; acknowledged fullscreen click-through probes saw zero native Dock hits with ~119–122 ms dwell acknowledgement and no immediate pre-acknowledgement claim; `102925` final candidate `ea1f4dca...` App.dll passed Release solution SDK `10.0.401` 0/0, Settings background including detached actual Viewbox pixel regression and App Dock background, and final Separate/Connected Mica Settings retake resolved oversized tray with aligned corners and no overflow/stale layers after Appearance, Disappearance and Aurora launch preview; broader visual/Hosting evidence remains from `085230`, no full-suite claim) are recorded in the [release checklist](docs/releases/MANUAL_REGRESSION.md#dock-visibility-animations-2026-12-20); Aurora background/visual acceptance, low-power physical GPU, compositor presented/dropped frames, mixed DPI/topology/taskbar, live real-OS reduced-motion/high-contrast changes, real-game/launch watcher coexistence, remaining early-input/broader visual-hosting checks and final combined evidence remain pending. [Carousel](docs/layout-modes/carousel.md) remains design-only. The DVD-case Shelf remains the default and unchanged; its **Shelf options** page appears only in Shelf mode.

A Windows desktop game shelf inspired by the physical DVD-case display in the [original Reddit post](https://www.reddit.com/r/desktops/s/z3bRaxvbXV).

**Goal:** closely reproduce the reference's slim, unselected game spines, expanding front covers, spacing, shelf and desktop placement. Do not replace the design with a conventional game grid.

## Current state

The shelf implements desktop hosting with a preview fallback, installed-library discovery, validated launch requests, game actions, saved preferences, tray controls and opt-in logon startup. Central Settings manages a shared artwork connection, automatic matching, derived spines and manual overrides. Self-contained Windows x64 installer and portable packages start at version **1.0.0**. Remaining visual, live-service, real-game and clean-machine acceptance is tracked in the [release checklist and recorded evidence](docs/releases/MANUAL_REGRESSION.md).

The first launch is an Explorer desktop widget with inert demo cases and its position locked; later executable launches restore saved preferences. Ordinary windows cover it. A visible fullscreen app on its monitor pauses/hides the shelf; minimizing, closing or leaving fullscreen resumes it without activation. The process stays resident for automatic resume and tray access. Recorded desktop checks cover Windows 11 at 100% scaling; Windows 10, actual higher/mixed DPI, exclusive games and Explorer/power/logon lifecycle remain pending. Cases use marked placeholders until local images are chosen or a configured artwork connection supplies confident matches. The [visual reference and measurements](docs/REFERENCE.md) retain the outstanding appearance differences. **Demo cases never launch programs.** Real game launch acceptance per platform remains pending; Windows process creation is checked with an owned test executable.

Without an artwork key, startup and library refresh make no artwork network requests. With automatic fetching enabled and a saved key, missing real-game artwork is fetched on startup or library refresh; complete caches need no downloads. Live SteamGridDB account compatibility and real-library match review remain pending.

The application and installer use the user-supplied disc-rack artwork in `GameShelf-icon.ico`, with transparent 16–256 pixel frames. The executable, tray and installed shortcuts share this icon; actual Windows appearance and DPI acceptance remain pending.

## Windows downloads

Successful pushes to `main` publish stable [GitHub Releases](https://github.com/StarlessNight13/game-shelf/releases), starting at **v1.0.0**, then **v1.0.1**, **v1.0.2**, and onward. Each release includes two Windows x64 downloads and their SHA-256 checksum files:

- **Installable:** `GameShelf-<version>-win-x64-Setup.exe` installs for the current user under `%LOCALAPPDATA%\Programs\GameShelf`, with Start menu and uninstall entries. A desktop shortcut is optional.
- **Portable:** `GameShelf-<version>-win-x64.zip` contains the complete application folder. Extract it and run `GameShelf.App.exe`.

Both bundle .NET; users do not need the SDK or Desktop Runtime. Startup remains opt-in. Installer removal preserves settings, artwork and credentials; see [installation, upgrades and complete removal](docs/releases/PORTABLE.md). Downloads are unsigned and retain the recorded limitations.

Settings → General offers an explicit check for a newer stable GitHub release. For the standard per-user installation using the normal data folder, it can download the installer and verify its SHA-256 sidecar before opening Setup. Portable and nonstandard installations must be upgraded manually. Checks and downloads are user-initiated; actual update and restart acceptance remains pending. Checksums detect corruption but do not authenticate the unsigned publisher.

## Requirements

- Windows 10/11
- .NET 10 SDK
- Optional: Visual Studio with .NET desktop development support

## Quick start

On Windows, double-click **`Start-App.cmd`** in the repository root, or run it from a terminal:

```powershell
.\Start-App.cmd
```

It restores/builds the latest source in Debug and starts the desktop widget, using your saved library and settings. The console stays open while the app runs and keeps any failure visible. Close the app with **Exit** in the shelf or tray menu, make your edits, then run the script again to test them. Exit an already running instance before rebuilding. Explorer attachment failure opens a usable preview with the reason shown in its shelf menu.

The PowerShell helper also supports these options (they can also be passed to `Start-App.cmd`):

```powershell
# Start with discovered installed games, or explicitly request diagnostic preview.
.\Start-App.cmd -Installed
.\Start-App.cmd -Preview

# Keep demo testing separate from your normal settings and artwork.
.\Start-App.cmd -Demo -DataDirectory "$env:LOCALAPPDATA\GameShelf-Testing"

# Select Release or an SDK that is not on PATH.
.\Start-App.cmd -Configuration Release -DotnetPath "C:\Tools\dotnet\dotnet.exe"
```

`scripts/Start-App.ps1` works with Windows PowerShell 5.1 and PowerShell 7. It requires the **.NET 10 SDK** and uses an existing user-local SDK under `%LOCALAPPDATA%\GameShelf\dotnet-sdk` when available, otherwise `dotnet` on PATH; `-DotnetPath` overrides that choice. `-SampleArtwork <folder>` loads permitted local demo images. Relative data/artwork paths resolve from your terminal's current directory. The script itself can be launched from any directory. `Start-App.cmd` supplies a process-local PowerShell execution-policy bypass.

To run the equivalent commands yourself:

```powershell
dotnet restore GameShelf.slnx
dotnet build GameShelf.slnx -c Debug
dotnet run --project src/GameShelf.App
```

Run checks:

```powershell
./scripts/Test-Windows.ps1
```

The shared runner restores/builds Release and runs all seven suites below, stopping on the first failure. Individual checks:

```powershell
dotnet run --project tests/GameShelf.Core.SmokeTests -c Release
dotnet run --project tests/GameShelf.Discovery.SmokeTests -c Release
dotnet run --project tests/GameShelf.Artwork.SmokeTests -c Release
dotnet run --project tests/GameShelf.Launching.SmokeTests -c Release
dotnet run --project tests/GameShelf.App.SmokeTests -c Release
dotnet run --project tests/GameShelf.Hosting.SmokeTests -c Release
dotnet run --project tests/GameShelf.Settings.SmokeTests -c Release
```

The App suite also checks the compiled assemblies: ordinary builds omit profiling counters, layout timing overrides and benchmark entry points; builds with `-p:GameShelfPerformanceDiagnostics=true` verify that the opt-in diagnostics are present.

For a native-region failure, the Hosting suite can repeat its unchanged coverage checks or inspect a fixed owned window separately:

```powershell
dotnet run --project tests/GameShelf.Hosting.SmokeTests -c Release -- --check-region-invalidation --repetitions 20
dotnet run --project tests/GameShelf.Hosting.SmokeTests -c Release -- --check-region-query --query-count 500000
dotnet run --project tests/GameShelf.Hosting.SmokeTests -c Release -- --background --monitor 1 --check-resident-resources --resource-cycles 90 --resource-diagnostics
```

The first two commands need the interactive desktop. Region-query checks clear only their own fixture's region to characterize the native API; they do not establish recovery behavior. An optional `--query-burst 500` adds inspection calls during animation for diagnostic stress; default coverage frequency is unchanged. Failures retain the first native error, destination/source checks, same/fresh-destination query results, callback stack and bounded native-message history. Resource diagnostics add USER/window/thread/module-name checkpoints; their observer overhead must be kept separate from ordinary resource samples. Passing retries do not close the [recorded intermittent failures](docs/releases/MANUAL_REGRESSION.md).

Create and check the Windows packages after committing the source:

```powershell
./scripts/Publish-Portable.ps1
./scripts/Test-Portable.ps1 -ArchivePath artifacts/packages/GameShelf-1.0.0-win-x64.zip
./scripts/Publish-Installer.ps1 -ArchivePath artifacts/packages/GameShelf-1.0.0-win-x64.zip
./scripts/Test-Installer.ps1 -InstallerPath artifacts/packages/GameShelf-1.0.0-win-x64-Setup.exe -ArchivePath artifacts/packages/GameShelf-1.0.0-win-x64.zip
```

`-DotnetPath <dotnet.exe>` selects an isolated SDK for the build/test runner and publisher. Packaging uses .NET 10, an untrimmed `win-x64` self-contained publish profile, a version/source/runtime manifest, per-file hashes and a ZIP checksum. It includes runtime licenses and matching upstream WPF/Windows Forms notices. `-AllowDirty` explicitly labels an uncommitted local candidate; existing ZIPs are never overwritten. Packaging can contact NuGet and official notice URLs; application startup makes no such requests. `Test-Portable.ps1 -VerifyOnly` performs integrity/rejection checks without starting the app. Normal package checks start only inert demos with isolated data and verify the loaded bundled runtime, saved preferences and clean exit.

Installer builds require the [Inno Setup 6 compiler](https://jrsoftware.org/isdl.php), already included in the Windows 2025 GitHub runner. `-IsccPath <ISCC.exe>` selects another compiler location. The builder verifies the portable archive and packages that exact payload, including runtime notices and provenance. Installer tests use a temporary install directory and isolated demo data, verify every installed payload hash, observe the bundled runtime and check startup/exit/uninstall. The optional `-CheckStartupCleanup` is for disposable accounts without an existing GameShelf Run entry; CI uses it to check removal of the installed executable's startup command and preservation of a foreign command. Ordinary local checks preserve the user's startup state.

The [Windows workflow](.github/workflows/windows-build.yml) runs version-selection checks, a Release build, the dependency-free core and discovery smoke checks, and portable package integrity checks before publishing. Installer exercise and suites that require an interactive Windows desktop or display are run locally via `scripts/Test-Windows.ps1` and `scripts/Test-Installer.ps1`, not in the git action. Main runs use [queued concurrency](https://docs.github.com/en/actions/how-tos/write-workflows/choose-when-workflows-run/control-workflow-concurrency) through version selection, packaging and publication. `Get-ReleaseVersion.ps1` starts from the project's `1.0.0` base and selects the next unused patch from stable tags/releases. A tag reserved by interrupted publication is reused only for its exact source commit. Reruns of a complete release keep its version/assets; unfinished drafts can resume. Failed publication can leave a reserved patch number. Resuming an older release preserves a newer release's Latest designation.

Pull requests and manual runs retain packages/checksums/evidence as CI artifacts for 14 days without publishing. Only the release job receives `contents: write`, using the built-in `GITHUB_TOKEN`; no additional publishing secret is required. See [release notes/limitations](docs/releases/RELEASE_NOTES.md) and [third-party notices/source-license status](docs/releases/THIRD_PARTY_NOTICES.md). Release numbering does not close the manual visual, lifecycle, platform or clean-machine acceptance gates.

The cases open near the bottom center of the primary monitor's work area. The window widens with the library to fit every spine plus one expanded cover, up to the work-area width; larger libraries scroll horizontally. There is no board beneath the cases. Right-click any game (or use Shift+F10) for its game actions followed by **Refresh library** (or **Cancel refresh**), **Add game (.exe)…**, **Settings**, **Preview mode** and **Exit Game Shelf**. Left-click or Enter/Space requests a validated launch; demo cases remain inert. Escape dismisses an open game menu before exiting. Use tray Settings when there are no games; Show controls also opens Settings for an empty shelf. Board widgets and board dragging are unavailable; use Settings to change placement.

Enable **Use installed games** in **Settings → Library & sources** and Save, or start with:

```powershell
dotnet run --project src/GameShelf.App -- --installed
```

**Refresh library** rescans local sources; **Cancel refresh** keeps the previous library. **Settings → Library & sources** shows counts, errors and coverage limits. Empty installed libraries stay empty. **Add game (.exe)…** verifies the header of a user-selected local executable and saves its entry to `%LOCALAPPDATA%\GameShelf\manual-games.json` using atomic replacement. Missing manual targets remain listed; corrupt storage is reported and preserved. Shortcuts, script files, DLLs, network paths, alternate data streams and paths through links/junctions are not accepted; choose the actual local executable path. Adding an entry does not run it.

Game actions include **Edit metadata…**, **Artwork…**, **Move left/right** and **Remove from shelf**. Metadata edits save a local title and notes, which survive refresh and restart; **Use original metadata** restores the discovered title and clears notes when saved. Artwork opens for the selected game. Removal hides the case; check it again in Settings → Library & sources to restore it. Ordering, visibility and metadata use the existing current-user settings store. Buttons, selectors, text inputs, action menus and owned dialogs use the built-in .NET 10 WPF Fluent dark theme; the physical DVD cases retain their custom faces and geometry.

Left-click an installed case, or focus it with Tab and press **Enter/Space**, to request a launch directly in either the normal window or desktop shelf. Right-click opens the actions menu; the context-menu key or Shift+F10 provides keyboard access. The menu also includes **Play**. The selected provider is read again locally before dispatch. Steam uses a positive numeric app ID; Epic requires namespace, catalog item and artifact IDs; supported Store/GDK games use a registered AUMID. Unknown or malformed identities fail with guidance to refresh or use the platform launcher. No manifest `LaunchCommand`, artwork URL or generic `LaunchTarget` is executed. Platform launchers may use their own saved game options and contact their services.

During validation and dispatch the selected cover stays expanded with a cyan pulsing outline, spinner, moving progress line and **Launching…** label. An accepted request shows green **Launch requested**; errors show red **Launch failed**. Terminal feedback clears after 2.4 seconds; demos show **Demo only**. The case retains its fixed height and flat face. Windows animation preferences are respected, and the case exposes its status to accessibility tools. Clicking outside a game's actions menu dismisses it in preview and desktop modes, including empty desktop space, while allowing the click to reach its target. In Dock mode the selected **Launch Animation** plays per game (see [Dock](docs/layout-modes/dock.md)); launch feedback is per-game, so different games can launch simultaneously with independent feedback and one game's terminal/clear state does not wipe another's. Aurora kinds keep their ambient lighting after dispatch until a new visible non-shell top-level fullscreen window appears on any monitor (any app; windows already fullscreen before launch are excluded, while a window already open windowed at launch counts if it later goes fullscreen), then run the completion fade and restore the dock; the 60 s window-wait timeout, failures, cancellation and suspension instead remove the lighting and restore the dock immediately without the completion fade (the host LiveDeadline is 60 s plus the fade only because that deadline includes the possible fade window, while the watcher itself times out at 60 s). Each attempt has a 15-second watchdog: on timeout it detaches, cancels, and reports failed feedback/status/dialog once, and late completions from that attempt are treated as stale — a launcher that ignores cancellation and dispatches late is still reported timed out.

To change what an installed case launches, right-click it and choose **Edit metadata… → Launch executable → Browse…**. Select a trusted local Windows `.exe` and **Save**. **Use default** followed by **Save** restores the original launch method. This choice survives restart and stays separate from title, notes and artwork. The original installation must still pass discovery and validation, including the original file for a manually added case. If the chosen executable fails validation, Play stops. Demo cases have no executable picker.

Manual cases and custom launch targets recheck the saved local `.exe` header, run it directly with its containing directory as the working directory, and pass no arguments. An argument editor is not implemented. Header validation is not signature verification; the selected executable can still be replaced between validation and process creation. Game Shelf does not request elevation or bypass launcher login, updates or ownership checks.

The same game cannot dispatch again while a launch for it is in flight or for two seconds after the request completes; duplicate in-flight same-game requests stay blocked, while different games may launch simultaneously. Held-key repeats are ignored. This protects against accidental input within one app instance; it does not track running games or coordinate separate instances. Each attempt is covered by the 15-second watchdog described above. Closing the shelf cancels pending validation and leaves already launched programs running. A successful status means Windows accepted the request; it does not prove the game loaded. Missing/incomplete installations and unavailable registrations show actionable errors.

Steam roots come from current-user/machine registry views; extra libraries come from `libraryfolders.vdf`. Epic data comes from the Windows common-application-data location, while individual game installations can be elsewhere. To override discovery locations (repeat either option for multiple roots):

```powershell
dotnet run --project src/GameShelf.App -- --installed --steam-root "D:\Steam" --epic-manifests "D:\EpicData\Manifests"
```

Steam manifests may include tools. Epic requires game-category metadata and excludes identifiable DLC/engine entries. Xbox/Store coverage is limited to current-user registered packages with readable `MicrosoftGame.config` and matching application IDs; legacy/protected/unregistered Game Pass games may be absent. No elevation or package permission changes are requested. Real Epic/GDK discovery and the platform matrix remain pending in the [release checklist](docs/releases/MANUAL_REGRESSION.md). Discovery records remain neutral metadata; the app's launch service revalidates local identities separately.

Desktop hosting is the default for fresh preferences. From preview, enable **Settings → General → Open on the desktop** and Save to attach the shelf to Explorer, or start there explicitly:

```powershell
dotnet run --project src/GameShelf.App -- --desktop --monitor 0
```

Monitor indices start at zero; the primary monitor is first. Settings → Shelf options (or Dock options when Dock mode is selected) chooses the display at runtime; the shared selector's explicit default is **Follow primary display** (no pinned device) in both modes, and a pinned device that is currently unavailable is retained (shown as unavailable, using primary meanwhile) rather than discarded. The hover menu travels with the desktop shelf; the independent dialog/fallback owner stays hidden. The tray also provides **Preview mode** and exit. If attachment or bounded recovery fails, the normal preview and its menu return with the reason in the menu status. Desktop icons take priority where they overlap the shelf, which can trim a case or menu. No Explorer windows are created or hidden by the product.

Choose **Settings** to move cases up/down, hide them, choose a monitor and adjust horizontal position or distance above the taskbar work area. **Apply** previews appearance and layout in memory while Settings stays open; use it again after further edits, **Save** to persist the final choices, or **Cancel** (including Escape or closing the dialog) to restore the settings from before opening it. Preview does not change logon startup or start automatic artwork fetching. Appearance-only edits update the existing preview/desktop game views in place and keep the attached desktop attached; placement-only edits on the same display reposition in place (layout, hosting-mode or monitor changes still rebuild/switch as needed). Artwork credential actions remain immediate. **Shelf options → Item size** scales the cases from 50% to 150%. **Reset size to 100%** restores their default dimensions. The **Shelf options** page appears only while Shelf is the selected layout; **Dock options** appears only in Dock mode and holds display selection, the **Dock Background** selector, tray shadow toggle with an opacity slider, icon size, horizontal position, bottom offset, reset and an illustrative preview. **Dock Background** offers Transparent, Solid, Mica, Mica Alt, Acrylic, Acrylic Thin, Custom Color (color + opacity) and Custom Acrylic (tint color + tint opacity + luminosity, reflected in the fallback tint/lightness); each option has a visual swatch, customization controls appear only for the relevant custom option, the selector/sliders update the in-dialog illustrative preview immediately, and changes apply to the live Dock on Apply/Save without restart (Apply previews in memory while Settings stays open, as elsewhere; Save persists and Cancel — including Escape/close — rolls back). Connected and Separated share the same material implementation; shape, radius, layout and animations are preserved, icons/text are unaffected (no effect/blur is applied to content), and high contrast overrides the selected material — the Settings preview and swatches also respect high contrast and refresh live if it toggles while Settings is open. Edited Dock custom color/tint fields normalize color-picker output and typed hex to `#RRGGBB` (typed alpha ignored), leaving the opacity/tint-opacity slider as the sole transparency control; untouched stored/external `#AARRGGBB` values are preserved with their alpha appearance, and Core/the resolver still accept them. Settings persist on Save (Cancel rolls back), and legacy `DockFrostedGlass` migrates — true to Mica, false to Solid — when no `DockBackground` is present. The **Launch Animation** selector offers Spring Bounce (default), Pulse, Ripple, Lift & Glow, Energy Charge, Ignition, Spotlight, Ghost Trail, Elastic Pop, Progress Orbit, Shimmer, None (None disables launch animations), Aurora — Liquid Morph and Aurora — Dissolve. Speed (0.5–2.0, default 1.0) shows for every non-None animation including Aurora, while Intensity (0.5–1.5, default 1.0) shows only for non-Aurora non-None animations (hidden for Aurora and None); Effect color (default `#E11421`, Settings-normalized to `#RRGGBB` only when edited, with typed alpha ignored and untouched stored `#AARRGGBB` preserved; Core still accepts `#AARRGGBB`) shows only for Ripple, Lift & Glow, Energy Charge, Ignition, Spotlight, Ghost Trail, Progress Orbit and Shimmer. Both Aurora variants show shared Color mode (RGB default, Game icon colors, System accent, Custom colors), Brightness (0.5–1.5, default 1.0), Glow height (40–140 DIP, default 80) and Color movement (Static, Flowing default, Breathing), with three custom color fields only for Custom colors; Liquid Morph also shows Morph intensity (0.5–1.5, default 1.0) — Aurora uses these shared controls instead of Intensity. The in-dialog preview uses the same shared host/definitions as the live Dock: the highlighted center icon auto-plays when the page becomes visible, on selection change, on **Replay preview**, and on reset/relevant control edits (slider/color edits debounced ~140 ms; Spotlight dims the four preview neighbors; the preview realigns/restarts on icon size/position/style changes) without launching a game. Selector/controls update the preview only; Apply previews in memory and updates the live Dock without restart, Save persists, Cancel/close rolls back, and Reset Dock options restores Spring Bounce/1.0/1.0/`#E11421`; a preview is not a real launch and demos remain inert. Reduced motion cancels/suppresses the preview, disables Replay and shows a note (turning it off re-enables Replay, with no automatic replay for unchanged settings in Settings; live launches still Launching resume, while failed/cleared games do not restart), and Windows high contrast resolves the effect color to a system highlight in both preview and live Dock. **Visibility animation** adds 13 Appearance choices (Unfold default) and an independent Disappearance selector (Reverse Appearance default or the same 13 choices), Animation speed 50–200% (default 100%) and Animation intensity 50–150% (default 100%) shown when either direction animates, and Respect system reduced motion (default on); explicit Preview Appearance/Disappearance buttons run bounded previews on the isolated illustration (no auto-play/launch; None stays visible; reduced motion suppresses previews with a note; Aurora/Liquid selections share the existing Aurora palette controls), Apply/Save update live Dock views and persistence without restart, Cancel/close rolls back, and Reset restores Unfold / Reverse Appearance / 100% / 100% / respect on, while the selected Dock Background material/transparency and its native fallback-tint limitation remain unchanged. The tray shadow defaults off and is omitted by the Connected style. Honest material limit: an authorized secondary-display test found every live system blur route unavailable to this Explorer-child layered WPF host (regular composition backdrop samples no wallpaper, host backdrop and DWM blur-behind are refused for child windows, and the WCA accent policy is ignored on them), so Mica/Mica Alt/Acrylic/Acrylic Thin are frozen WPF fallback tints that look distinct, not live wallpaper blur; choose Solid for an opaque finish. See the [recorded investigation](docs/releases/MANUAL_REGRESSION.md). Normal Shelf Settings no longer shows the obsolete board, widget, style or drag controls; ordinary Apply/Save preserves their stored legacy values unchanged (size/placement controls and the illustrative demo shelf preview remain), and those legacy values do not affect the displayed shelf. Cases have flat faces and expand only in width: both idle and hover are 430 units tall at 100%, with no vertical lift. Very large sizes on a short work area can require the preview fallback. New discoveries follow saved cases in catalog order; absent IDs keep their order/visibility until they return. Hidden games remain in the library and retain their artwork/manual entries. **Settings → Artwork** includes hidden games. Use General, the mode-specific options page and Library & sources for hosting mode, display and library preferences. Shelf placement is saved through Settings.



The tray menu provides **Show controls**, **Settings**, **Refresh library**, **Preview mode**, **Hide desktop controls** and **Exit**. In desktop Shelf mode, Show controls opens Settings; Refresh also works through the tray. A failed attachment restores the normal preview. **Exit**, **Exit Game Shelf** and Escape stop the app completely; they do not stop already launched games. A second launch with the same data directory opens Settings in desktop Shelf mode (or restores the normal preview) and exits; its command-line options are not forwarded. While fullscreen pauses the shelf, Show controls and duplicate activation leave it paused. The guard is per user and interactive Windows session. The desktop menu remains behind normal application windows; use tray **Preview mode** to bring the shelf into a foreground preview.

**Launch at Windows logon** defaults off. Enabling it explicitly writes only Game Shelf's entry in the current user's Windows Run key, with a quoted local `GameShelf.App.exe` path and fixed `--logon` argument. Place the built app in a stable local folder first; UNC locations and `dotnet`-hosted launches cannot register. Disable startup before moving/removing the app, then enable it from the new location. Windows may delay or disable the entry through Startup apps. Logon-style launches hide controls only after a saved desktop preference attaches successfully. Actual reboot/logon acceptance remains pending.

Preferences use `%LOCALAPPDATA%\GameShelf\settings.json` (1 MiB limit) with atomic replacement and a last-good `.bak`. Invalid, inaccessible or newer primary/backup files are preserved. Valid current preferences, a validated backup or defaults are used read-only until reset. **Reset settings** archives existing files with `.preserved-<id>` suffixes before creating defaults. If the on-disk reset succeeds, the dialog closes as committed even if refreshing the live app then fails; in that case it says to restart Game Shelf to apply the defaults to the running app. Reset keeps artwork, manual executables and the actual Windows startup registration. The startup checkbox reads Windows' current registration; loading a backup never enables startup. A failed save retains current preferences and attempts to restore a changed startup entry. A process crash between the registry and file updates cannot make both atomic; check Windows Startup apps if interrupted.

Explicit `--demo`/`--installed`, `--preview`/`--desktop` and `--monitor` override preferences for that session. Discovery-root and sample/cache arguments are also session options. Use `--data-directory <folder>` for an isolated settings/manual/artwork store; logon registration is disabled there, and its saved artwork credential uses a separate hashed profile target in Credential Manager. Screenshot helpers use isolated data and inert demos. There is no periodic library polling or artwork scan. Automatic artwork runs only on key validation or library changes, pauses with the fullscreen widget, and can be cancelled or retried in Settings.

Capture settings, restart persistence and tray interactions on an interactive Windows desktop:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Capture-Settings.ps1 -IsolateDesktop
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Capture-Settings.ps1 -ItemSizePercent 75 -IsolateDesktop
dotnet run --project tests/GameShelf.Settings.SmokeTests -c Release -- --desktop
```

Captures go to ignored `artifacts/phase-06/`; use `-OutputDirectory <folder>` to retain separate size comparisons. The helper verifies saved size against actual preview/desktop spine bounds and restart, then checks an actual popup through native tray callbacks and physical menu clicks, including hidden refresh and full exit. It never enables the user's startup entry or launches a game. Actual tray-icon clicks, Explorer restart and reboot are separate acceptance checks.

Run `scripts/Capture-Widget.ps1` on an interactive Windows desktop after the Release build to check default desktop startup, ordinary-window coverage, fullscreen pause/resume, startup during fullscreen and short process CPU samples. It uses isolated inert demos and owned probe windows, then restores the desktop; evidence goes to ignored `artifacts/phase-08/widget/`. Optional `-BaselinePath <previous GameShelf.App.exe>` adds a before capture/sample from a retained previous build.

Hidden preview shelves and released desktop shelves receive no launch-feedback clocks or clearing timers. Switching back restores the preview menu; late recovery failures cannot close a newer desktop attachment.

For repeatable idle resource samples on an interactive Windows desktop, use:

```powershell
foreach ($scenario in 'Preview', 'Desktop', 'Occluded', 'Fullscreen', 'Resumed') {
    ./scripts/Measure-Performance.ps1 -Scenario $scenario -OutputDirectory artifacts/performance/current
}
```

To keep using the primary display, run the background subset and desktop samples on a secondary monitor:

```powershell
./scripts/Test-Windows.ps1 -MonitorIndex 1 -Background
foreach ($scenario in 'Desktop', 'Occluded', 'Fullscreen', 'Resumed') {
    ./scripts/Measure-Performance.ps1 -MonitorIndex 1 -Background -Scenario $scenario -OutputDirectory artifacts/performance/secondary
}
```

Monitor indices use the app's order: primary first, then device name. Background mode requires a secondary display, uses nonactivating probe windows, and issues no desktop minimization, pointer movement or foreground restoration calls. The background suites run non-UI contracts and selected-monitor fullscreen/recovery/resource checks; skipped focus, dialog, dragging and physical-input checks remain pending. Preview sampling and the physical capture helpers require an uninterrupted interactive session. Desktop sampling stops if the app's preview fallback appears; that fallback can activate its window. Monitor selection in `Test-Windows.ps1` applies to its background subset.

Each sampler invocation starts three fresh isolated demo processes, warms each for ten seconds, and samples for sixty seconds. CSV records normalized process CPU, private bytes, working set and native resource counts; JSON records run totals, selected display, mode and staged binary hashes. Interactive mode temporarily minimizes/restores desktop windows and restores the pointer. Both modes close their own processes and delete temporary data. Use a fresh output directory for each comparison; existing scenario samples are preserved. An interrupted CSV without JSON is incomplete. The sampler measures no presented frames, GPU time or network traffic. Primary user activity can cause native event work during background samples; see the [recorded results and remaining acceptance](docs/releases/MANUAL_REGRESSION.md).

Optional offline sample artwork (use only images you have permission to use):

```powershell
dotnet run --project src/GameShelf.App -- --sample-artwork "C:\GameShelfSamples"
```

For each demo ID (`demo-01` through `demo-08`), name files `demo-01.cover.png` and `demo-01.spine.png` (JPEG `.jpg` also supported). Cover and spine art are independent and fill their face with a centered crop, preserving aspect ratio. Missing, corrupt, oversized or inaccessible files use the marked demo fallback. No sample artwork is distributed.

The WPF smoke check opens a temporary Windows window. To capture actual desktop idle/hover/focus states and check mouse interactions:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Capture-Preview.ps1 -CheckInteraction -CheckRapidHover -CheckMenu -CheckGameActions
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Capture-Preview.ps1 -ItemSizePercent 75 -CheckInteraction -CheckRapidHover -CheckMenu
```

Captures go to ignored `artifacts/phase-01/`. The script temporarily brings its preview forward over a neutral Windows backdrop, then closes both and restores the pointer. The optional game-action check uses inert demos and an isolated temporary data folder to edit, reorder, remove/restore and restart with saved metadata. Run it at each actual Windows display scaling setting; it records the observed DPI.

Open **Settings → Artwork** to save, test or remove the shared SteamGridDB key from [account preferences](https://www.steamgriddb.com/profile/preferences). The normal profile retains `GameShelf/SteamGridDB` in Windows Credential Manager. A saved key is shown without revealing it or asking again in each game editor. Key actions apply immediately; saving persists the credential even if the connection check fails offline. Test it later to retry. Remove key cancels online work and retains cached images. The key is never written to JSON or sent to the image CDN.

**Automatically fetch missing artwork** defaults on. A successful connection check starts a batch for every real game in the current library, including hidden cases; startup/refresh also fill missing artwork. Demo cases remain inert. Installed Steam app IDs take precedence over title search. Unique normalized exact titles and conservative spelling matches qualify; ambiguous sequels/editions and missing covers appear in Settings for review. Candidates are ranked by cover proportions, score, resolution and a stable tie-break. There are at most two network operations in flight, shared with manual requests. Cancel preserves completed art; Retry checks missing faces. Rejected credentials and provider cooldowns stop the batch. Fullscreen suspension cancels/requeues unfinished automatic work for desktop resume. Complete caches do not download again; there are no periodic artwork scans.

The saved key appears as a fixed asterisk mask in **Settings → Artwork**. Enter a replacement to enable Save key. Opening that page checks a saved, unverified connection: a green dot and **Connected** indicate success, while a red dot and **Connection failed** indicate a failed check. Checking/cancelled/unverified states remain neutral; removing the key removes its mask. The secret remains in Credential Manager and is never loaded into the displayed mask.

From a game's actions choose **Artwork…**, use **Settings → Artwork → Edit game artwork…**, or double-click a game in the Artwork results list. Pressing Enter on a selected result also opens that game's editor. Search, confirm a game, preview a portrait and **Use selected cover** to correct a match. Both face pages use the shared connection and contain no key input. Covers also supply a derived narrow spine background with a readable vertical title; independent custom spines are imported locally. Cover replacements update derived spines while retaining custom ones. Automatically chosen, derived and manual origins, matched game/grid IDs and attribution are kept in the cache. Manual artwork takes precedence, including when selected during a background download. These spines are app-rendered adaptations, not authentic downloaded DVD spines. Artwork data never changes discovery identity or game-launch instructions.

Images fill their face with an aspect-preserving centered crop by default. **Fit entire image** preserves the whole image with letterboxing; **Apply fit to saved image** persists that choice. **Refresh saved cover** redownloads the saved remote cover; local images can be replaced through the file picker. **Reset this face** removes only that face's override and returns to its placeholder or explicit sample image. Failed/cancelled downloads or saves retain the previous choice; unreadable cache entries fall back and report an error. Corrupt selection JSON is preserved and blocks edits until repaired or moved aside.

Artwork saves and automatic completions update the affected existing case in preview and desktop modes, preserving focus, scroll position, hover and launch feedback. Bursts merge changed game IDs without polling; catalog changes still rebuild the shelf. A cover and spine using the same verified image share frozen pixels. Broader performance and Windows acceptance remain in the [release checklist](docs/releases/MANUAL_REGRESSION.md).

Artwork is stored under `%LOCALAPPDATA%\GameShelf\artwork`, separately from secrets. Selected cover/spine images load offline after restart. Downloads are limited to 8 MiB each, metadata to 1 MiB, decoded images to 4096 pixels per side / 12 million pixels, and each request to 20 seconds. Redirects and unsupported image hosts/formats are rejected. Rate limits stop requests until the indicated delay (bounded to one hour); requests are not retried automatically. Replacement/reset removes unused image blobs within that game's cache. No global disk quota or whole-library purge is implemented. `--artwork-cache <folder>` overrides the image cache only, useful for isolated testing; credentials remain in Windows Credential Manager.

Read the [SteamGridDB API documentation](https://www.steamgriddb.com/api/v2), [terms](https://www.steamgriddb.com/terms) and [privacy policy](https://www.steamgriddb.com/privacy) before using the service. The terms restrict personal/non-commercial use, redistribution and automated access; use the documented API within your account's permissions, without scraping or bulk harvesting. Community uploads are not a blanket license to redistribute the underlying game artwork. This repository ships no third-party game covers. Automatic matching sends the discovered title or Steam app ID; manual search sends the title you enter to SteamGridDB; preview/refresh contacts its image CDN.

Capture owned synthetic artwork and the actual picker on Windows without contacting the API or modifying your normal artwork cache:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Capture-Artwork.ps1 -IsolateDesktop
# Also save a fit change and reset a face in the owned temporary fixture;
# verify existing case identities and the shelf's updated fallback.
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Capture-Artwork.ps1 -IsolateDesktop -CheckUpdates
```

Captures go to ignored `artifacts/phase-04/`. `-IsolateDesktop` temporarily minimizes normal windows and restores them afterward; keep the interactive desktop uninterrupted during mouse checks. The capture helper rejects obstructed screenshots. Synthetic image colors demonstrate decoding/crop/cache behavior, not visual acceptance or real cover art.

Capture the installed-library UI using synthetic Steam/Epic manifests and check actual Refresh/Sources controls:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Capture-Discovery.ps1
dotnet run --project tests/GameShelf.App.SmokeTests -c Release -- --local-discovery
```

Discovery captures go to ignored `artifacts/phase-03/`. Temporary fixture files are deleted. The optional native probe reads current local libraries and tests cancellation of the fixed Store-package helper; its output contains counts rather than private paths/titles.

Capture a missing synthetic launch target and check that physical left-click, Enter and Space request a launch directly and display the Fluent error dialog; right-click opens actions without launching, and menu Play reaches the same result:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Capture-Launching.ps1 -IsolateDesktop
```

Captures go to ignored `artifacts/phase-05/`. The helper invokes only its missing fixture, never an installed user game. The launch smoke suite tests native process creation using a temporary owned executable; no real game is started by CI.

Check desktop hosting on an interactive Windows session:

```powershell
dotnet run --project tests/GameShelf.Hosting.SmokeTests -c Release -- --desktop
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Capture-Desktop.ps1
```

Without `--desktop`, the hosting check verifies native regions, icon exclusions and forced-failure fallback without requiring Explorer (also run in CI). The interactive check additionally attaches to Explorer, recreates only its own destroyed shelf window, exercises display/resume notification paths and checks each available monitor. It does not restart Explorer or change display/power settings. The capture helper temporarily minimizes/restores normal windows, shows a neutral child behind the actual shelf, checks physical hover/click and the runtime switch, then closes its windows and restores the pointer. Captures go to ignored `artifacts/phase-02/`. See the [release checklist](docs/releases/MANUAL_REGRESSION.md) for actual lifecycle and OS checks still required.

Capture locked/enabled shelf movement and all four edge stops with isolated inert demo data:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Capture-Movement.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Capture-Movement.ps1 -Desktop
```

The helper minimizes/restores normal windows, uses an owned neutral backdrop and restores the pointer. It checks default locking, the Fluent movement setting, edge reversal, mouse-up, relocking and enabled movement after restart. Evidence goes to ignored `artifacts/phase-08/movement/`. `-Baseline -ApplicationPath <previous-build.exe>` reproduces the old unrestricted preview drag without modifying user settings.

## Repository map

- `src/GameShelf.App/` – WPF shelf UI, preview and Windows desktop integration
- `src/GameShelf.Core/` – shared game model and library-source contract
- `src/GameShelf.Core/Discovery/` – neutral manifest readers, package reader contract and manual catalog
- `src/GameShelf.App/Discovery/` – Windows location/package adapters and library refresh controller
- `src/GameShelf.Core/Artwork/` – neutral artwork matching/selection contract
- `src/GameShelf.Core/Settings/` – neutral preferences, order/visibility and bounded atomic JSON storage
- `src/GameShelf.App/Artwork/` – shared artwork connection, automatic queue, validated cache, Windows credentials and picker
- `src/GameShelf.App/Launching/` – fresh local launch validation, repeat protection and isolated Windows dispatch
- `src/GameShelf.App/Settings/` – settings dialog and explicit startup/save coordination
- `src/GameShelf.App/Background/` – native tray, current-user logon entry and instance guard
- `tests/GameShelf.Core.SmokeTests/` – dependency-free core smoke test
- `tests/GameShelf.Discovery.SmokeTests/` – synthetic provider, aggregation, manual-storage and cancellation checks
- `tests/GameShelf.Artwork.SmokeTests/` – HTTP/bounds/error/cancellation, cache/offline, native credentials and picker checks
- `tests/GameShelf.Launching.SmokeTests/` – platform/identity/cancellation checks and owned native process creation
- `tests/GameShelf.Settings.SmokeTests/` – storage/recovery, preference projection, startup, instance and tray checks
- `tests/GameShelf.App.SmokeTests/` – Windows WPF animation, layout, focus and artwork checks
- `src/GameShelf.App/Hosting/` – isolated Explorer detection, native regions, monitor placement and lifecycle handling
- `tests/GameShelf.Hosting.SmokeTests/` – Windows native region/fallback checks and opt-in actual Explorer checks
- `scripts/Capture-Preview.ps1` – actual Windows desktop screenshots and interaction checks
- `scripts/Capture-Discovery.ps1` – fixture library screenshots and actual refresh/source-reporting checks
- `scripts/Capture-Artwork.ps1` – owned artwork fixtures and actual Windows picker/shelf screenshots
- `scripts/Capture-Launching.ps1` – missing synthetic target screenshots and actual click/Enter/Space error checks
- `scripts/Capture-Desktop.ps1` – actual Explorer-hosted screenshots, input and runtime-switch checks
- `scripts/Capture-Movement.ps1` – physical opt-in movement and work-area edge checks in preview/Explorer
- `scripts/Capture-Settings.ps1` – isolated settings/restart screenshots and actual tray menu actions
- `scripts/Capture-Widget.ps1` – desktop startup, ordinary-window coverage and fullscreen pause/resume checks
- `docs/REFERENCE.md` – visual contract, source measurements and comparison limits
- `docs/releases/` – portable use, release notes, notices and acceptance checklist with retained evidence links
- `AGENTS.md` – instructions for coding agents

## Design reference

- [Gaming Focused Desktop – r/desktops](https://www.reddit.com/r/desktops/s/z3bRaxvbXV)
- Author's description: built as a native desktop widget; sources Steam, Epic and Xbox; supports manual executables and SteamGridDB artwork.
- The **reference is the visual source of truth**. Demo and derived artwork do not establish final visual acceptance.

Read the [visual contract](docs/REFERENCE.md) and [remaining acceptance checks](docs/releases/MANUAL_REGRESSION.md) before changing behavior.


Dock Style offers **Separate** (default, existing detached finish) and **Connected** in Dock options. Connected ignores the saved bottom offset and tray shadow, removes the shadow and bottom border, squares the bottom corners and aligns the tray with the bottom work-area edge; the **Dock Background** selector applies in both styles (only geometry/shadow differ). Switching back restores the detached preferences. The separate tray shadow defaults off; enabling **Tray shadow** reveals an opacity slider and uses a reduced default opacity when first enabled. Neither style implements exact Explorer taskbar blur/transparency, border or third-party custom themes. Side/top taskbars and auto-hide taskbar seams are not accepted.

- [ ] Dock Style, tray shadow and Dock Background: recorded Linux/Windows builds (0 warnings/0 errors), Core persistence checks, focused Windows Settings/App background suites and the offscreen WPF harness now pass (see the [release checklist](docs/releases/MANUAL_REGRESSION.md#dock-background-selector-2026-12-19)); before/after actual Windows desktop screenshots for all eight materials in both styles over real wallpaper, conditional custom controls interactively, live Apply/Save/Cancel/reset/restart and legacy migration on the real desktop, shadow on/off/opacity, light/dark/accent/high-contrast changes (including a live high-contrast toggle with Settings open), DPI/magnification and secondary-monitor seams, pointer/hover animations over the real desktop, full interactive App smoke and Separate regression remain pending. No interactive desktop session was authorized for this change; offscreen/background results are not desktop screenshot acceptance.
- [ ] Dock Launch Animation: recorded Linux Release build (0 warnings/0 errors), Core and pure Dock smoke checks, focused Windows App (`--background --dock-only`) and Settings (`--background`) background suites from an isolated snapshot, and an uncommitted offscreen synthetic PNG harness (22 frames) now pass (see the [release checklist](docs/releases/MANUAL_REGRESSION.md#dock-launch-animation-2026-12-19)); before/after actual Windows desktop screenshots and per-kind visual/motion review in both Connected and Separated over real wallpaper, Settings selector/preview/replay visuals at real DPI/minimum window size, physical launches and feedback, magnification/hover/selection/menu interplay during animation, real simultaneous and failed launches, the 15-second watchdog end-to-end with a real/hung launcher, live reduced-motion and high-contrast toggles, DPI/multi-monitor seams, Explorer host/region behaviour during animation, real-game launches, and desktop idle/resource/performance measurement remain pending. The offscreen harness is synthetic/placeholder illustration, not desktop screenshot or visual acceptance. The preferences-review fixes described above (Aurora fullscreen completion, shared Follow-primary/unavailable-device handling, edited-only Dock color normalization, Shelf legacy-control removal, Reset restart wording, and in-place appearance/placement updates) likewise remain pending Windows acceptance; no Windows testing was run for this documentation update.
- [ ] Aurora Launch Animations (Liquid Morph + Dissolve): recorded Linux Release build (0 warnings/0 errors), `GameShelf.Core.SmokeTests`, pure `GameShelf.Dock.SmokeTests` (catalog/spec/palette/placement/timing/ignition physics/fallback/window-candidate checks), and source review of the WPF scene/window integration pass; Windows App/Settings background suites, actual desktop visual/motion review in both styles and taskbar positions, multi-monitor/DPI/high-contrast/reduced-motion, real launcher/game-window lifecycle, GPU fallback, and CPU/GPU/memory/frame/idle performance measurements remain pending because this environment has no Windows desktop/runtime (see the [release checklist](docs/releases/MANUAL_REGRESSION.md#aurora-launch-animations-2026-12-19)). No real-desktop visual or performance acceptance is claimed.
