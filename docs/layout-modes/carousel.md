# Carousel — layered cover-art spotlight

![Layout reference](images/carousel.svg)

**Status:** planned, not implemented. The reference's **composition and spatial hierarchy** are key; do not flatten into a conventional scrolling grid or equal-size row.

## Locked user requirements

- Game artwork appears in a **carousel**.
- The **focused game is large and centered**.
- Other game artworks are **behind the center card in z-order**, with partial overlap, not simply arranged side by side.
- Cards farther from focus **fade into the background using lower opacity** and feel visually recessed.
- Reference should resemble the cinematic, layered carousel concept shown in the design discussion.

## Interaction and geometry details for implementation

- Center artwork is largest and fully opaque, at highest z-index. Neighbor cards are smaller, partially covered by the center card, set behind it, and arranged symmetrically. Farther cards are progressively smaller and lower opacity. Never let a side card render over the focused center card.
- Proposed visual starting point: center scale **1.0 / opacity 1.0**; immediate neighbor scale **~0.80–0.88 / opacity ~0.65**; next neighbor scale **~0.66–0.75 / opacity ~0.30–0.40**. These ratios are **initial tuning suggestions**, not fixed acceptance constants.
- Center-focused title and compact Play/action affordance may appear above the artwork. Side-card click focuses that game; arrow keys and optional wheel/swipe navigation cycle focus. The focused game's launch is an explicit activation, routed through the same safe launch service as Shelf.
- Animate changes of transform, layer, and opacity cohesively; no momentary z-order jump, disappearance, or text flicker. Respect reduced motion and avoid continual idle movement.
- Support real artwork aspect ratios without unlicensed art; do not stretch portrait images into panoramic cards without considered cropping, framing or a variant selected from the existing artwork cache.
- For long libraries, display only the nearby cards and virtualize the rest while preserving navigation order and identity. Keep the foreground game hit target unambiguous.

## Acceptance

At rest and while navigating, one centered artwork card dominates; both sides demonstrably **sit behind** it, recede, and fade. Focus transition is smooth, stable with fast input, and the selected game can launch through validation without an accidental neighboring-card activation.
