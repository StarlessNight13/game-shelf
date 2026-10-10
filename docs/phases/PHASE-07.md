# Phase 7 — Testing, packaging and release

**Status:** In progress; preview packaging and automated integration verified on Windows 11 at 100%. Clean-machine/full-matrix, final visual, owner licensing and reviewer acceptance remain pending. No public release is claimed.
**Branch:** `phase-07/portable-release`
**Baseline:** `bc9c85c` (merged Phase 6 PR #6).

Earlier phases retain their open acceptance, including exact artwork/reference fidelity, Windows 10/mixed DPI, actual Explorer restart/logon and real platform launches. Starting this phase does not mark them complete.

## Small implementation plan

1. Reuse the seven existing automated core/provider/artwork/launch/settings/WPF/hosting suites. Add one Windows runner with fail-fast exit handling and a portable-package integration check that exercises the shipped executable using isolated data, verifies bundled runtime/provenance/checksums and rejects tampered archives. Keep real games, credentials and the user's startup entry untouched.
2. Publish an untrimmed, self-contained `win-x64` folder in a portable ZIP with a version, source commit, bundled runtime identity, per-file SHA-256 manifest and archive checksum. Include usage, removal/rollback, release notes and the runtime's actual license/notices. Produce CI artifacts after regression checks; do not automatically publish GitHub releases.
3. Document a release-blocking Windows manual matrix: Windows 10/11, actual DPI/multiple monitors, shell lifecycle, real platform launches, startup, offline operation, upgrade/removal and a clean machine without .NET. Prefer portable distribution provisionally; defer an installer until clean-machine results justify one. Record source-license uncertainty without inventing a license grant.
4. Run required native Windows restore/Release build and all seven suites. Build/extract/verify/run the package on the available Windows desktop and capture its idle/hover/focus states using the existing helper. Compare packaged and baseline rendering; placeholders do not satisfy final visual acceptance.
5. Update README, phase status, evidence and remaining limitations. Prepare one reviewer-ready Phase 7 PR; retain pending release gates explicitly.

**Affected files:** `scripts/` test/package helpers and preview capture keyboard injection, app publish profile/version metadata, Windows CI, `docs/releases/`, this phase plan and evidence, README/implementation status. No changes to case geometry, game discovery contracts or launching.

**Ownership:** One owner, sequential implementation and verification; no delegated agents.

## Local manual-testing launcher plan

- Add `Start-App.cmd` at the repository root and `scripts/Start-App.ps1` so a Windows user can rebuild the current source and open the app without typing the build commands. Resolve the project from the script location, independently of the caller's working directory.
- Default to the visible preview window; support explicit desktop/installed-game selection, isolated test data, sample artwork, Debug/Release configuration and an alternate .NET executable. Keep existing app settings behavior and make build/startup failures visible.
- Affected files: the two launchers, README quick start and this plan. No UI, discovery, launch-service or shell-hosting changes.
- Validation: required native Windows restore/Release build/Core smoke check; PowerShell 5.1 launch and clean exit with isolated demo data; invocation from another directory and a path containing spaces; missing SDK/build-failure reporting and batch-wrapper exit handling. No new permanent test suite for this small helper.
- Risks: source builds require the .NET 10 SDK; an existing instance may be running older code and lock build output. Tell the user to exit before rebuilding. Normal runs use existing user data unless an isolated directory is supplied. Rollback: remove the two launchers and revert only their README/plan additions.
- Status: implemented and verified on Windows 11. Native restore/Release build passed with zero warnings/errors, and all seven existing smoke suites passed. Windows PowerShell 5.1 batch launch from another working directory showed eight inert demo cases and exited cleanly; missing executable, runtime-only SDK selection and build failures returned exit code 1 with visible guidance, including a script path containing spaces. PowerShell 7.6.6 direct Release launch passed with an explicit SDK and relative data/artwork paths containing spaces. The helper reuses an existing user-local development SDK or PATH and installs nothing. Windows 10 remains unverified; existing Phase 7 release gates remain open.

## Acceptance checklist

- [x] Required Windows restore/build and all existing automated suites pass through a shared runner.
- [x] Self-contained x64 archive includes correct executable/runtime, provenance, hashes, documentation and bundled third-party notices; malformed/tampered packages fail verification.
- [x] Extracted package starts with isolated data without an SDK/shared runtime dependency, exits cleanly, and makes no startup registration on first launch. Actual bundled coreclr path observed on an existing Windows host; fresh-machine acceptance is separate.
- [x] Packaged Windows screenshots compared with the baseline and reference; marked placeholder limitations recorded.
- [x] Manual regression/compatibility matrix, clean install/removal, upgrade/rollback and release notes documented.
- [ ] Fresh Windows machine without .NET can extract, use and remove the app; optional data/credential cleanup and startup removal verified.
- [ ] Final source/license decision, visual acceptance and remaining lifecycle/platform gates reviewed before a public release.

## Risks and rollback

- Bundled runtime increases archive size and must be rebuilt for servicing updates. WPF stays untrimmed, with no single-file extraction or AOT changes. x86/ARM64 builds are outside this candidate.
- Hashes establish integrity relative to the manifest, not publisher authenticity. The candidate is unsigned; do not imply signing or SmartScreen acceptance. Do not distribute API keys, user data or third-party artwork.
- A portable folder is not a portable data store: defaults remain under the current user's local application data and Credential Manager. Startup is opt-in and must be disabled before moving/removing the executable. Removal instructions distinguish explicit data retention from complete removal; no arbitrary recursive deletion tool is added.
- CI and the existing Windows desktop cannot establish clean-machine, actual reboot, Windows 10/DPI or final visual acceptance. Keep those as blocking manual gates.
- No repository license exists at baseline. Bundled Microsoft notices do not grant rights to repository source; the owner must choose redistribution terms before a public release.
- Roll back this branch to `bc9c85c`; package/test tooling makes no persistent OS changes. For a deployed candidate, disable startup, exit and replace the whole application folder with the previous known-good package. Preserve/back up user stores deliberately before downgrade; unsupported schemas remain protected by existing recovery.

## Implementation decisions

- The seven existing suites already provide independent core contracts and provider/settings/native integration coverage. A shared fail-fast Windows runner preserves them; the new package suite tests the shipped executable and distribution boundary rather than duplicating parser/storage tests.
- `Portable.pubxml` produces an untrimmed self-contained folder, with no single-file extraction, AOT or ReadyToRun changes. The publisher gives app/Core global symbol settings and excludes reference PDBs so private checkout paths are not shipped. Version `0.1.0-preview.1` is a candidate identifier, not a final release designation.
- A clean Git revision is required by default. Explicit `-AllowDirty` records that fact. SDK/runtime versions, source commit, official Desktop notice URLs and per-file SHA-256/size are stored in the manifest; the outer ZIP has a separate checksum. Windows PowerShell 5.1 and PowerShell 7 ZIPs use standard forward-slash paths. Existing output ZIPs are refused. ZIP creation happens in an owned staging directory before moving the finished artifact; temporary staging is removed on failure.
- Core runtime licenses/notices and the Desktop pack's license are copied from actual runtime packs. Desktop pack `10.0.12` omits notices; WPF and Windows Forms notices are fetched from each matching official `v10.0.12` tag. Missing notices fail packaging. No runtime, game artwork or reference media is committed to the repository. No app-time notice/package network request is added.
- The package check validates archive paths, duplicate names, extraction bounds, complete inventory/hashes, x64 PE identity, embedded app version/commit and runtime licenses/versions before executing a trusted candidate. It rejects modified documentation, extra payload files, traversal and case-duplicate ZIP entries. The executable runs from another working directory under a temporary path containing spaces, with isolated data and a minimal PATH/nonexistent DOTNET_ROOT. Observing its loaded `coreclr.dll` from the extraction establishes actual app-local runtime use without pretending this is a clean machine.
- The package suite checks eight default inert cases, full exit, seven hidden/reordered cases from a saved file on process restart, unchanged settings on load, unchanged startup registration and no application-folder writes. It cleans up only its owned temporary files/processes. It does not invoke installed games, remote artwork or a real startup entry.
- CI runs all suites, then publishes/verifies the package and retains ZIP/checksum/evidence for 14 days with read-only repository permission. There is no tag-triggered release/upload, installer, service, updater or source-license grant. The portable-vs-installer decision remains provisional until clean-machine results exist.

## Windows validation and artifact

Host: Windows 11 **10.0.26200**, x64, native .NET SDK **10.0.401** through WSL; captures report **96 DPI / 100%**. `Test-Windows.ps1` restores `GameShelf.slnx`, builds Release with **zero warnings/errors** and passes Core, discovery, artwork, launching, WPF, hosting and settings suites. The SDK used for this run is temporary and does not change the system PATH or SDK installation.

The committed-source candidate is built from **`e117e573d720af2488efbf133612e44319a73ca5`**, `sourceDirty: false`, with **409 payload files** and bundled **Microsoft.NETCore.App / Microsoft.WindowsDesktop.App 10.0.12**. The complete `0.1.0-preview.1` ZIP is approximately **61 MiB**. Its SHA-256 is `5198fad8caa68d1fe67ec976e33e650c65005f7a87c2aca672cfb9f7681b39a8`. Archives are ignored local/CI artifacts; see [package checks](evidence/phase-07/package-checks.json). The native Windows PowerShell 5.1 full package check and PowerShell 7.6.6 integrity-only check pass. Later capture-helper/evidence/documentation changes do not change the tested executable.

Initial verification corrected Windows PowerShell 5.1 multiline-expression/ZIP-type differences, ZIP separator normalization, absent-registry-value reading and BOM-free fixture settings. Inventory review found Core's reference PDB surviving app-only publish settings; global symbol settings now remove it and the verifier rejects PDBs. These were tooling/packaging corrections; no shelf geometry, provider or launch implementation changed.

Additional invocation captures repeatedly detected click/Enter but missed the Space dialog through the prior Windows Forms `SendKeys` helper. A separately focused native Space probe succeeded. The capture helper now checks case keyboard focus and sends explicit native down/up using Microsoft's [SendInput API](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput), with key release in `finally`. The full packaged interaction/click/Enter/Space capture passes with that helper; `Capture-Launching.ps1` also passes click/Enter/Space regression against its missing synthetic target. This fixes the verification path; no WPF input/launch code changed.

## Actual screenshots and reference comparison

The original Reddit video was inspected through the collaborative browser at its exposed **1920 × 1036** resolution and eight-second frame. No source media or third-party cover/wallpaper is redistributed. The existing helper captures the extracted package on the actual Windows desktop through `CopyFromScreen`, using an isolated data store and temporary neutral backdrop.

| State | Merged Phase 6 baseline | Extracted package |
| --- | --- | --- |
| Idle | [Baseline idle](evidence/phase-06/after-idle.png) | [Packaged idle](evidence/phase-07/packaged-idle.png) |
| First cover expanded | [Baseline hover](evidence/phase-06/after-hover.png) | [Packaged hover](evidence/phase-07/packaged-hover.png) |
| Keyboard focus | Earlier Phase 1 focus acceptance | [Packaged focus](evidence/phase-07/packaged-focus.png) |
| Last cover expanded | Earlier Phase 1 last-case acceptance | [Packaged last hover](evidence/phase-07/packaged-last-hover.png) |
| Inert invocation | Earlier Phase 5 demo behavior | [Actual packaged demo dialog](evidence/phase-07/demo-invocation.png) |

[Capture measurements/interaction](evidence/phase-07/packaged-evidence.json) show idle **50 × 430**, expanded **294 × 442**, eight cases, stationary hover, full mouse sweep, exit collapse, keyboard focus and inert click/Enter/Space invocation passing. [Pixel comparison](evidence/phase-07/pixel-comparison.json) finds **zero differing pixels** for idle/hover across both the entire 1040 × 544 preview and shelf region against the Phase 6 captures. Packaging retains the baseline rendering at this tested DPI.

Source estimates remain approximately 50 × 430 / 294 × 442 with 1–2-pixel gaps and cover lift. The candidate retains 2-DIP gaps and provisional 240-ms easing. Marked demo artwork, the eight-case row rather than the source's longer library, source palette/crop/shadows/exact easing and actual 125%/150% comparisons remain unaccepted. These are **package-regression screenshots**, not final matching screenshots. Desktop hosting is unchanged and its prior Windows 10/lifecycle gates remain open.

## Remaining release acceptance

Execute and review [MANUAL_REGRESSION.md](../releases/MANUAL_REGRESSION.md), including fresh-machine use/removal with no .NET, explicit retention versus complete data/credential removal, true logon/reboot, physical tray activation, Explorer restart, monitor/DPI changes, offline use and actual platform game launches. Obtain final permitted-art/reference comparisons and the owner's source redistribution terms. Follow [portable removal/rollback](../releases/PORTABLE.md), [release notes](../releases/RELEASE_NOTES.md) and [notices](../releases/THIRD_PARTY_NOTICES.md). Earlier phase checklists and reviewer approval remain open. Phase 7 is **in progress**, not complete.
