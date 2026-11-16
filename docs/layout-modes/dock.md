# Dock — desktop game-icon launcher

![Layout reference](images/dock.svg)

**Status:** planned, not implemented. It is a **dock of game icons**, not the current narrow-spine shelf.

## Locked user requirements

- Present games as compact **icons in a dock**, rather than DVD spines or cover-expanding shelf cases.
- On pointer hover, the individual game icon should **grow to about 120%** and **move slightly upward**, using a carefully tuned, smooth animation curve.
- Icon click requests launch using existing validation; do not invent new launch paths.
- Dock is selected as a **full layout mode** in Settings. Keep Shelf available.

## Interaction and placement details for implementation

- Initial direction: centered near the lower edge of the **desktop work area**, above rather than on top of the Windows taskbar. Position, icon size and dock spacing can be made adjustable as subsequent mode-specific preferences.
- Animation starting target: `ScaleTransform = 1.20` and `TranslateTransform.Y ≈ -12 px` at 100% item size, over about **220 ms** with a cubic ease-out such as `cubic-bezier(0.2, 0.8, 0.2, 1)`. These exact timing/displacement numbers are **design proposals**, not tested or user-mandated values.
- Use rendering transforms and stable hit-test bounds, not layout-width reflows, to avoid adjacent icons jittering or repeatedly entering/leaving hover. Optional subtle neighbor magnification must not obscure or replace the requested main 120% behavior.
- Idle state should be compact, with a small unobtrusive tray/dock body. Hover/focus can reveal an accessible game name label. Use square artwork/icons, retaining consistent crops and fallback assets.
- Preserve ordering, visibility, right-click actions, drag/reposition settings when implemented, and scrolling/paging for libraries too wide for the current work area.
- Support pointer, keyboard, focus, reduced motion and accessibility without making labels depend solely on hover. Animate only when visible.

## Acceptance

Hovering one icon causes an unmistakable roughly 120% enlargement and slight rise without disturbing the rest of the dock; crossing icons is smooth; click/keyboard launch goes through existing validation; taskbar and desktop interactions remain usable.
