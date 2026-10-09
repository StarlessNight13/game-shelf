# Game Shelf

A Windows desktop game shelf inspired by the physical DVD-case display in the [original Reddit post](https://www.reddit.com/r/desktops/s/z3bRaxvbXV).

**Goal:** closely reproduce the reference's slim, unselected game spines, expanding front covers, spacing, shelf and desktop placement. Do not replace the design with a conventional game grid.

## Current state

This repository starts with a **buildable preview scaffold**, not a finished desktop widget. The WPF preview has sample game cases and basic hover expansion. It does **not** scan installed games, launch programs, download covers, or attach itself to Explorer. Those features have planned phases.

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
```

The preview has a close button and a movable title bar. Clicks on demo cases display a placeholder message.

## Repository map

- `src/GameShelf.App/` – WPF preview UI and future Windows desktop integration
- `src/GameShelf.Core/` – shared game model and library-source contract
- `tests/GameShelf.Core.SmokeTests/` – dependency-free core smoke test
- `docs/IMPLEMENTATION_PLAN.md` – ordered phases, risks, acceptance checks and visual reference
- `AGENTS.md` – instructions for coding agents

## Design reference

- [Gaming Focused Desktop – r/desktops](https://www.reddit.com/r/desktops/s/z3bRaxvbXV)
- Author's description: built as a native desktop widget; sources Steam, Epic and Xbox; supports manual executables and SteamGridDB artwork.
- The **reference is the visual source of truth**. Mock artwork in the scaffold is deliberately temporary. Match the screenshot before adding enhancements.

See [the implementation plan](docs/IMPLEMENTATION_PLAN.md) before changing behavior.
