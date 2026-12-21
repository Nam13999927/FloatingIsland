# FloatingIsland — Stage 1 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build the Stage 1 foundation of FloatingIsland: the full 3-stage `.NET 8` solution scaffold, razor-sharp `PerMonitorV2` WPF Notch with 4 adaptive visibility states, spring physics & expanding hover pills, live Clock + WinRT Media Player + WASAPI audio spectrum, full 2-way LocalSend v2 (LAN) with incoming confirmation popup (`Tải / Không`, `Copy / Không`) & File Tray, and core Settings.

**Architecture:** Clean 5-project `.NET 8` solution (`FloatingIsland.Core`, `FloatingIsland.Platform`, `FloatingIsland.App`, `FloatingIsland.Hook`, `FloatingIsland.Tests`) separating pure testable domain/protocol/state logic (`Core`) from Win32/WinRT/WASAPI interop (`Platform`) and WPF UI (`App`). All Stage 1–3 directories are scaffolded upfront so Stage 2 and Stage 3 add modules cleanly without restructuring.

**Tech Stack:** C# 12 / .NET 8 (`net8.0-windows10.0.19041.0`), WPF (`UseWPF`), `Microsoft.AspNetCore.App` (Kestrel HTTPS for LocalSend v2), `CommunityToolkit.Mvvm`, `NAudio` (WASAPI loopback), `System.Security.Cryptography.ProtectedData` (DPAPI), WinRT GSMTC (`Windows.Media.Control`), xUnit.

**Spec:** `docs/superpowers/specs/2026-12-22-floating-island-design.md`

## Global Constraints

- Platform: Windows 10 (1903+) / Windows 11, clean-room C# + WPF (.NET 8), no `explorer.exe` injection, no Windhawk dependency.
- Privacy: 100% local for files/clipboard/notes/capture; LocalSend v2 strictly LAN (`224.0.0.167:53317` UDP multicast, TCP HTTPS/TLS default port `53317`); zero telemetry or third-party cloud uploads.
- Secrets: Local TLS certificate private key stored encrypted with Windows DPAPI (`ProtectedData.Protect`, `DataProtectionScope.CurrentUser`) under `%LOCALAPPDATA%\FloatingIsland\`.
- Sharpness: `PerMonitorV2` in `app.manifest`, `UseLayoutRounding="True"`, `SnapsToDevicePixels="True"`, `TextOptions.TextFormattingMode="Ideal"`, `TextOptions.TextRenderingMode="ClearType"`, embedded `Inter` `.ttf` fonts (fallback `Segoe UI Variable`), 100% vector `StreamGeometry` Lucide icons (`1.75px` stroke, Round cap/join).
- Visual tokens: Notch background `#0B0B0E`, Card `#17171C` (hover `#202027`), Hairline `1px #16FFFFFF`, Status Green `#22C55E`, Amber `#F59E0B`, Red `#EF4444`, Blue `#3B82F6`, Text `#F4F4F7` / `#9898A6` / `#7A7A88`, Notch bottom corner `22px`, concave top ears, inner card `14px`, pill buttons `999px`.
- Adaptive visibility: `Auto-Slim` default (`FullPill` ~`34px` high on Desktop ↔ `UltraThinStrip` ~`6–8px` high × `130px` wide when maximized window present ↔ hover expands directly to `Expanded`, collapses after ~`350ms` leave delay ↔ `Drop-to-Send` center zone ~`200px` wide; `Exclusive Fullscreen` auto-hide); `AlwaysFullPill` mode option.
- Incoming popup: Slides directly below Notch without stealing keyboard focus (`WS_EX_NOACTIVATE`); files show `Tải` / `Không` → live `%` → `Mở file` / `Mở thư mục`; `text/plain` shows preview (max 3 lines) + `Copy` / `Không` → `Đã copy` badge auto-closing after `1.5s`.

## Review Focus

1. **Path traversal / invalid filename in LocalSend v2 upload** (`../evil.exe`, `..\\evil.exe`, absolute paths, Windows reserved chars): `UniqueFilePathResolver.ResolveSafeFilePath` must reject or neutralize traversal so no file ever writes outside `downloadDir`, while allowing valid nested relative paths (`folder/sub/file.txt`) and auto-renaming collisions (`file (1).ext`). *(Pinned in Task 2)*
2. **Port `53317` conflict with official LocalSend PC app**: `LocalSendServer.StartAsync` must catch `IOException`/`SocketException` (`AddressAlreadyInUse`), never crash the app, expose `ServerStatus.PortInUse` with diagnostic message, and allow changing port or stopping server cleanly. *(Pinned in Task 4)*
3. **Aero Snap false trigger when dragging an application window to the top edge**: `NotchStateMachine` must suppress `DropToSend` and hover-expand whenever `IsWindowMovingOrResizing == true`. *(Pinned in Task 3)*
4. **LocalSend transfer cancellation, rejection, and duplicate cleanup**: Rejecting returns HTTP `403`; cancelling `/cancel` or aborted upload stream cleans up `.part` temp files and leaves zero corrupted target files; duplicate downloads produce `name (1).ext`. *(Pinned in Task 2 & Task 4)*
5. **Spring physics numerical stability on frame delta spikes** (e.g., sleep/resume `dt = 2.0s`): `SpringScalar.Step(dt)` must clamp `dt` to `<= 0.05` and remain finite without NaN/Infinity or explosive overshoot. *(Pinned in Task 3)*

