# Game Shelf — Performance and Animation Optimization Plan

Status: **Phase 7 final review is in progress; independent source/evidence review, compiled diagnostic-build checks, all seven full Windows suites and six final capture helpers pass.** The native-region failure has reproduced with Win32 error 6 at 150% item size; fixed-region query controls and extended resource checks pass without establishing its cause. Eighteen original/Phase 1/current compositor captures now exist, but exact presentation/GPU timing and Phase 1 acceptance remain pending; see the 2026-10-15 blocker investigation in the release checklist. Phase 6 retains verified hidden-feedback/recovery fixes and matched Windows samples. No general idle CPU or memory gain is claimed. Phase 5 retains measured artwork refresh/allocation reductions. Phase 4's pointer candidate and Phase 3's region candidate retain targeted Windows validation; Phase 2 retains its profile-backed no-layout-rewrite decision. Phase 0's full profiling baseline, Phase 1's performance acceptance and Phase 7's final gates remain open, so overall performance acceptance is pending. This file is a temporary execution plan for implementation agents. **The last phase MUST remove this file from the repository after verified completion.** Do not delete it early.

## Objective

Minimize CPU, GPU/rendering, disk, allocation, and memory use of the resident Windows desktop shelf, especially at idle, without changing the physical DVD-case design or breaking desktop integration. Make hover animations smooth and responsive. Prefer targeted C#/.NET 10/WPF improvements over a rewrite; do not migrate to Rust, Tauri, Electron, or WinUI 3.

This is a **measurement-driven optimization project**. Source inspection identifies likely hot spots, not proved bottlenecks. Each change must beat or match the original under an equivalent workload. Skip/revert speculative changes that do not produce measurable benefit or that create visual/input regressions.

### Required reading and current contracts

Read before editing:
- **AGENTS.md**, **README.md**, **docs/REFERENCE.md**, **docs/releases/MANUAL_REGRESSION.md**.
- **src/GameShelf.App/Controls/GameCase.xaml(.cs)** and **ShelfMenu.xaml(.cs)**.
- **src/GameShelf.App/Views/ShelfView.xaml(.cs)**; **src/GameShelf.App/Presentation/GameCasePresentation.cs**, **ShelfMetrics.cs**.
- **src/GameShelf.App/Hosting/DesktopShelfWindow.cs**, **WindowsDesktopHost.cs**, **FullscreenActivityMonitor.cs**, **ExplorerDesktopSurface.cs**, **DesktopNative.cs**.
- **src/GameShelf.App/MainWindow.xaml.cs**, **Artwork/ArtworkCache.cs**, **Artwork/ArtworkImage.cs**, **Artwork/AutomaticArtworkQueue.cs**.
- **scripts/Test-Windows.ps1**, **scripts/Capture-Preview.ps1**, **scripts/Capture-Desktop.ps1**, **scripts/Capture-Widget.ps1**, **scripts/Capture-Settings.ps1**.

As inspected, the implementation:
- Animates **GameCase.Expansion** and **ShelfMenu.Expansion** over 240 ms with cubic ease-out. Their callbacks change **Width** and opacity on every animation update, causing layout work. They also set z-order repeatedly.
- Positions cases in an **ItemsControl** using a non-virtualizing horizontal **StackPanel**, inside a **ScrollViewer**.
- Has a transparent **DesktopShelfWindow** that subscribes to **LayoutUpdated**; **UpdateInputRegion** traverses interactive elements, builds pixel rectangles, compares a signature, and uses Win32 regions, including icon exclusions.
- Uses an active-interaction **50 ms DispatcherTimer** and repeated hit-testing in **ShelfView**; it stops when idle. Do not regress this into permanent polling.
- On **MainWindow.ReloadArtworkAsync**, loops through every visible game, loads artwork one by one, then calls **SetGames** on preview and desktop shelves. **SetGames** replaces the entire ItemsSource and recreates presentation objects. This is a potential I/O, allocation and focus/hover churn source.
- Already constrains image decode size, freezes WPF bitmaps, uses cancellation, pauses on fullscreen, and avoids idle library polling. Preserve these improvements.
- Shows temporary launch feedback (including pending spinner/track animations). Preserve its behavior and ensure infinite animations stop when no longer needed.

### Hard invariants — never trade these away for a benchmark

