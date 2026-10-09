# Game Shelf

A Windows desktop game shelf inspired by the physical DVD-case display in the [original Reddit post](https://www.reddit.com/r/desktops/s/z3bRaxvbXV).

**Goal:** closely reproduce the reference's slim, unselected game spines, expanding front covers, spacing, shelf and desktop placement. Do not replace the design with a conventional game grid.

## Current state

**Phase 3 is in progress.** Opt-in installed-library discovery reads Steam/Epic manifests, recognizes a limited subset of Xbox/Store GDK packages, and retains explicitly selected local executables. Refresh runs in the background, can be cancelled and reports each source separately. See the [Phase 3 plan, coverage and Windows evidence](docs/phases/PHASE-03.md).

The default is still a normal, movable demo preview. The opt-in [desktop host](docs/phases/PHASE-02.md) has been checked on Windows 11 at 100% scaling; Windows 10, actual mixed DPI, Explorer restart and other lifecycle acceptance remain pending. Artwork is still placeholder graphics, and [Phase 1 visual acceptance](docs/phases/PHASE-01.md) is open. Cases do **not** launch games, and no covers are downloaded.

## Requirements

- Windows 10/11
- .NET 10 SDK
- Optional: Visual Studio with .NET desktop development support

## Quick start

```powershell
dotnet restore GameShelf.slnx
dotnet build GameShelf.slnx -c Debug
dotnet run --project src/GameShelf.App
```

Run checks:

```powershell
dotnet run --project tests/GameShelf.Core.SmokeTests -c Release
dotnet run --project tests/GameShelf.Discovery.SmokeTests -c Release
dotnet run --project tests/GameShelf.App.SmokeTests -c Release
dotnet run --project tests/GameShelf.Hosting.SmokeTests -c Release
```

The preview opens near the bottom center of the primary monitor's work area. Drag its title label to move it, use Tab to focus cases, and press Escape or the close button to exit. Clicking a demo case or pressing Enter/Space displays a preview message.

Choose **Installed games** in the library picker, or start with:

```powershell
dotnet run --project src/GameShelf.App -- --installed
```

**Refresh** rescans local sources; **Cancel** keeps the previous library. **Sources** shows counts, errors and coverage limits. Empty installed libraries stay empty. **Add .exe** verifies the header of a user-selected local executable and saves its entry to `%LOCALAPPDATA%\GameShelf\manual-games.json` using atomic replacement. Missing manual targets remain listed; corrupt storage is reported and preserved. Shortcuts, script files, DLLs and network paths are not accepted. No selected file is executed.

Steam roots come from current-user/machine registry views; extra libraries come from `libraryfolders.vdf`. Epic data comes from the Windows common-application-data location, while individual game installations can be elsewhere. To override discovery locations (repeat either option for multiple roots):

```powershell
dotnet run --project src/GameShelf.App -- --installed --steam-root "D:\Steam" --epic-manifests "D:\EpicData\Manifests"
```

Steam manifests may include tools. Epic requires game-category metadata and excludes identifiable DLC/engine entries. Xbox/Store coverage is limited to current-user registered packages with readable `MicrosoftGame.config` and matching application IDs; legacy/protected/unregistered Game Pass games may be absent. No elevation or package permission changes are requested. See the phase plan for format and real-machine coverage. Discovery records are inert metadata, separate from future launching.

Choose **Use desktop** to attach the shelf to Explorer, or start there explicitly:

```powershell
dotnet run --project src/GameShelf.App -- --desktop --monitor 0
```

Monitor indices start at zero; the primary monitor is first. The monitor picker can move the desktop shelf at runtime. The normal control window remains available through the taskbar for **Use preview** or exit; it is not a tray application. If attachment or bounded recovery fails, it displays the reason and returns to Preview. Desktop icons take priority where they overlap the shelf, which can trim a case's visible artwork. No Explorer windows are created or hidden by the product.

Optional offline sample artwork (use only images you have permission to use):

```powershell
dotnet run --project src/GameShelf.App -- --sample-artwork "C:\GameShelfSamples"
```

For each demo ID (`demo-01` through `demo-08`), name files `demo-01.cover.png` and `demo-01.spine.png` (JPEG `.jpg` also supported). Cover and spine art are independent and fill their face with a centered crop, preserving aspect ratio. Missing, corrupt, oversized or inaccessible files use the marked demo fallback. No sample artwork is distributed.

The WPF smoke check opens a temporary Windows window. To capture actual desktop idle/hover/focus states and check mouse interactions:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Capture-Preview.ps1 -CheckInteraction
```

Captures go to ignored `artifacts/phase-01/`. The script temporarily brings its preview forward over a neutral Windows backdrop, then closes both and restores the pointer. Run it at each actual Windows display scaling setting; it records the observed DPI.

Capture the installed-library UI using synthetic Steam/Epic manifests and check actual Refresh/Sources controls:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Capture-Discovery.ps1
dotnet run --project tests/GameShelf.App.SmokeTests -c Release -- --local-discovery
```

Discovery captures go to ignored `artifacts/phase-03/`. Temporary fixture files are deleted. The optional native probe reads current local libraries and tests cancellation of the fixed Store-package helper; its output contains counts rather than private paths/titles.

Check desktop hosting on an interactive Windows session:

```powershell
dotnet run --project tests/GameShelf.Hosting.SmokeTests -c Release -- --desktop
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Capture-Desktop.ps1
```

Without `--desktop`, the hosting check verifies native regions, icon exclusions and forced-failure fallback without requiring Explorer (also run in CI). The interactive check additionally attaches to Explorer, recreates only its own destroyed shelf window, exercises display/resume notification paths and checks each available monitor. It does not restart Explorer or change display/power settings. The capture helper temporarily minimizes/restores normal windows, shows a neutral child behind the actual shelf, checks physical hover/click and the runtime switch, then closes its windows and restores the pointer. Captures go to ignored `artifacts/phase-02/`. See the phase plan for actual lifecycle and OS checks still required.

## Repository map

- `src/GameShelf.App/` – WPF preview UI and future Windows desktop integration
- `src/GameShelf.Core/` – shared game model and library-source contract
- `src/GameShelf.Core/Discovery/` – neutral manifest readers, package reader contract and manual catalog
- `src/GameShelf.App/Discovery/` – Windows location/package adapters and library refresh controller
- `tests/GameShelf.Core.SmokeTests/` – dependency-free core smoke test
- `tests/GameShelf.Discovery.SmokeTests/` – synthetic provider, aggregation, manual-storage and cancellation checks
- `tests/GameShelf.App.SmokeTests/` – Windows WPF animation, layout, focus and artwork checks
- `src/GameShelf.App/Hosting/` – isolated Explorer detection, native regions, monitor placement and lifecycle handling
- `tests/GameShelf.Hosting.SmokeTests/` – Windows native region/fallback checks and opt-in actual Explorer checks
- `scripts/Capture-Preview.ps1` – actual Windows desktop screenshots and interaction checks
- `scripts/Capture-Discovery.ps1` – fixture library screenshots and actual refresh/source-reporting checks
- `scripts/Capture-Desktop.ps1` – actual Explorer-hosted screenshots, input and runtime-switch checks
- `docs/IMPLEMENTATION_PLAN.md` – ordered phases, risks, acceptance checks and visual reference
- `AGENTS.md` – instructions for coding agents

## Design reference

- [Gaming Focused Desktop – r/desktops](https://www.reddit.com/r/desktops/s/z3bRaxvbXV)
- Author's description: built as a native desktop widget; sources Steam, Epic and Xbox; supports manual executables and SteamGridDB artwork.
- The **reference is the visual source of truth**. Mock artwork in the scaffold is deliberately temporary. Match the screenshot before adding enhancements.

See [the implementation plan](docs/IMPLEMENTATION_PLAN.md) before changing behavior.