---

## File Structure Overview

- `FloatingIsland.sln`, `.gitignore`
- `src/FloatingIsland.Core/`:
  - `Config/`: `AppSettings.cs`, `SettingsStore.cs`
  - `Security/`: `DpapiSecretStore.cs`, `LocalSendCertificateProvider.cs`
  - `Storage/`: `UniqueFilePathResolver.cs`
  - `Animation/`: `SpringScalar.cs`
  - `Notch/`: `NotchStateMachine.cs`, `NotchModels.cs`
  - `LocalSend/`: `LocalSendModels.cs`, `PeerRegistry.cs`, `LocalSendDiscoveryService.cs`, `LocalSendServer.cs`, `LocalSendClient.cs`, `FileTrayStore.cs`
  - Stage 2 placeholders (empty folders/README stubs only as needed): `Agents/`, `Telegram/`, `Clipboard/`, `Notes/`
- `src/FloatingIsland.Platform/`:
  - `Windowing/`: `NativeMethods.cs`, `MonitorInfoHelper.cs`, `WindowStateDetector.cs`, `WindowActivationHelper.cs`
  - `Media/`: `MediaInfo.cs`, `MediaSessionService.cs`, `WasapiSpectrumService.cs`
  - Stage 3 folders: `SystemFlyouts/`, `Capture/`
- `src/FloatingIsland.App/`:
  - `app.manifest`, `App.xaml`, `App.xaml.cs`
  - `Assets/Fonts/`: `Inter-Regular.ttf`, `Inter-Medium.ttf`, `Inter-SemiBold.ttf`, `Inter-Bold.ttf`
  - `Theme/`: `DesignTokens.xaml`, `LucideIcons.xaml`, `Styles.xaml`
  - `Animation/`: `SpringAnimator.cs`
  - `Controls/`: `NotchChrome.cs`, `ExpandingPillButton.cs`, `SpectrumBars.cs`
  - `ViewModels/`: `NotchViewModel.cs`, `NowTabViewModel.cs`, `LocalSendTabViewModel.cs`, `IncomingPopupViewModel.cs`, `SettingsViewModel.cs`
  - `Views/`: `NotchWindow.xaml(.cs)`, `IncomingPopupWindow.xaml(.cs)`, `SettingsWindow.xaml(.cs)`, `TrayIconService.cs`, `Tabs/NowTabView.xaml(.cs)`, `Tabs/LocalSendTabView.xaml(.cs)`, `Tabs/ComingSoonTabView.xaml(.cs)`
- `src/FloatingIsland.Hook/`:
  - `FloatingIsland.Hook.csproj`, `Program.cs` (Stage 2 non-blocking hook stub)
- `src/FloatingIsland.Tests/`:
  - `FloatingIsland.Tests.csproj`
  - `Config/SettingsStoreTests.cs`
  - `Security/DpapiAndCertTests.cs`
  - `Storage/UniqueFilePathResolverTests.cs`
  - `Animation/SpringScalarTests.cs`
  - `Notch/NotchStateMachineTests.cs`
  - `LocalSend/PeerRegistryTests.cs`
  - `LocalSend/FileTrayStoreTests.cs`
  - `LocalSend/LocalSendProtocolIntegrationTests.cs`

---

### Task 1: Git Initialization & Full 3-Stage Solution Scaffold

**Files:**
- Create: `.gitignore`
- Create: `FloatingIsland.sln`
- Create: `src/FloatingIsland.Core/FloatingIsland.Core.csproj`
- Create: `src/FloatingIsland.Platform/FloatingIsland.Platform.csproj`
- Create: `src/FloatingIsland.App/FloatingIsland.App.csproj`
- Create: `src/FloatingIsland.App/app.manifest`
- Create: `src/FloatingIsland.Hook/FloatingIsland.Hook.csproj`
- Create: `src/FloatingIsland.Hook/Program.cs`
- Create: `src/FloatingIsland.Tests/FloatingIsland.Tests.csproj`
- Create: `src/FloatingIsland.App/Assets/Fonts/Inter-*.ttf` (downloaded static TTFs)

**Interfaces:**
- Produces: Compilable `.sln` with all 5 projects, NuGet packages restored (`CommunityToolkit.Mvvm`, `NAudio`, `System.Security.Cryptography.ProtectedData`, `xunit`, `xunit.runner.visualstudio`, `Microsoft.NET.Test.Sdk`), and `PerMonitorV2` manifest.

- [ ] **Step 1: Initialize git repository and `.gitignore`**
  Run `git init -b main`, configure local repo identity if global identity is unset, create standard `.NET` + `.superpowers` `.gitignore`.