1. Original **50 × 430 DIP spine**, **294 × 430 DIP expanded cover**, **2 DIP gaps**, **240 ms cubic ease-out**, flat faces, stable bottom alignment, correct centered shelf geometry; sizes scale at **50%, 75%, 100%, 150%**. See docs/REFERENCE.md for current visual truth. No warped artwork or snapping/jumping neighbors.
2. Hover must reverse smoothly mid-flight, retain the 2-DIP seam allowance, avoid opening a neighbor beneath a stationary pointer, and support rapid sweeps. Keyboard focus and tab navigation must expand/reveal the correct case; accessibility/UIA names and bounds remain usable.
3. Desktop shelf stays behind ordinary windows and does not activate the preview/controller. Empty desktop, icons and taskbar receive their own clicks. Win32 region must follow actual rendered geometry, including during transitions and across DPI changes. Preserve click-through and Explorer recovery/fallback.
4. Fullscreen apps suspend/hide the shelf and avoid render work; resume correctly. No continuous idle timer, uncontrolled event hook, background artwork fetch, or network request. Offline default must stay offline.
5. Demo cases never launch games. Keep Steam/Epic/Xbox/manual launch validation, existing settings, user data format, artwork credentials, and tray/startup behavior unchanged.
6. Never add a heavy dependency or change to an unrelated module merely to improve a synthetic metric.

### Agent execution procedure

