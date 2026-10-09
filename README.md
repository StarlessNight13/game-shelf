# Game Shelf

A Windows desktop game shelf inspired by the physical DVD-case display in the [original Reddit post](https://www.reddit.com/r/desktops/s/z3bRaxvbXV).

**Goal:** closely reproduce the reference's slim, unselected game spines, expanding front covers, spacing, shelf and desktop placement. Do not replace the design with a conventional game grid.

## Current state

**Phase 1 is in progress.** The WPF preview has packed DVD-style spines, animated cover expansion and keyboard focus, using geometry measured from the reference video. Demo colors and titles are placeholders; exact visual acceptance, 125%/150% display checks and review remain pending. See the [Phase 1 plan and Windows captures](docs/phases/PHASE-01.md).

This is a normal, movable preview window. It does **not** scan installed games, launch programs, download covers, or attach itself to Explorer. Those features have planned phases.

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
dotnet run --project tests/GameShelf.App.SmokeTests -c Release
```

The preview opens near the bottom center of the primary monitor's work area. Drag its title bar to move it, use Tab to focus cases, and press Escape or the close button to exit. Clicking a demo case or pressing Enter/Space displays a preview message.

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

## Repository map

- `src/GameShelf.App/` – WPF preview UI and future Windows desktop integration
- `src/GameShelf.Core/` – shared game model and library-source contract
- `tests/GameShelf.Core.SmokeTests/` – dependency-free core smoke test
- `tests/GameShelf.App.SmokeTests/` – Windows WPF animation, layout, focus and artwork checks
- `scripts/Capture-Preview.ps1` – actual Windows desktop screenshots and interaction checks
- `docs/IMPLEMENTATION_PLAN.md` – ordered phases, risks, acceptance checks and visual reference
- `AGENTS.md` – instructions for coding agents

## Design reference

- [Gaming Focused Desktop – r/desktops](https://www.reddit.com/r/desktops/s/z3bRaxvbXV)
- Author's description: built as a native desktop widget; sources Steam, Epic and Xbox; supports manual executables and SteamGridDB artwork.
- The **reference is the visual source of truth**. Mock artwork in the scaffold is deliberately temporary. Match the screenshot before adding enhancements.

See [the implementation plan](docs/IMPLEMENTATION_PLAN.md) before changing behavior.