- [ ] **Step 2: Create the 5 `.csproj` files and `FloatingIsland.sln`**
  - `FloatingIsland.Core`: `net8.0-windows10.0.19041.0`, `<FrameworkReference Include="Microsoft.AspNetCore.App" />`, `System.Security.Cryptography.ProtectedData`.
  - `FloatingIsland.Platform`: `net8.0-windows10.0.19041.0`, `NAudio`, references `FloatingIsland.Core`.
  - `FloatingIsland.App`: `net8.0-windows10.0.19041.0`, `OutputType=WinExe`, `UseWPF=true`, `ApplicationManifest=app.manifest`, `CommunityToolkit.Mvvm`, references `FloatingIsland.Core` and `FloatingIsland.Platform`, embeds `Assets/Fonts/*.ttf` as `Resource`.
  - `FloatingIsland.Hook`: `net8.0`, `OutputType=Exe`, minimal `Program.cs` writing `{}` to stdout and exiting `0`.
  - `FloatingIsland.Tests`: `net8.0-windows10.0.19041.0`, `xunit`, `xunit.runner.visualstudio`, `Microsoft.NET.Test.Sdk`, references `FloatingIsland.Core` and `FloatingIsland.Platform`.
  - Create Stage 1–3 folder tree matching Spec Section 7.

- [ ] **Step 3: Download static Inter `.ttf` fonts (`Regular`, `Medium`, `SemiBold`, `Bold`) into `src/FloatingIsland.App/Assets/Fonts/`**
  Verify each file is a valid TrueType font (`> 50KB`).

- [ ] **Step 4: Verify restore and build**
  Run: `dotnet build FloatingIsland.sln --nologo -v minimal`
  Expected: `Build succeeded. 0 Warning(s) 0 Error(s)`

- [ ] **Step 5: Commit initial scaffold**
  `git add .gitignore docs FloatingIsland.sln src`
  `git commit -m "chore: initialize git repo and 3-stage solution scaffold"`

---

### Task 2: Core Config, DPAPI Security, TLS Certificate Provider & Safe File Paths

**Files:**
- Create: `src/FloatingIsland.Core/Config/AppSettings.cs`
- Create: `src/FloatingIsland.Core/Config/SettingsStore.cs`
- Create: `src/FloatingIsland.Core/Security/DpapiSecretStore.cs`
- Create: `src/FloatingIsland.Core/Security/LocalSendCertificateProvider.cs`
- Create: `src/FloatingIsland.Core/Storage/UniqueFilePathResolver.cs`
- Test: `src/FloatingIsland.Tests/Config/SettingsStoreTests.cs`
- Test: `src/FloatingIsland.Tests/Security/DpapiAndCertTests.cs`
- Test: `src/FloatingIsland.Tests/Storage/UniqueFilePathResolverTests.cs`

**Interfaces:**
- Produces:
  - `enum NotchDisplayMode { AutoSlim, AlwaysFullPill }`
  - `class AppSettings` (properties: `DisplayMode`, `HideOnExclusiveFullscreen`, `Use24HourClock`, `ShowClockSeconds`, `AnimationSpeed`, `Language`, `SelectedMonitorDeviceName`, `DeviceAlias`, `LocalSendPort`, `LocalSendEnabled`, `LocalSendDownloadDir`, `AutoAcceptTrustedFingerprints`, `TrustedFingerprints`)
  - `class SettingsStore(string settingsPath)`: `AppSettings Load()`, `void Save(AppSettings settings)`
  - `class DpapiSecretStore`: `byte[] Protect(byte[] plaintext)`, `byte[] Unprotect(byte[] protectedBytes)`, `string ProtectString(string plaintext)`, `string UnprotectString(string base64Ciphertext)`
  - `class LocalSendCertificateProvider(string certFilePath, DpapiSecretStore secretStore)`: `LocalSendCertificateInfo GetOrCreateCertificate()` returning `(X509Certificate2 Certificate, string Sha256Fingerprint)`
  - `static class UniqueFilePathResolver`: `string ResolveSafeFilePath(string downloadRootDir, string incomingRelativePath)`

- [ ] **Step 1: Write failing tests for `SettingsStore`, `DpapiSecretStore`, `LocalSendCertificateProvider`, and `UniqueFilePathResolver`**
  - `SettingsStoreTests`: defaults (`AutoSlim`, `HideOnExclusiveFullscreen=true`, `LocalSendPort=53317`, `AutoAcceptTrustedFingerprints=false`), round-trip save/load, corrupted JSON gracefully returns defaults.
  - `DpapiAndCertTests`: DPAPI round-trip encrypt/decrypt differs from plaintext; `LocalSendCertificateProvider` generates ECDSA P-256 self-signed cert with 64-char lowercase hex SHA-256 fingerprint and reloads identical fingerprint on second call from DPAPI-encrypted file.
  - `UniqueFilePathResolverTests`: normal file, duplicate collision produces `photo (1).png` then `photo (2).png`, valid subfolder `album/photo.png` preserved inside root, **Review Focus #1** traversal attempts (`../../evil.exe`, `..\\evil.exe`, `C:\Windows\evil.exe`, invalid chars) throw `InvalidOperationException` or stay strictly inside `downloadRootDir`.

- [ ] **Step 2: Run tests to verify RED**
  Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~SettingsStoreTests|FullyQualifiedName~DpapiAndCertTests|FullyQualifiedName~UniqueFilePathResolverTests"`
  Expected: FAIL (missing types).