- Work on the **current branch**, consistent with AGENTS.md. Do not create a branch unless the user explicitly requests one.
- **Sequential dependency:** Phase 0 -> 1 -> 2 -> 3 -> 4 -> 5 -> 6 -> 7. Independent investigation/testing may run in parallel *within* a phase, but do not implement UI animation and native region changes concurrently: they share layout/coordinate assumptions.
- Assign a reviewer for each phase. An implementation agent changes only phase-scoped files; a reviewer independently verifies code, measurements and regressions before the next phase. Keep commits small and phase-specific.
- Before every phase: inspect latest code and rebase assumptions against it. Keep an external task checklist or work log if necessary; **do not create additional tracked plan files or TODO documents**.
- After each implementation phase: run **./scripts/Test-Windows.ps1** on Windows and the phase-specific interactive capture checks; record before/after measurements, hardware and source commit. Linux build agents may inspect/edit source but **must not** claim Windows desktop performance or interactive visual acceptance.
- Use a real interactive Windows 10/11 desktop to validate Explorer hosting. CI Windows compilation/smoke tests alone do not prove animations, visuals, icon click-through, frame pacing, or desktop lifecycle.
- Store raw profiling traces, generated screenshots and temporary fixtures under ignored **artifacts/performance/**; never commit personal library data, API keys, raw trace files, or third-party artwork. Record a small, redacted summary in the existing **docs/releases/MANUAL_REGRESSION.md**, not a new permanent plan.
- For a failed phase, document the blocker and keep that phase open, or revert the unsuccessful experiment and record why. Do not blindly carry a regression into the next phase.

## Common measurement protocol and gates

Phase 0 defines the *exact* repeatable process. Subsequent phases run it unchanged before and after their changes.

**Environment:** Release build, stable AC power mode, warmed caches; note Windows version/build, .NET runtime, CPU/GPU, screen resolution, DPI, display count, render tier, wallpaper/background conditions, commit SHA, and whether preview or Explorer-hosted. Avoid concurrent game launchers, updates, and unrelated processes. Keep application data in a fresh isolated temporary directory. Run the same scenario at least 3 times; publish median and worst/p95 where meaningful.

**Scenarios:**
- **Idle (60 s)**: demo preview and Explorer desktop mode, mouse away, no artwork fetching. Start collecting after a consistent warm-up (e.g., 10 s). Also idle with an ordinary window covering the shelf, and fullscreen suspension.
- **Interactions:** 30 repeated open/close hovers, rapid left/right hover sweep, mid-flight reversal, keyboard focus and menu hover, scrollbar where needed; measure frame pacing, layout counts and UI thread activity. No fake game should launch.
- **Catalog sizes:** 8 demo items; 50 and 200 **synthetic inert entries** in isolated perf/test fixture, if Phase 0 can make these cases reproducible safely. Do not inject synthetic games into real installed libraries or production settings. If fixture support is unavailable, mark these scenarios as pending rather than fabricate measurements.
- **Artwork:** no art, 50/200 locally-owned synthetic image fixtures, one-artwork replacement during visible hover, burst of replacements and canceled loads, offline cache restarts. Compare refresh latency and memory after operations.
- **Display:** actual 100% and 150% DPI when available; 50/75/100/150% item-size setting in preview and desktop. Include negative monitor origin/mixed DPI when hardware permits; mark unavailable configurations explicitly.

**Record numeric data:** normalized process CPU (% of whole system), private bytes/working set, managed allocation/GC where measurable, handle/GDI object counts, active timers/hooks, number and elapsed time of **UpdateInputRegion / SetWindowRgn / GetInteractiveBounds** calls, layout passes or time, artwork read/decode count, and frame interval / missed-frame indicators using a suitable WPF/ETW or presentation diagnostic method. Distinguish UI rendering callback frequency from actual presented frames. Save raw CSV/JSON locally and a concise source-revision comparison in the release checklist. Provide measurement commands and methodological limitations. Avoid adding continuous telemetry to production.

**Performance decisions:**
- Target effectively zero background work when fully idle. CPU values near zero require absolute comparisons; do not interpret tiny percentage ratios as meaningful.
- A candidate is accepted only if its targeted metric improves beyond run-to-run noise **without meaningful regressions** in idle CPU, memory, frame pacing, or behavior. A repeated >10% regression in a major metric warrants investigation/revert unless clearly outweighed and documented; this is a review trigger, not a substitute for analysis.
- Goals (not guarantees or unconditional release requirements): fewer full layout passes during hover, fewer expensive region recalculations/Win32 calls, smaller redundant artwork I/O and allocations, consistent 60 FPS-class smoothness where monitor/hardware permit. **Do not promise <100 MB** for arbitrary artwork libraries or declare a benchmark passed based on invented numbers.
- Geometry acceptance: use existing screenshot/capture measurements with the tolerances and known provisional values in **docs/REFERENCE.md**; preserve reference fidelity rather than changing dimensions to gain speed.

## Phase 0 — Baseline and benchmarking infrastructure

**Goal:** Know the real bottleneck before changing shelf behavior.

**Files:** existing **scripts/Capture-*.ps1**, **scripts/Test-Windows.ps1**, new reusable **scripts/Measure-Performance.ps1** if useful; optional test-only diagnostics in App/Hosting/Views; existing **docs/releases/MANUAL_REGRESSION.md**.

**Tasks:**
1. Check clean Windows Release restore/build and run all seven suites with **./scripts/Test-Windows.ps1**. Record commit and full environment.
2. Build a reproducible measuring command/script. Sample normalized CPU using CPU time deltas over wall time and logical processor count; record private bytes and working set from the correct GameShelf.App PID. Include warm-up, sample interval, duration, scenario, cancellation/cleanup, and raw CSV/JSON output. Explicitly distinguish idle vs interactions; do not run a timer in the shipped app for this.
3. For rendering/region diagnostics, add removable or opt-in counters around **GameCase.UpdateGeometry**, **ShelfMenu.UpdateGeometry**, **DesktopShelfWindow.UpdateInputRegion/ApplyRegion**, and **ShelfView.GetInteractiveBounds**. Count calls and total duration without allocating/logging on each frame. If using ETW, document reproducible capture and profiler permissions. Avoid instrumentation that materially changes measured behavior.
4. Run the common scenarios. Use **Capture-Preview.ps1** with **-CheckRapidHover** and **-CheckInteraction**, **Capture-Desktop.ps1**, and **Capture-Widget.ps1** (separate capture invocations as needed). Save visual baselines before edits. Ensure isolated demo settings.
5. Profile and rank UI layout, region work, shadows/rendering, image decode/rebinding, pointer reconciliation, and suspended/idle activity based on evidence. Mark any unsupported metric or absent physical test environment as **not measured**.

**Exit gate:** repeatable commands and raw samples exist, visual baselines are captured, bottlenecks are ranked, and smoke tests pass. No unverified performance claim. Reviewer approves the baseline protocol.

## Phase 1 — Low-risk animation overhead reductions

**Goal:** Remove unnecessary per-frame work **before** replacing animation architecture.

**Files:** **Controls/GameCase.xaml.cs**, **Controls/ShelfMenu.xaml.cs**, possibly **Presentation/ShelfMetrics.cs** and focused App smoke tests.

**Tasks:**
1. Measure how often **UpdateGeometry** runs and time spent arranging the row.
2. Set invariant geometry such as case height once, instead of assigning it every expansion frame. Update z-order/ContentPresenter z-order only when the required layer actually changes; avoid needless parent/visual tree traversal each frame.
3. Keep one animation clock per interaction, proper cancellation, completion cleanup and mid-flight reversal; do not leave completed animations holding onto stale references. Test opening/closing rapidly, suspend/reset, template reapplication, and focus scrolling.
4. Consider frozen/static reusable Freezables or easing objects *only* if profiler evidence supports the complexity. Preserve keyboard and launch-feedback effects.
5. Compare before/after CPU, allocation, layout, animation cadence, and capture output; revert any change with no benefit or behavior changes.

**Exit gate:** baseline geometry/timing match, mid-flight reversal and focus behave correctly, expected redundant operations are removed, targeted metric is not worse, seven smoke suites plus rapid-hover/desktop visual checks pass.

## Phase 2 — Animation layout/render prototype (conditional)

**Goal:** Reduce animation-induced WPF layout/render work without changing shelf appearance.

**Files:** **Controls/GameCase.xaml(.cs)**, **Controls/ShelfMenu.xaml(.cs)**, **Views/ShelfView.xaml(.cs)**, **Presentation/ShelfMetrics.cs**, relevant App/Hosting tests.

**Tasks:**
1. Profile **Width** animation's Measure/Arrange cost in 8/50/200-item scenarios. Establish whether this is material on real hardware. If not, keep the Phase 1 approach and record why this phase required no layout rewrite.
2. If material, prototype fixed-size cover visuals with **clipping and translations** (or an equivalent WPF arrangement model) that preserve actual physical width, neighbor movement, row centering, scrollbar extent, and hit targets. **Do not** simply apply ScaleTransform to a 50-DIP spine or stretch the cover to 294 DIP; that distorts artwork/text and loses width semantics.
3. Render transforms are not equivalent to layout bounds. Coordinate this with **DesktopShelfWindow.GetInteractiveBounds/Win32 input region** before enabling the prototype on the Explorer desktop. Test pointer-to-element ownership during *every* stage of an animation, not only its end states.
4. Avoid expanding the render surface or setting CacheMode=BitmapCache indiscriminately. If a double-layer visual is used, do not retain huge invisible bitmap surfaces.
5. Run A/B perf and screenshot checks at four item sizes, preview and Explorer modes, large libraries and both hover directions. Choose the variant with a demonstrated improvement and correct desktop input behavior; otherwise revert and preserve layout animation.

**Exit gate:** either an evidence-backed optimized implementation with pixel-aligned proportions and continuous input correctness, **or an explicitly recorded no-change decision** based on profiling. Smooth 240 ms transitions, full tests, no distorted faces or jumping shelf.

**Profile decision (2026-10-11):** The current Windows 11 profile did not justify a layout/render rewrite. See the Phase 2 results in `docs/releases/MANUAL_REGRESSION.md`. This conditional no-change decision does not close the still-pending Phase 0 or Phase 1 acceptance gates.

## Phase 3 — Desktop input-region computation

**Goal:** Reduce expensive layout-to-native-region work while retaining precise desktop click-through.

**Files:** **Hosting/DesktopShelfWindow.cs**, **Views/ShelfView.xaml(.cs)**, **Hosting/WindowsDesktopHost.cs**, **Hosting/DesktopNative.cs** only if strictly required; Hosting smoke tests.

**Tasks:**
1. Measure **LayoutUpdated -> UpdateInputRegion -> GetInteractiveBounds -> ApplyRegion** rates and durations separately in idle, hover and monitor/DPI changes. The current signature already avoids unchanged **SetWindowRgn** calls; do not mistake that for avoiding all expensive computation.
2. Cache stable visual/container references and transforms where safe, or use targeted invalidation / coalescing to avoid repeated visual-tree walks and identical rectangle computations. Ensure cache invalidation on ItemsSource changes, unload/reload, scroll, resize, DPI, monitor reparent, and active case animation.
3. Quantize input rectangles consistently to physical pixels; keep clipping to the visible viewport, padding around shadow/focus ring, and **desktop icon exclusion subtraction**. Native input regions must always cover visible interactive pixels without stealing icon/empty-desktop/taskbar clicks.
4. If coalescing work to the next render/dispatcher turn, ensure there is **no lagging or missed hit region** while cases expand/move. Reject arbitrary 100–300 ms throttles; do not temporarily use a single giant clickable region.
5. Keep region failure handling and preview fallback, native handle lifetime, Explorer restart/re-attachment, secondary monitor positioning and fullscreen suspension behavior. Avoid native GDI region leaks.
6. Compare event/call counts, CPU, hover success rate and desktop screenshots. Include real clicks on nearby desktop icons and ordinary windows, including during active hover.

**Exit gate:** region update work is measurably lower (or experiment reverted), no stale/corrupt hit regions at any tested scale, icons/desktop remain clickable, no GDI handle growth, all Hosting smoke tests and actual Windows desktop/widget capture checks pass.

**Candidate results (2026-10-11):** Opt-in Explorer-hosted comparisons at 8/50/200 inert entries show 52–54% fewer hover region computations and 83–93% less bounds time; unrelated layout computations fall from 60 to zero. Windows restore/Release build and all seven suites, native invalidation/GDI checks at four item sizes, primary/secondary desktop captures at 96 DPI, preview/widget captures and a physical icon click during expansion pass. The native Apply timing tradeoff and pending Windows 10, higher/mixed DPI, negative-origin monitors, frame pacing, lifecycle and earlier-phase gates are recorded in `docs/releases/MANUAL_REGRESSION.md`. This does not close full performance/release acceptance.

## Phase 4 — Pointer path, visual tree, and visual effects

**Goal:** Reduce work in frequent input callbacks and inexpensive per-case rendering.

**Files:** **Views/ShelfView.xaml(.cs)**, **Controls/GameCase.xaml(.cs)**, **Controls/ShelfMenu.xaml(.cs)**, App tests.

**Tasks:**
1. Measure **ReconcilePointer**, **FindCaseNearSeam**, **FindDescendantCase**, **InputHitTest**, and context menu navigation. The current 50 ms timer already stops when inactive; preserve that. Investigate cached case lookup and stop conditions only where verified safe for a stationary pointer, moving geometry and keyboard ownership.
2. Ensure cache and mapping invalidation when cases are rebound, virtualized (if ever), removed, reordered, or moved. Do not turn physical mouse movement into involuntary focus switching or remove the 2-DIP seam behavior.
3. A/B profile existing **DropShadowEffect** and transparent layered-window rendering. Test current effect, reduced-radius/frozen shared effect, and alternative lightweight borders/shadows. Preserve the original appearance unless a reviewer accepts the visual delta based on captures. Do not assume shadow caching helps; it may increase memory.
4. Keep keyboard navigation, right-click/context menu, launch-state animation, accessibility, dragging, and scrollbars working at every item scale.
5. Include rapid pointer sweeps and leave/re-enter actions. If reductions are noise-level, keep the original code and document the no-change decision.

**Exit gate:** interactions feel at least as responsive, no hover/focus/click regressions, there is a verified reduction in hot-path work (or a documented revert), and Windows capture checks + smoke tests pass.

**Candidate (2026-10-11):** Seam lookup reuses Phase 3's invalidated case identities and rejects points outside the current case row before transforming individual faces. Per-face transforms and the 2-DIP seam allowance stay current during animation/scrolling. Opt-in 8/50/200-case pointer/context-menu probes, shadow comparisons in both variant orders and new four-size lifecycle checks are implemented. Windows Release restore/build, all seven suites, four-size physical preview interaction, actual Explorer capture and fullscreen widget checks pass; all baseline/current comparison PNGs are byte-identical. Current shadows are retained after the profile. Measurement tradeoffs and pending acceptance are recorded in `docs/releases/MANUAL_REGRESSION.md`. Independent source review completed on 2026-10-13; GPU/presentation profiling and the broader OS/display matrix remain pending. These results preceded the Phase 5 candidate below.

## Phase 5 — Artwork refresh and memory allocation improvements

**Goal:** Stop repeatedly reloading/rebuilding the whole shelf for a single changed image.

**Files:** **MainWindow.xaml.cs**, **Artwork/ArtworkCache.cs**, **Artwork/AutomaticArtworkQueue.cs**, **Views/ShelfView.xaml(.cs)**, **Presentation/GameCasePresentation.cs**, **Artwork/ArtworkImage.cs** only if profiling justifies, Artwork/App tests.

**Tasks:**
1. Benchmark **MainWindow.ReloadArtworkAsync**, currently a serial **LoadAsync** for all _games followed by two **SetGames** operations. Measure I/O calls, bitmap decode count, allocations, UI refresh latency and hover/focus state disruption for 8/50/200 cases.
2. Design a **per-game artwork update** signal or changed-ID batching from both manual edits and **AutomaticArtworkQueue.ArtworkChanged**. Maintain a generation/cancellation guard so stale async results cannot replace newer selections. Batch bursts without imposing a permanent polling timer.
3. Keep stable case/view-model identity when only one cover/spine changes; notify only the affected bindings. Avoid rebuilding **ItemsSource**, losing focus/scroll/hover, or decoding unchanged cached content on every artwork update. Preserve normal full reset when the game catalog truly changes.
4. Carefully manage image ownership and memory. Prefer reusing **frozen** BitmapSources when safe; consider a bounded cache or loading only visible art **only if** memory profiles show a benefit. Keep present size/security limits, cache hash/integrity checks, atomic writes, and fallback for corrupt/missing art. Do not retain unlimited decoded textures.
5. Preserve launch-feedback state across image updates, preview and desktop consistency, settings/artwork editor behavior, offline operation and cancellation when a game disappears or an editor closes.
6. Test repeated refresh, reorder, remove/restore, manual art update, automatic multi-item completion, bad/huge images, cancellation, suspend/resume, and restart. Compare steady private bytes after 10+ full cycles; check no growing event subscriptions/BitmapSources.
7. Only if large-catalog data show a clear issue, evaluate virtualization with **ScrollViewer**/horizontal **StackPanel** constraints. This is a high-risk optional prototype; reject it if it breaks expanded-case geometry, keyboard focus, UIA or drag/scroll behavior.

