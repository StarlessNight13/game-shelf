---
description: Rebuild and restart the running dev app now (on-demand signal)
---

Tell the running Start-App.ps1 development instance to rebuild and restart now.
Follow the `manual-dev-rebuild` skill: only signal when the current edits are
complete, and run the signal command exactly once:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\Request-Rebuild.ps1
```

If no Start-App console is running, say so instead of signalling — a signal
with no listener does nothing. Do not start a new dev instance unless the
user asks.