- [ ] **Step 3: Implement `AppSettings`, `SettingsStore`, `DpapiSecretStore`, `LocalSendCertificateProvider`, `UniqueFilePathResolver`**
  - `SettingsStore` uses atomic write (write temp file + `File.Move(..., overwrite: true)`).
  - `LocalSendCertificateProvider` uses `ECDsa.Create(ECCurve.NamedCurves.nistP256)` + `CertificateRequest`, exports PFX with random password or empty password encrypted by `DpapiSecretStore`, computes `SHA256.HashData(cert.RawData)` lowercase hex.
  - `UniqueFilePathResolver` normalizes `/` & `\`, rejects `..` segments and rooted paths, verifies `Path.GetFullPath(candidate)` starts with normalized `downloadRootDir + Path.DirectorySeparatorChar`, appends ` (1)`, ` (2)` on collision.

- [ ] **Step 4: Run tests to verify GREEN**
  Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --nologo -v minimal`
  Expected: All tests PASS.

- [ ] **Step 5: Commit**
  `git add src/FloatingIsland.Core src/FloatingIsland.Tests`
  `git commit -m "feat(core): add settings store, DPAPI security, TLS cert provider, and safe path resolver"`

---

### Task 3: Spring Physics Engine & Adaptive Notch State Machine

**Files:**
- Create: `src/FloatingIsland.Core/Animation/SpringScalar.cs`
- Create: `src/FloatingIsland.Core/Notch/NotchModels.cs`
- Create: `src/FloatingIsland.Core/Notch/NotchStateMachine.cs`
- Test: `src/FloatingIsland.Tests/Animation/SpringScalarTests.cs`
- Test: `src/FloatingIsland.Tests/Notch/NotchStateMachineTests.cs`

**Interfaces:**
- Consumes: `NotchDisplayMode` from Task 2.
- Produces:
  - `class SpringScalar(double initialValue, double stiffness = 320.0, double damping = 28.0)`: properties `Value`, `Velocity`, `Target`, `IsSettled`; methods `void Step(double deltaSeconds)`, `void SnapTo(double value)`
  - `enum NotchVisualState { Hidden, UltraThinStrip, FullPill, Expanded, DropToSend }`
  - `record NotchEnvironmentSnapshot(NotchDisplayMode DisplayMode, bool HideOnExclusiveFullscreen, bool IsExclusiveFullscreen, bool HasMaximizedWindow, bool IsWindowMovingOrResizing, bool IsPointerInsideNotch, bool IsPinnedOpen, bool IsDragOverDropZone, bool IsMediaPlaying, bool HasActiveTransfer)`
  - `class NotchStateMachine(TimeSpan? collapseDelay = null)`: `NotchVisualState CurrentState`, `NotchVisualState Evaluate(NotchEnvironmentSnapshot snapshot, DateTimeOffset now)`

- [ ] **Step 1: Write failing tests for `SpringScalar` and `NotchStateMachine`**
  - `SpringScalarTests`: converges smoothly from `0` to `100` within `1.0s` at 60fps; `IsSettled` becomes true within epsilon; **Review Focus #5** huge `dt = 2.0` or `dt = 10.0` stays finite (no NaN/Infinity, bounded overshoot).
  - `NotchStateMachineTests`:
    - Exclusive fullscreen + `HideOnExclusiveFullscreen=true` → `Hidden`; when `false` → normal state.
    - `AutoSlim` + Desktop (`HasMaximizedWindow=false`) → `FullPill`.
    - `AutoSlim` + Maximized (`HasMaximizedWindow=true`) → `UltraThinStrip`.
    - `AlwaysFullPill` + Maximized → `FullPill`.
    - Hover over `UltraThinStrip` or `FullPill` → `Expanded` immediately; leaving hover stays `Expanded` for `350ms`, then collapses back to `UltraThinStrip` (if maximized) or `FullPill` (if desktop).
    - Drag over drop zone (not moving a window) → `DropToSend`.
    - **Review Focus #3** `IsWindowMovingOrResizing=true` + `IsDragOverDropZone=true` or `IsPointerInsideNotch=true` → NEVER transitions to `DropToSend` or `Expanded` (Aero Snap safety).

- [ ] **Step 2: Run tests to verify RED**
  Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~SpringScalarTests|FullyQualifiedName~NotchStateMachineTests"`
  Expected: FAIL.

- [ ] **Step 3: Implement `SpringScalar`, `NotchModels`, `NotchStateMachine`**
  - `SpringScalar.Step(dt)` clamps `dt` to `[0, 0.05]`, uses semi-implicit Euler (or sub-stepped integration at max `0.008s` substeps) for unconditional stability, snaps to `Target` when `|Target - Value| < 0.05 && |Velocity| < 0.05`.
  - `NotchStateMachine` tracks `_lastPointerInsideAt` to enforce `350ms` default hover leave debounce before collapsing.

