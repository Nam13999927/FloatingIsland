# FloatingIsland Workspace Rules

## Always Deliver Ready-to-Install `.exe` (`Setup.exe` + Portable)
- After completing any feature, bugfix, or UI change in this repo, **always run the release script** to build both the self-contained portable `FloatingIsland.exe` and the Inno Setup installer `FloatingIsland-v<version>-Setup.exe` so the user can install or launch immediately without building manually:
  ```powershell
  powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version <version>
  ```
- What the script guarantees (and manual checklist if running steps separately):
  1. Publishes self-contained `win-x64` into `publish\FloatingIsland-v<version>-win-x64\`.
  2. Copies `FloatingIsland.Hook.dll` alongside `FloatingIsland.Hook.exe` (because `ReferenceOutputAssembly="false"` omits it during `dotnet publish`).
  3. Strips `*.pdb` and `ScreenRecorderLib.xml`, creates the portable `.zip`, and compiles `installer\FloatingIsland.iss` with Inno Setup 6 (`ISCC.exe`) into `publish\FloatingIsland-v<version>-Setup.exe`.
  4. Never kills a running `FloatingIsland.exe` process without asking; publishing into `publish\...` avoids locks in `bin\Release\`.
  5. Report clickable `file:///` links to `FloatingIsland-v<version>-Setup.exe` and `FloatingIsland.exe` at the end of the reply.
