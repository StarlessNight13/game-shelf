# Game Shelf

Game Shelf is a Windows 10/11 desktop library for installed and manually added games. The default **Shelf** shows packed game-case spines that expand to front covers on hover. It sits behind ordinary windows on the Explorer desktop and can fall back to a normal preview window.

The opt-in **Dock** uses the same library, artwork, settings, and validated launch service. Demo cases are inert in both layouts.

- [Download and installation guide](docs/releases/PORTABLE.md)
- [Shelf visual reference](docs/REFERENCE.md)
- [Dock behavior and implementation record](docs/layout-modes/dock.md)
- [Windows release acceptance checklist](docs/releases/MANUAL_REGRESSION.md)

## Layouts

### Shelf (default)

The Shelf preserves the physical DVD-case layout: narrow, packed spines at rest and horizontal expansion to a front cover on hover. Settings control its display, size, and placement. Its design reference and current measurements are in [docs/REFERENCE.md](docs/REFERENCE.md).

### Dock (opt-in)

Choose **Settings → Appearance → Dock** to switch layouts. The current Dock is the **Surface-Tension Liquid Dock**, with Liquid Bleed covers and **Edge-Connected** or **Floating** placement. It supports seven hover animations (**Settings → Dock options → Hover animation**), keyboard navigation, scrolling, shared game actions, and launch and visibility animations. **Smart Auto-Hide** is optional and applies only to the desktop-hosted Dock. Shelf remains the default.

Dock running-game indicators have identity limits: some Steam/Epic protocol launches, already-running Store games, and protected or unreadable processes are not detected. See the [Dock record](docs/layout-modes/dock.md) and [acceptance checklist](docs/releases/MANUAL_REGRESSION.md) for details.

## Install and update

Download the per-user installer or portable ZIP from [GitHub Releases](https://github.com/StarlessNight13/game-shelf/releases). Both Windows x64 packages include the .NET runtime. Startup is off by default, and no service is installed. Packages are unsigned; SHA-256 sidecars can detect file corruption but do not authenticate the publisher.

**Settings → General** can check for a stable update when asked. Automatic download and restart are supported for the standard per-user installation; portable and nonstandard installations are updated manually. See the [installation guide](docs/releases/PORTABLE.md) for upgrades, rollback, and complete removal.

## First use

A fresh profile starts with inert demo cases. To show installed games, enable **Show installed games** in **Settings → Library & sources → Sources** and refresh the library. Game Shelf discovers local Steam and Epic games, some Xbox/Store/GDK games, and manually added executables. Protected or unregistered Store titles may not be discoverable.

- Click a game or focus it and press **Enter/Space** to request a launch.
- Right-click, press the context-menu key, or use **Shift+F10** for game actions.
- **Ctrl or Shift + click** opens [Game details](#game-details); a plain click launches.
- Choose **Preview mode** from the tray to use a normal window. If Explorer hosting fails, Game Shelf returns to preview and reports the reason.

Game Shelf rechecks local launch identities before dispatch. Artwork, provider metadata, and manifest launch commands are not executed. Manually added games must be local `.exe` files.

If a manual game or a chosen launch executable needs administrator rights, Windows shows its permission (UAC) prompt; choosing **No** cancels the launch. Game Shelf itself keeps running without administrator rights. Steam, Epic and Xbox/Store launchers handle their own prompts.

## Settings and artwork

Settings covers desktop/preview mode, optional logon startup, Shelf and Dock options, library sources, artwork, and appearance. Preference edits can be previewed, saved, or cancelled. Appearance selects the layout and shared game-title font and size; Dock options appear only while Dock is selected.

The **Artwork** page can connect to SteamGridDB with one shared key. If automatic fetching is enabled, confident matches can receive covers and derived spines. You can also choose local covers and spines, plus optional Dock hero and logo art. Selected artwork is cached for offline use. Use SteamGridDB only within your account permissions and its [API terms](https://www.steamgriddb.com/terms); community uploads do not grant rights to redistribute game artwork.

## Sounds

**Settings → General → Sound effects** is off by default. Turning it on adds a **Sounds** page with the original Game Shelf pack and twelve packs from [uisfx](https://github.com/romainsimon/uisfx), plus volume and a switch for each event: hover, launch, failed launch, menus, Game details, and Smart Auto-Hide showing or hiding the Dock.

Choose any bundled sound for an event to make the pack **Custom**; built-in packs never change. **Save as new pack…** keeps your version under its own name at once. Which pack is active still follows **Save** and **Cancel**. Your own audio files and pack import/export are not supported. Windows "N" editions need the Media Feature Pack for all packs except Game Shelf.

## Playtime

Playtime tracking is on by default and stores sessions locally. It recognizes manual games and games with a launch executable by process path, Steam games through Steam's running mark, and Xbox/Store games through their registered application ID. Epic games are tracked when a launch executable is set. Sessions shorter than one minute are not recorded, and sleep is excluded. Steam's locally stored total and last-played date can also be shown; Steam's total is not added to Game Shelf's recorded sessions.

Open **Play history…** from a game menu, or manage tracking and history in **Settings → Library & sources → Playtime**.

## Build and run from source

Use Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). This starts an inert demo in preview mode with a separate data folder:

```powershell
dotnet restore GameShelf.slnx
dotnet build GameShelf.slnx -c Release
dotnet run --project src/GameShelf.App -- --demo --preview --data-directory "$env:LOCALAPPDATA\GameShelf-Preview"
```

## Game details

**Ctrl or Shift + click** a game in Shelf or Dock to open its details. The panel can show notes, artwork, and playtime figures when available. Choose **Play history…** from the game menu to see recorded sessions. Details and sample/demo data do not establish visual acceptance.

## Validation and limitations

This README describes implemented behavior. Automated, background, and offscreen checks do not replace Windows acceptance. Final Shelf and Dock visual comparisons, real-game behavior, some monitor/DPI and Explorer lifecycle cases, and clean-machine packaging checks remain pending. The [release checklist](docs/releases/MANUAL_REGRESSION.md) records validation evidence and open checks; demo titles and placeholder artwork are not visual acceptance.
