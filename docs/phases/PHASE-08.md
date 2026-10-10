# Phase 8 — Shelf hover menu

**Status:** Implemented and verified on Windows 11 at 100%; reviewer acceptance, Windows 10 and actual higher-DPI checks remain pending.
**Branch:** `phase-08/shelf-menu`
**Baseline:** `873c720` (merged Phase 7 PR #7).

The user requested moving the pictured toolbar into the shelf and revealing its menu items on hover. This is a focused visual/interaction follow-up, not completion of the earlier artwork, platform or release acceptance gates.

## Small implementation plan

1. Replace the separate toolbar with a narrow Game Shelf menu spine in the same bottom-aligned row as the cases. Expand it to the existing cover proportions and reveal the library, refresh/cancel, add executable, artwork, sources, monitor, settings, hosting and exit controls. Keep status inside this menu.
2. Share shelf hover ownership so the menu and game covers behave consistently. Keep the menu available during keyboard navigation and open selector popups; return to the narrow spine after interaction ends. Preserve preview dragging through the menu title.
3. Move the same menu between the preview and disposable desktop shelf; include its visible bounds in the native input region. Keep the independent owner/tray available for fallback, dialogs and exit, without a persistent external toolbar.
4. Run native Windows restore/Release build and the seven existing suites. Add focused WPF/native checks for hidden menu input, focus, animation reversal, placement and input regions. Capture before/after Windows idle, menu-hover and game-hover states, plus physical menu interactions and desktop/preview round trips using isolated inert demo data.
5. Record evidence and limitations here, update usage documentation and prepare one focused PR. Await review before further dependent work.

**Affected files:** `MainWindow.xaml[.cs]`, `Views/ShelfView.xaml[.cs]`, a reusable `Controls/ShelfMenu.xaml[.cs]`, relevant WPF/hosting tests and Windows capture helpers, README, this plan and owned evidence. Core game/discovery/launch contracts remain unchanged.

**Ownership:** One owner; sequential implementation and verification.

## Tests and acceptance

- [x] Native Windows restore and Release build; all seven smoke suites.
- [x] Packed menu spine at rest; hover reveals all existing controls and preserves case dimensions/gaps.
- [x] Stationary hover, reverse/sweep, menu-to-game transitions, keyboard navigation and selector popups.
- [x] Menu bounds included in desktop regions without intercepting transparent space or overriding desktop icons.
- [x] Desktop/preview round trip, empty shelf, refresh, dialogs, tray access and full exit remain usable.
- [x] Before/after actual Windows screenshots compared with the reference; differences and actual DPI recorded.
- [ ] Reviewer acceptance; Windows 10 and actual 125%/150% DPI remain unverified unless captured.

## Risks and rollback

- Animated centered rows move beneath the pointer. Keep a single shelf-level hover owner and ignore layout-only pointer events; check the menu's edge and stationary pointer physically.
- Focus and selector popups must not collapse the menu mid-interaction or expose invisible buttons. Test tab traversal and leaving a selector with the pointer outside the shelf.
- Reparenting a menu across disposable desktop views must recover when hosting fails/rebuilds. Keep the independent owner and tray, and check fallback and repeated mode switches.
- Placeholder cases prove geometry and menu behavior only; they do not satisfy artwork/reference acceptance. Do not redistribute reference media.
- Roll back this phase's commit(s) to `873c720`; no settings schema, startup registration or game data migration is introduced.

## Implementation and evidence

Validation host: Windows 11 **10.0.26200**, x64, .NET SDK **10.0.401**, actual **96 DPI / 100%**. Native .NET/WPF and screenshot helpers ran through Windows interop from WSL. Screenshots use `CopyFromScreen` on the real desktop with an owned neutral backdrop; all case graphics are repository placeholders. Reference frame `reference-03.png` and the Phase 1 source measurements were inspected locally; reference media is not redistributed.

The owner keeps the existing controls/event handlers in its WPF namescope and moves one menu control into the active shelf. The normal owner is hidden in desktop mode and restored if hosting returns to preview. The shelf includes the menu face in its bounded native region, so the existing desktop-icon exclusions still apply. Tray Show controls/duplicate activation reveal the desktop menu; it remains behind normal windows, and tray Preview mode provides foreground access. Selector popups and keyboard focus keep the menu open; hidden actions cannot take clicks or enter Tab navigation. Animation reverses from the current value and repeated pointer motion does not restart an opening transition.

| State | Before | After |
| --- | --- | --- |
| Preview idle | [External toolbar](evidence/phase-08/before-idle.png) | [Packed menu spine](evidence/phase-08/after-idle.png) |
| Game cover | [Previous game hover](evidence/phase-08/before-hover.png) | [Game hover beside menu spine](evidence/phase-08/after-hover.png) |
| Menu hover / focus | — | [Hover controls](evidence/phase-08/after-menu-hover.png), [keyboard focus](evidence/phase-08/after-menu-focus.png) |
| Desktop idle / menu | — | [Desktop spines](evidence/phase-08/desktop-idle.png), [desktop menu](evidence/phase-08/desktop-menu-hover.png) |
| All games hidden | — | [Menu with empty-shelf notice](evidence/phase-08/empty-shelf-menu.png) |

| Comparison at 100% | Before | After / reference difference |
| --- | --- | --- |
| Game spine / cover | 50 × 430 / 294 × 442 | Unchanged; within the source's estimated ±2 px dimensions |
| Menu spine / front face | Separate 32 px-high toolbar | 50 × 430 / 294 × 442, with the same 2 px gap and 8 px lift as the cases |
| Preview bounds | 1040 × 544 | 1040 × 486; toolbar/footer removed, 8 px drawing gutter retained for shadows |
| Idle row | Eight demo spines | Eight demo spines plus one menu spine; idle extent grows by 52 px and remains centered |
| Source fidelity | Placeholder art and separate controls | Menu integration is the requested addition; placeholder palette/art, source DPI, complete row extent and exact easing acceptance remain open |

Required restore/Release build passed with zero warnings/errors, and all seven suites passed. The WPF suite checks hidden action focus, animation reversal, packed spacing, selector/focus retention and the existing case overflow/artwork behavior. Native-region checks cover idle/expanded menu bounds and desktop-icon priority.

Recorded desktop interactions: [preview/menu/artwork](evidence/phase-08/after-evidence.json), [baseline](evidence/phase-08/before-evidence.json), [Explorer hosting](evidence/phase-08/desktop-evidence.json), [settings/tray/empty shelf](evidence/phase-08/settings-evidence.json), [inert click/Enter/Space](evidence/phase-08/invocation-evidence.json) and [fixture refresh/Sources](evidence/phase-08/discovery-evidence.json). Physical checks cover stationary hover, full case sweep, menu control visibility, a monitor dropdown with the pointer outside the shelf, Tab entry, runtime Preview switching, saved settings/restart, duplicate activation, hidden refresh and complete exit. Startup registration and real games were untouched. An empty-shelf capture exposed a notice overlapping the title; the notice now appears inside the expanded menu. One combined capture lost foreground focus before an invocation check and stopped without sending input; the separate owned-window click/Enter/Space run passed.

Remaining acceptance: reviewer checklist, actual Windows 10/125%/150% scaling, actual Explorer restart/logon and earlier artwork/platform/release gates. Current evidence proves this menu change and its tested interactions, not final reference or release acceptance.
