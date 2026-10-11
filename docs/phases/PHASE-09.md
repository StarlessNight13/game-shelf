# Phase 9 proposal — Central settings and automatic artwork

**Status:** Approved by the user's “start working”; implementation in progress.
**Inspected baseline:** `57cde4e`, on `phase-08/shelf-menu`; Phase 8 PR #8 remains open. Phase 9 uses `phase-09/settings-artwork` and a PR stacked on Phase 8 under the user's explicit continuation approval. This does not claim Phase 8 has been reviewed or merged. Keep one reviewer-ready PR for this phase and small commits within it.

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
