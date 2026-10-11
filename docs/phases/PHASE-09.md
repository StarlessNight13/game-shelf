# Phase 9 proposal — Central settings and automatic artwork

**Status:** Approved by the user's “start working”; implemented and validated on Windows 11 at 100%. Reviewer acceptance and the live-account/platform matrix remain pending.
**Inspected baseline:** `57cde4e`, on `phase-08/shelf-menu`; Phase 8 PR #8 was open when implementation began. Phase 9 uses `phase-09/settings-artwork` under the user's explicit continuation approval. PR #8 merged as `7374247` during validation; Phase 9 was then moved onto `main`. Its Phase 8 tree is identical to the inspected baseline. Merge does not imply final visual/platform acceptance. Keep one reviewer-ready PR for this phase and small commits within it.

## Refined request

Use one persistent SteamGridDB connection for the entire application, configured exclusively in Settings. Saving a working API key should automatically find suitable artwork for every real game in the current library, including both the front cover and a readable spine. Keep individual artwork choices editable without asking for credentials again. Expand Settings into an extensible Fluent dialog and move infrequent configuration out of the shelf menu. Keep that menu focused on quick actions and preserve the physical DVD shelf and desktop-widget behavior.

## Findings and scope

- `WindowsArtworkKeyStore` already uses one current-user credential target, `GameShelf/SteamGridDB`. There are no separate cover/spine credential targets in the inspected code. Investigate the reported persistence failure with save/read/reopen/restart checks instead of assuming two existing stores. The artwork dialog currently shows key entry for either face without initializing a saved-key indicator.
- Remote selection currently supports front covers; spine selection is local-only. This is a separate limitation from credential persistence.
- `SettingsWindow` already exists. Expand it into the central settings dialog, preserving existing preferences and adding reusable category pages.
- The shelf menu currently exposes the library selector, refresh, executable entry, artwork, sources, display, settings, hosting mode and exit.
- Interpret “oration” as orientation. There is currently no orientation setting or vertical shelf implementation. Orientation belongs under Shelf layout when implemented. This proposal retains the horizontal reference layout; a vertical layout is a separate visual change to approve, rather than adding a nonfunctional option.

## 1. One connection, managed in Settings

Create a shared artwork connection/service used by Settings, automatic jobs and the per-game editor. Retain the existing Windows Credential Manager target so an already saved key continues working.

- Settings → Artwork contains a masked key input, Save/replace, Test connection and Remove key. Show state such as Not configured, Saved, Connected or Connection failed without revealing the key. Clear the input after saving; reopening Settings shows the saved state rather than an empty-key prompt.
- Save a key independently of successful network availability. Validate its format, try an authenticated connection check and start automatic fetching after successful validation. Offline/unverified state keeps the saved credential for later retry. Cancellation and credential-save failure must not start a job or claim success.
- Remove all key entry/save/remove controls from Game artwork. If credentials need attention, show a short status and an Open Settings action targeting Artwork.
- Both face workflows use the same connection. Replacing/removing the key cancels pending authenticated jobs; removal preserves downloaded and local artwork.
- Never put the secret in settings/artwork JSON, logs, screenshots, URLs or request error text. Keep launch metadata independent of remote artwork data.

## 2. Automatic matching and selection

Default **Automatically fetch missing artwork** to enabled whenever a usable key is configured. Trigger a bounded job after key validation, library startup/refresh and newly added games. Process the complete current real library, including hidden entries, while leaving demo entries clearly identified and inert. Do not switch library mode or enable discovery sources implicitly.

Matching rules:

1. Prefer a supported exact external platform identity, beginning with the installed Steam app ID. Use other provider identities only when their mapping is verified. Otherwise search the original discovered title, before any local display-title override.
2. Prefer a unique normalized exact title. Preserve sequel numbers and edition distinctions. Permit fuzzy matching only with an initially proposed score of at least 0.92 and a lead of at least 0.10 over the next candidate; verify/tune those thresholds with fixtures before enabling them. Ties, conflicting editions, weak matches and missing results become Needs review instead of silently saving the wrong game's art.
3. Rank valid static portrait PNG/JPEG candidates by suitability for the existing cover aspect ratio, provider score, resolution and a stable ID tie-break. Exclude unsupported/flagged candidates. Record the chosen game/artwork identity and attribution.

