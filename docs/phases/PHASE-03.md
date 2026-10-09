# Phase 3 — Installed-game discovery

**Status:** In progress; discovery baseline implemented and verified on Windows 11 at 100%. Real Epic/GDK game coverage, Windows 10 and checklist review remain pending.
**Branch:** `phase-03/installed-game-discovery`
**Baseline:** `7c9d5ed` (merged Phase 2 PR #2).

The user explicitly requested Phase 3 after Phase 2 was merged. Phase 1 visual acceptance and Phase 2's Windows 10, mixed-DPI and real lifecycle checks remain open; this work does not mark them complete.

## Small implementation plan

1. Extend the neutral catalog with installation metadata and per-provider diagnostics. Preserve the sample source contract and inert launch behavior. Aggregate by provider-qualified identity, with deterministic ordering, cancellation and independent provider failures.
2. Add bounded Steam KeyValues and Epic `.item` readers, accepting injectable roots for fixtures. Resolve Windows Steam roots through registry views and Epic data through the system's common-application-data location, with explicit folder overrides. Do not read launcher credentials or execute manifest launch strings.
3. Enumerate current-user Store packages through Microsoft's documented `Get-AppxPackage` command in a fixed, bounded, cancellable Windows helper. Recognize readable GDK `MicrosoftGame.config` files and correlate executable IDs with registered application IDs. Report limited coverage, inaccessible packages and unsupported Xbox/Game Pass formats; do not label every Store application as a game.
4. Let users explicitly switch from demo data to their installed library, refresh/cancel, inspect provider results and select a local `.exe`. Persist only manual entries in user-local storage so refresh/restart preserves them; broader settings stay in Phase 6. Verify executable structure without running it. Keep placeholder artwork clearly marked and cases inert.
5. Verify empty/malformed/mixed libraries, stable IDs/order, duplicate handling, traversal/bounds, provider failure/cancellation and manual persistence using synthetic fixtures. Run required native Windows restore/Release build/core checks plus WPF/hosting/discovery checks. Capture before/after Windows preview states and record reference differences.
6. Update status, limitations and evidence, then prepare one Phase 3 PR. Obtain checklist review before dependent Phase 4 work.

**Affected files:** Core catalog/discovery parsers and manual-entry store; app `Discovery/` Windows adapters and library controller; main-window library controls, placeholder labels and desktop data refresh; discovery fixtures/checks, solution/CI, capture helper, README and phase documentation.

**Ownership:** One owner; sequential contract, provider, UI and verification work. No delegated agents.

## Acceptance checklist

- [x] Native Windows solution restore/Release build and core/WPF/hosting/discovery checks pass.
- [x] Steam multi-library modern/legacy VDF, installed/incomplete/missing states and malformed manifests checked.
- [x] Epic relocated installations, game/DLC filtering, incomplete states and malformed manifests checked with synthetic fixtures. Real Epic acceptance remains pending.
- [x] Xbox supported-package fixture and actual current-user enumeration checked; unavailable/limited coverage reported. No real supported GDK game is installed on this host.
- [x] One unavailable/malformed source preserves other providers; empty library stays empty without silently inserting demos.
- [x] Provider-qualified IDs, reliable deduplication and deterministic ordering checked across fresh scans and actual UI refresh.
- [x] Refresh runs away from the dispatcher; cancellation/superseded results cannot replace the previous/newer snapshot. Native helper cancellation passes; disposal cancels pending work.
- [x] Explicit executable-selection service verifies PE headers and retains entries across fresh store instances, including missing targets and corrupt storage. Actual game file-picker acceptance remains pending.
- [x] Actual before/after Windows screenshots recorded; case proportions/animation preserved and artwork still identified as placeholders.
- [ ] Reviewer acceptance and real-library compatibility matrix recorded; earlier phase limitations retained.

## Risks and rollback

- Launcher manifests are local implementation details, not stable discovery APIs. Bound inputs, isolate failures, maintain fixtures and document version coverage.
- Steam manifests can also describe tools; Epic metadata can include engine/content entries. Avoid unsupported title-based merges and document classification limits.
- Current-user Store package enumeration does not prove complete Xbox/Game Pass coverage. Protected/legacy installations may be unavailable without a supported game marker; do not request elevation or change package permissions.
- A fixed PowerShell metadata query introduces an owned child process, not a game launcher. Use the system executable, no profiles/input interpolation, bounded output/timeout and cancellation cleanup. Core has no process/shell dependency.
- Manual entries need narrow persistence now. Use atomic replacement, bounded JSON and preserve invalid storage; do not overwrite an unreadable catalog or add general settings.
- Roll back this phase's commits to `7c9d5ed`; demo preview and opt-in hosting remain available. Manual catalog data can be retained separately; no launcher installation, artwork download or shell changes are made.

## Research

- [Valve KeyValues format](https://github.com/ValveSoftware/source-sdk-2013/blob/master/src/public/tier1/KeyValues.h): quoted/unquoted nested key/value syntax. Steam installation manifests are treated as observed local formats, with fixtures rather than an API-stability claim.
- [Epic's manifest location and AppName guidance](https://dev.epicgames.com/documentation/unreal-engine/academic-installation-of-unreal-engine); [Legendary's own Epic manifest model](https://github.com/derrod/legendary/blob/master/legendary/models/egl.py) provides field-format evidence. No third-party implementation is copied.
- [Microsoft current-user package enumeration](https://learn.microsoft.com/en-us/powershell/module/appx/get-appxpackage?view=windowsserver2025-ps) and [persistent AUMID construction](https://learn.microsoft.com/en-us/windows/configuration/store/find-aumid).
- [GDK executable IDs](https://learn.microsoft.com/en-us/gaming/gdk/docs/reference/system/microsoftgameconfig/elements/microsoftgameconfig-element-executable) and [ShellVisuals names](https://learn.microsoft.com/en-us/gaming/gdk/docs/reference/system/microsoftgameconfig/elements/microsoftgameconfig-element-shellvisuals).

## Implementation decisions

- `IGameLibrarySource.ScanAsync` remains compatible with the existing demo/tests. Its new diagnostic method returns games and issues together; manifest providers implement both through `DiagnosticGameLibrarySource`. `GameInstallation` carries neutral source identity, install location/state and, only for manual selections, the chosen executable. `LaunchTarget` remains null for all discovered entries.
- Each provider runs on a worker task. Exact qualified IDs merge; title similarity never merges games across sources. Installed results sort by title and then ID; duplicate copies prefer Installed over Incomplete/Missing and use deterministic tie-breaks. Demo order remains the original sample order.
- Steam reads registry roots, both observed index locations and modern/legacy text VDF. Text files are bounded to 1 MiB; nested VDF is bounded to 32 levels, duplicate keys are rejected and relative game directories must stay within their library. Install-directory presence and manifest flags are discovery facts, not a guarantee of launch readiness. Steam app manifests can also describe tools.
- Epic reads `.item` game-category entries, excludes identifiable DLC and non-executable/engine entries, and uses each manifest's installation location. Unknown/unclassified formats produce diagnostics. Launcher commands, executable strings, URLs and ownership fields are never used as launch instructions.
- Windows registry/package enumeration stays in the app. The system Windows PowerShell executable runs a fixed read-only current-user `Get-AppxPackage -PackageTypeFilter Main` query with profiles disabled, no metadata interpolation, bounded output and a 30-second deadline. Cancel/error/exit terminates only its owned helper. No extra NuGet packages or elevation are required.
- Xbox recognizes readable GDK configurations and correlates their explicit IDs or executable names with `AppxManifest.xml`, building version-independent AUMIDs. Ordinary Store apps without the game marker are omitted; developer-only executables are omitted. No package directory ACLs, Gaming Services internals or undocumented Game Pass databases are changed/read.
- Manual entries accept local `.exe` selections with DOS/PE signatures and executable/non-DLL flags. This is header validation, not signature verification or a security guarantee. SHA-256 of the normalized Windows path supplies a stable opaque ID. Atomic JSON replacement is limited to the manual catalog; malformed storage is preserved and blocks additions. Catalog editing/removal, broader settings and single-instance coordination remain later work.
- Demo mode stays the default. The normal controller provides Installed games, Refresh, Cancel, Add .exe and Sources; errors are grouped by code without exposing private paths. Snapshot changes update both the preview and an existing desktop shelf. Cases only display information; all art is still the existing placeholder template.

## Windows evidence and reference comparison

Host: Windows 11 **10.0.26200**, x64, .NET SDK **10.0.401**, invoked natively from WSL. Captures report **96 DPI / 100%**. Required solution restore and Release build pass with **zero warnings/errors** in the final verification build. Core, discovery fixtures, WPF/controller/native-package and hosting checks pass; the hosting check also exercises actual Explorer with `--desktop`.

The native local probe found **10 Steam entries**, **0 Epic entries**, **0 recognized GDK games** and **0 manual entries**, with no provider errors. Store enumeration and cancellation of a running helper both pass. This validates installed Steam roots/manifests and package enumeration on this host, not real Epic/GDK game compatibility.

Screenshots are actual `CopyFromScreen` captures of Windows windows over a temporary neutral backdrop. Installed-library captures use four synthetic Steam entries, four synthetic Epic entries and a malformed Epic manifest to exercise partial failure. Temporary manifests are deleted; no game artwork, source media or private paths are committed. The Sources image was taken separately without the physical-input sweep; its own [refresh/diagnostic evidence](evidence/phase-03/sources-only-evidence.json) records that distinction and contains only the app-owned dialog.

| State | Before | After |
| --- | --- | --- |
| Demo idle | [Phase 2 preview](evidence/phase-03/before-idle.png) | [Phase 3 controls](evidence/phase-03/after-demo-idle.png) |
| Demo first cover | [Before hover](evidence/phase-03/before-hover.png) | [After hover](evidence/phase-03/after-demo-hover.png) |
| Installed fixtures | — | [Idle](evidence/phase-03/installed-idle.png), [first cover](evidence/phase-03/installed-hover.png), [last cover](evidence/phase-03/installed-last-hover.png), [focus](evidence/phase-03/installed-focus.png) |
| Provider diagnostics | — | [Source counts, partial failure and Xbox limitation](evidence/phase-03/installed-sources.png) |

Measured/interaction evidence: [before](evidence/phase-03/before-evidence.json), [after demo](evidence/phase-03/after-demo-evidence.json), [installed fixtures](evidence/phase-03/installed-evidence.json).

| Comparison at 100% | Before / after | Reference / remaining difference |
| --- | --- | --- |
| Idle spine | 50 × 430 / 50 × 430 | ≈50 × 430 |
| Expanded cover | 294 × 442 / 294 × 442 | ≈294 × 442; same 8-DIP lift |
| Gap / row arrangement | 2 DIPs; centered packed row | Source ≈1–2 px; eight fixtures do not match the source's full row extent |
| Interaction | Stationary hover, full sweep, collapse, first/last cover and keyboard focus pass in final captures | Original provisional 240 ms easing retained; exact source timing remains unaccepted |
| Preview controls | Header expanded with library/refresh/source controls; case region unchanged | Controls belong to the normal preview/controller, not the Explorer shelf |
| Artwork / palette / crop | Demo or clearly labeled placeholder art | Source art, palette, crop and exact shadow fidelity remain unaccepted |

The existing local reference frame at 8 seconds was inspected alongside the captures. Its physical-case design is retained; no dashboard/grid replacement is introduced. One initial installed-fixture capture failed its stationary-hover assertion; its cause is not established. Further capture attempts exposed unrelated notifications, backdrop ordering and dialog fade-in/invisible borders. A later sweep was interrupted with the pointer on the other monitor (x=2554) and hitting a window outside the preview/backdrop. The helper now raises only its own windows, keeps its backdrop below the preview, waits for rendering, bounds the dialog through DWM and records failed-state pixels/cursor/window ownership. Full checked demo/installed runs pass; inspected screenshots and separate source-reporting checks are recorded above. Physical checks require an uninterrupted interactive session; no assertion was weakened. Windows file-lock warnings occurred when a development build overlapped a capture; the final build ran after the app closed and passed without warnings.

## Remaining acceptance and compatibility

- Repeat native discovery and UI checks on Windows 10, actual 125%/150% scaling and mixed DPI. Phase 1/2 limitations remain unchanged.
- Verify supported current Epic manifests with real relocated games, plus real GDK/Xbox installed titles and unavailable/protected packages. Legacy/unregistered Game Pass and older unclassified Epic formats remain unsupported rather than guessed.
- Exercise the Add .exe file-picker with a real game, restart the app and check its retained entry. Service-level persistence/header checks pass, but this real user workflow is not yet accepted. Shortcuts are deliberately unsupported.
- Check runtime library changes while attached to Explorer on supported OS/DPI combinations. The snapshot update path is implemented; the existing actual hosting regression uses demo data.
- Review concurrent app instances before promoting the narrow manual catalog to general settings; currently one source instance serializes reads/writes, but different processes do not coordinate.
- Obtain checklist review before Phase 4. Phase 3 remains **in progress**, not complete.
