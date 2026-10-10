# Phase 7 — Testing, packaging and release

**Status:** In progress; release engineering begins at the user's explicit request. No public release or clean-machine/visual acceptance is claimed.
**Branch:** `phase-07/portable-release`
**Baseline:** `bc9c85c` (merged Phase 6 PR #6).

Earlier phases retain their open acceptance, including exact artwork/reference fidelity, Windows 10/mixed DPI, actual Explorer restart/logon and real platform launches. Starting this phase does not mark them complete.

## Small implementation plan

1. Reuse the seven existing automated core/provider/artwork/launch/settings/WPF/hosting suites. Add one Windows runner with fail-fast exit handling and a portable-package integration check that exercises the shipped executable using isolated data, verifies bundled runtime/provenance/checksums and rejects tampered archives. Keep real games, credentials and the user's startup entry untouched.
2. Publish an untrimmed, self-contained `win-x64` folder in a portable ZIP with a version, source commit, bundled runtime identity, per-file SHA-256 manifest and archive checksum. Include usage, removal/rollback, release notes and the runtime's actual license/notices. Produce CI artifacts after regression checks; do not automatically publish GitHub releases.
3. Document a release-blocking Windows manual matrix: Windows 10/11, actual DPI/multiple monitors, shell lifecycle, real platform launches, startup, offline operation, upgrade/removal and a clean machine without .NET. Prefer portable distribution provisionally; defer an installer until clean-machine results justify one. Record source-license uncertainty without inventing a license grant.
4. Run required native Windows restore/Release build and all seven suites. Build/extract/verify/run the package on the available Windows desktop and capture its idle/hover/focus states using the existing helper. Compare packaged and baseline rendering; placeholders do not satisfy final visual acceptance.
5. Update README, phase status, evidence and remaining limitations. Prepare one reviewer-ready Phase 7 PR; retain pending release gates explicitly.

**Affected files:** `scripts/` test/package helpers, app publish profile/version metadata, Windows CI, `docs/releases/`, this phase plan and evidence, README/implementation status. No changes to case geometry, game discovery contracts or launching.

**Ownership:** One owner, sequential implementation and verification; no delegated agents.

## Acceptance checklist

- [ ] Required Windows restore/build and all existing automated suites pass through a shared runner.
- [ ] Self-contained x64 archive includes correct executable/runtime, provenance, hashes, documentation and bundled third-party notices; malformed/tampered packages fail verification.
- [ ] Extracted package starts with isolated data without an SDK/shared runtime dependency, exits cleanly, and makes no startup registration on first launch.
- [ ] Packaged Windows screenshots compared with the baseline and reference; marked placeholder limitations recorded.
- [ ] Manual regression/compatibility matrix, clean install/removal, upgrade/rollback and release notes documented.
- [ ] Fresh Windows machine without .NET can extract, use and remove the app; optional data/credential cleanup and startup removal verified.
- [ ] Final source/license decision, visual acceptance and remaining lifecycle/platform gates reviewed before a public release.

## Risks and rollback

- Bundled runtime increases archive size and must be rebuilt for servicing updates. WPF stays untrimmed, with no single-file extraction or AOT changes. x86/ARM64 builds are outside this candidate.
- Hashes establish integrity relative to the manifest, not publisher authenticity. The candidate is unsigned; do not imply signing or SmartScreen acceptance. Do not distribute API keys, user data or third-party artwork.
- A portable folder is not a portable data store: defaults remain under the current user's local application data and Credential Manager. Startup is opt-in and must be disabled before moving/removing the executable. Removal instructions distinguish explicit data retention from complete removal; no arbitrary recursive deletion tool is added.
- CI and the existing Windows desktop cannot establish clean-machine, actual reboot, Windows 10/DPI or final visual acceptance. Keep those as blocking manual gates.
- No repository license exists at baseline. Bundled Microsoft notices do not grant rights to repository source; the owner must choose redistribution terms before a public release.
- Roll back this branch to `bc9c85c`; package/test tooling makes no persistent OS changes. For a deployed candidate, disable startup, exit and replace the whole application folder with the previous known-good package. Preserve/back up user stores deliberately before downgrade; unsupported schemas remain protected by existing recovery.