- [ ] **Step 4: Run tests to verify GREEN**
  Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --nologo -v minimal`
  Expected: All tests PASS.

- [ ] **Step 5: Commit**
  `git add src/FloatingIsland.Core src/FloatingIsland.Tests`
  `git commit -m "feat(core): add damped spring physics and adaptive notch state machine"`

---

### Task 4: LocalSend v2 Protocol Engine (Discovery, HTTPS Server, Client) & File Tray

**Files:**
- Create: `src/FloatingIsland.Core/LocalSend/LocalSendModels.cs`
- Create: `src/FloatingIsland.Core/LocalSend/PeerRegistry.cs`
- Create: `src/FloatingIsland.Core/LocalSend/FileTrayStore.cs`
- Create: `src/FloatingIsland.Core/LocalSend/LocalSendDiscoveryService.cs`
- Create: `src/FloatingIsland.Core/LocalSend/LocalSendServer.cs`
- Create: `src/FloatingIsland.Core/LocalSend/LocalSendClient.cs`
- Test: `src/FloatingIsland.Tests/LocalSend/PeerRegistryTests.cs`
- Test: `src/FloatingIsland.Tests/LocalSend/FileTrayStoreTests.cs`
- Test: `src/FloatingIsland.Tests/LocalSend/LocalSendProtocolIntegrationTests.cs`

**Interfaces:**
- Consumes: `LocalSendCertificateProvider`, `UniqueFilePathResolver` from Task 2.
- Produces:
  - `LocalSendDeviceInfo`, `LocalSendPeer`, `LocalSendFileMetadata`, `PrepareUploadRequest`, `PrepareUploadResponse`, `IncomingTransferRequest`, `TransferProgress`, `LocalSendServerStatus` (`Stopped`, `Running`, `PortInUse`, `Error`)
  - `PeerRegistry`: `Upsert(LocalSendPeer)`, `PruneStale(TimeSpan maxAge, DateTimeOffset now)`, `IReadOnlyList<LocalSendPeer> GetPeers()`, `event Action PeersChanged`
  - `FileTrayStore`: `AddPaths(IEnumerable<string>)`, `RemovePath(string)`, `Clear()`, `IReadOnlyList<FileTrayItem> Items`
  - `LocalSendServer`: `StartAsync(int port, CancellationToken)`, `StopAsync()`, `LocalSendServerStatus Status`, `string? StatusMessage`, `event Func<IncomingTransferRequest, Task<bool>>? IncomingTransferRequested`, `event Action<TransferProgress>? TransferProgressChanged`, `event Action<LocalSendPeer>? PeerRegistered`
  - `LocalSendDiscoveryService`: `StartAsync()`, `StopAsync()`, `AnnounceAsync()`, `ProbePeerAsync(string ip, int port)`
  - `LocalSendClient`: `SendFilesAsync(LocalSendPeer peer, IReadOnlyList<string> paths, IProgress<TransferProgress>?, CancellationToken)`, `SendTextAsync(LocalSendPeer peer, string text, IProgress<TransferProgress>?, CancellationToken)`

- [ ] **Step 1: Write failing tests for `PeerRegistry`, `FileTrayStore`, and end-to-end `LocalSendServer` ↔ `LocalSendClient` over real loopback HTTPS**
  - `PeerRegistryTests`: ignores self fingerprint, upserts by fingerprint, prunes stale peers.
  - `FileTrayStoreTests`: pins local paths without copying files, deduplicates case-insensitively on Windows, removes and clears.
  - `LocalSendProtocolIntegrationTests` (spinning up real Kestrel `LocalSendServer` on ephemeral port `0` or free port with self-signed TLS cert):
    1. `SendFilesAsync` accepts transfer → uploads file & nested folder preserving relative structure, verifies exact bytes on disk and `TransferProgress` reaches 100%.
    2. `SendTextAsync` (`text/plain` with preview) → triggers `IncomingTransferRequested` with `IsTextOnly=true` and `TextPreview`, returns accepted text via completion event.
    3. **Review Focus #4a:** Rejected transfer (`IncomingTransferRequested` returns `false`) → server responds `403` and client receives rejection result without uploading data.
    4. **Review Focus #4b:** Cancelled transfer (`/api/localsend/v2/cancel`) cleans up partial `.part` file and leaves download directory clean.
    5. **Review Focus #2:** Starting a second `LocalSendServer` on an already-bound port does NOT throw unhandled crash — sets `Status == LocalSendServerStatus.PortInUse` and populates `StatusMessage`.

- [ ] **Step 2: Run tests to verify RED**
  Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~LocalSend"`
  Expected: FAIL.

- [ ] **Step 3: Implement LocalSend v2 models, `PeerRegistry`, `FileTrayStore`, `LocalSendServer`, `LocalSendDiscoveryService`, `LocalSendClient`**
  - `LocalSendServer` uses `WebApplication.CreateBuilder()` + Kestrel listening on `IPAddress.Any` at configured port with `UseHttps(cert)` (plus HTTP support if fallback configured). Endpoints match LocalSend v2.1 exact JSON camelCase paths: `/api/localsend/v2/info`, `/api/localsend/v2/register`, `/api/localsend/v2/prepare-upload`, `/api/localsend/v2/upload`, `/api/localsend/v2/cancel`.
  - Streams incoming file bytes to `<target>.part`, then atomically renames to `UniqueFilePathResolver.ResolveSafeFilePath(...)` on completion; deletes `.part` on error/cancel.
  - `LocalSendClient` verifies peer certificate SHA-256 fingerprint matches `peer.Fingerprint` (when non-empty) inside `ServerCertificateCustomValidationCallback`.
  - `LocalSendDiscoveryService` joins UDP multicast `224.0.0.167:53317` with `ReuseAddress = true` across active IPv4 LAN interfaces and broadcasts JSON announcement on startup + on demand.

