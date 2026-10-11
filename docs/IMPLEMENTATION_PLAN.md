# Game Shelf — implementation plan

**Status:** Phase 9 implements the user-approved central Settings/shared credential/automatic artwork follow-up, based on the now-merged Phase 8; see [Phase 9](phases/PHASE-09.md). Review and live-account acceptance remain pending. Phase 8 is the user-requested visual follow-up: move the toolbar into a shelf spine, fix fast-hover state, add per-game actions, apply Fluent UI controls bound opt-in shelf dragging, default to a desktop widget and pause its UI during fullscreen apps; see [Phase 8](phases/PHASE-08.md). Phase 7 preview packaging is merged with its remaining release gates open; see [Phase 7](phases/PHASE-07.md). No public release, clean-machine or final visual acceptance is claimed. [Phase 6 logon/tray acceptance](phases/PHASE-06.md), [Phase 5 real-game launches](phases/PHASE-05.md), [Phase 4 live artwork acceptance](phases/PHASE-04.md), [Phase 3 real-library coverage](phases/PHASE-03.md), [Phase 1 visual limitations](phases/PHASE-01.md) and [Phase 2 cross-version/lifecycle acceptance](phases/PHASE-02.md) remain open.
**Platform:** Windows 10/11, C# / .NET 10, WPF; Win32 interop isolated behind an interface.  
**Visual reference:** https://www.reddit.com/r/desktops/s/z3bRaxvbXV  
**Visual brief:** [REFERENCE.md](REFERENCE.md)

## Goal

Build a lightweight Windows desktop game shelf that **recreates the appearance and behavior of the linked Reddit post**. Games look like physical DVD cases standing in a line. A resting case is a slim spine; hover expands it to a cover. Click launches the selected game. Source libraries can include Steam, Epic, Xbox, and user-defined executables. The widget sits on the Windows desktop behind normal windows.

The reference's visual fidelity takes priority over additional features. Do not redesign it as a card grid, launcher dashboard, or dock.

## Ground rules

- Every implementation phase starts with a short, specific `docs/phases/PHASE-XX.md` before code changes. Include tasks, parallel-work boundaries, affected files, risks and acceptance checks.
- No phase is complete until its checks pass and screenshots or evidence are attached to its PR.
- Use sample data until scanning and launching are deliberately enabled. Label mocks as mocks.
- Isolate OS integration, external APIs, and game launch from the UI layer.
- Prefer no extra packages unless their purpose and maintenance risk are documented.
- Desktop embedding uses undocumented Explorer behavior on some Windows versions. Keep a safe normal-window fallback. Never modify Explorer's binaries or inject into processes.

## Baseline architecture

```text
GameShelf.slnx
  src/GameShelf.Core/
    Catalog/GameEntry.cs                 neutral record
    Catalog/IGameLibrarySource.cs        scan adapter contract
    Catalog/DemoGameLibrarySource.cs     safe placeholder data
  src/GameShelf.App/
    App.xaml                             WPF entry point
    MainWindow.xaml                      moveable visual prototype
    MainWindow.xaml.cs                   demo interactions only
  tests/GameShelf.Core.SmokeTests/       dependency-free checks
```

Planned extension (add during the corresponding phase, not immediately):

```text
src/GameShelf.App/
  Views/ShelfView.xaml
  ViewModels/ShelfViewModel.cs
  Services/IDesktopHost.cs
  Services/WindowsDesktopHost.cs
  Services/IGameLauncher.cs
src/GameShelf.Core/
  Catalog/SteamLibrarySource.cs
  Catalog/EpicLibrarySource.cs
  Catalog/XboxLibrarySource.cs
  Artwork/ISteamGridDbClient.cs
  Settings/ISettingsStore.cs
```

These planned paths are provisional. A phase owner can refine them in the phase plan.

## Phase 0 — Bootstrap and agent readiness (scaffold provided)

**Affected surfaces:** repository, WPF preview window, CI, tests, documentation.

- [x] Create root README and agent instructions.
- [x] Add .NET 10 solution, WPF app, independent core model, sample source and smoke test.
- [x] Provide normal-window shelf preview using mock DVD-style spines and hover expansion.
- [x] Add Windows GitHub Actions build and smoke-test workflow.
- [x] Confirm restore/build, core smoke check and visual launch on Windows 11 through WSL interop. Windows 10 remains untested; PR CI is recorded with Phase 1.
- [x] Capture an initial preview screenshot for comparison (see Phase 1 evidence).

**Exit checks:** Windows `dotnet restore`, `dotnet build -c Release`, smoke test, and manual preview launch pass. No demo clicks start processes. A known-issues list is created.

## Phase 1 — Match the reference appearance EXACTLY

**Affected surfaces:** WPF shelf view/templates, layout, animations, demo artwork, optional visual test harness.

