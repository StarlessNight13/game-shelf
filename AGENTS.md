# Agent instructions

Read `README.md`, `docs/REFERENCE.md`, and `docs/IMPLEMENTATION_PLAN.md` before editing code.

## Non-negotiable scope

- Target **Windows 10/11** using **C# / .NET 10 / WPF**, with Win32 interoperability only when needed.
- The [Reddit post](https://www.reddit.com/r/desktops/s/z3bRaxvbXV) is the visual source of truth. Recreate the physical DVD-case shelf. Do **not** substitute ordinary tiles, a grid, a taskbar dock, or a modern dashboard.
- Preserve narrow, packed *spines* at rest and smooth expansion to the *front cover* on hover. Reproduce proportions, spacing, shadows, alignment, animation and desktop positioning after checking the reference image.
- The scaffold is a normal preview window. Do not claim that it is attached to the Windows desktop, detects games, or launches them.
- Treat the demo titles, sample colors and fake cover graphics as placeholders only. Do not present them as visual acceptance.
- Never embed an API key, token, private file path, or third-party artwork without an appropriate right to redistribute.
- Keep untrusted game metadata separate from process launching. Do not execute arbitrary strings from artwork or metadata providers.

## Work procedure

1. Inspect the current phase, contracts, and prior commits.
2. Create a **small phase-specific plan** before implementing that phase. Put it in `docs/phases/PHASE-XX.md`; include affected files, tests, risks and rollback.
3. Work on a feature branch. Keep changes small and focused, with one reviewer-ready PR per phase.
4. Run `dotnet restore GameShelf.slnx`, `dotnet build GameShelf.slnx -c Release`, and `dotnet run --project tests/GameShelf.Core.SmokeTests -c Release` on Windows.
5. For changes to visuals or shell attachment, also collect before/after screenshots on the actual Windows desktop. Compare them with the reference and record differences; CI compilation alone is not enough.
6. Update phase status and limitations in the plan. Do not mark a feature complete if only its interface or mock exists.
7. Obtain review against the acceptance checklist before starting the next dependent phase.

## Module boundaries

- `GameShelf.Core`: no dependency on WPF, shell APIs, UI brushes, or launchers. Contracts and neutral game records.
- `GameShelf.App`: visual UI, interaction, Windows integration (future). Avoid adding platform scanning into XAML code-behind.
- `tests/`: fast independent contract checks; add proper unit/integration tests as code grows.
- Add game discovery providers behind `IGameLibrarySource`; do not tie the UI to Steam/Epic/Xbox implementation details.

## Scope at repository initialization

- Present: solution, core game model, sample source, WPF preview with DVD-spine hover prototype, CI build and smoke check.
- Absent: accurate artwork, real desktop attachment, installed-game discovery, SteamGridDB client, production launcher, settings persistence and installer.
- Agents should start with **Phase 1: Visual fidelity**, not rewrite the scaffold.