**Exit gate:** same visual data and persistence, repeated single-art edits avoid broad redundant disk reads/rebuilds, no memory or native handle growth, unchanged/faster perceived update time, Artwork/App smoke tests and actual Windows captures pass.

**Candidate results (2026-10-13):** Changed-ID batching updates stable presentations in both shelves; per-ID versions, catalog generation and cancellation protect newer selections, removal, suspension and disposal. Identical verified cover/spine blobs share frozen pixels. At 200 inert cases, ten cached notifications fall from 7,136.97 to 130.37 ms median and 1,247.14 to 0.72 MB managed allocation, with 2,000 → 10 loads, 4,000 → 10 decodes and 20 → zero shelf resets. Thirty full cycles show bounded resource checkpoints. Windows Release restore/build and all seven suites, physical preview/Explorer comparisons, actual isolated editor fit/reset with stable case identities and fullscreen widget captures pass. Independent review supports retention. The widget helper now waits for native ownership before its unchanged checks after fixed-delay failures also reproduced on the baseline. Full methodology, screenshot differences and pending real-library/OS/DPI/idle/presentation acceptance are recorded in `docs/releases/MANUAL_REGRESSION.md`; overall performance acceptance remains open.

## Phase 6 — Idle/suspend lifecycle and final resource tuning