- [ ] Measure the reference image. Record idle and expanded widths, height, gap, positioning, corner treatments, case depth, shadows, perspective if present, artwork crop, hover duration and easing.
- [x] Extract the shelf view and reusable case component from the scaffold without losing the preview.
- [ ] Reproduce idle spines, expanded front covers, adjacent-case displacement, layering and shelf rail.
- [x] Support mouse entry/exit without snapping, flicker, overlap errors or losing the hovered state during animation (Windows 11 at 100%, including stationary pointer and sweep checks).
- [x] Add local sample cover/spine loading with safe fallback placeholders; no third-party artwork is distributed.
- [ ] Compare real screenshots against the reference at identical viewport conditions. Measure and fix visible differences.
- [ ] Check 100%, 125% and 150% display scaling and keyboard focus states.

**Exit checks:** image comparisons for idle/hovered states attached to PR; layout matches reference within documented measurement tolerance; no clipped art or jerky movement; app can run with no network.

**Parallel work:** visual measurement/spec and reusable visual component tests can proceed together, but appearance changes need a single owner.

## Phase 2 — Reliable Windows desktop hosting

**Affected surfaces:** host window, Windows interop service, app lifecycle, multi-monitor behavior.

- [x] Define `IDesktopHost` with Desktop and Preview modes and a runtime switch.
- [x] Investigate Explorer's Progman/WorkerW surfaces; isolate undocumented detection and fail safely on unsupported hierarchies. No WorkerW creation requests.
- [x] Place the shelf **behind normal application windows** on the verified Windows 11 desktop, reserving icon areas and the taskbar work area. Cross-version coverage remains open.
- [x] Make click/hover work inside the intended shelf hit area; native regions and layered-window transparency leave empty space available to Explorer (Windows 11 at 100%).
- [ ] Handle Explorer restart, shell refresh, Win+D, monitor disconnect, taskbar movement, mixed DPI, sleep/resume and app exit.
- [x] If embedding fails, fall back to normal-window mode; bounded recovery stops after three attempts and creates no Explorer windows.

**Exit checks:** on Windows 10 and Windows 11, shelf behaves like part of the desktop, does not cover desktop icons unexpectedly, restores after Explorer restart, and cleans up its window handle on exit. Multi-monitor and DPI test evidence attached.

**Risk:** Explorer internals are not a stable Microsoft API. Maintain a documented compatibility matrix and fallback.

## Phase 3 — Installed-game discovery

**Affected surfaces:** game library adapters, aggregation logic, refresh UI, tests.

- [x] Steam: read modern/legacy library locations and app manifests; normalize title, installation state and provider-qualified ID. Actual Windows 11 Steam discovery verified.
- [x] Epic: read game-category `.item` manifests using common application data or explicit roots; installation paths can be relocated. Synthetic coverage passes; real Epic installation acceptance remains pending.
- [x] Xbox/Microsoft Store: research current-user package enumeration/AUMIDs; recognize readable GDK metadata and report limited coverage. No claim of exhaustive Xbox/Game Pass enumeration.
- [x] Manual: choose a local executable, verify its PE header and persist the explicit selection. Shortcuts are not supported in this phase.
- [x] Aggregate by exact provider-qualified IDs with deterministic ordering; retain distinct platforms/editions.
- [x] Background refresh/cancellation and per-provider diagnostics preserve other sources and the previous snapshot on cancel.
- [x] Synthetic fixtures cover Steam/Epic/GDK formats, empty/malformed libraries, bounds and manual persistence.

**Exit checks:** works with no games installed, with one source unavailable, and with multiple sources; stable ordering across restart; manual entries remain accessible.

**Acceptance pending:** real Epic and supported installed GDK games, Windows 10, manual file-picker workflow on a real game executable, and reviewer checklist acceptance. See [Phase 3 evidence and limitations](phases/PHASE-03.md). Implementation checkboxes do not mark the phase complete.

**Parallel work:** Steam/Epic/Xbox providers can run in parallel after the core ID/metadata and error contracts are agreed.

## Phase 4 — Artwork selection and cache

**Affected surfaces:** cover images, artwork-picker dialog, settings, HTTP client and cache.

- [x] Implement SteamGridDB lookup and explicit per-game cover selection using user-provided credentials. Live account/API acceptance remains pending.
- [x] Use static portrait PNG/JPEG covers with centered crop or persisted whole-image fit, without stretching; separate local spine overrides.
- [x] Cache images under current-user application data; replace, refresh remote cover and reset individual faces.
- [x] Use cancellation, size/dimension/time bounds, explicit rate-limit/errors and offline fallback.
- [x] Store API keys in Windows Credential Manager, separately from artwork JSON.
- [x] Document API terms and permissions; distribute only owned synthetic test images.

**Exit checks:** no network needed after cache warm-up; broken artwork cannot crash layout; override persists; key is never visible in logs.

**Acceptance pending:** live SteamGridDB account/API compatibility, Windows 10/scaling matrix and reviewer acceptance. Phase 4 remains in progress; see its plan for actual Windows evidence.

