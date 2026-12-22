# FloatingIsland Workspace Rules

## Always Deliver Ready-to-Install `.exe` (`Setup.exe` + Portable)
- After completing any feature, bugfix, or UI change in this repo, **always run the release script** to build both the self-contained portable `FloatingIsland.exe` and the Inno Setup installer `FloatingIsland-v<version>-Setup.exe` so the user can install or launch immediately without building manually:
  ```powershell
  powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version <version>
  ```
- What the script guarantees (and manual checklist if running steps separately):
  1. Publishes self-contained `win-x64` into `publish\FloatingIsland-v<version>-win-x64\`.
  2. Copies `FloatingIsland.Hook.dll` alongside `FloatingIsland.Hook.exe` AND compiles/copies `FloatingIsland.Updater.exe` (`net48` WinExe supervisor helper).
  3. Strips `*.pdb` and `ScreenRecorderLib.xml`, creates the portable `.zip`, compiles `installer\FloatingIsland.iss` with Inno Setup 6 (`ISCC.exe`) into `publish\FloatingIsland-v<version>-Setup.exe`, and generates mandatory `publish\SHA256SUMS.txt` for both `Setup.exe` and `.zip`.
  4. Never kills a running `FloatingIsland.exe` process without asking; publishing into `publish\...` avoids locks in `bin\Release\`.
  5. Report clickable `file:///` links to `FloatingIsland-v<version>-Setup.exe`, `FloatingIsland.exe`, and `SHA256SUMS.txt` at the end of the reply.