**Goal:** Ensure Game Shelf consumes as little as practical when no user action is occurring.

**Files:** **Hosting/FullscreenActivityMonitor.cs**, **Hosting/WindowsDesktopHost.cs**, **Background/TrayController.cs**, **Artwork/AutomaticArtworkQueue.cs**, **Views/ShelfView.xaml.cs**, **MainWindow.xaml.cs** as profiler findings justify.

**Tasks:**
1. Record process CPU, memory and active timers in demo idle, desktop idle, fully occluded, fullscreen suspended, no network and after resume. Verify event hooks are registered once and released on dispose. Distinguish intended resident tray service from active rendering.
2. Check that pointer polling, pending launch spinner/sweep, artwork workers, desktop refresh timers, feedback-clear timer and any new animation clocks all stop when appropriate. Fix only verified unexpected activity; do not add heartbeat polling or change the safety/validation rules.
3. Audit event subscriptions and CancellationTokenSource/disposal paths for repeated switch preview<->desktop, Explorer restart, monitor changes, artwork editor open/close, settings, and application exit.
4. Confirm no unnecessary artwork network requests on cold/offline startup and cached refresh. Background library scan should stay user-triggered (apart from existing intended startup behavior).
5. Capture before/after idle traces and repeat memory/handle leak checks. Do not reduce responsiveness by disabling necessary Explorer/fullscreen event handling.

