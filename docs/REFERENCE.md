# Visual and behavior reference

**Original post:** [Gaming Focused Desktop – r/desktops](https://www.reddit.com/r/desktops/s/z3bRaxvbXV)  
**Direct post URL:** https://www.reddit.com/r/desktops/comments/1x1h15n/gaming_focused_desktop/

## Design contract

- Recreate the **same look**, not merely a similar widget.
- Idle cases read like physical DVD/game cases standing beside each other: **narrow spines** with near-contiguous spacing.
- Hovered/selected case expands smoothly to display its **front cover** while surrounding spines retain shelf continuity.
- Preserve the original palette, case borders, visible depth, shelf line, shadows, cover proportions, placement and hover timing as observed from the image.
- The game shelf is a desktop element, not a fullscreen launcher or dashboard.
- Use the linked post as the source of truth; do not use the unrelated game-shelf examples in search results as substitutes.

## Before implementing Phase 1

1. Open the reference image at its highest available resolution and record the screenshot dimensions.
2. Record case width/height at rest and while expanded, spacing, shelf offset, location on screen, case top/bottom treatment, cover crop, easing and hover duration. Keep estimates clearly labeled until measured.
3. Save a measurement/spec table in `docs/phases/PHASE-01.md` and link comparison screenshots. Do not commit someone else's photograph or game cover without permission.
4. Match at least one selected/expanded and one idle state side-by-side. Repeat at 100% and 150% Windows scaling.
5. Cover art must eventually come from the user's game library and SteamGridDB (with API terms respected), not invented screenshots.

## Features described by the author

- Installed game sources: Steam, Epic Games, Xbox.
- Manual executable entries.
- SteamGridDB for cover selection and overrides.
- Desktop integration rather than a heavy foreground launcher.

Source: the author's description in the linked Reddit post. These features are **targets**, not existing scaffold features.
