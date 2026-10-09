# Phase 5 — Launch actions and safety

**Status:** In progress; launch baseline implemented and verified on Windows 11 at 100%. Real per-platform game launches, Windows 10/scaling and reviewer acceptance remain pending.
**Branch:** `phase-05/validated-launch-actions`
**Baseline:** `0b70635` (merged Phase 4 PR #4; Windows CI passed).

The user explicitly requested Phase 5 after Phase 4 was merged. Earlier visual, hosting, discovery and live-artwork acceptance remains open; this request does not mark those checks complete.

## Small implementation plan

1. Preserve neutral discovery records and the unused legacy `LaunchTarget`. Add Epic namespace/catalog identity facts. Re-read only the selected local provider before invocation so removed/stale entries and caller-supplied artwork/command strings cannot authorize a launch.
2. Add app-owned `IGameLauncher`, fixed typed launch requests and isolated Windows execution. Validate provider-qualified IDs, installation state and paths. Use Steam/Epic protocol activation and Store AUMID activation; manual launch revalidates the saved local `.exe`, sets its working directory separately and passes no arguments. Never interpret manifest launch strings or artwork metadata as commands.
3. Route preview and desktop case clicks and Enter/Space through the same launcher. Keep demo entries inert, suppress in-flight and rapid repeated requests, cancel pending validation on exit and show fixed actionable errors. Preserve case dimensions, hover animation and desktop positioning.
4. Add independent launch checks for all platforms, malicious/mismatched IDs, fresh source resolution, missing/incomplete files, PE validation, concurrency, cancellation and sanitized Windows failures. Exercise actual Windows process creation using a temporary owned executable; never automatically launch installed user games during verification. Run native restore/Release build and every regression suite, collect actual before/after Windows captures and record reference differences.
5. Update status/limitations, prepare one Phase 5 PR and obtain checklist review before Phase 6. Real Steam/Epic/GDK launches remain pending unless verified on actual installed games.

**Affected files:** Core catalog/Epic discovery/manual executable validation; app `Launching/`, Windows provider lookup and main-window invocation/status; launch tests, solution/CI; screenshot helper, README and phase status/evidence.

**Ownership:** One owner; sequential implementation and verification. No delegated agents.

## Acceptance checklist

- [x] Native Windows restore/Release build/Core and all regression checks pass.
- [x] Fixed Steam/Epic protocol and Store AUMID requests validated; invalid IDs cannot dispatch. Missing actual protocol/Store registration checks pass.
- [x] Saved manual target revalidated at invocation; separate working directory/empty arguments checked with an owned native process fixture.
- [x] Fresh provider resolution catches removed games and ignores caller launch/artwork strings; demos never dispatch.
- [x] In-flight/rapid repeat suppression, cancellation and sanitized public errors checked. Actual click/Enter/Space mapping verified; physical held-key repeat acceptance remains pending.
- [x] Actual Windows before/after captures compared with the reference; packed case geometry retained.
- [ ] Real game launch per platform, Windows 10/DPI matrix and reviewer acceptance recorded.

## Risks and rollback

- Protocol dispatch success means Windows accepted a request, not that a game loaded. Launchers can still require login, updates or ownership; show accurate status and document this limit.
- Local manifest schemas/registrations can change. Fail closed for unknown/invalid identities; re-read the chosen provider without querying artwork services or falling back to manifest commands.
- A user-selected file can be replaced between validation and process creation. Recheck PE structure and local paths; this is neither signature verification nor a guarantee about executable behavior. Do not add elevation or shell/script execution.
- Repeat suppression is bounded in-process protection against accidental input, not cross-instance or game-process tracking. General single-instance/settings behavior stays in Phase 6.
- Windows activation can fail or be unavailable. Return fixed actionable errors without private paths, command text or raw exception data. Cancellation stops pending validation, not a game already started.
- Roll back this phase to `0b70635`. Discovery/artwork data remain usable; no new persistence, shell registrations, startup entries or launcher installations are introduced.

## Research

- Valve's [ISteamApps documentation](https://partner.steamgames.com/doc/API/iSteamApps) describes `steam://run/<appid>` activation. Only a positive canonical decimal app ID is appended; no query parameters or game arguments are accepted.
- Epic's [Protocol Activation document](https://assets-unreal2-epic-prod-us2.s3.dualstack.us-east-1.amazonaws.com/original/4X/f/c/4/fc4342c50e1a0abf34943e019ee90bacccc62950.pdf) describes namespace/catalog/artifact IDs, encoded colons and fixed launch/silent parameters. Full identity is required here; deprecated artifact-only and install-path variants are not guessed.
- Microsoft's [ActivateApplication contract](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-iapplicationactivationmanager-activateapplication) activates a registered AUMID through `IApplicationActivationManager` with separate arguments. App-owned COM interop belongs in the Windows adapter, not Core.

## Implementation decisions

- Core retains discovery records, independent parsers and manual storage. `EpicCatalogIdentity` adds namespace/catalog item facts; `LaunchTarget` remains unused. The app's `IGameLauncher` resolves the requested ID again using only its selected local provider on a worker task. Caller title/platform/artwork/executable fields do not supply execution instructions. Source failure or removed entries return refresh/reinstall guidance.
- Steam accepts only canonical positive decimal `uint` IDs. Epic requires bounded ASCII namespace/catalog/artifact identifiers and constructs the documented encoded-colon URI with fixed launch/silent parameters. Missing full Epic identity is unsupported rather than falling back to a guessed command. Store/GDK uses the validated package-family/application AUMID through isolated COM activation, with empty arguments. OS protocol registration is checked without reading/interpreting handler command text.
- Manual IDs must agree with the saved canonical executable path. The same neutral selection validator runs at addition and invocation, checking local drive/path, extension, DOS/PE signatures and executable/non-DLL flags. Network paths, alternate streams and paths through reparse points (including links/junctions) are rejected; choose the actual executable instead. `UseShellExecute=false` runs that path directly with its containing directory and no arguments. This does not verify signatures or eliminate file-replacement races.
- One launcher is shared by normal and desktop shelves. Per-game in-flight/two-second cooldowns use a monotonic clock. The UI also blocks concurrent invocations while handling a request/dialog. Existing Button Enter/Space behavior is retained and auto-repeat key-down events are ignored. Accepted requests report OS dispatch rather than game readiness; errors never expose raw exceptions, private paths or command strings. Closing cancels pending validation and does not stop launched games.
- No argument editor, open-library context action, persistent launch settings, running-game detection, cross-instance guard, process injection, protocol registration or new package dependency is added. A platform launcher may apply its own saved options, show login/update UI and use its network services.

## Windows evidence and reference comparison

Host: Windows 11 **10.0.26200**, x64, native .NET SDK **10.0.401** through WSL. Captures report **96 DPI / 100%**. Required solution restore/Release build passes with **zero warnings/errors**. Core, discovery, artwork, launching, WPF and hosting suites pass. The hosting suite also passes its opt-in actual Explorer/recovery checks.

The launching suite covers generated Steam/Epic/Store requests, malformed/mismatched IDs, incomplete/missing directories, tampered caller fields, fresh Steam/Epic source resolution, removed manifests, manual-file replacement/DLL rejection, deterministic repeat suppression, cancelled lookup and sanitized native failures. It copies only owned compiled test artifacts to a temporary local directory containing spaces, saves the selection through the real manual catalog, invokes the production Windows executor and checks the child process's reported working directory/zero arguments. Temporary proof/catalog/artifacts are removed. Native missing-protocol and nonexistent Store AUMID checks fail safely. No installed user game or remote artwork service is invoked.

Actual `CopyFromScreen` images use temporary neutral Windows backdrops; game artwork remains marked placeholders. The original local 8-second reference frame was inspected beside before/after captures and is not redistributed.

| State | Before | After |
| --- | --- | --- |
| Demo idle | [Phase 4 baseline](evidence/phase-05/before-idle.png) | [Phase 5 idle](evidence/phase-05/after-idle.png) |
| Demo first cover | [Before hover](evidence/phase-05/before-hover.png) | [After hover](evidence/phase-05/after-hover.png) |
| Inert demo action | — | [Actual demo dialog](evidence/phase-05/demo-invocation.png) |
| Missing installation | — | [Missing fixture](evidence/phase-05/missing-hover.png), [actionable error](evidence/phase-05/missing-invocation.png) |
| Explorer-hosted demo | [Prior desktop baseline](evidence/phase-02/after-desktop-hover.png) | [Current actual desktop hover](evidence/phase-05/desktop-hover.png) |

Measurements and physical input: [before](evidence/phase-05/before-evidence.json), [after demo](evidence/phase-05/after-evidence.json), [missing fixture](evidence/phase-05/missing-evidence.json). The capture helper checks physical click, Enter and Space against the expected owned dialogs. Missing-game invocation selects only the specifically identified synthetic Steam case; an arbitrary first installed game is never clicked. The demo captures also check stationary hover, full sweep, exit collapse and focus.

| Comparison at 100% | Before / after | Reference / remaining difference |
| --- | --- | --- |
| Idle spine | 50 × 430 / 50 × 430 | Source estimate ≈50 × 430 |
| Expanded cover | 294 × 442 / 294 × 442 | Source estimate ≈294 × 442; existing 8-DIP lift retained |
| Gap, alignment, animation | Existing 2-DIP gap, centered packed row and 240 ms easing retained | Exact source easing/shadow acceptance remains open |
| Idle/hover pixels | Before/after demo PNGs have identical SHA-256 hashes | Demonstrates unchanged baseline, not reference acceptance |
| Artwork / row extent | Marked demo/installed placeholders | Real artwork, palette/crop/shadows and full source row extent remain unaccepted |

Initial native Store failure testing exposed HRESULT classification as a missing file; the adapter now classifies failed registered-app activation as unavailable, with access denial separate. The initial capture cleanup used `Process.CloseMainWindow`, which returned false after modal interactions and left two owned previews open; those obstructed a subsequent desktop-occlusion check. The helper now closes its original PID-verified HWND, waits for exit and has a bounded kill fallback only for its own preview, then restores desktop/pointer state. The desktop capture also still searched for the old `Preview mode` dialog title; its selector now matches the actual PID-owned `Game Shelf` dialog and native dialog class. The final [desktop evidence](evidence/phase-05/desktop-evidence.json) passes actual child hosting, normal-window occlusion, transparent padding, physical inert click and runtime Preview switching. Both final preview/invocation helpers return successfully and no `GameShelf.App` processes remain afterward. Actual installed-game dispatch while hosted remains pending.

## Remaining acceptance

- Verify real Steam, Epic and supported GDK/Xbox launches, login/update/ownership failure behavior and a real manually selected game through the file picker. The owned executable proves process creation, not any game's readiness or launcher compatibility.
- Repeat on Windows 10, actual 125%/150% scaling and mixed DPI, including installed-library invocation while Explorer-hosted. Existing Phase 1/2 visual/lifecycle limitations remain open.
- Check physical held-key auto-repeat and separate app instances. The implemented key filter and in-process guard do not establish cross-instance or running-game coordination.
- Review PE/path restrictions against real manual installations; links/junctions require selecting the actual target path. Executable signature verification and prevention of replacement between validation/dispatch are not implemented.
- Obtain checklist review before Phase 6. Phase 5 remains **in progress**, not complete.