The documented provider exposes external-ID lookup and artwork score data, with grids, heroes, logos and icons as artwork categories. It lists no dedicated DVD-spine category. See the [official API](https://www.steamgriddb.com/api/v2). Proposed spine behavior: use the matched cover as a narrow background with a readable vertical game title, marking it as derived artwork; keep a separate local/custom spine override. This is an app-rendered adaptation, not a claim to have downloaded an authentic game-box spine.

Fill only missing or automatically derived faces. Existing manual/local selections take precedence. If a front cover is already chosen and its spine is missing, derive the spine from that chosen image. Update an automatically derived spine when its source cover changes; keep an independent manual spine intact. Persist selection origin so future refreshes can distinguish automatic, derived and user-selected faces. Protect unreadable/newer cache metadata from automatic replacement.

## 3. Background jobs and manual correction

- Use one application-owned queue with at most two concurrent network operations, per-game deduplication and serialized cache commits. Coordinate manual editor requests with the same connection and rate-limit state.
- Show progress in Settings: queued/completed/cached/needs review/failed. Provide Cancel and Retry missing/failed actions and a list that opens each affected game's artwork editor.
- Preserve completed selections on cancellation, partial failure or shutdown. Stop further authenticated work on rejected credentials; respect provider Retry-After and avoid repeated prompts or endless retry loops.
- Cache selections for restart and offline use. Ordinary startup with complete caches performs no artwork downloads; do not add periodic library scans or continuous polling.
- Pause automatic work during fullscreen suspension, cancel/requeue an unfinished request safely and resume when the desktop widget returns. Manual artwork actions are explicit user work; closing the app cancels all pending operations.
- The editor supports front-cover selection and a derived-spine preview through the shared connection, plus independent local imports, fit/reset and manual match correction. It contains no credential fields.

## 4. Settings structure and quick menu

Use one WPF Fluent dialog with category navigation, reusable page controls and a stable Save/Cancel footer. Keep keyboard access, accessible names, scrolling and minimum-size behavior.

| Category | Contents |
| --- | --- |
| General | Desktop/diagnostic preview mode, Windows logon startup, preference reset |
| Shelf layout | Display, horizontal position and taskbar offset, movement lock and edge behavior; future orientation settings belong here |
| Library & sources | Installed/demo library choice, source counts/errors/coverage, game order and visibility |
| Artwork | Shared credential/status, automatic fetching, progress, missing/ambiguous results and retry/cancel |

**Shelf quick menu:** Refresh library, Add game (.exe), Settings, Exit. While refreshing, provide Cancel and a short progress/status line. Move the global Artwork button into Settings; keep Artwork in each game's action menu. Move the library selector, display picker, sources details and desktop/preview toggle into their Settings categories. Preserve game-specific Play, metadata, artwork, ordering and removal actions, and keep tray Settings/Exit reachable while the shelf is hidden.

## Affected files and boundaries

- `Settings/SettingsWindow.xaml[.cs]`, `SettingsSession.cs`, new category page controls and neutral preference fields in `GameShelf.Core/Settings/UserSettings.cs`.
- `Artwork/WindowsArtworkKeyStore.cs`, `SteamGridDbClient.cs`, `ArtworkWindow.xaml[.cs]`, `ArtworkCache.cs`; new connection, matching and queue services.
- Neutral artwork contracts under `GameShelf.Core/Artwork/` for matching IDs, ranking data and selection origin. Core remains independent of WPF, Windows credentials and launchers.
- `MainWindow.xaml[.cs]` for the reduced menu, settings navigation and library/host lifecycle wiring; avoid putting matching/provider scanning in XAML code-behind.
- Artwork/settings/app tests, relevant native capture/package helpers, README, release acceptance matrix and this plan/evidence.

## Implementation order after approval

1. Reproduce the reported saved-key issue; centralize connection ownership and move credentials into the expanded Settings dialog. Verify key reuse across faces and restart.
2. Implement/test identity matching, ranked selection, derived spines and compatible cache-origin metadata. Preserve all manual choices.
3. Connect the automatic queue to key/library/desktop lifecycle; add progress, cancellation, retries and manual correction.
4. Reduce the shelf menu and finish the Settings categories; verify persistence, desktop/tray access and the reference geometry.
5. Run native Windows checks, collect before/after desktop captures, update limitations and prepare the phase PR. Obtain review before further dependent phases.

## Acceptance and validation

- One saved credential works for all games and both face workflows after switching faces, closing/reopening dialogs and restarting the app. Existing stored credentials require no re-entry. Tests use isolated fake credentials; never export a real key.
- Saving a working key initiates one automatic batch. New games receive missing artwork; all confident matches fill both faces. Ambiguous/no-result cases have an actionable status. Repeated refresh/restart does not duplicate jobs or overwrite manual selections.
- Fixtures cover exact IDs, normalized titles, editions/sequels, ties, candidate ranking, missing art, rejected credentials, rate limits, offline operation, oversized/malformed images, partial/canceled jobs, concurrent manual edits and protected cache metadata.
- Both faces work offline after caching. Removing the key stops online jobs while retaining artwork. Fullscreen pauses automatic work and resume does not reactivate or move the widget.
- Settings persist display/placement/source/library/order preferences. Cancel retains them. The shelf quick menu has only the agreed quick actions, and keyboard/tray access remains usable with an empty or paused shelf.
- On Windows: `dotnet restore GameShelf.slnx`, `dotnet build GameShelf.slnx -c Release`, all seven smoke suites via `scripts/Test-Windows.ps1`, and extracted-package checks. Collect actual Windows before/after Settings/editor/menu/spine/cover captures and compare with the reference; no third-party art is committed without redistribution rights.
- Distinguish mock HTTP/credential fixtures from live SteamGridDB validation. Live account/API compatibility, Windows 10 and the actual DPI/monitor matrix remain explicitly pending unless exercised.

## Risks and rollback

Matching can confuse similarly named games; confidence rules and manual correction are required. Derived spines need visual review for legibility and fidelity. Background work can contend with manual edits or fullscreen transitions; cancellation, origin tracking and serialized commits must preserve prior choices. Credential Manager can fail independently of JSON settings, so settings/key state must report partial failure honestly. Settings refactoring must preserve hidden-desktop/tray access, unavailable-display fallback and fixed footer actions. Provider fields/limits and cache compatibility need verified contracts.

Keep the existing credential target and prefer additive preference/cache metadata with validated backwards-compatible reads. Preserve artwork/settings metadata before any necessary version migration. Roll back the Phase 9 commits to the approved Phase 8 baseline; keep the credential and image blobs, and use a compatible metadata backup if an older build cannot read new origin fields. Do not delete user artwork or register/change startup as part of migration or rollback.

## Implementation and native evidence (2026-10-11)

PR [#9](https://github.com/StarlessNight13/game-shelf/pull/9) targets `main` after PR #8 merged. Native implementation/capture evidence below was collected from pre-rebase implementation `5ebd409`; documentation/capture navigation followed in `35e4c73` and `a3e7120`. Moving onto the identical Phase 8 tree changes commit history, not application source. PR #9 and final visual/platform acceptance remain pending.

`ArtworkConnection` owns the shared credential/transport lifetime. Settings displays its saved state and clears secret input. A rejected connection prevents subsequent online requests; replacement/removal cancels old requests. The normal target remains `GameShelf/SteamGridDB`. Alternate data folders now use a stable hashed profile target, preventing diagnostic fixtures from reading, replacing or sending the normal credential. No existing normal-profile key is migrated or removed.

`AutomaticArtworkQueue` processes the complete discovered real library, before visibility/display-title projection. It uses two workers and the transport's shared two-request gate, conservative matching, at most three ranked image attempts, atomic cache commits and explicit review/failure states. Fullscreen suspension requeues unfinished work; explicit cancellation stays cancelled on resume. It has no periodic timer. Queue/cancel operations publish one progress update per batch rather than rebuilding Settings for each entry; a 2,000-game fixture checks this bound. UI-only metadata/order/visibility changes do not trigger another network batch. Existing cover/spine selections default to manual origin; additive origin/game-ID metadata stays at cache version 1 and is readable by the prior build. Derived faces share the cover blob and receive an app-rendered title/darkening layer; replacing the cover updates them. Independent manual spines are retained.

### Validation

- Native Windows 11 `10.0.26200`, SDK `10.0.401`, 1920 × 1080 display, 1920 × 1032 work area, 96 DPI. `scripts/Test-Windows.ps1` passed restore, Release build (zero warnings/errors) and all seven suites on implementation `5ebd409`.
- Artwork fixtures cover exact Steam identity, normalized/fuzzy title confidence, sequel/edition distinctions, ties, deterministic cover ranking, synthetic authenticated requests, two-operation transport bounds, deduplication, cached retries, automatic/derived origins, manual-priority commits and spine independence. Offline saved-key validation retains the credential; rejected authentication stops requests. Existing bounded image/JSON, malformed data, cancellation and Retry-After fixtures remain passing.
- Actual isolated Windows Credential Manager save/read/remove passed, including a fresh child process reading the same synthetic credential. WPF Settings saves/tests/clears key input and retains shared status on reopen. Both per-game face workflows reuse the same connection without credential controls.
- Newer/corrupt cache metadata is preserved. The newer-version fixture found a pre-existing uncaught `InvalidDataException`; cache fallback and editor error handling now include it. Automatic jobs report unreadable caches for review.
- [Interaction evidence](evidence/phase-09/interaction-evidence.json): twelve alternating 20 ms pointer sweeps, stationary hover, first/last case, keyboard focus/Tab, exactly four quick actions, metadata edits, order/remove/restore and fresh-process persistence pass on the actual desktop. The helper explicitly retains its `--preview` session override when saving unrelated preferences.
- [Settings/tray evidence](evidence/phase-09/settings-evidence.json): all four categories, minimum-size footer, saved placement/order/visibility, restart, desktop round trip, duplicate activation, hidden refresh, logon-style mode restoration, empty-shelf controls and physical exit pass. No startup entry is enabled by these checks.
- [Desktop movement evidence](evidence/phase-09/movement-evidence.json): default locking, the relocated Fluent setting, all four work-area edge stops, immediate reversal, release/relock and fresh-process enabled movement pass. [Setting](evidence/phase-09/movement-setting.png), [edge stop](evidence/phase-09/movement-edge.png).
- [Widget evidence](evidence/phase-09/widget-evidence.json): fresh desktop startup, ordinary-window coverage/input, fullscreen pause while another window takes foreground, resume without activation/placement changes, duplicate activation during pause and startup behind fullscreen pass. [Idle](evidence/phase-09/after-desktop-idle.png), [ordinary window](evidence/phase-09/after-ordinary-window.png), [paused](evidence/phase-09/after-fullscreen-paused.png), [resumed](evidence/phase-09/after-resumed.png). Short 10-second CPU samples are diagnostic observations, not performance guarantees.
- [Artwork evidence](evidence/phase-09/artwork-evidence.json): owned local fixtures show cached cover and derived-spine previews through Settings; no provider requests or normal-profile credential changes occur.
- [Local extracted-package evidence](evidence/phase-09/package-evidence.json): source `35e4c73` (pre-rebase), clean provenance, 409-file inventory, ZIP SHA-256 `572c99aba1bc70b04e12407a9d1df74381bcc38b6ab1974bd3d6012d7b7a6b8d`, tamper rejection, bundled .NET/Desktop Runtime `10.0.12`, default/saved-order startup and full exit pass. This uses the existing developer host, not a clean machine.
- [Windows CI on `5ebd409`](https://github.com/StarlessNight13/game-shelf/actions/runs/38119336906) passed all suites, self-contained x64 publish, extracted-package checks and artifact retention.

### Before/after comparison

| Surface | Before (`57cde4e`) | After |
| --- | --- | --- |
| Shelf controls | [Full utility menu](evidence/phase-09/before-menu.png) | [Four quick actions](evidence/phase-09/quick-menu.png) |
| Settings | [Single scrolling page](evidence/phase-09/before-settings.png) | [General](evidence/phase-09/settings-dialog.png), [Shelf layout](evidence/phase-09/settings-shelf.png), [Library & sources](evidence/phase-09/settings-library.png), [Artwork](evidence/phase-09/settings-artwork.png), [minimum-size footer](evidence/phase-09/settings-minimum.png) |
| Artwork editor | [Repeated key expander](evidence/phase-09/before-artwork.png) | [Cover editor](evidence/phase-09/cached-artwork-picker.png), [derived-spine editor](evidence/phase-09/cached-artwork-spine.png) |
| Packed/expanded cases | Phase 8 geometry | [Owned idle fixtures](evidence/phase-09/cached-idle.png), [front cover](evidence/phase-09/cached-hover.png) |

The reference frame was inspected alongside these actual Windows captures. Resting 50 × 430 spines, 294 × 442 expanded covers, 2 px gaps, 8 px lift, alignment and 240 ms transition are preserved. Utility controls retain the built-in WPF Fluent dark theme. Derived text is legible over the dimmed cover background. The reference uses individual game spine artwork/logos; the generic derived title treatment and synthetic gradients do not reproduce that typography/palette. Synthetic images establish behavior only and do not close final visual acceptance. Reference wallpaper/video/game artwork is not redistributed.

### Remaining acceptance

- [ ] Live SteamGridDB account/API and real-library best-match review, including edition ambiguity, offline transitions and provider throttling. Fixtures are not live provider validation; no real key is exported or placed in the repository.
- [ ] Windows 10, actual 125%/150% and mixed DPI, secondary/negative-origin monitors, high contrast, exclusive graphics games and actual Explorer/power/logon lifecycle.
- [ ] Authentic/custom spine visual review and the earlier release/clean-machine gates. Orientation remains the existing horizontal reference layout, as approved; no nonfunctional selector is added.
- [ ] Reviewer acceptance before further dependent phases.
