# 0.1.0-preview.1 — Portable preview candidate

**Release status: review/testing only.** No final release or visual acceptance is declared. Consult the source commit and bundled runtime versions in `package-manifest.json`; local uncommitted packages are labelled `sourceDirty`.

Packaging provides a self-contained Windows x64 portable ZIP, archive and per-file SHA-256 checks, source/version/runtime provenance, runtime licenses/notices, an extracted-executable integration check and one local/CI regression runner. CI retains tested candidates as artifacts; it does not publish GitHub releases. The portable format is provisional until clean-machine testing determines whether an installer is necessary.

The shelf provides slim DVD-style spines and hover expansion, Explorer hosting with preview fallback, local Steam/Epic/limited Store-GDK discovery and manual executable entries, validated platform/manual launch requests, saved placement/order/visibility, tray controls, duplicate-instance protection and opt-in logon registration. Demo entries remain inert. Discovery, launchers and hosting retain the limits in the [release checklist](MANUAL_REGRESSION.md); successful launch dispatch does not prove a game loaded.

The shelf's Fluent menu exposes quick actions; game menus provide Play, metadata, artwork, ordering and removal. Rapid hover reversal reconciles pointer state. Dragging stays locked until enabled and stops at monitor work-area edges. Fresh launches and the development launcher default to the Explorer desktop widget. Ordinary windows cover it; fullscreen coverage pauses its visual/input work until automatic resume. Explicit saved preview preferences and diagnostic `--preview` remain supported. The resident tray/listener remain active; real exclusive games and the cross-version/display matrix await acceptance.

Central Settings provides General, Shelf layout, Library & sources and Artwork categories. One saved artwork connection supplies conservative automatic matching and derived spines, with retry/cancellation, offline caching and manual overrides. Per-game editors reuse that connection. Live-account compatibility and real-library match acceptance remain pending.

Shelf layout now saves a 50–150% Item size preference with a reset to 100%. It scales the physical cases and menu in preview and desktop modes. Settings navigation uses rounded rows and a selection marker, with extra space below each page. Saved API keys remain masked; successful checks show a green Connected badge and failed checks show red. Double-clicking an Artwork result opens that game's editor.

Cases and the shelf menu now have flat faces without inset shading. Hover expands their width while keeping the same height and vertical position at every item size; the artwork editor matches those dimensions.

Left-clicking a case or pressing Enter/Space now requests a launch directly. Right-click opens its actions menu; the context-menu key and Shift+F10 retain keyboard access. Menu Play uses the same validated launch path, and demos remain inert.

The selected cover now shows animated **Launching…** feedback during validation/dispatch, followed by green **Launch requested** or red **Launch failed**. The outline, spinner and progress line respect Windows animation preferences and preserve fixed case height. Clicking outside game actions closes the menu in preview and desktop modes and passes the click through to its target.

## Known release blockers

- Exact reference appearance with permitted real cover/spine artwork is not accepted. The supplied screenshots show marked placeholders; source color/crop/shadows/easing, row extent and actual 125%/150% comparisons remain open.
- Windows 10, actual mixed DPI, monitor disconnect/reconnect, physical tray activation, actual Explorer restart and real reboot/logon need acceptance evidence.
- Real Epic/GDK discovery, real Steam/Epic/GDK/manual game launches, live SteamGridDB account compatibility, automatic matching on real libraries and interrupted-write UX require acceptance checks.
- Fresh-machine use/removal without preinstalled .NET, startup cleanup and deliberate data/credential retention/removal must pass the manual matrix.
- The owner must choose repository redistribution terms before a public release. Packages are unsigned; publisher-signing and Windows security prompt behavior are unverified.

## Upgrade/removal and reporting

Follow [PORTABLE.md](PORTABLE.md) for whole-folder upgrade, opt-in data preservation, startup removal and rollback. The app has no automatic updater. Include package version/source commit, Windows version, DPI, scenario and a redacted error in a report. Exclude credentials, private paths, registry exports and third-party artwork. Reviewer approval of compilation does not close manual release gates.