**Exit gate:** no unexpected idle loop, no unbounded growth, reliable suspend/resume and recovery, no behavior regression, all Windows smoke and widget capture checks pass.

**Candidate results (2026-10-13/14):** Hidden/waiting preview feedback timers and animation clocks stop, unloaded previous shelves ignore late feedback, and obsolete recovery failures preserve newer desktop attachments. Controlled negative builds reproduce both regressions. Full Windows restore/Release build, all seven full suites, real Explorer recovery/resource checks and before/after preview/desktop/widget/launch captures pass at 96 DPI; nineteen of twenty image pairs are byte-identical, with six window-edge pixels differing in the launch error dialog. After the owner's interruption, monitor-aware background tooling preserves primary-display use and explicitly skips physical input/focus/dialog/drag acceptance. Twenty-four matched fresh-process secondary samples cover desktop/occluded/fullscreen/resumed, with median CPU near zero and 29 GDI objects throughout both builds; CPU/private-byte differences do not support a general idle gain. Eighteen primary and 54 secondary mode-switch cycles collect retired shelves and release native hooks/timers, with bounded finite checkpoints. Independent source/numeric review supports retaining the verified fixes without speculative tuning. Methodology, interrupted primary evidence and actual measurements are recorded in `docs/releases/MANUAL_REGRESSION.md`. Long-duration, network/GPU/presentation, real-game, Explorer restart/power/topology, Windows 10 and mixed-DPI acceptance remain pending; this does not close the exit gate's broader resource guarantee or overall release acceptance.

