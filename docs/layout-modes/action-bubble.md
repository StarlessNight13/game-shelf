# Action Bubble — radial floating launcher

![Layout reference](images/action-bubble.svg)

**Status:** planned, not implemented. This mode is a new interaction model, not a variant of the DVD shelf.

## Locked user requirements

- Default location: **top-right** of the selected Windows desktop work area, with enough safe inset for controls to remain visible.
- The main **floating button is draggable**; save its position independently of the Shelf position.
- Clicking the main button toggles a **radial circle** of game icons around it. Do not substitute a rectangular menu, fan, or vertical list.
- **First click on a game icon** selects/highlights it and shows a small label/tooltip with its game title. It must **not launch**.
- **Double-click on a game icon** requests a launch through the existing validated launch service. Demo games remain inert.
- Clicking the main button again, Escape, or clicking appropriate empty desktop space collapses the ring. An outside click should not eat the underlying desktop click.

## Interaction and placement details for implementation

- Prefer a round main button with a compact settings/library management access path (e.g. context menu); do not force users to switch back to Shelf to manage games.
- Dragging needs a movement threshold so a drag is not misread as a click; keep drag and click semantics separate. Dragging should not accidentally activate a game.
- Keep the expanded ring reachable on all monitor edges. Default position may be inset; if dragged near a corner, reposition the ring center or intelligently adjust the icon ring while keeping the button visible. **Preserve circular geometry** rather than clipping icons offscreen.
- As a starting point, use 8 icons per ring/page with paging or another accessible method for larger libraries. This capacity is a proposal, **not** a user-specified final number.
- Single-click selection should have a stable label (not just a momentary hover tooltip). Double-click should follow system timing/thresholds; keyboard users need a clear equivalent through focus/Enter or an explicit Play command.
- Expand/collapse using a short, smooth radial transition; obey reduced-motion settings. Avoid obstructing desktop content while collapsed, including desktop icon click targets.
- Preserve selection/game IDs through refreshes; removal or reordering cannot cause the next icon to launch unexpectedly.

## Acceptance

User can drag the bubble, reopen it in top-right or saved position, select any displayed game without launching, see its title, and then explicitly double-click to launch; no click leaks to other game icons, no icons become unreachable near display boundaries, and game dispatch is identical to Shelf.
