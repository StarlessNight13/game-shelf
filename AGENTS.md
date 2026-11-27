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
4. Select validation using the focused testing policy below. Run only checks relevant to the changed behavior and its consumers; do not run every suite by default. For documentation-only changes, check changed links and the diff.
5. Changes to visuals or shell attachment require before/after actual Windows desktop screenshots for acceptance, compared with the reference with differences recorded. Collect these only during an explicitly authorized interactive test session; otherwise leave visual/shell acceptance pending. CI compilation alone is not enough.
6. Update current behavior and limitations in the existing README, reference or release checklist as appropriate. Do not mark a feature complete if only its interface or mock exists.
7. Record evidence and review against `docs/releases/MANUAL_REGRESSION.md`; keep untested acceptance items pending.

## Focused testing policy

Keep the user's PC usable during development. A request to implement or fix something does **not** authorize taking over the interactive desktop for testing.

- Before testing, briefly state which checks apply and why. Inspect suite entry points and flags rather than assuming a smoke test is noninteractive.
- For code changes, run `dotnet restore GameShelf.slnx` and `dotnet build GameShelf.slnx -c Release` on Windows when available, then select the relevant suites below. Restore/build once per validation pass; use `--no-build --no-restore` for subsequent test runs against that build. Rebuild after code changes.
- Do not run the full `scripts/Test-Windows.ps1` runner by default. Expand coverage only for affected consumers, cross-cutting changes, failures or an explicit full-regression request. Do not repeat passing checks unless new changes or evidence justify it.
- Do not automatically run tests or capture helpers that move the pointer, send physical input, activate windows/dialogs, minimize user windows, change foreground focus, restart Explorer or change display/power settings. Run these only when the user explicitly authorizes an interactive desktop test session. A request for full regression still needs to clearly authorize desktop disruption. If authorization is absent, finish safe work and report the specific pending checks; do not repeatedly ask for permission.
- Prefer existing noninteractive subsets. App, Artwork and Settings suites support `--background` without requiring a second monitor. Hosting background checks require a secondary display (`--background --monitor 1`); do not assume one exists or fall back to interactive checks. The shared runner's `-Background` mode also requires a secondary display.
- Use isolated temporary settings/artwork and inert or owned fixtures. Do not launch the user's games or modify their normal settings/startup state for routine validation.
- If Windows or a needed noninteractive subset is unavailable, record the check as not run and why. Do not weaken assertions or claim acceptance from source review alone. A missing safe subset can be reported as follow-up work.

Choose suites by the actual behavior changed, including affected consumers:

| Change | Relevant validation |
| --- | --- |
| Documentation/instructions only | Changed links and `git diff --check`; no application build, launch or desktop capture |
| Core records/contracts | `GameShelf.Core.SmokeTests`, plus suites consuming changed contracts |
| Library discovery/provider parsing | `GameShelf.Discovery.SmokeTests`; Launching if launch identities/validation inputs change |
| Launch validation/process dispatch | `GameShelf.Launching.SmokeTests` (owned subprocess fixture); physical launch feedback stays pending unless authorized |
| Artwork HTTP/cache/matching/jobs | `GameShelf.Artwork.SmokeTests --background`; dialog/picker checks only in an authorized session |
| Settings/storage/startup coordination | `GameShelf.Settings.SmokeTests --background`; affected App contracts as needed; dialogs only in an authorized session |
| Layout/XAML/interaction | `GameShelf.App.SmokeTests --background` for covered contracts; relevant interaction/captures remain pending until authorized |
| Explorer hosting/native regions/lifecycle | Hosting background subset only with an available secondary display; relevant actual-desktop checks remain pending until authorized |
| Packaging/installer/release scripts | Relevant script/integrity checks, e.g. `Test-Portable.ps1 -VerifyOnly`; app startup/installer exercise only in a suitable authorized environment |

Suite names above refer to projects under `tests/`. Pass program flags after `--`, for example:

```powershell
dotnet run --project tests/GameShelf.Settings.SmokeTests -c Release --no-build --no-restore -- --background
```

In the handoff, state checks passed, failures, and relevant checks not run (with reasons). Keep skipped physical-input, screenshot, real-game and hardware acceptance pending in the release checklist; background success is not full interactive acceptance.

## Module boundaries

- `GameShelf.Core`: no dependency on WPF, shell APIs, UI brushes, or launchers. Contracts and neutral game records.
- `GameShelf.App`: visual UI, interaction and Windows integration, with separate discovery, artwork, hosting, launching, settings and background services. Alternative layouts are distinct views selected by saved settings; do not fork library discovery or bypass launch validation. Avoid adding platform scanning into XAML code-behind.
- `tests/`: fast independent contract checks; add proper unit/integration tests as code grows.
- Add game discovery providers behind `IGameLibrarySource`; do not tie the UI to Steam/Epic/Xbox implementation details.

## Current implementation

Use the README for current capabilities and the release checklist for remaining acceptance. Extend the existing shelf and service boundaries; preserve the physical DVD-case **Shelf mode** and safe preview fallback. Action Bubble is implemented as an opt-in layout but is not yet accepted on a real Windows desktop; Dock and Carousel remain planned. Every alternative mode must stay opt-in. Placeholder artwork, synthetic tests and developer-host package checks do not establish final visual, real-game or clean-machine acceptance.
