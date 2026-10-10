# 0.1.0-preview.1 — Phase 7 candidate

**Release status: review/testing only.** No final release or visual acceptance is declared. Consult the source commit and bundled runtime versions in `package-manifest.json`; local uncommitted packages are labelled `sourceDirty`.

This phase adds a self-contained Windows x64 portable ZIP, archive and per-file SHA-256 checks, source/version/runtime provenance, runtime licenses/notices, an extracted-executable integration check and one local/CI regression runner. CI retains tested candidates as artifacts; it does not publish GitHub releases. The portable format is provisional until clean-machine testing determines whether an installer is necessary.

The existing shelf provides slim DVD-style spines and hover expansion, opt-in Explorer hosting with preview fallback, local Steam/Epic/limited Store-GDK discovery and manual executable entries, explicit artwork selection/offline caching, validated platform/manual launch requests, saved placement/order/visibility, tray controls, duplicate-instance protection and opt-in logon registration. Demo entries remain inert. Discovery, launchers and hosting retain the limits in the phase plans; successful launch dispatch does not prove a game loaded.

Phase 8 source follow-ups move Fluent controls into the shelf, add explicit game actions and local metadata, fix rapid hover reversal, and keep dragging locked until enabled and bounded at monitor edges. Fresh launches and the development launcher now default to the Explorer desktop widget. Ordinary windows cover it; fullscreen coverage pauses its visual/input work until automatic resume. Explicit saved preview preferences and diagnostic `--preview` remain supported. The resident tray/listener remain active; real exclusive games and the cross-version/display matrix await acceptance.

## Known release blockers

- Exact reference appearance with permitted real cover/spine artwork is not accepted. The supplied screenshots show marked placeholders; source color/crop/shadows/easing, row extent and actual 125%/150% comparisons remain open.
- Windows 10, actual mixed DPI, monitor disconnect/reconnect, physical tray activation, actual Explorer restart and real reboot/logon need acceptance evidence.
- Real Epic/GDK discovery, real Steam/Epic/GDK/manual game launches, live SteamGridDB account compatibility and interrupted-write UX retain earlier phases' pending checks.
- Fresh-machine use/removal without preinstalled .NET, startup cleanup and deliberate data/credential retention/removal must pass the manual matrix.
- The owner must choose repository redistribution terms before a public release. Packages are unsigned; publisher-signing and Windows security prompt behavior are unverified.

## Upgrade/removal and reporting

Follow `PORTABLE.md` for whole-folder upgrade, opt-in data preservation, startup removal and rollback. The app has no automatic updater. Include package version/source commit, Windows version, DPI, scenario and a redacted error in a report. Exclude credentials, private paths, registry exports and third-party artwork. Reviewer approval of compilation does not close manual release gates.