- [ ] **Step 4: Run tests to verify GREEN**
  Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --nologo -v minimal`
  Expected: All tests PASS.

- [ ] **Step 5: Commit**
  `git add src/FloatingIsland.Core src/FloatingIsland.Tests`
  `git commit -m "feat(localsend): implement 2-way LocalSend v2 discovery, HTTPS server, client, and File Tray"`

---

### Task 5: Windows Platform Layer (Window/Fullscreen Detector, GSMTC Media, WASAPI Spectrum)

**Files:**
- Create: `src/FloatingIsland.Platform/Windowing/NativeMethods.cs`
- Create: `src/FloatingIsland.Platform/Windowing/MonitorInfoHelper.cs`
- Create: `src/FloatingIsland.Platform/Windowing/WindowStateDetector.cs`
- Create: `src/FloatingIsland.Platform/Windowing/WindowActivationHelper.cs`
- Create: `src/FloatingIsland.Platform/Media/MediaInfo.cs`
- Create: `src/FloatingIsland.Platform/Media/MediaSessionService.cs`
- Create: `src/FloatingIsland.Platform/Media/WasapiSpectrumService.cs`
- Test: `src/FloatingIsland.Tests/Platform/WindowAndSpectrumTests.cs`

**Interfaces:**
- Produces:
  - `MonitorBounds(string DeviceName, string FriendlyName, RectPx Bounds, RectPx WorkArea, double DpiScale, bool IsPrimary)`
  - `MonitorInfoHelper`: `IReadOnlyList<MonitorBounds> GetAllMonitors()`, `MonitorBounds GetMonitorOrPrimary(string? deviceName)`
  - `WindowStateDetector`: `Start(IntPtr excludedHwnd, string? targetMonitorDeviceName)`, `UpdateTargetMonitor(string? deviceName)`, `event Action<WindowStateReading>? StateChanged`, `WindowStateReading PollCurrentState()`, `Dispose()`
  - `WindowActivationHelper`: `bool TryBringProcessWindowToFront(string appIdOrProcessName)`, `void SetNoActivateToolWindow(IntPtr hwnd)`
  - `MediaSessionService`: `StartAsync()`, `MediaTrackInfo CurrentTrack`, `event Action<MediaTrackInfo>? TrackChanged`, `PlayPauseAsync()`, `NextAsync()`, `PreviousAsync()`, `Dispose()`
  - `WasapiSpectrumService`: `Start()`, `Stop()`, `bool IsRunning`, `event Action<float[]>? SpectrumUpdated`, `static float[] ComputeBands(ReadOnlySpan<float> interleavedSamples, int channels, int bandCount, float[] previousBands)`

- [ ] **Step 1: Write failing tests for pure spectrum band calculation & monitor/window helper contracts**
  - `WindowAndSpectrumTests`:
    - `WasapiSpectrumService.ComputeBands` returns normalized `[0..1]` values for sine/impulse input, decays smoothly toward `0` on silence, never outputs NaN/negative values.
    - `MonitorInfoHelper.GetAllMonitors()` returns at least 1 monitor with positive width/height and positive DPI scale on Windows.

- [ ] **Step 2: Run tests to verify RED**
  Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~WindowAndSpectrumTests"`
  Expected: FAIL.

- [ ] **Step 3: Implement `FloatingIsland.Platform` windowing, GSMTC media, and WASAPI spectrum services**
  - `WindowStateDetector`: uses `SHQueryUserNotificationState` + foreground full-monitor bounds check for Exclusive Fullscreen; `EnumWindows` + `IsWindowVisible` + `DwmGetWindowAttribute(DWMWA_CLOAKED)` + `GetWindowPlacement(SW_SHOWMAXIMIZED)` + work-area coverage >= 95% on target monitor (ignoring `Progman`, `WorkerW`, `Shell_TrayWnd`, and `excludedHwnd`); hooks `EVENT_SYSTEM_MOVESIZESTART` / `EVENT_SYSTEM_MOVESIZEEND` via `SetWinEventHook`.
  - `MediaSessionService`: uses `GlobalSystemMediaTransportControlsSessionManager.RequestAsync()`, subscribes to `CurrentSessionChanged`, `MediaPropertiesChanged`, `PlaybackInfoChanged`, `TimelinePropertiesChanged`, extracts thumbnail PNG stream.
  - `WasapiSpectrumService`: uses `NAudio.Wasapi.WasapiLoopbackCapture`, starts ONLY when media is actively playing, stops cleanly when paused/idle.

