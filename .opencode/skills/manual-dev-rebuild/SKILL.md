---
name: manual-dev-rebuild
description: Use when running the GameShelf development app via Start-App.cmd/Start-App.ps1 while editing source, or when asked to rebuild/restart/hot-reload the dev app. Rebuild only on an explicit signal after the task's edits are complete — never per file save and never mid-edit, so unfinished changes do not trigger failing builds.
---

# Manual dev rebuild (signal once when edits are finished)

Start-App.ps1's default watch mode rebuilds ~600 ms after any save. During a
multi-file edit that means repeated builds of half-finished source. Instead,
run the dev instance with manual rebuilds and signal it once, at the end.

## Start the dev app (if it is not already running)

From the repo root:

```powershell
.\Start-App.cmd -NoWatch
```

Add `-Preview`, `-Demo` or `-Installed` as the session requires. `-NoWatch`
keeps the interactive console loop (press `R` to rebuild) without watching
files. If a watch instance is already running, do not restart it just for
this — pressing `W` in its console pauses auto-reload.

## Signal a rebuild — once, after all edits are done

Only when every edit for the task is complete (not between saves, and not
while further edits in the same task are pending), run exactly once from the
repo root:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\Request-Rebuild.ps1
```

(PowerShell 7: `pwsh -File scripts\Request-Rebuild.ps1`.)

This writes `artifacts\rebuild.request` (gitignored). Start-App.ps1 polls it
in its idle loop, consumes (deletes) it, clears the WPF markup cache like
pressing `R`, then rebuilds and restarts the dev app. Focusing the console
and pressing `R` is equivalent.

## Rules

- Signal **once per finished batch of edits**. Never signal per file save.
- Signal only while the Start-App console is running and idle (after its
  "started" message). With no instance running the signal does nothing;
  start one first.
- If the build fails, the console prints the errors and keeps running. Fix
  the source, then signal again — again only once edits are complete.
- A rebuild discards unsaved Settings previews on the dev instance
  (existing Start-App behavior); warn the user only if they had previews open.
- Custom signal location: if Start-App was started with `-RebuildSignalPath`,
  pass the same path to `scripts\Request-Rebuild.ps1 -SignalPath ...`.
  Default for both is `artifacts\rebuild.request` under the repo root.
