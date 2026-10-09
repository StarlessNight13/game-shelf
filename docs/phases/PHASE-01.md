# Phase 1 — Visual fidelity

**Status:** In progress; visual acceptance and review are pending.

**Branch:** `phase-01/visual-fidelity`

**Baseline:** `dda5aab` (preview scaffold); core records/source contract stay unchanged.

**Handoff:** PR #1 was merged as `53da49e` on 2026-10-09. The user then explicitly requested Phase 2, superseding this plan's earlier instruction to wait before starting desktop hosting. The unchecked Phase 1 acceptance items below remain open; merging did not supply missing DPI/artwork evidence or a recorded checklist review.

## Reference measurements (2026-10-09)

Source: [original Reddit post](https://www.reddit.com/r/desktops/comments/1x1h15n/gaming_focused_desktop/), video `6y1m9rehweuh1`. The highest exposed rendition is **1920 × 1036**, 19.52 s at 30 fps. Reference frames and video are local, ignored inspection artifacts; no third-party covers or wallpaper will be committed.

| Property | Observation in source pixels | Implementation target / uncertainty |
| --- | --- | --- |
| Idle case | Approximately 50 wide × 430 high; top y≈594, bottom y≈1024 | 50 × 430 device-independent units initially; source Windows DPI is unknown |
| Expanded case | Approximately 294 wide × 442 high; Odyssey at x≈626–920, y≈575–1017 at 3 s | 294 × 442; lift 8 at bottom, 20 at top |
| Gaps | Approximately 1–2 pixels between idle cases | 2 units; no large button margins |
| Alignment / displacement | Bottom aligned row; expansion pushes following cases right; no visible tilt | Horizontal layout with animated occupied width; active case above neighbors |
| Location | Row centered horizontally (x≈266–1638 in expanded frame); bottom clearance ≈12 | Bottom-centered **normal preview window**, never Explorer attachment |
| Corners / depth | Nearly square, ≈2 px rounding; dark hairline edges, subtle edge light | 2-unit corners, 1-unit border and restrained edge shading |
| Artwork | Cover fills the case without invented PC/DVD header/footer; spine uses full-height artwork and vertical title | Local sample image support with uniform crop; clearly marked fallback demo art |
| Shadows / rail | Soft dark case shadows; no distinct thick rail visible in the captured lower edge | Subtle contact shadow; do not invent the scaffold's prominent rail |
| Animation | Width, cover visibility and lift change together; transition ≈0.2–0.3 s by frame inspection | Provisional 240 ms cubic ease-out, reverse from current values; timing still needs frame measurement |
| Idle state | Most cases idle throughout; completely idle row requires locating a transition frame | Compare individual idle cases and selected cover; full idle screenshot still required |

Pixel estimates have ±2 px edge uncertainty (video compression); timing remains provisional. Geometry comparisons at 100% will target ±2 units for widths/height/gaps; exact artwork/palette acceptance requires rights-cleared art. Screenshot dimensions are a cropped desktop recording, not proof of monitor resolution or DPI.

## Small implementation plan

1. Capture the baseline on the actual Windows desktop; keep the movable/closable preview and inert demo clicks.
2. Extract `Views/ShelfView` and `Controls/GameCase` with shared measured metrics. Implement packed spines, cover expansion/lift, uninterrupted reversal, keyboard focus and adjacent-case displacement.
3. Keep artwork presentation in the app. Load only bounded local PNG/JPEG sample files from an explicit preview folder, fully decode/close files, crop uniformly and fall back for missing/corrupt art. No network or provider integration.
4. Run Windows restore, Release build and core smoke check. Add focused Windows visual checks for animation reversal, focus, layout bounds and artwork fallback; collect actual desktop idle/hover screenshots. Record DPI coverage and remaining differences.
5. Prepare one Phase 1 PR with evidence and outstanding acceptance checks. Await checklist review before Phase 2.

**Affected files:** `MainWindow.xaml[.cs]`, new app views/controls/artwork presentation, focused Windows visual smoke project and solution/CI if needed, README, reference/phase status docs and rights-cleared preview evidence. `GameShelf.Core` stays platform-neutral and unchanged.

**Ownership:** One visual owner. Measurement and verification are sequential in this run; no delegated work is necessary.

## Validation / acceptance checklist

- [x] Windows `dotnet restore GameShelf.slnx`.
- [x] Windows `dotnet build GameShelf.slnx -c Release` (zero warnings/errors).
- [x] Windows `dotnet run --project tests/GameShelf.Core.SmokeTests -c Release` (8 inert sample entries).
- [x] Actual Windows desktop baseline and updated idle/expanded captures linked below.
- [x] Measured dimensions inspected against source frames; differences recorded. Real-art crop/palette acceptance remains pending.
- [x] Mouse sweep/reversal, stationary pointer, first/last case, horizontal overflow and keyboard focus checked at 100%.
- [x] Missing/corrupt/oversized local art, closed file handles, aspect-preserving decode and offline startup checked.
- [ ] Actual Windows display scaling checked at 100%, 125%, 150% (a render transform is not a substitute).
- [ ] Reviewer acceptance obtained; exact-match Phase 1 exit checks satisfied.

## Risks and rollback

- Source DPI and exact animation curve are unavailable. Keep assumptions explicit and leave fidelity open until comparisons support them.
- Layout movement can cause hover oscillation. Use one shelf-level active owner and reverse animation from its current state; verify stationary-pointer and rapid traversal behavior.
- Demo art differs from the source and cannot prove palette or artwork fidelity. Do not redistribute the source media.
- WSL must invoke Windows .NET/WPF and desktop capture through Windows interop. Isolated SDK installation avoids changing global SDK/PATH settings.
- Roll back this branch's visual changes to `dda5aab`; remove the isolated SDK/local evidence separately if no longer needed. No shell hosting, game discovery, launch or settings migration is introduced.

## Evidence and remaining limitations

Validation host: Windows 11 Pro **10.0.26200**, x64, **.NET SDK 10.0.401**; native Windows .NET/WPF invoked from WSL. Both available 1920 × 1080 monitors report 96 DPI (100%); primary work area is 1920 × 1032.

Actual desktop captures use `CopyFromScreen`, cropped to the preview's window bounds over a temporary neutral Windows backdrop to avoid including unrelated desktop content. They are not offscreen renders. All displayed graphics are the repository's demo placeholders.

| State | Before | After |
| --- | --- | --- |
| Idle | [Baseline idle](evidence/phase-01/before-idle.png) | [Packed idle cases](evidence/phase-01/after-idle.png) |
| First expanded | [Baseline hover](evidence/phase-01/before-hover.png) | [Expanded cover](evidence/phase-01/after-hover.png) |
| Keyboard focus | — | [Focused expanded cover](evidence/phase-01/after-focus.png) |
| Last expanded | — | [Last-case hover](evidence/phase-01/after-last-hover.png) |

Recorded geometry/interaction results: [before](evidence/phase-01/before-evidence.json), [after](evidence/phase-01/after-evidence.json).

| Comparison at 100% | Baseline | Updated | Source estimate / remaining difference |
| --- | --- | --- | --- |
| Idle width / height | 49 × 250 | **50 × 430** | ≈50 × 430, within estimated ±2 px bounds |
| Cover width / height | 174 × 250 | **294 × 442** | ≈294 × 442, within estimated ±2 px bounds |
| Inter-case gap | 6 | **2** | ≈1–2 px |
| Expanded top / bottom relative to idle | 0 / 0 | **−20 / −8** | ≈−20 / −7 px |
| Row / case count | Left-aligned / 8 | Centered / 8 | Centered / approximately 22; sample data does not reproduce full row extent |
| Shell / baseline treatment | Large tinted panel, PC/DVD header and prominent rail | Hairline dark case edges, edge light, individual shadow; separate preview controls | Source artwork has no uniform PC/DVD header; no prominent rail visible |
| Placement | Centered preview | Bottom center of primary **work area** | Recording's idle case bottom ≈12 px above cropped edge; preview footer/taskbar affect absolute offset |
| Artwork / palette | Demo colors | Demo colors or explicit local samples | **Not matched**; source cover art, spine logos and palette are not distributed or accepted |
| Transition | Width animation and instant face switch | 240 ms cubic easing, synchronized fade/lift/width with mid-flight reversal | Source curve/timing and precise fade still provisional |

`GameShelf.App.SmokeTests` passed native Windows checks for interrupted and rapid animation reversal, keyboard expansion, adjacent-case separation, narrow-window last-cover scrolling, unclipped lift and inert invocation. Artwork checks cover missing/corrupt/oversized files, traversal rejection, complete decode/closed handles and preserved aspect ratio. `Capture-Preview.ps1 -CheckInteraction` passed physical mouse sweep, stationary hover for >1 s, first/last expansion, exit collapse and keyboard focus. The helper resets hover before enumerating cases and sorts them by screen position so item layering cannot change traversal order. The capture helper raises only the temporary preview window; the product itself remains a normal window.

Remaining Phase 1 acceptance work:

- Run the same checks/captures at **actual 125% and 150% Windows scaling**; both current monitors are at 100%. No transform/synthetic DPI output is claimed as that validation.
- Match rights-cleared cover/spine art, palette, crop and shadow strength side-by-side with the source. Current placeholders prove geometry/interaction only.
- Confirm source DPI, exact easing/fade timing, full idle row extent and placement without the preview controls. The preview intentionally retains its title/close/status controls.
- Obtain acceptance-checklist review. PR #1 is merged; the user's explicit Phase 2 request allows that work to proceed while these Phase 1 checks remain open.

Phase 1 is **in progress**, not complete.