- [ ] **Step 4: Run tests and build**
  Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --nologo -v minimal`
  Expected: All tests PASS.

- [ ] **Step 5: Commit**
  `git add src/FloatingIsland.Platform src/FloatingIsland.Tests`
  `git commit -m "feat(platform): add Win32 window/fullscreen detector, WinRT media session, and WASAPI spectrum"`

---

### Task 6: WPF Design System, Lucide Vector Icons, SpringAnimator & Custom Controls

**Files:**
- Create: `src/FloatingIsland.App/Theme/DesignTokens.xaml`
- Create: `src/FloatingIsland.App/Theme/LucideIcons.xaml`
- Create: `src/FloatingIsland.App/Theme/Styles.xaml`
- Create: `src/FloatingIsland.App/Animation/SpringAnimator.cs`
- Create: `src/FloatingIsland.App/Controls/NotchChrome.cs`
- Create: `src/FloatingIsland.App/Controls/ExpandingPillButton.cs`
- Create: `src/FloatingIsland.App/Controls/SpectrumBars.cs`
- Modify: `src/FloatingIsland.App/App.xaml`

**Interfaces:**
- Consumes: `SpringScalar` from Task 3.
- Produces:
  - Merged ResourceDictionaries (`DesignTokens.xaml`, `LucideIcons.xaml`, `Styles.xaml`) with embedded `Inter` font family, exact palette tokens, and crisp Lucide `StreamGeometry` icons (`1.75px` stroke).
  - `SpringAnimator`: manages named `SpringScalar` animations ticked by `CompositionTarget.Rendering`, automatically unsubscribes when all springs settle (~0% idle CPU!).
  - `NotchChrome`: draws concave-ear top Notch geometry with configurable `CornerRadius`, `EarRadius`, `Fill` (`#0B0B0E`), `BorderBrush` (`#16FFFFFF`).
  - `ExpandingPillButton`: `30×30px` icon circle that spring-expands on hover to show `Label`, with `IconGeometry`, `IsActive`, `Command`.
  - `SpectrumBars`: lightweight custom control rendering 5–7 animated rounded bars from `float[] Levels`.

- [ ] **Step 1: Create `DesignTokens.xaml`, `LucideIcons.xaml`, `Styles.xaml`, and register in `App.xaml`**
  Exact spec colors, typography sizes (`13px SemiBold #F4F4F7`, `11.5px Regular #9898A6`, `10.5px Medium #7A7A88`, tabular clock `12.5px SemiBold`), `UseLayoutRounding`, `ClearType`.

- [ ] **Step 2: Implement `SpringAnimator`, `NotchChrome`, `ExpandingPillButton`, `SpectrumBars`**
  - `SpringAnimator` attaches to `CompositionTarget.Rendering` only while at least one spring is unsettled; detaches immediately once all springs settle.
  - `NotchChrome` builds `StreamGeometry` with smooth quadratic/cubic concave top ears (`EarRadius`) transitioning flush into top screen edge and `22px` bottom rounded corners, frozen for GPU rendering speed.

- [ ] **Step 3: Build `FloatingIsland.App` to verify XAML & C# compile cleanly**
  Run: `dotnet build FloatingIsland.sln --nologo -v minimal`
  Expected: `Build succeeded. 0 Warning(s) 0 Error(s)`

- [ ] **Step 4: Commit**
  `git add src/FloatingIsland.App`
  `git commit -m "feat(ui): add WPF design tokens, Lucide icons, SpringAnimator, and Notch custom controls"`

---

### Task 7: Notch Main Window, ViewModels, `Now` Tab, `LocalSend` Tab, File Tray & Drop-to-Send

**Files:**
- Create: `src/FloatingIsland.App/ViewModels/NotchViewModel.cs`
- Create: `src/FloatingIsland.App/ViewModels/NowTabViewModel.cs`
- Create: `src/FloatingIsland.App/ViewModels/LocalSendTabViewModel.cs`
- Create: `src/FloatingIsland.App/Views/Tabs/NowTabView.xaml` (+ `.cs`)
- Create: `src/FloatingIsland.App/Views/Tabs/LocalSendTabView.xaml` (+ `.cs`)
- Create: `src/FloatingIsland.App/Views/Tabs/ComingSoonTabView.xaml` (+ `.cs`)
- Create: `src/FloatingIsland.App/Views/NotchWindow.xaml` (+ `.cs`)

**Interfaces:**
- Consumes: `NotchStateMachine`, `SpringAnimator`, `NotchChrome`, `ExpandingPillButton`, `SpectrumBars`, `LocalSendDiscoveryService`, `LocalSendClient`, `LocalSendServer`, `FileTrayStore`, `MediaSessionService`, `WasapiSpectrumService`, `WindowStateDetector`, `MonitorInfoHelper`.
- Produces: Fully interactive `NotchWindow` with all 4 adaptive states (`UltraThinStrip`, `FullPill`, `Expanded`, `DropToSend`) + `Hidden` fullscreen mode, `Now` tab, `LocalSend` tab, `File Tray` (drag-in & drag-out via `DragDrop.DoDragDrop`), and `Drop-to-Send` overlay.

- [ ] **Step 1: Implement `NowTabViewModel`, `LocalSendTabViewModel`, and `NotchViewModel`**
  - Live clock timer (`1s` tick, tabular digits, 12h/24h + optional seconds).
  - Media binding + Prev/PlayPause/Next commands + Focus player command + WASAPI auto-start/stop tied to `IsPlaying`.
  - LocalSend peer list, Send Files / Send Folder / Send Text commands, live transfer progress items with Cancel, File Tray items with drag-out & Send All to Peer.

