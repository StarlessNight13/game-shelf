# Game Shelf installer and portable packages

Windows x64 releases start at v1.0.0 and increment the patch version for later successful main pushes. Open `package-manifest.json` in the installed/extracted folder for the exact version, source commit, SDK and bundled .NET/Desktop runtime versions. `sourceDirty: true` identifies an uncommitted local build. Both formats include the runtime, use the same application payload and keep startup opt-in. Neither installs a service or checks for updates automatically.

## Install

Download `GameShelf-<version>-win-x64-Setup.exe` and its `.sha256` file from the same trusted GitHub release. Compare the checksum with `Get-FileHash -Algorithm SHA256 .\GameShelf-<version>-win-x64-Setup.exe`. Run Setup to install for the current user; it requests no elevation. The default location is `%LOCALAPPDATA%\Programs\GameShelf`. Setup creates a Start menu entry and an Apps & features uninstall entry. Desktop shortcut and launch-after-install options are unchecked by default. Packages remain unsigned.

Exit Game Shelf before upgrading with a newer Setup executable. Keeping the same install folder retains a startup command already enabled in Settings. To remove the program, use Windows Settings → Apps → Installed apps → Game Shelf → Uninstall. The uninstaller removes its files, shortcuts and only a GameShelf logon command pointing exactly to that installed executable. Settings, artwork and Credential Manager keys remain; follow **Remove** below for complete data removal. A portable installation at another path keeps its own startup command.

## Extract and run

1. Use Windows 10/11 x64. Windows 11 at 100% scaling has been exercised; Windows 10 and other scaling settings remain acceptance gates. x86 and ARM64 packages are not provided.
2. Compare the ZIP's SHA-256 with the checksum obtained from the same trusted release/build. In PowerShell, run `Get-FileHash -Algorithm SHA256 .\GameShelf-1.0.0-win-x64.zip` (substitute your downloaded version). Hashes do not authenticate a publisher. Packages are unsigned.
3. Extract the **whole folder** to a stable local location you can write, such as a folder under your user profile. Do not run from inside the ZIP or copy just the executable. Run `GameShelf.App.exe`. A separately installed .NET SDK or Desktop Runtime is not needed; Windows native prerequisites still apply. Do not disable Windows security controls to run an untrusted download.
4. The first launch shows an inert demo shelf on the Explorer desktop, beneath ordinary windows. Fullscreen apps on its monitor pause/hide the shelf until coverage ends; the tray and event listener remain resident. Enable Use installed games in Settings → Library & sources deliberately to discover/launch local games. Use the tray's Preview mode or `--preview` for diagnostics; Explorer attachment failure restores the preview. Explicit saved mode preferences survive later executable launches. Artwork stays marked as a placeholder until chosen locally or fetched using a configured connection.
5. Startup defaults off. If you opt in through Settings, keep the executable at the same stable location. Disable startup before moving or removing it. No account, API key or network is needed for demo/offline cached use.

Default preferences/manual entries/artwork live under `%LOCALAPPDATA%\GameShelf`, **outside** the application folder. A saved SteamGridDB key lives in Windows Credential Manager under `GameShelf/SteamGridDB`. `--data-directory <folder>` isolates the file stores and disables startup registration for that session; artwork credentials use a separate hashed profile target in Credential Manager. The normal profile retains its existing target. Do not submit keys, private paths or game artwork in reports.

## Upgrade and rollback

Settings → General can check GitHub for a stable release on request. For the standard per-user install path with the normal data folder, download and install are separate actions: the app verifies the installer's SHA-256 sidecar and opens the normal unsigned Setup after confirmation. Unsaved Settings edits and previews are discarded when proceeding. The app exits after Setup starts successfully. If the verified installer declares restart support, Setup is asked to restart Game Shelf after successful installation; otherwise start it manually after Setup finishes. Portable and nonstandard installations use the manual procedure below. A checksum from the same release detects corruption but does not authenticate its publisher. This update flow still needs Windows installation and restart acceptance.

Exit fully using the tray's Exit action. Disable Launch at Windows logon before replacing/moving a startup-enabled build. If you request preservation, back up the complete data folder, including settings backups, manual entries and artwork selections/blobs, to a private location. Credential Manager keys are separate; they are not exported by the app.

Extract a new ZIP into a separate empty folder, verify it, and launch it there. Never merge runtime files from different versions. Re-enable startup only from the chosen stable folder. Keep the previous trusted ZIP/checksum while testing. For rollback, exit, disable startup, restore that **whole** application folder and, when needed, a deliberately retained compatible data backup. Newer/invalid settings are preserved read-only by the app; reset explicitly only after deciding what to retain. Reset settings does not remove artwork, manual entries, credentials or startup registration.

The bundled runtime does not receive system-wide .NET servicing automatically. A maintainer must republish and test a new package for runtime security updates.

## Remove

1. In Settings, disable Launch at Windows logon. Confirm Game Shelf is no longer enabled in Windows Startup apps. If the app cannot run, inspect the current-user `Software\Microsoft\Windows\CurrentVersion\Run` key and remove only the `GameShelf` value whose command points to this application's executable; preserve any unrelated value. Never remove other Run entries.
2. For complete removal, choose Remove key in Settings → Artwork (or remove **only** `GameShelf/SteamGridDB` from Windows Credential Manager), then Exit from the tray. This removes no downloaded image or game executable by itself.
3. For the installed version, use its Apps & features uninstall entry. For the portable version, delete the extracted application folder. Check Task Manager to confirm GameShelf.App has exited; the game processes it previously launched are independent.
4. Delete `%LOCALAPPDATA%\GameShelf` for complete removal. **Keep/back up that folder and the credential only when explicitly requesting preservation for a reinstall.** If you used isolated data or an explicit artwork cache, remove only the folders you assigned to this app. Do not delete a parent/shared folder. Manual entries reference game executables; never delete those executables as part of removing Game Shelf.

Clean-machine installation, real reboot/logon and final visual acceptance remain pending; see `MANUAL_REGRESSION.md`. Automated install/uninstall observations are recorded separately there. `THIRD_PARTY_NOTICES.md` describes runtime attribution and the unresolved repository license decision.