## Phase 5 — Launch actions and safety

**Affected surfaces:** click behavior, IGameLauncher, launch methods, error UI.

- [x] Implement platform-aware requests using documented, validated Steam/Epic protocol identities and registered Store/GDK AUMIDs. Real game launches remain pending.
- [x] For manual entries, revalidate the saved user-selected local executable and set its working directory separately. No arguments are passed; an argument editor remains unimplemented.
- [x] Ignore generic launch strings, manifest commands and artwork/remote metadata; re-read only the selected local provider before dispatch.
- [x] Suppress in-flight/two-second repeat launches and return actionable missing/incomplete/unavailable errors.
- [x] Preserve keyboard focus and route Enter/Space through the shared invocation handler; ignore held-key repeat. Optional open-library context actions are deferred.

**Exit checks:** launch test per platform on real Windows installation; invalid IDs and missing files are handled; preview/demo entries never start programs.

**Acceptance pending:** real Steam/Epic/GDK game launches, Windows 10/DPI matrix and reviewer acceptance. Demo records remain inert in both hosting modes; selecting Installed games deliberately enables launch requests. See the Phase 5 plan for test/evidence distinctions.

## Phase 6 — User settings and background behavior

**Affected surfaces:** settings UI, user preferences, system tray and lifecycle.

- [x] Persist order, hidden games, library/hosting preference, chosen monitor, shelf placement and startup option; retain separate cover overrides/manual executable stores. Process restart verified on Windows 11.
- [x] Use user-local application storage (`%LOCALAPPDATA%\GameShelf`) with bounded atomic saves, last-good backup, version checks and explicit reset preserving unreadable files.
- [x] Add a native tray menu for settings, refresh, preview mode, controls and full exit; duplicate launches restore the existing controller.
- [x] Implement explicit opt-in current-user logon registration without admin rights or a service. Actual Windows logon/reboot acceptance remains pending.
- [x] Keep background work event-driven; hidden refresh remains usable and no idle polling/continuous animation is added.

**Exit checks:** settings survive reboot, invalid file recovers safely, app exits fully from tray, no unexpected elevation or network activity.

**Acceptance pending:** actual logon/reboot, physical tray-icon activation, actual Explorer restart, Windows 10/DPI matrix and reviewer acceptance. Native menu callbacks, physical menu actions and `--logon` behavior are verified separately from real logon. See [Phase 6 evidence](phases/PHASE-06.md); this phase remains in progress.

## Phase 7 — Testing, packaging and release

**Affected surfaces:** builds, documentation, installer/distribution, release assets.

- [x] Run existing automated core/provider/settings/native integration suites through one fail-fast Windows runner; add extracted-package integrity/runtime/startup/restart checks.
- [x] Add Windows manual regression checklist for display scaling, multiple monitors, Explorer restarts, gaming launchers, startup and offline operation. Execution of the full matrix remains pending.
- [ ] Capture actual final screenshots matching the Reddit source.
- [x] Produce self-contained x64 portable preview ZIPs with provenance, checksums and bundled licenses/notices; retain tested CI artifacts. Public release and the final portable-vs-installer decision await clean-machine acceptance.
- [ ] Verify clean install/uninstall; preserve user settings only on request and avoid unwanted startup entries.
- [x] Document limitations, third-party notices, release notes, removal and rollback procedures. The owner's source-license decision remains a release gate.

**Exit checks:** fresh Windows machine can install, launch, use and uninstall the shelf; visual comparison passes; no critical lifecycle regressions.

## Sequence and owner handoff

Phase 8 is a focused follow-up on the existing shelf: a packed menu spine reveals Fluent controls on hover/focus, travels between preview and desktop hosts and preserves native input bounds. The launcher defaults to the Explorer desktop widget beneath ordinary windows; fullscreen apps pause its UI until coverage ends. Shelf dragging defaults off and stops at monitor work-area edges when enabled. Rapid pointer sweeps reconcile hover state; game clicks open explicit Play, metadata, artwork, ordering and reversible removal actions. Its [plan and acceptance evidence](phases/PHASE-08.md) retain all earlier open gates.

`Phase 0 -> Phase 1 -> Phase 2 -> Phase 3 -> Phase 4 -> Phase 5 -> Phase 6 -> Phase 7`

- Phase 8 is the current task, at the user's explicit request after Phase 7 PR #7 merged. Earlier phases' remaining acceptance is not waived or marked complete.
- After the data contracts exist, library providers can be split among agents.
- A reviewer must verify each phase's exit checks before dependent work starts.
- If the exact reference cannot be measured, flag that blocker and request a higher-resolution capture rather than inventing proportions.

## Non-goals for the initial release

- Cloud accounts or cloud sync.
- A separate always-on backend.
- Running as administrator.
- Overlaying full-screen games.
- Replacing the Windows shell or modifying Explorer binaries.
- Feature additions that alter the requested design without approval.