- [ ] **Step 2: Build `NowTabView.xaml`, `LocalSendTabView.xaml`, `ComingSoonTabView.xaml`, and `NotchWindow.xaml(.cs)`**
  - `NotchWindow`: `AllowsTransparency="True"`, `WindowStyle="None"`, `Topmost="True"`, `ShowInTaskbar="False"`, `ShowActivated="False"`, applies `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE` in `OnSourceInitialized`.
  - Dynamically sizes/repositions centered at top of target monitor (`WorkArea.Left + (WorkArea.Width - windowWidth)/2`, `Top = MonitorBounds.Top`) so in collapsed/slim states the window only covers the center Notch region (~`130–260px` wide) and NEVER blocks browser tabs or IDE controls left/right!
  - Handles `DragEnter` / `DragOver` / `DragLeave` / `Drop` on the Notch center region (ignored when `IsWindowMovingOrResizing`) to transition smoothly into `DropToSend` view where user drops files/folders/text onto a LAN device tile or onto the File Tray tile.
  - Top bar uses `ExpandingPillButton` controls for `Now`, `LocalSend`, `Clipboard` (Stage 2 preview), `Notes` (Stage 2 preview), and right quick tools `Screenshot` (Stage 3), `Record` (Stage 3), `Settings`.

- [ ] **Step 3: Build solution and verify zero warnings/errors**
  Run: `dotnet build FloatingIsland.sln --nologo -v minimal`
  Expected: `Build succeeded. 0 Warning(s) 0 Error(s)`

- [ ] **Step 4: Commit**
  `git add src/FloatingIsland.App`
  `git commit -m "feat(ui): implement NotchWindow with adaptive states, Now tab, LocalSend tab, File Tray, and Drop-to-Send"`

---

### Task 8: Incoming Transfer Popup, Settings Window, System Tray & End-to-End Wiring

**Files:**
- Create: `src/FloatingIsland.App/ViewModels/IncomingPopupViewModel.cs`
- Create: `src/FloatingIsland.App/ViewModels/SettingsViewModel.cs`
- Create: `src/FloatingIsland.App/Views/IncomingPopupWindow.xaml` (+ `.cs`)
- Create: `src/FloatingIsland.App/Views/SettingsWindow.xaml` (+ `.cs`)
- Create: `src/FloatingIsland.App/Views/TrayIconService.cs`
- Modify: `src/FloatingIsland.App/App.xaml.cs`

**Interfaces:**
- Consumes: `SettingsStore`, `AppSettings`, `LocalSendServer`, `LocalSendDiscoveryService`, `LocalSendCertificateProvider`, `MonitorInfoHelper`, `NotchWindow`.
- Produces: Complete runnable `FloatingIsland.App.exe` wired end-to-end with DI/composition root in `App.xaml.cs`.

- [ ] **Step 1: Implement `IncomingPopupViewModel` and `IncomingPopupWindow.xaml(.cs)`**
  - Positioned directly centered below the Notch (`Top = MonitorTop + CurrentNotchHeight + 8`), `ShowActivated="False"`, `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`, smooth spring slide-in/out.
  - File mode: sender device icon & alias, filename or `N files`, formatted size, **`Tải`** (`#22C55E`) and **`Không`** buttons → live `%` progress bar → completed state with **`Mở file`** and **`Mở thư mục`** buttons.
  - Text mode (`text/plain`): sender alias, preview max 3 lines (`TextTrimming="CharacterEllipsis"`), **`Copy`** and **`Không`** buttons → copies text to Windows Clipboard, shows **`Đã copy`** green badge, auto-closes smoothly after `1.5s`.

- [ ] **Step 2: Implement `SettingsViewModel` and `SettingsWindow.xaml(.cs)`**
  - Dark UI matching Notch tokens (`#0B0B0E` / `#17171C`).
  - Sections for Stage 1:
    1. **Notch & Hiển thị:** `Auto-Slim` ↔ `Luôn hiện đầy đủ`, Ẩn khi toàn màn hình (Exclusive Fullscreen), Đồng hồ 24h / Hiện giây, Chọn màn hình, Tốc độ animation.
    2. **LocalSend (LAN):** Tên thiết bị (Alias), Cổng mặc định (`53317`), trạng thái server (Xanh: Đang chạy / Vàng-Đỏ: Cổng đang bị chiếm dụng + nút đổi cổng nhanh hoặc tắt nhận), Thư mục lưu file tải về, Tùy chọn tự động nhận thiết bị tin cậy (mặc định TẮT), nút Mở cấu hình Firewall (profile Private) / Làm mới quét LAN, danh sách thiết bị LAN đang thấy.

- [ ] **Step 3: Implement `TrayIconService` and wire full application lifecycle in `App.xaml.cs`**
  - Single-instance mutex (`FloatingIsland.SingleInstance.Mutex`).
  - Minimal Win32 Shell_NotifyIcon tray menu (`Mở / Thu gọn Notch`, `Cài đặt`, `Thoát`).
  - Clean graceful shutdown stopping Kestrel server, UDP discovery, WASAPI capture, WinEvent hook, and saving settings.

- [ ] **Step 4: Full solution build, full test suite, and smoke verification**
  Run: `dotnet build FloatingIsland.sln -c Release --nologo -v minimal; dotnet test FloatingIsland.sln --nologo -v normal`
  Expected: `Build succeeded. 0 Warning(s) 0 Error(s)` and 100% tests passing.

- [ ] **Step 5: Commit**
  `git add src/FloatingIsland.App`
  `git commit -m "feat(app): wire IncomingPopupWindow, SettingsWindow, TrayIcon, and full Stage 1 lifecycle"`
