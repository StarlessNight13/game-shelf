# Phase 6 — User settings and background behavior

**Status:** In progress; implementation verified on Windows 11 at 100%. Actual reboot/logon, Windows 10/DPI matrix and reviewer acceptance remain pending.
**Branch:** `phase-06/settings-background`
**Baseline:** `503d3cc` (merged Phase 5 PR #5, Windows CI passed).

The user explicitly requested Phase 6 after Phase 5 merged. Earlier phases' open visual, lifecycle and real-platform acceptance stays open; the merge does not establish those checks.

**Handoff:** PR #6 was merged as `bc9c85c` on 2026-10-10 with passing Windows CI. The user explicitly requested Phase 7, superseding the instruction to wait before starting it. No checklist review was recorded on PR #6; the unchecked acceptance below remains open.

## Small implementation plan

1. Add neutral versioned settings and order/visibility projection in Core. Save bounded JSON atomically under `%LOCALAPPDATA%\GameShelf`, keeping a last-good backup. Preserve invalid/newer files, offer explicit reset and recover from a validated backup. Keep artwork selections, credentials and manual catalogs in their existing separate stores.
2. Add a compact settings dialog for ordered/hidden cases, library/hosting preference, monitor and shelf position, plus opt-in current-user logon startup. Explicit command-line options override saved preferences for that session. Missing monitors fall back safely. Persist changes only after successful save; never treat metadata as startup commands.
3. Add an isolated native tray adapter with Settings, Refresh, Preview, Show controls and Exit. Hiding desktop controls leaves the shelf running; Exit and preview close retain explicit exit semantics. Handle shell recreation, dispose native resources, cancel work on exit, and guard against duplicate instances without polling.
4. Keep the DVD case geometry/animation unchanged. Add meaningful storage, migration/recovery, projection, startup and lifecycle checks; run Windows restore/Release build and all smoke suites. Collect actual Windows before/after shelf and settings/tray screenshots and compare with the original reference.
5. Update README, phase status, evidence and limitations; prepare one reviewer-ready Phase 6 PR. Reboot/logon, Windows 10 and mixed-DPI acceptance remain pending unless actually exercised.

**Affected files:** Core `Settings/`; app `Settings/`, `Background/`, startup/main-window integration and desktop placement; settings smoke project, solution/CI; capture helper, README and implementation status/evidence.

**Ownership:** One owner, sequential implementation and verification; no delegated agents.

## Acceptance checklist

- [x] Native Windows restore/Release build and all regression suites pass.
- [x] Order, hidden entries, library/hosting preference, monitor and placement survive process restart; absent IDs retain preferences.
- [x] Bounded storage, schema migration, atomic backup, invalid/newer file preservation, recovery/reset and failed-save behavior checked.
- [x] Existing manual entries and artwork selections retain their separate persistence; credentials never enter settings.
- [x] Tray menu actions and full exit work on Windows; duplicate-instance guard and tray recreation callback checked. Physical tray-icon activation/actual Explorer restart remain pending.
- [x] Startup defaults off; explicit opt-in writes the owned current-user entry with fixed quoted executable/arguments. Native verification uses a unique test entry and removes it; the user's entry is untouched.
- [x] Idle behavior is event-driven; hidden controls do not suppress shelf updates or error recovery.
- [x] Actual Windows before/after evidence compared with the reference.
- [ ] Actual reboot/logon, Windows 10/mixed DPI and reviewer acceptance recorded.

## Risks and rollback

- Invalid or future settings must not be silently overwritten. Recover read-only from a valid backup or defaults and require explicit reset before editing. Keep the invalid file on disk when resetting; no automatic promotion of startup from a backup.
- Startup uses only the current-user Run key and this app's local executable with fixed arguments. Developer/UNC/dotnet-host launches cannot register; failed writes must not claim success. Windows may delay or disable logon entries.
- Monitor names can change. Clamp normalized shelf position to the available work area and fall back to primary without losing the saved choice. Actual mixed-DPI behavior needs Windows evidence.
- Tray registration may fail or Explorer may restart. Keep/show the independent controller when there is no usable tray or attachment fails; no hidden unreachable app.
- Keep writes serialized and guard the production instance to avoid clobbering preferences. Tests use isolated data and registry entries; do not modify the user's normal startup choice.
- Roll back to `503d3cc`. Disable logon startup before rollback; the earlier app ignores `settings.json`, while existing artwork/manual stores remain usable. No service, elevation, installer or package dependency is added.

## Implementation decisions

- Core owns the neutral preferences, stable order/hidden projection and bounded JSON storage; WPF, registry and native tray APIs stay in the app. Preferences contain IDs and display choices, never credentials, launch commands or artwork URLs. Existing artwork selections and manual executables keep their established stores.
- Schema 1 supports an explicit version-0 compatibility upgrade using the same preference fields; no earlier released settings file is claimed. A migrated file is replaced only on an explicit save, preserving its original as backup. Unknown/newer schemas remain read-only. Saves serialize, flush to disk, atomically replace and keep a last-good backup. Explicit reset archives both originals; no automatic reset/promotion or silent startup registration occurs.
- The settings dialog saves order/visibility, library/hosting preference, monitor and normalized horizontal position plus bottom offset. Newly discovered IDs follow saved entries in catalog order, and absent IDs retain preferences. A missing monitor is displayed as unavailable and falls back to primary; it can be deliberately replaced with the current primary. Desktop placement accounts for the pre-existing 8-DIP drawing gutter, preserving the 12-DIP default view offset. The work area bounds placement; offsets near zero keep that gutter inside it. Dragging the controller is temporary.
- Library, monitor and mode controls persist only the changed preference. Explicit `--demo`/`--installed`, `--preview`/`--desktop` and `--monitor` override startup preferences for that session. The additional `--data-directory` isolates settings, manual entries and the default artwork cache; startup registration is disabled for non-default data roots. Provider-root, sample-art and explicit cache arguments remain session options. Existing Credential Manager keys remain separate.
- A native `Shell_NotifyIcon` adapter uses a shared Windows application icon and a WPF popup menu. It handles the `TaskbarCreated` message and removes its icon/HWND on exit. It does not poll, force tray visibility or display notifications. Hiding controls requires working desktop attachment and tray registration; preview fallback/tray failure restores them. Settings saves block exit until they finish, and modal dialogs retain focus rather than accepting competing tray preview/refresh actions.
- The instance guard uses a named mutex per current user, data root and interactive session. A duplicate process posts a fixed Show-controls message and exits; it never forwards paths/arguments or requests a game launch. Settings writes are also serialized. Simultaneous sessions and aliased filesystem roots are not globally coordinated.
- Startup registration uses only the app's own current-user Run value, a bounded quoted local `GameShelf.App.exe` path and fixed `--logon`. Unsupported/UNC/dotnet-host paths cannot register, and a conflicting foreign value is preserved. Registry state is authoritative in the dialog. A failed JSON save attempts to restore a changed registration; a crash between two different storage systems cannot make them atomic. Disable/re-enable startup after moving the application. Logon-style launches hide controls only after successful saved desktop attachment, with readable settings and a usable tray.
- Refresh and artwork loading continue while controls are hidden. No idle library/artwork polling is added; the existing desktop debounce timer is event-triggered and stops at idle. Case animation, dimensions and launch validation remain unchanged.

## Research

Microsoft documents [notification-area registration, callbacks and removal](https://learn.microsoft.com/en-us/windows/win32/shell/notification-area) and [current-user Run keys](https://learn.microsoft.com/en-us/windows/win32/setupapi/run-and-runonce-registry-keys). These are isolated in the Windows adapters. Windows controls tray promotion and logon scheduling; an accepted Run entry is not evidence that a real logon has been exercised.

## Windows evidence and reference comparison

Host: Windows 11 **10.0.26200**, x64, native .NET SDK **10.0.401** through WSL. Captures report **96 DPI / 100%**. Required restore/Release build passes with **zero warnings/errors**. Core, discovery, artwork, launching, WPF, hosting and settings smoke checks pass. The hosting suite's opt-in actual Explorer checks and the settings suite's actual tray registration/recreation callback also pass.

The new suite checks settings across store instances, last-good backups, cancelled/failed writes, bounds, malformed/unknown/future schemas, version upgrade, preserved reset, external schema changes, invalid/newer backup preservation even with a valid primary, absent/hidden ordering, negative monitor origins and DPI-aware placement. It checks startup-write failure before save, startup rollback after save failure, no registration on load/reset/runtime save, native fixed quoted Run commands, foreign entry preservation, instance isolation, native tray callbacks/menu routing/disposal and an actual WPF settings save. Registry tests use a unique owned value and a never-executed fixture; cleanup removes only that value. Existing regression checks prove manual/artwork persistence remains usable.

Actual `CopyFromScreen` evidence uses neutral temporary Windows backdrops and marked demo placeholders. The original local eight-second reference frame was inspected; no reference video, wallpaper or third-party game artwork is redistributed.

| State | Before | After |
| --- | --- | --- |
| Default idle | [Phase 5 baseline](evidence/phase-06/before-idle.png) | [Phase 6 idle](evidence/phase-06/after-idle.png) |
| Default expanded cover | [Before hover](evidence/phase-06/before-hover.png) | [After hover](evidence/phase-06/after-hover.png) |
| Settings | — | [Actual dialog](evidence/phase-06/settings-dialog.png) |
| Hidden/reordered cases | — | [Saved shelf](evidence/phase-06/managed-shelf.png), [fresh-process shelf](evidence/phase-06/restarted-shelf.png) |
| Tray | — | [Actual native-callback popup](evidence/phase-06/tray-menu.png) |
| Explorer shelf | [Phase 5 desktop](evidence/phase-05/desktop-hover.png) | [Phase 6 desktop](evidence/phase-06/desktop-hover.png) |

Measurements: [before](evidence/phase-06/before-evidence.json), [after](evidence/phase-06/after-evidence.json), [pixel comparison](evidence/phase-06/pixel-comparison.json), [settings/restart/tray](evidence/phase-06/settings-evidence.json) and [desktop](evidence/phase-06/desktop-evidence.json).

The actual settings helper hides the first demo and moves the last one up, saves a primary-monitor choice, horizontal position 0.25 and bottom offset 40, then verifies ordering and physical window position after restart. It exercises physical menu clicks for hidden refresh, preview, settings and full exit; a duplicate process restores hidden controls and exits. A fresh `--logon` launch restores the saved desktop preference and hides controls after attachment. Native callbacks open the popup; physical right/left clicks on the system tray icon itself are not claimed. No user game, live artwork service, real startup checkbox or normal settings store is invoked.

| Comparison at 100% | Result | Reference / remaining difference |
| --- | --- | --- |
| Idle / expanded case | 50 × 430 / 294 × 442 before and after | Source estimates ≈50 × 430 / 294 × 442 |
| Default shelf pixels | Identical for idle, first/last hover and keyboard focus within the shelf region | Proves baseline retained; reference art/shadow acceptance stays open |
| Preview toolbar | Added Settings button; 8,747 differing pixels confined to y=8–33 | Control-window change only; not part of the desktop shelf |
| Desktop placement | Left 440, top 542, child 1040 × 486 before and after | Existing placement retained at the tested work area/DPI |
| Saved preferences | Seven packed demo spines, reordered last case; saved position restored | Intentional user choice, not a new visual reference |
| Artwork / row extent | Marked placeholders, same 2-DIP gaps and 240-ms easing | Real art, palette/crop, source row extent and exact easing/shadow acceptance remain open |

Initial verification caught an `InvalidDataException` that was not covered by the storage-error classifier; corrupt settings now recover safely. The first settings capture used a title-only checkbox locator while its actual accessible name includes the platform; the helper now uses the complete name. An interrupted helper left its owned hidden preview open and blocked an intermediate rebuild; that owned process was removed, the build reran cleanly, and the final helpers leave no app processes. A placement review caught the drawing gutter incorrectly contributing an extra 8-DIP upward shift; the final desktop capture matches the Phase 5 native coordinates. Capture helpers now isolate preferences so runtime mode checks cannot alter normal user settings or startup.

## Remaining acceptance

- Exercise a real Windows logon/reboot from a stable local installation, Windows Startup-app disable/delay behavior and removal after relocation. `--logon` and registry round-trips are separate evidence.
- Check physical tray-icon mouse/keyboard activation, actual Explorer restart and tray recovery in the user's overflow/visibility configuration. Native callbacks and actual menu clicks do not establish those paths.
- Repeat on Windows 10, actual 125%/150% scaling and mixed DPI, with real monitor removal/reconnection and saved placement. Unit placement calculations are not actual display tests.
- Review recovery/reset UX on real interrupted/denied writes. Settings and registry changes cannot form one crash-atomic transaction; backups/archives have no global quota. Aliased data paths and concurrent interactive sessions are not coordinated.
- Earlier visual, real-game discovery/launch and live SteamGridDB acceptance remains open. Obtain checklist review before Phase 7; Phase 6 remains **in progress**, not complete.
