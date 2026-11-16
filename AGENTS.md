# Agent instructions

Read `README.md`, `docs/REFERENCE.md`, and `docs/releases/MANUAL_REGRESSION.md` before editing code.

## Non-negotiable scope

- Target **Windows 10/11** using **C# / .NET 10 / WPF**, with Win32 interoperability only when needed.
- The [Reddit post](https://www.reddit.com/r/desktops/s/z3bRaxvbXV) is the visual source of truth **for the existing Shelf layout only**. Preserve it exactly as the default layout; do not replace it with ordinary tiles, a grid, a taskbar dock, or a dashboard. **Alternative opt-in layouts** (Action Bubble, Dock, Carousel) have separate requirements and references in [docs/layout-modes/README.md](docs/layout-modes/README.md). They must not alter the default Shelf experience.
- In **Shelf mode**, preserve narrow, packed *spines* at rest and smooth expansion to the *front cover* on hover. Reproduce proportions, spacing, shadows, alignment, animation and desktop positioning after checking the reference image. For other modes, use their mode-specific references; share discovery, launch validation, hosting and settings infrastructure.
- Describe only implemented behavior and distinguish recorded validation from pending acceptance. Demo cases remain inert in both preview and desktop modes.
- Treat the demo titles, sample colors and fake cover graphics as placeholders only. Do not present them as visual acceptance.
- Never embed an API key, token, private file path, or third-party artwork without an appropriate right to redistribute.
- Keep untrusted game metadata separate from process launching. Do not execute arbitrary strings from artwork or metadata providers.

## Work procedure

1. Inspect the current implementation, contracts, known limitations and prior commits.
2. **Use the current branch. Create a new branch only when the user explicitly asks.**
3. Keep changes small and focused. Describe implementation plans in the conversation when useful; create separate plan files only when requested.
4. For code changes, run `dotnet restore GameShelf.slnx`, `dotnet build GameShelf.slnx -c Release`, and `dotnet run --project tests/GameShelf.Core.SmokeTests -c Release` on Windows, plus the relevant suites in `scripts/Test-Windows.ps1`. For documentation-only changes, check links and the diff.
5. For changes to visuals or shell attachment, also collect before/after screenshots on the actual Windows desktop. Compare them with the reference and record differences; CI compilation alone is not enough.
6. Update current behavior and limitations in the existing README, reference or release checklist as appropriate. Do not mark a feature complete if only its interface or mock exists.
7. Record evidence and review against `docs/releases/MANUAL_REGRESSION.md`; keep untested acceptance items pending.

## Module boundaries

- `GameShelf.Core`: no dependency on WPF, shell APIs, UI brushes, or launchers. Contracts and neutral game records.
- `GameShelf.App`: visual UI, interaction and Windows integration, with separate discovery, artwork, hosting, launching, settings and background services. Alternative layouts are distinct views selected by saved settings; do not fork library discovery or bypass launch validation. Avoid adding platform scanning into XAML code-behind.
- `tests/`: fast independent contract checks; add proper unit/integration tests as code grows.
- Add game discovery providers behind `IGameLibrarySource`; do not tie the UI to Steam/Epic/Xbox implementation details.

## Current implementation

Use the README for current capabilities and the release checklist for remaining acceptance. Extend the existing shelf and service boundaries; preserve the physical DVD-case **Shelf mode** and safe preview fallback. Action Bubble is implemented as an opt-in layout but is not yet accepted on a real Windows desktop; Dock and Carousel remain planned. Every alternative mode must stay opt-in. Placeholder artwork, synthetic tests and developer-host package checks do not establish final visual, real-game or clean-machine acceptance.