## Phase 7 — Independent final review, evidence, cleanup and PLAN DELETION (mandatory last phase)

**This is the final implementation phase. The plan file must NOT be left behind.**

**Tasks:**
1. Independent reviewer examines every phase's diff, rejected experiments, instrument removal, cancellation/thread correctness, caching invalidation and full list of hard invariants. Remove debugging-only code, temporary feature switches and unneeded build dependencies. Keep only genuinely useful, documented performance measurement tooling.
2. On an actual Windows desktop run **./scripts/Test-Windows.ps1** plus:
   - **./scripts/Capture-Preview.ps1 -CheckRapidHover -CheckInteraction -OutputDirectory artifacts/performance/final/preview**
   - **./scripts/Capture-Desktop.ps1 -OutputDirectory artifacts/performance/final/desktop**
   - **./scripts/Capture-Widget.ps1 -OutputDirectory artifacts/performance/final/widget**
   - **./scripts/Capture-Settings.ps1 -OutputDirectory artifacts/performance/final/settings**
   - Also run relevant artwork and launch capture helpers if the changed areas require them. These commands require a Release build and an interactive Windows session; record explicit limits if unavailable.
3. Rerun the **same Phase 0 benchmark protocol** at the same machine/settings. Provide a before/after table for CPU (idle/interaction), private memory, frame pacing, layout work, Win32 region calls, artwork read/decode count, and handles. Never invent missing numbers. Mark all untested Windows 10/mixed-DPI cases pending in the release checklist.
4. Compare idle/spine/hover/menu screenshots with the original references and regression checklist; run rapid reversal and native desktop-icon click-through tests. Require no significant functional or visual regression. If a gate fails, fix/revert and repeat rather than claiming completion.
5. Update **README.md** only where actual behavior or commands changed and append a concise **Performance optimization — results** section to **docs/releases/MANUAL_REGRESSION.md**: baseline/final commit IDs, environment, methodology, numeric results, accepted/reverted changes, Windows coverage, and remaining limitations. Do not create a replacement plan document.
6. Check **git diff --check**, tests, documentation paths and clean temporary outputs. Ensure **artifacts/performance/** stays ignored/untracked, no secrets/personal data, no untracked plan copies, no stale TODO documents from this project.
7. **After steps 1–6 pass, delete this exact tracked file from the current branch using git rm PERFORMANCE_OPTIMIZATION_PLAN.md, and commit the deletion as part of the final phase.** Verify **git ls-files PERFORMANCE_OPTIMIZATION_PLAN.md** returns nothing; verify no tracked references to this temporary plan remain and the working tree is clean. **Do not simply mark it DONE or archive it. It must be deleted.**
8. Final agent response: list actual changes, measured deltas, test commands/results, items still unverified, final commit SHA, and explicitly confirm that **PERFORMANCE_OPTIMIZATION_PLAN.md was deleted**. If any required acceptance gate is unfinished, **retain the plan and report the blocker**; do not delete it prematurely.

**Final definition of done:** measurable improvements supported by Windows evidence, visual and native hosting invariants intact, tests green, permanent factual results added to the existing release checklist, and this temporary plan file absent from the final repository tree.
