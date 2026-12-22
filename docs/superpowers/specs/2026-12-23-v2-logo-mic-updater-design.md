# FloatingIsland v2.0.0 Design Spec: Official Logo, Mic Privacy Fix & In-App Self-Updater

Date: 2026-12-23
Branch: `main` (4 strictly separated commits after this spec)

## Goals
1. **Official Logo Integration (Commit 1):** Embed untouched official logo assets from `assets/logo/floatingisland-logo-pack/` into the executable, tray icon, Settings UI, Inno Setup installer, and `README.md`.
2. **Mic Privacy Yellow Dot Fix (Commit 2):** Reliably detect active microphones across Windows apps and avoid hiding the amber indicator when an unused default capture device is muted.
3. **In-App Self-Updater — Option 1 (Commit 3):** Gentle Pill Toast (once per version, hover-pause remaining time, dismiss `×`, busy-state queue), `AccentPrimary #4F7CFF` badges (never green), Settings → About update card, mandatory `SHA256SUMS.txt` verification, and a compiled supervisor helper `FloatingIsland.Updater.exe` for both Inno Setup and Portable updates.
4. **Release `v2.0.0` (Commit 4):** Bump version to `2.0.0`, package `Setup.exe` + portable `.zip` + `SHA256SUMS.txt`, push `main` and tag `v2.0.0` to GitHub Release, and run full end-to-end verification (including real `1.9.9 → 2.0.0` upgrade on the user's machine with backup of `v1.0.2` and `%LocalAppData%\FloatingIsland`).

## Design Invariants
- Typography strictly `{11, 12, 15}` DIP.
- Margin/Padding strictly 4px scale (`0, 4, 8, 12, 16, 20`), zero negative margins (except documented optical `Margin="2,0,0,0"` on Play icon).
- Card `CornerRadius="12"`, pill half-height, outer panel `28`.
- Update badge color strictly `AccentPrimary` `#4F7CFF` (green stays reserved for LocalSend LAN peers).
- Hover dwell `100ms` Pill / `120ms` AutoHidden preserved.
- User data in `%LocalAppData%\FloatingIsland` is NEVER modified or deleted by the updater.

## Supervisor Helper Architecture (`FloatingIsland.Updater.exe`)
Locked-in constraints:

1. **Inno Setup Sequencing (never run `Setup.exe` while app is alive):**
   - **Per-user (no elevation):** App spawns helper non-elevated → helper re-verifies SHA-256 → helper signals `CLOSE_APP` → waits for main PID + all child processes inside `--app-dir` (e.g., `FloatingIsland.Hook.exe`) to exit AND `Local\FloatingIsland.SingleInstance` mutex to disappear → backs up `--app-dir` → runs `Setup.exe /SILENT /CLOSEAPPLICATIONS /NORESTART /SUPPRESSMSGBOXES /LOG=... /DIR=...` → verifies exit code `0` and `FileVersion`.
   - **Per-machine (Admin required):** App spawns helper with `Verb = "runas"` FIRST. If user clicks **No** at UAC (`Win32Exception` 1223), helper never runs and the main app stays open with an error message in the About card. If approved, the elevated helper verifies SHA-256 → signals `CLOSE_APP` → waits for exit + child processes + mutex → backs up `--app-dir` → runs `Setup.exe` under the same elevated token (single UAC prompt total) → de-elevates via Explorer shell token (`CreateProcessWithTokenW`, fallback `IShellDispatch2.ShellExecute`) when relaunching `FloatingIsland.exe`.

2. **Compiled Executable (No PowerShell script):**
   - `FloatingIsland.Updater` is compiled as a small `net48` `WinExe` (`FloatingIsland.Updater.exe`, no console window), copied to `%TEMP%\FloatingIslandUpdate\FloatingIsland.Updater-<SessionId>.exe` before launch.
   - Double SHA-256 verification: once by the app after download, and again by `FloatingIsland.Updater.exe` immediately before signaling `CLOSE_APP`.
   - App watchdog monitors both helper process exit and signal timeout so a killed/hung helper never leaves the app stuck in updating state.
   - Single-flight lock (`SessionId`) prevents double-clicking "Cập nhật ngay".

3. **Full Backup & Deferred Cleanup for BOTH Inno Setup and Portable:**
   - Both modes create `<Parent(AppDir)>\<FolderName>_backup_v<OldVersion>_<SessionId>` before mutating `--app-dir`.
   - Any error, non-zero exit code, version mismatch, or timeout triggers full rollback from backup, logs the failing step, error code, and backup path, waits for mutex clear, and relaunches the old version (de-elevated if elevated).
   - Child processes running from `--app-dir` (e.g., `FloatingIsland.Hook.exe`) are waited on with bounded timeout; on timeout the update aborts without force-deleting and relaunches the old app.
   - Backup is NOT deleted immediately after launch. The helper writes `%TEMP%\FloatingIslandUpdate\pending-backup-cleanup.json`, and the new version deletes the backup only after completing startup (`_startupCompleted == true`).
   - `installer/FloatingIsland.iss` sets `RestartApplications=no` and keeps only the manual `[Run]` line (`postinstall skipifsilent runasoriginaluser`), so `FloatingIsland.Updater.exe` is the sole launcher during updates.

## Mandatory Release Artifacts
Every release build via `scripts/build-release.ps1` produces and publishes:
- `FloatingIsland-vX.Y.Z-Setup.exe`
- `FloatingIsland-vX.Y.Z-win-x64.zip`
- `SHA256SUMS.txt` (lowercase SHA-256 hashes of both files, UTF-8 without BOM)

Release asset missing `SHA256SUMS.txt`, missing entry, or hash mismatch MUST abort installation and delete the downloaded package.
