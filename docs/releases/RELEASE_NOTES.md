# Game Shelf 1.0 releases

**Initial release: v1.0.0.** Later successful main pushes increment the patch version automatically. GitHub publishes these as stable releases with Windows x64 installer and portable downloads. Consult the exact version, source commit and bundled runtime versions in `package-manifest.json`; local uncommitted packages are labelled `sourceDirty`. The validation still pending below remains recorded.

Packaging provides a self-contained Windows x64 portable ZIP and a per-user `Setup.exe` built from the same verified payload. Both downloads have SHA-256 sidecars; payload files have individual hashes, source/version/runtime provenance and runtime licenses/notices. CI runs the regression suites, portable startup/preferences checks and installer payload/startup/uninstall checks before publication. Pull requests and manual workflow runs retain artifacts without publishing. Installer removal preserves user data/credentials and removes only its own exact opt-in logon command. Clean-machine and Windows security-prompt acceptance remain pending.

The shelf provides slim DVD-style spines and hover expansion, Explorer hosting with preview fallback, local Steam/Epic/limited Store-GDK discovery and manual executable entries, validated platform/manual launch requests, saved placement/order/visibility, tray controls, duplicate-instance protection and opt-in logon registration. Demo entries remain inert. Discovery, launchers and hosting retain the limits in the [release checklist](MANUAL_REGRESSION.md); successful launch dispatch does not prove a game loaded.

The shelf's Fluent menu exposes quick actions; game menus provide Play, metadata, artwork, ordering and removal. Rapid hover reversal reconciles pointer state. Dragging stays locked until enabled and stops at monitor work-area edges. Fresh launches and the development launcher default to the Explorer desktop widget. Ordinary windows cover it; fullscreen coverage pauses its visual/input work until automatic resume. Explicit saved preview preferences and diagnostic `--preview` remain supported. The resident tray/listener remain active; real exclusive games and the cross-version/display matrix await acceptance.

Central Settings provides General, mode-specific Shelf options or Dock options, Library & sources, Artwork and Appearance categories; the layout-specific options pages appear only for the selected layout. One saved artwork connection supplies conservative automatic matching and derived spines, with retry/cancellation, offline caching and manual overrides. Per-game editors reuse that connection. Live-account compatibility and real-library match acceptance remain pending.

Settings → General offers a user-initiated stable GitHub release check and, for the standard per-user installation using the normal data folder, a separately requested installer download with SHA-256 verification and Setup handoff. Portable and nonstandard installations require manual upgrades. The installer remains unsigned; checksum verification does not authenticate the publisher. Actual Windows upgrade and restart acceptance remains pending.

Settings → Shelf options saves a 50–150% Item size preference with a reset to 100%. It scales the physical cases and menu in preview and desktop modes. Settings navigation uses rounded rows and a selection marker, with extra space below each page. Saved API keys remain masked; successful checks show a green Connected badge and failed checks show red. Double-clicking an Artwork result opens that game's editor. Dock options provides its own size, placement and frosted-glass tray controls and appears only in Dock mode.

Cases and the shelf menu now have flat faces without inset shading. Hover expands their width while keeping the same height and vertical position at every item size; the artwork editor matches those dimensions.

The left-hand menu spine is replaced by a shelf board under the cases. Clicking it (or Enter/Space/Down) opens a dropdown with Refresh, Add game, Settings and Exit instead of expanding. Settings → Shelf options → Shelf board customizes its text, text color, height, width (fit to the games or fixed), the radius of each corner and background color or local PNG/JPEG image; the dropdown has its own text size and no longer scales with Item size. The shelf window also widens to fit an opened cover, so hovering no longer shows a scrollbar while the library fits on the monitor. Desktop-mode and visual acceptance remain pending.

Left-clicking a case or pressing Enter/Space now requests a launch directly. Right-click opens its actions menu; the context-menu key and Shift+F10 retain keyboard access. Menu Play uses the same validated launch path, and demos remain inert.

The selected cover now shows animated **Launching…** feedback during validation/dispatch, followed by green **Launch requested** or red **Launch failed**. The outline, spinner and progress line respect Windows animation preferences and preserve fixed case height. Clicking outside game actions closes the menu in preview and desktop modes and passes the click through to its target.

## Known limitations and pending validation

- Exact reference appearance with permitted real cover/spine artwork is not accepted. The supplied screenshots show marked placeholders; source color/crop/shadows/easing, row extent and actual 125%/150% comparisons remain open.
- Windows 10, actual mixed DPI, monitor disconnect/reconnect, physical tray activation, actual Explorer restart and real reboot/logon need acceptance evidence.
- Real Epic/GDK discovery, real Steam/Epic/GDK/manual game launches, live SteamGridDB account compatibility, automatic matching on real libraries and interrupted-write UX require acceptance checks.
- Fresh-machine use/removal without preinstalled .NET, startup cleanup and deliberate data/credential retention/removal must pass the manual matrix.
- Repository redistribution terms remain undecided; release publication adds no source/binary license grant. Packages are unsigned; publisher-signing and Windows security prompt behavior are unverified.

## Upgrade/removal and reporting

Follow [PORTABLE.md](PORTABLE.md) for whole-folder upgrade, opt-in data preservation, startup removal and rollback. Update checks, downloads and installation require user action. Include package version/source commit, Windows version, DPI, scenario and a redacted error in a report. Exclude credentials, private paths, registry exports and third-party artwork. Reviewer approval of compilation does not close manual release gates.
