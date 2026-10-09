# Phase 4 — Artwork selection and cache

**Status:** In progress; artwork baseline implemented and verified on Windows 11 at 100%. Live account/API compatibility, Windows 10/scaling and checklist review remain pending.
**Branch:** `phase-04/artwork-selection-cache`
**Baseline:** `aa66384` (merged Phase 3 PR #3; Windows CI passed).

The user explicitly requested Phase 4 after merging Phase 3. Earlier visual, lifecycle and real-library acceptance remains open; the merge and this request do not mark those checks complete.

## Small implementation plan

1. Add UI-neutral artwork records and a SteamGridDB client contract in Core. Implement bounded HTTPS search/portrait lookup/download in the app, with cancellation, timeouts, explicit rate-limit errors and no automatic requests during discovery/startup. Keep credentials and artwork metadata separate from inert launch data.
2. Store the user-provided API key in Windows Credential Manager. Add an atomic, bounded per-game cover/spine override cache under user-local application data, with image validation, replacement, refresh/reset and offline reload. Keep prior artwork when a request, decode or save fails.
3. Add an explicit artwork dialog reachable from the preview controls. Let users confirm search matches and portrait covers, import authorized local cover/spine images, refresh and reset individual faces, manage/remove the key and cancel work. Preserve packed case dimensions and centered aspect-preserving crop; do not imply downloaded covers provide true spine art.
4. Add meaningful HTTP/cache/secret-store/decoder checks using owned synthetic images and fake HTTP responses. Run native Windows restore, Release build and all smoke checks. Collect before/after actual Windows screenshots, including cached artwork and the picker; inspect the existing reference frame and record remaining differences. No third-party images or keys enter the repository.
5. Update documentation and limitations, prepare one reviewer-ready Phase 4 PR, and stop before Phase 5 pending review.

**Affected files:** Core `Artwork/` contracts; app `Artwork/` client/cache/credential/dialog; shelf presentation and main-window controls; artwork smoke tests, solution/CI, capture helper, README and implementation status.

**Ownership:** One owner; sequential implementation and verification. No delegated agents.

## Acceptance checklist

- [x] Native Windows restore/Release build/core and existing regression checks pass.
- [x] Search/match/portrait selection, error/rate-limit/timeout/cancellation and bounded download checks pass without a live key.
- [x] Atomic replacement, independent face reset, fresh-store/offline reload, concurrent writes and corrupt-image/storage fallback checked.
- [x] Windows user-scoped key save/read/remove checked using a uniquely named synthetic credential; no real account credential read or modified. Keys absent from JSON/output and HTTP image requests.
- [x] Actual Windows captures show unchanged spine/cover geometry, non-stretched artwork and the picker.
- [ ] Live SteamGridDB account/API compatibility, Windows 10/DPI matrix and reviewer acceptance recorded.

## Risks and rollback

- API formats/terms can change. Verify official documentation; do not scrape covers or retry indefinitely. External game matches require user confirmation.
- Images and metadata are untrusted. Restrict HTTPS destinations, redirects, size/dimensions/formats and sanitize public errors. Never pass metadata to a process/shell.
- Cache writes can fail or be interrupted. Use content-addressed files and atomic selection replacement; preserve unreadable storage and prior selections. Separate processes may race; explicitly document coordination limits.
- Cached community artwork is not a redistribution license. Download only at user request; record source attribution locally and document rights. Commit only synthetic test art.
- Roll back this phase to `aa66384`. User-local artwork/credential data can be removed separately; no launcher, shell registration or startup changes are introduced.

## Research and implementation decisions

- Checked the official [API v2 documentation](https://www.steamgriddb.com/api/v2) / [OpenAPI specification](https://www.steamgriddb.com/static/openapi.yml) on 2026-10-09: bearer authentication, autocomplete search, game-ID grid lookup, portrait dimensions and static PNG/JPEG filters. Image width/height fields are also present in the service's [own client declarations](https://github.com/SteamGridDB/node-steamgriddb/blob/master/src/index.ts). No implementation code was copied and no extra NuGet package was added.
- Artwork records and `ISteamGridDbClient` live in Core; HTTP, WPF decoding, files and Windows credentials live in the app. Matching is explicit by title and does not rewrite any discovered game's identity or inert launch metadata. The picker shows title/platform so entries from different sources can be distinguished. It offers the first 50 results, not pagination or automatic library downloads.
- API traffic uses the fixed `www.steamgriddb.com` endpoint, while image traffic accepts only HTTPS on `cdn2.steamgriddb.com` with no user info, custom port or fragment. The production handler rejects redirects and uses no cookies/ambient credentials. API authorization is per request and absent from CDN requests; transport/server-body details are replaced with fixed public errors. Inputs/body size, image format/dimensions and a 20-second request deadline are bounded. HTTP 429 honors Retry-After (1 second to 1 hour, default 60 seconds); there are no automatic retries.
- [Windows generic credentials](https://learn.microsoft.com/en-us/windows/win32/api/wincred/nf-wincred-credwritew) use a [current-user credential set with local-machine persistence](https://learn.microsoft.com/en-us/windows/win32/api/wincred/ns-wincred-credentialw), accessed through isolated `CredReadW` / `CredWriteW` / `CredDeleteW` interop. The masked input is cleared after save/remove/close, and unmanaged temporary key bytes are zeroed before release. The key is never placed in the command line, source, selection JSON, image requests or public errors. As with ordinary bearer authentication, managed strings briefly exist in process memory.
- Each provider-qualified game ID maps to a SHA-256 cache directory. Each face's selection stores only a content hash, fit mode and optional service attribution; local source paths are not persisted. Immutable validated blobs precede atomically replaced selection JSON. A per-game file lock excludes readers/writers across processes, preserving independent face changes. Missing/corrupt images show fallback; invalid selection JSON is preserved and blocks modifications. Successful replacement/reset removes unreferenced image blobs; interrupted writes can leave orphan blobs until a later successful edit. There is no global quota/purge yet.
- Background loading returns frozen bitmaps; generation/cancellation checks prevent a previous library/cache load replacing a newer shelf. Both existing and newly created desktop shelves receive the current cache snapshot. The picker is a modal normal control window; it is not a new desktop dashboard. Cases retain their inert information actions.
- PNG/JPEG decoding verifies signatures, static frame count, 4096-pixel side / 12-million-pixel limits and downscales to at most 660 × 930. Cover/spine images are independent. The default centered crop and optional persisted whole-image fit preserve aspect ratio. In fit mode, the case shell supplies letterboxing rather than exposing placeholder text beneath the image. Arbitrary crop rectangles, WebP/animated assets and automatic synthesized spines are not implemented.
- Checked the service's [terms](https://www.steamgriddb.com/terms), which restrict personal/non-commercial use, redistribution and automated access. The product exposes only user-requested documented API actions; it does not infer blanket redistribution rights for community uploads. README links the terms/privacy policy and identifies what each request sends. No third-party artwork is distributed.

## Windows evidence and reference comparison

Host: Windows 11 **10.0.26200**, x64, .NET SDK **10.0.401**, invoked natively through WSL. Final required solution restore/Release build passes with **zero warnings/errors**. Core, discovery, artwork, WPF and hosting smoke checks pass. The additional actual Explorer hosting/recovery check passes with `--desktop`.

Artwork checks use fake HTTP responses with the real client/parser and owned PNG data: title escaping, bearer/CDN separation, portrait/host filtering, malformed/negative service data, 401, 429 cooldown, redirects, known/unknown-length oversized downloads, cancellation, timeout error mapping and sanitized transport errors. A real WPF picker exercises search, match, cover preview, explicit save, fit, remote refresh, reset and cancel. Opening it makes zero HTTP requests. Native Credential Manager roundtrip/removal uses a random test target and synthetic value, removed in `finally`. Cache checks cover fresh instances without any HTTP client, failed/cancelled replacements, independent faces, concurrent instances, cleanup, corrupt metadata preservation and corrupt/oversized image fallback.

Actual Windows `CopyFromScreen` captures use a temporary neutral backdrop. The **before** executable was rebuilt from a clean `aa66384` archive; **after demo** uses an empty isolated cache; **cached** uses eight owned synthetic cover/spine images in a temporary cache deleted afterward. Normal windows are temporarily minimized/restored with `-IsolateDesktop`, and captures check window ownership/occlusion before reading pixels. No account key, downloaded cover, private file path or unrelated desktop content is committed.

| State | Before | After |
| --- | --- | --- |
| Demo idle | [Baseline](evidence/phase-04/before-idle.png) | [Artwork control](evidence/phase-04/after-demo-idle.png) |
| Demo first cover | [Baseline hover](evidence/phase-04/before-hover.png) | [After hover](evidence/phase-04/after-demo-hover.png) |
| Owned cached images | — | [Idle](evidence/phase-04/cached-idle.png), [cover](evidence/phase-04/cached-hover.png), [last cover](evidence/phase-04/cached-last-hover.png), [focus](evidence/phase-04/cached-focus.png) |
| Artwork picker | — | [Cached preview, fit and selection controls](evidence/phase-04/cached-artwork-picker.png) |

Measured evidence: [before](evidence/phase-04/before-evidence.json), [after demo](evidence/phase-04/after-demo-evidence.json), [cached](evidence/phase-04/cached-evidence.json). All checked runs report **96 DPI / 100%**, eight cases, **50 × 430** idle spines and **294 × 442** expanded covers. Stationary hover, the full sweep, last-cover expansion, exit collapse and keyboard focus pass. The actual Artwork button opens the picker and its cached preview without a service request.

The existing 1920 × 1036 reference frame at 8 seconds was inspected alongside the before/after images. Packed spines, centered contiguous row, 2-DIP gaps and the 8-DIP expanded-cover lift are retained. Eight demo cases and gradient test images do not reproduce the reference's full library, game art/palette or exact shadows; Phase 1 acceptance remains open. A screenshot inspection caught picker action buttons clipped by its original fixed-height image; the final layout scales a case-proportioned preview and a regression check asserts visible fit/save actions.

Initial baseline capture attempts were obstructed by another foreground window and are excluded from evidence. The final checked captures use temporary desktop isolation and restore normal windows/pointer afterward. Compilation and screenshots were performed sequentially to avoid app file locks or competing input.

## Remaining acceptance

- Verify authenticated searches/current CDN delivery with the user's own SteamGridDB account and permitted artwork. Do not send credentials through chat, commit them or harvest another application's key. The real client/picker exists; live API/account acceptance is **not** claimed from fake responses.
- Repeat on Windows 10 and actual 125%/150%/mixed-DPI displays. Earlier Phase 1/2/3 compatibility/lifecycle limitations remain open.
- Exercise local cover/spine selection through the real Windows file-picker and a representative library, plus artwork replacement while Explorer-hosted on the OS/DPI matrix. Service-level imports/persistence and cached picker/actual host regression pass; these complete user workflows remain unaccepted.
- Verify remaining fault-injection cases (process interruption during atomic writes, disk-full/read-only media, real 429 delays/timeouts). Current checks cover corrupt storage, cancellation, concurrent writes and synthetic service errors.
- Obtain reviewer acceptance against this checklist before dependent Phase 5 work. Phase 4 is **in progress**, not complete.
