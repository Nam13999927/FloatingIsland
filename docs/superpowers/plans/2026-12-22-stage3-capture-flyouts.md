# FloatingIsland Stage 3 — Capture, Recording & System Flyouts Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Implement Stage 3 — Screenshot + Quick Annotation, Screen Recording (`.mp4` H.264/AAC), System Flyouts (Volume, Brightness, Mic Privacy, Bluetooth Battery), Global Hotkeys, Windows Startup, and new Settings sections — unified inside FloatingIsland's Dynamic Island shell.

**Architecture:** Pure domain logic, state-machine extensions, hotkey parsing, capture rectangle normalization, and Bluetooth alert tracking live in `FloatingIsland.Core` (100% unit-tested with xUnit). Windows APIs (`BitBlt`, DWM, `SetWindowDisplayAffinity`, `RegisterHotKey`, `ScreenRecorderLib` v7.x behind `IScreenRecorderService`, `NAudio`, WMI Brightness, PnP `DEVPKEY_Bluetooth_Battery`, `HKCU\...\Run`) live in `FloatingIsland.Platform` returning framework-neutral DTOs (raw BGRA pixel buffers so Platform stays WPF-free). WPF overlays, tab views, view models, and `NotchWindow` integration live in `FloatingIsland.App`.

**Tech Stack:** C# / .NET 8 (`net8.0-windows10.0.19041.0`), WPF, `CommunityToolkit.Mvvm` 8.3.2, `NAudio` 2.2.1, `ScreenRecorderLib` 7.x (MIT), `System.Management` 8.0.0, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-22-stage3-capture-flyouts-design.md` (and `docs/superpowers/specs/2026-12-22-dynamic-island-language-design.md`).

## Global Constraints

- Target `net8.0-windows10.0.19041.0` and `win-x64` self-contained deployment; `FloatingIsland.Platform` must remain WPF-free (no `<UseWPF>true</UseWPF>`).
- Fixed-Canvas `NotchWindow` (`700 × 460 DIP`): never change `Window.Width` / `Window.Height` or call `SetWindowPos` during animation callbacks; never attach `DropShadowEffect` to text containers.
- Backward compatibility: every new `AppSettings` property has a safe default; every new parameter on `NotchEnvironmentSnapshot` and `OuterPillModeResolver.Resolve` is appended with a default value so all existing tests continue to pass unchanged.
- Dynamic Island visual grammar: `#0C0C0F` obsidian shell, `1px #14FFFFFF` hairline rim, pill heights `24 / 36 / 44 DIP`, concentric panel `r = 28 / padding = 16 / card r = 12`, Inter `400/500/600` + `tabular-nums`, at most 1 accent color per state.
- Zero `explorer.exe` injection, zero `ffmpeg.exe` dependency, zero unhandled exceptions on missing hardware (desktop without WMI brightness, no Bluetooth adapter, no microphone, Windows N without Media Feature Pack, OS < build 19041).
- H.264 `SourceRect` dimensions must be even (`width % 2 == 0`, `height % 2 == 0`, `>= 2`) and clamped inside target monitor bounds; multi-monitor coordinates must support negative virtual desktop origins (`SM_XVIRTUALSCREEN < 0` / `SM_YVIRTUALSCREEN < 0`).
- Screenshot default behavior copies immediately to Clipboard with no confirmation dialog, closes the overlay immediately, and shows a clickable `2.5s` toast (`Đã copy ảnh · W×H`) that opens `AnnotationWindow`.

## Review Focus

1. Odd or out-of-bounds multi-monitor capture rectangles (including negative `SM_XVIRTUALSCREEN` / `SM_YVIRTUALSCREEN` coordinates and selections smaller than 2px) must clamp inside `monitorBounds` and round to even `>= 2` dimensions → pinned in Task 2 (`CaptureRectNormalizerTests`).
2. Malformed hotkey strings in `settings.json` (extra whitespace, missing modifier, unknown key, duplicate modifiers) must fail cleanly without throwing, and OS hotkey registration conflicts must surface status text rather than crashing → pinned in Task 2 (`HotkeyParserTests`) and Task 3 (`Stage3WindowingTests`).
3. Bluetooth battery flapping around 20% (`19% ↔ 20%`), initial snapshot on startup, disconnect/reconnect while low, and hysteresis reset at `>= 25%` must not spam duplicate alerts → pinned in Task 2 (`BluetoothBatteryAlertTrackerTests`).
4. Overlapping Dynamic Island states (`Recording` + `SystemFlyout` + `TransientToast` + `CaptureResult` + `MakeRoom`/`AutoSlim` + window move/resize + Game Mode + dismissal without `300ms` `Expanded` bounce) must follow the exact priority order → pinned in Task 1 (`NotchStateMachineTests`, `OuterPillModeResolverTests`, `PillLayoutMathTests`).
5. Legacy Stage 2 `settings.json` missing all Stage 3 keys must preserve existing fields and populate Stage 3 defaults → pinned in Task 1 (`SettingsStoreTests`).

---

### Task 1: Core State Machine, Pill Math & AppSettings Extensions (TDD)

**Files:**
- Modify: `src/FloatingIsland.Core/Config/AppSettings.cs`
- Modify: `src/FloatingIsland.Core/Notch/NotchModels.cs`
- Modify: `src/FloatingIsland.Core/Notch/NotchStateMachine.cs`
- Modify: `src/FloatingIsland.Core/Notch/OuterPillModeResolver.cs`
- Modify: `src/FloatingIsland.Core/Notch/PillLayoutMath.cs`
- Test: `src/FloatingIsland.Tests/Notch/NotchStateMachineTests.cs`
- Test: `src/FloatingIsland.Tests/Notch/OuterPillModeResolverTests.cs`
- Test: `src/FloatingIsland.Tests/Notch/PillLayoutMathTests.cs`
- Test: `src/FloatingIsland.Tests/Config/SettingsStoreTests.cs`

**Interfaces:**
- Consumes: existing `NotchDisplayMode`, `NotchVisualState`, `NotchEnvironmentSnapshot`, `OuterPillMode`, `PillLayoutMath`, `AppSettings`.
- Produces:
  - `NotchVisualState.CaptureResult`
  - `OuterPillMode.SystemFlyout`, `OuterPillMode.Recording`
  - `NotchEnvironmentSnapshot(..., bool HasSystemFlyout = false, bool IsRecording = false, bool HasCaptureResult = false)`
  - `OuterPillModeResolver.Resolve(bool isMediaPlaying, bool hasActiveToast, bool hasWorkingAgent, bool hasActiveTransfer, bool isInterruptiveToast = false, bool hasSystemFlyout = false, bool isRecording = false)`
  - `PillLayoutMath.MicIndicatorExtraWidth` (`22.0`) and `PillLayoutMath.AddMicIndicatorWidth(double width, bool hasMicIndicator, double maxWidth)`
  - 14 Stage 3 `AppSettings` properties with exact defaults from Spec §5.4 (`CaptureSaveDir`, `AutoSaveScreenshotPng = false`, `HideIslandFromCapture = true`, `ScreenshotHotkey = "Ctrl+Shift+S"`, `RecordHotkey = "Ctrl+Shift+R"`, `RecordSystemAudio = true`, `RecordMicrophone = false`, `RecordingFps = 30`, `RecordingQuality = "Standard"`, `EnableVolumeFlyout = true`, `EnableBrightnessFlyout = true`, `EnableMicPrivacyIndicator = true`, `EnableBluetoothBattery = true`, `StartWithWindows = false`).

- [ ] **Step 1: Write failing unit tests across the 4 test files**

In `NotchStateMachineTests.cs`:
```csharp
[Fact]
public void Evaluate_CaptureResult_SurvivesWindowMoveAndSuppressesHoverAndBouncesCleanly()
{
    var sm = new NotchStateMachine(TimeSpan.FromMilliseconds(300));
    var t0 = DateTimeOffset.UtcNow;
    var snap = CreateSnapshot(hasMaximizedWindow: true, isWindowMovingOrResizing: true, isPointerInsideNotch: true, isPinnedOpen: true)
        with { HasCaptureResult = true };
    Assert.Equal(NotchVisualState.CaptureResult, sm.Evaluate(snap, t0));
    Assert.Equal(NotchVisualState.Hidden, sm.Evaluate(snap with { IsGameModeManual = true }, t0));
    Assert.Equal(NotchVisualState.IncomingApproval, sm.Evaluate(snap with { HasIncomingApproval = true }, t0));
    Assert.Equal(NotchVisualState.DropToSend, sm.Evaluate(snap with { IsWindowMovingOrResizing = false, IsDragOverDropZone = true }, t0));
    // Dismissing CaptureResult drops straight to resting state without 300ms Expanded delay
    Assert.Equal(NotchVisualState.UltraThinStrip, sm.Evaluate(CreateSnapshot(hasMaximizedWindow: true) with { HasCaptureResult = false }, t0.AddMilliseconds(10)));
}

[Fact]
public void Evaluate_RecordingAndSystemFlyout_PeekAboveMakeRoomAndAutoSlim()
{
    var sm = new NotchStateMachine();
    var t0 = DateTimeOffset.UtcNow;
    Assert.Equal(NotchVisualState.FullPill, sm.Evaluate(CreateSnapshot(NotchDisplayMode.MakeRoom, hasMaximizedWindow: true) with { IsRecording = true }, t0));
    Assert.Equal(NotchVisualState.FullPill, sm.Evaluate(CreateSnapshot(NotchDisplayMode.MakeRoom, hasMaximizedWindow: true, isWindowMovingOrResizing: true) with { IsRecording = true }, t0));
    Assert.Equal(NotchVisualState.FullPill, sm.Evaluate(CreateSnapshot(NotchDisplayMode.AutoSlim, hasMaximizedWindow: true) with { HasSystemFlyout = true }, t0));
    Assert.Equal(NotchVisualState.AutoHidden, sm.Evaluate(CreateSnapshot(NotchDisplayMode.MakeRoom, hasMaximizedWindow: true, isWindowMovingOrResizing: true) with { HasSystemFlyout = true }, t0));
    Assert.Equal(NotchVisualState.Hidden, sm.Evaluate(CreateSnapshot(isExclusiveFullscreen: true, hideOnExclusiveFullscreen: true) with { IsRecording = true, HasSystemFlyout = true }, t0));
}
```

In `OuterPillModeResolverTests.cs`:
```csharp
[Fact]
public void Resolve_Stage3Priority_SystemFlyoutThenToastThenRecordingThenMedia()
{
    Assert.Equal(OuterPillMode.SystemFlyout, OuterPillModeResolver.Resolve(true, true, true, true, true, hasSystemFlyout: true, isRecording: true));
    Assert.Equal(OuterPillMode.TransientToast, OuterPillModeResolver.Resolve(true, true, true, true, false, hasSystemFlyout: false, isRecording: true));
    Assert.Equal(OuterPillMode.Recording, OuterPillModeResolver.Resolve(true, false, true, true, false, hasSystemFlyout: false, isRecording: true));
    Assert.Equal(OuterPillMode.Media, OuterPillModeResolver.Resolve(true, false, true, true, false, hasSystemFlyout: false, isRecording: false));
}
```

In `PillLayoutMathTests.cs`:
```csharp
[Fact]
public void AddMicIndicatorWidth_Adds22DipAndClampsToMax()
{
    Assert.Equal(132.0, PillLayoutMath.AddMicIndicatorWidth(132.0, false, 340.0));
    Assert.Equal(154.0, PillLayoutMath.AddMicIndicatorWidth(132.0, true, 340.0));
    Assert.Equal(320.0, PillLayoutMath.AddMicIndicatorWidth(310.0, true, 320.0));
}
```

In `SettingsStoreTests.cs`, add `Load_LegacyJsonWithoutStage3Fields_AppliesStage3Defaults` asserting every one of the 14 Stage 3 defaults (with `CaptureSaveDir` ending in `FloatingIsland` under `MyPictures`, `HideIslandFromCapture == true`, `AutoSaveScreenshotPng == false`, `ScreenshotHotkey == "Ctrl+Shift+S"`, `RecordHotkey == "Ctrl+Shift+R"`, `RecordSystemAudio == true`, `RecordMicrophone == false`, `RecordingFps == 30`, `RecordingQuality == "Standard"`, all 4 flyout flags `true`, `StartWithWindows == false`), and extend `SaveAndLoad_RoundTripsAllProperties` to verify non-default Stage 3 values round-trip.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~NotchStateMachineTests|FullyQualifiedName~OuterPillModeResolverTests|FullyQualifiedName~PillLayoutMathTests|FullyQualifiedName~SettingsStoreTests" --no-restore`
Expected: FAIL (compile error: missing enum members, parameters, method, and properties).

- [ ] **Step 3: Implement Core extensions**

- `AppSettings.cs`: add the 14 Stage 3 properties listed in `Produces:` (use `Environment.SpecialFolder.MyPictures` + `"FloatingIsland"` for `CaptureSaveDir`).
- `NotchModels.cs`: add `CaptureResult` to `NotchVisualState`, append `bool HasSystemFlyout = false, bool IsRecording = false, bool HasCaptureResult = false` to `NotchEnvironmentSnapshot`.
- `OuterPillModeResolver.cs`: add `SystemFlyout` and `Recording` to `OuterPillMode`; append `bool hasSystemFlyout = false, bool isRecording = false` to `Resolve(...)` with order `SystemFlyout > TransientToast > Recording > Media > AgentWorking > ActiveTransfer > Clock`.
- `NotchStateMachine.cs`: after `IncomingApproval`, evaluate `if (snapshot.HasCaptureResult)` resetting `_lastExpandedActivityAt` and returning `NotchVisualState.CaptureResult`; on `IsWindowMovingOrResizing`, return `snapshot.IsRecording ? NotchVisualState.FullPill : restingState`; on peek rule, include `snapshot.HasSystemFlyout || snapshot.IsRecording`.
- `PillLayoutMath.cs`: add `public const double MicIndicatorExtraWidth = 22.0;` and `public static double AddMicIndicatorWidth(double width, bool hasMicIndicator, double maxWidth) => hasMicIndicator ? Math.Min(Math.Max(width, maxWidth), width + MicIndicatorExtraWidth) : width;`.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~NotchStateMachineTests|FullyQualifiedName~OuterPillModeResolverTests|FullyQualifiedName~PillLayoutMathTests|FullyQualifiedName~SettingsStoreTests"`
Expected: PASS (0 failed).

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.Core/Config/AppSettings.cs src/FloatingIsland.Core/Notch/ src/FloatingIsland.Tests/Notch/ src/FloatingIsland.Tests/Config/SettingsStoreTests.cs
git commit -m "feat(core): add Stage 3 notch states, pill math, and AppSettings properties"
```

---

### Task 2: Core Stage 3 Domain Logic — CaptureRectNormalizer, HotkeyParser & BluetoothBatteryAlertTracker (TDD)

**Files:**
- Create: `src/FloatingIsland.Core/Capture/CaptureModels.cs`
- Create: `src/FloatingIsland.Core/Capture/CaptureRectNormalizer.cs`
- Create: `src/FloatingIsland.Core/Config/HotkeyParser.cs`
- Create: `src/FloatingIsland.Core/SystemFlyouts/BluetoothBatteryModels.cs`
- Create: `src/FloatingIsland.Core/SystemFlyouts/BluetoothBatteryAlertTracker.cs`
- Test: `src/FloatingIsland.Tests/Capture/CaptureRectNormalizerTests.cs`
- Test: `src/FloatingIsland.Tests/Config/HotkeyParserTests.cs`
- Test: `src/FloatingIsland.Tests/SystemFlyouts/BluetoothBatteryAlertTrackerTests.cs`

**Interfaces:**
- Produces:
  - `readonly record struct PixelRect(int X, int Y, int Width, int Height)` (with `Right => X + Width`, `Bottom => Y + Height`)
  - `enum ScreenshotMode { Region, FullScreen, Window }`
  - `enum RecordingQualityPreset { Compact, Standard, High }`
  - `enum RecordingState { Idle, Recording, Paused, Finalizing }`
  - `sealed record CaptureResultInfo(string FilePath, TimeSpan Duration, long FileSizeBytes)`
  - `sealed record WindowCaptureCandidate(nint Handle, string Title, PixelRect Bounds)`
  - `CaptureRectNormalizer.NormalizeForH264(PixelRect selection, PixelRect monitorBounds) -> PixelRect`
  - `CaptureRectNormalizer.ClampToBounds(PixelRect selection, PixelRect bounds) -> PixelRect`
  - `[Flags] enum HotkeyModifiers { None = 0, Alt = 0x0001, Control = 0x0002, Shift = 0x0004, Win = 0x0008 }`
  - `readonly record struct ParsedHotkey(HotkeyModifiers Modifiers, uint VirtualKey, string NormalizedText)`
  - `HotkeyParser.TryParse(string? input, out ParsedHotkey parsed) -> bool`
  - `sealed record BluetoothBatteryDevice(string Id, string Name, int BatteryPercent, string Category)`
  - `enum BluetoothBatteryEventKind { Connected, LowBattery }`
  - `sealed record BluetoothBatteryEvent(BluetoothBatteryDevice Device, BluetoothBatteryEventKind Kind)`
  - `BluetoothBatteryAlertTracker.Update(IReadOnlyList<BluetoothBatteryDevice> current) -> IReadOnlyList<BluetoothBatteryEvent>` (thresholds: low `< 20`, hysteresis reset `>= 25`; first `Update` call establishes baseline silently for `Connected` while emitting `LowBattery` once per device if `< 20`, then suppressing duplicate alerts until `>= 25` or disconnect/reconnect).

- [ ] **Step 1: Write failing unit tests for all 3 modules**

- `CaptureRectNormalizerTests.cs`:
  - `NormalizeForH264_OddDimensions_RoundsDownToEvenAndMinimumTwo`: input `(10, 10, 301, 203)` in `(0, 0, 1920, 1080)` → `(10, 10, 300, 202)`; input `(10, 10, 1, 1)` → `(10, 10, 2, 2)`.
  - `NormalizeForH264_NegativeMonitorOrigin_ClampsWithinMonitor`: monitor `(-1920, -100, 1920, 1080)`, selection `(-2100, -150, 500, 400)` → `(-1920, -100, 320, 350)` (all coordinates inside monitor, width/height even).
  - `NormalizeForH264_RightBottomOverflow_ClampsAndKeepsEven`: monitor `(0, 0, 1920, 1080)`, selection `(1800, 1000, 300, 200)` → `(1800, 1000, 120, 80)`.
  - `NormalizeForH264_CompletelyOutside_ReturnsMinimalValidRectInsideMonitor`: returns `Width == 2, Height == 2` inside `monitorBounds`.
- `HotkeyParserTests.cs`:
  - `TryParse_ValidCombinations_NormalizesModifiersAndVk`: `"ctrl + shift + s"` → `Control | Shift`, `0x53`, `"Ctrl+Shift+S"`; `"Alt+F9"` → `Alt`, `0x78`, `"Alt+F9"`; `"Win+Shift+R"` → `Win | Shift`, `0x52`, `"Win+Shift+R"`.
  - `TryParse_InvalidOrMissingModifier_ReturnsFalse`: `""`, `"   "`, `"S"`, `"Ctrl+"`, `"Ctrl+Ctrl+S"`, `"Ctrl+UnknownKey"`, `"Ctrl+Shift+A+B"`.
- `BluetoothBatteryAlertTrackerTests.cs`:
  - `Update_InitialSnapshotAndHysteresis_AlertsOnceUntilResetOrReconnect`: baseline with `A=80`, `B=15` emits only `LowBattery(B)` (no `Connected` events); subsequent updates `B=15 → B=20 → B=19` emit nothing; `B=25` resets hysteresis so a following `B=18` emits `LowBattery(B)` again; dropping `A` from the list then adding `A=18` emits both `Connected(A)` and `LowBattery(A)`.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~CaptureRectNormalizerTests|FullyQualifiedName~HotkeyParserTests|FullyQualifiedName~BluetoothBatteryAlertTrackerTests" --no-restore`
Expected: FAIL (compile error: types not yet defined).

- [ ] **Step 3: Implement the 5 Core files**

- `CaptureModels.cs`: exact records and enums listed in `Produces:`.
- `CaptureRectNormalizer.cs`: `ClampToBounds` intersects `selection` with `bounds`; `NormalizeForH264` clamps then rounds `Width`/`Height` down to even integers (`& ~1`), nudging `X`/`Y` left/up if clamping forced `< 2` near the right/bottom edge.
- `HotkeyParser.cs`: case-insensitive split on `'+'`, trims parts, rejects empty tokens, duplicate modifiers, missing modifier, or multiple main keys; supports `A–Z`, `0–9`, `F1–F12`, `PrintScreen` (`0x2C`), `Space` (`0x20`), and canonicalizes modifier order `Ctrl+Alt+Shift+Win+<Key>`.
- `BluetoothBatteryModels.cs`: exact records and enum.
- `BluetoothBatteryAlertTracker.cs`: tracks `_devices` (`Dictionary<string, int>`) and `_lowAlerted` (`HashSet<string>`), `_initialized` flag; `LowThreshold = 20`, `ResetThreshold = 25`.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~CaptureRectNormalizerTests|FullyQualifiedName~HotkeyParserTests|FullyQualifiedName~BluetoothBatteryAlertTrackerTests"`
Expected: PASS (0 failed).

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.Core/Capture/ src/FloatingIsland.Core/Config/HotkeyParser.cs src/FloatingIsland.Core/SystemFlyouts/ src/FloatingIsland.Tests/Capture/ src/FloatingIsland.Tests/Config/HotkeyParserTests.cs src/FloatingIsland.Tests/SystemFlyouts/
git commit -m "feat(core): add CaptureRectNormalizer, HotkeyParser, and BluetoothBatteryAlertTracker"
```

---

### Task 3: Platform Windowing — `WindowAffinityHelper`, `GlobalHotkeyService` & `WindowsStartupService`

**Files:**
- Modify: `src/FloatingIsland.Platform/Windowing/NativeMethods.cs`
- Create: `src/FloatingIsland.Platform/Capture/WindowAffinityHelper.cs`
- Create: `src/FloatingIsland.Platform/Windowing/GlobalHotkeyService.cs`
- Create: `src/FloatingIsland.Platform/Windowing/WindowsStartupService.cs`
- Test: `src/FloatingIsland.Tests/Platform/Stage3WindowingTests.cs`

**Interfaces:**
- Consumes: `HotkeyParser`, `ParsedHotkey`, `HotkeyModifiers`.
- Produces:
  - `WindowAffinityHelper.Apply(IntPtr hwnd, bool excludeFromCapture) -> bool`
  - `GlobalHotkeyService` (`Attach(IntPtr hwnd)`, `TryRegister(int id, string hotkeyText, out string? error) -> bool`, `Unregister(int id)`, `UnregisterAll()`, `ProcessWndProcMessage(int msg, IntPtr wParam) -> bool`, `event Action<int>? HotkeyPressed`, `IDisposable`)
  - `WindowsStartupService` (`IsEnabled() -> bool`, `SetEnabled(bool enabled, string? executablePath = null)`)
  - Internal `NativeMethods` additions for `SetWindowDisplayAffinity`, `RegisterHotKey`, `UnregisterHotKey`, `GetSystemMetrics`, `DwmGetWindowAttribute` (`RECT` overload), `DWMWA_EXTENDED_FRAME_BOUNDS = 9`, `WDA_NONE = 0x00`, `WDA_EXCLUDEFROMCAPTURE = 0x11`, `WM_HOTKEY = 0x0312`, `SM_XVIRTUALSCREEN`/`Y`/`CX`/`CY`, GDI capture imports (`GetDC`, `ReleaseDC`, `CreateCompatibleDC`, `CreateCompatibleBitmap`, `SelectObject`, `BitBlt`, `GetDIBits`, `DeleteObject`, `DeleteDC`, `SRCCOPY`, `CAPTUREBLT`, `BITMAPINFO`).

- [ ] **Step 1: Write failing test `Stage3WindowingTests.cs`**

```csharp
[Fact]
public void WindowAffinityHelper_ZeroHandle_ReturnsFalseWithoutThrowing()
{
    Assert.False(WindowAffinityHelper.Apply(IntPtr.Zero, true));
    Assert.False(WindowAffinityHelper.Apply(IntPtr.Zero, false));
}

[Fact]
public void GlobalHotkeyService_InvalidHotkeyOrUnattached_ReturnsFriendlyError()
{
    using var service = new GlobalHotkeyService();
    Assert.False(service.TryRegister(1, "NoModifier", out var error));
    Assert.False(string.IsNullOrWhiteSpace(error));
    Assert.False(service.TryRegister(1, "Ctrl+Shift+S", out var attachError));
    Assert.False(string.IsNullOrWhiteSpace(attachError));
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~Stage3WindowingTests" --no-restore`
Expected: FAIL (types not defined).

- [ ] **Step 3: Extend `NativeMethods.cs` and implement the 3 Platform helpers**

- `WindowAffinityHelper.cs`: return `false` if `hwnd == IntPtr.Zero`; guard `WDA_EXCLUDEFROMCAPTURE` with `OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)` when `excludeFromCapture == true`; call `NativeMethods.SetWindowDisplayAffinity` inside `try/catch` and return result.
- `GlobalHotkeyService.cs`: track registered IDs in `HashSet<int>`; `TryRegister` parses with `HotkeyParser.TryParse`, unregisters existing `id` first, calls `NativeMethods.RegisterHotKey(_hwnd, id, (uint)parsed.Modifiers, parsed.VirtualKey)`, sets Vietnamese error message if OS rejects (`"Phím tắt đang bị ứng dụng khác sử dụng"`). `ProcessWndProcMessage` invokes `HotkeyPressed` when `msg == NativeMethods.WM_HOTKEY`.
- `WindowsStartupService.cs`: uses `Microsoft.Win32.Registry.CurrentUser` key `SOFTWARE\Microsoft\Windows\CurrentVersion\Run`, value name `"FloatingIsland"`; quotes `executablePath ?? Environment.ProcessPath`; handles exceptions quietly returning `false` on read errors.

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~Stage3WindowingTests"`
Expected: PASS (0 failed).

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.Platform/Windowing/ src/FloatingIsland.Platform/Capture/WindowAffinityHelper.cs src/FloatingIsland.Tests/Platform/Stage3WindowingTests.cs
git commit -m "feat(platform): add WindowAffinityHelper, GlobalHotkeyService, and WindowsStartupService"
```

---

### Task 4: Platform Capture — `IScreenshotService`/`ScreenCaptureService` & `IScreenRecorderService`/`ScreenRecorderLibService`

**Files:**
- Modify: `src/FloatingIsland.Platform/FloatingIsland.Platform.csproj` (add `ScreenRecorderLib` NuGet package v7.x — latest stable 7.0.1+)
- Delete: `src/FloatingIsland.Platform/Capture/.gitkeep`
- Create: `src/FloatingIsland.Platform/Capture/IScreenshotService.cs`
- Create: `src/FloatingIsland.Platform/Capture/ScreenCaptureService.cs`
- Create: `src/FloatingIsland.Platform/Capture/IScreenRecorderService.cs`
- Create: `src/FloatingIsland.Platform/Capture/ScreenRecorderLibService.cs`

**Interfaces:**
- Consumes: `PixelRect`, `RecordingQualityPreset`, `RecordingState`, `CaptureResultInfo`, `WindowCaptureCandidate`, `CaptureRectNormalizer`, `MonitorInfoHelper`, `NativeMethods`.
- Produces:
  - `sealed record CapturedBitmapData(int Width, int Height, int Stride, byte[] BgraPixels)`
  - `IScreenshotService`: `GetVirtualScreenBounds() -> PixelRect`, `CaptureRect(PixelRect rectPx) -> CapturedBitmapData`, `CaptureMonitor(string? deviceName) -> CapturedBitmapData`, `GetVisibleWindows(IntPtr excludeHwnd) -> IReadOnlyList<WindowCaptureCandidate>`
  - `sealed record RecordingRequest(string OutputFilePath, string? MonitorDeviceName, PixelRect? RegionPx, bool RecordSystemAudio, bool RecordMicrophone, int Fps, RecordingQualityPreset Quality)`
  - `IScreenRecorderService : IDisposable`: `RecordingState State`, `TimeSpan Elapsed`, `event Action<RecordingState>? StateChanged`, `event Action<CaptureResultInfo>? RecordingCompleted`, `event Action<string>? RecordingFailed`, `event Action<string>? RecordingWarning`, `Task StartAsync(RecordingRequest request, CancellationToken ct = default)`, `void Pause()`, `void Resume()`, `Task StopAsync(CancellationToken ct = default)`

- [ ] **Step 1: Add `ScreenRecorderLib` package and remove `.gitkeep`**

Run: `dotnet add src/FloatingIsland.Platform/FloatingIsland.Platform.csproj package ScreenRecorderLib`
Remove `src/FloatingIsland.Platform/Capture/.gitkeep`. Verify `FloatingIsland.Platform.csproj` restores cleanly on `net8.0-windows10.0.19041.0` without adding `<UseWPF>true</UseWPF>`.

- [ ] **Step 2: Implement `IScreenshotService` and `ScreenCaptureService`**

- `GetVirtualScreenBounds()`: reads `SM_XVIRTUALSCREEN`, `SM_YVIRTUALSCREEN`, `SM_CXVIRTUALSCREEN`, `SM_CYVIRTUALSCREEN` (supports negative origins).
- `CaptureRect(PixelRect rectPx)`: validates `Width > 0 && Height > 0`, calls `GetDC(IntPtr.Zero)`, creates compatible DC & bitmap, `BitBlt` with `SRCCOPY | CAPTUREBLT`, extracts top-down 32bpp BGRA via `GetDIBits` (`biHeight = -height`), cleans up all GDI handles in `finally`.
- `CaptureMonitor(string? deviceName)`: uses `MonitorInfoHelper.GetMonitorOrPrimary(deviceName)` and calls `CaptureRect`.
- `GetVisibleWindows(IntPtr excludeHwnd)`: enumerates top-level windows in Z-order via `EnumWindows`; skips invisible, iconic, cloaked (`DWMWA_CLOAKED`), `excludeHwnd`, own PID, `Progman`/`WorkerW`/`Shell_TrayWnd`, zero-area windows, or windows with `WS_EX_TOOLWINDOW` + empty title; reads bounds via `DWMWA_EXTENDED_FRAME_BOUNDS` (falling back to `GetWindowRect`).

- [ ] **Step 3: Implement `IScreenRecorderService` and `ScreenRecorderLibService`**

- Map `RecordingQualityPreset` to bitrate (`Compact = 2_500_000`, `Standard = 4_500_000`, `High = 8_000_000`) and `Fps` clamped to `30` or `60`.
- Resolve target monitor via `MonitorInfoHelper.GetMonitorOrPrimary(request.MonitorDeviceName)`; if `request.RegionPx` is provided, normalize via `CaptureRectNormalizer.NormalizeForH264(request.RegionPx.Value, monitorRect)` and compute monitor-relative `ScreenRect` for `SourceOptions.SourceRect`.
- When `request.RecordMicrophone == true`, check if any active capture endpoint exists via `NAudio` (`MMDeviceEnumerator`); if none, disable mic input for the session and raise `RecordingWarning("Không tìm thấy micro — đang quay không kèm tiếng mic")`.
- Track active elapsed time accurately (pausing stopwatch on `Pause()`, resuming on `Resume()`).
- Wire `Recorder.OnRecordingComplete`, `OnRecordingFailed`, and `OnStatusChanged`; wrap `Recorder.CreateRecorder` / `Record` in `try/catch` to surface readable Vietnamese error messages (e.g., Windows N missing Media Feature Pack or VC++ Redistributable missing) via `RecordingFailed` without crashing.
- On `Dispose()`, cleanly stop and dispose any active `Recorder` instance.

- [ ] **Step 4: Build solution and run tests**

Run: `dotnet build FloatingIsland.sln -c Debug; dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj`
Expected: 0 build errors, all unit tests PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.Platform/FloatingIsland.Platform.csproj src/FloatingIsland.Platform/Capture/
git commit -m "feat(platform): add ScreenCaptureService and ScreenRecorderLibService"
```

---

### Task 5: Platform System Flyouts — Volume, Brightness, Mic Privacy & Bluetooth Battery

**Files:**
- Modify: `src/FloatingIsland.Platform/FloatingIsland.Platform.csproj` (add `System.Management` 8.0.0)
- Delete: `src/FloatingIsland.Platform/SystemFlyouts/.gitkeep`
- Create: `src/FloatingIsland.Platform/SystemFlyouts/VolumeMonitorService.cs`
- Create: `src/FloatingIsland.Platform/SystemFlyouts/BrightnessMonitorService.cs`
- Create: `src/FloatingIsland.Platform/SystemFlyouts/MicPrivacyService.cs`
- Create: `src/FloatingIsland.Platform/SystemFlyouts/BluetoothBatteryService.cs`

**Interfaces:**
- Consumes: `NAudio.CoreAudioApi`, `BluetoothBatteryDevice`, `BluetoothBatteryEvent`, `BluetoothBatteryAlertTracker`.
- Produces:
  - `VolumeMonitorService : IDisposable`: `void Start()`, `void Stop()`, `int CurrentPercent`, `bool IsMuted`, `event Action<int, bool>? VolumeChanged`
  - `BrightnessMonitorService : IDisposable`: `bool IsSupported`, `void Start()`, `void Stop()`, `int CurrentPercent`, `event Action<int>? BrightnessChanged`
  - `MicPrivacyService : IDisposable`: `void Start()`, `void Stop()`, `void SetPollingActive(bool active)`, `bool IsMicInUse`, `bool IsMuted`, `string ActiveAppsSummary`, `bool ToggleDefaultMicMute()`, `event Action? StateChanged`
  - `BluetoothBatteryService : IDisposable`: `void Start()`, `void Stop()`, `IReadOnlyList<BluetoothBatteryDevice> Devices`, `Task RefreshAsync(CancellationToken ct = default)`, `event Action<BluetoothBatteryEvent>? AlertRaised`, `event Action? DevicesChanged`

- [ ] **Step 1: Add `System.Management` package and remove `.gitkeep`**

Run: `dotnet add src/FloatingIsland.Platform/FloatingIsland.Platform.csproj package System.Management --version 8.0.0`
Remove `src/FloatingIsland.Platform/SystemFlyouts/.gitkeep`.

- [ ] **Step 2: Implement `VolumeMonitorService.cs`**

- Subscribe to `MMDeviceEnumerator.RegisterEndpointNotificationCallback` (`IMMNotificationClient`) so changing default playback device (e.g., unplugging headphones) automatically re-attaches `AudioEndpointVolume.OnVolumeNotification`.
- Skip emitting `VolumeChanged` on initial attach (baseline only).
- Coalesce rapid updates (~`20ms` window) so dragging volume slider doesn't flood the UI dispatcher; clamp percent to `0–100`.
- Catch `COMException` cleanly when no audio render device exists.

- [ ] **Step 3: Implement `BrightnessMonitorService.cs`**

- Watch `WmiMonitorBrightnessEvent` in `root\WMI` via `ManagementEventWatcher`, reading current level from `WmiMonitorBrightness`.
- On any `ManagementException` / `COMException` (common on desktop monitors without DDC/WMI support), set `IsSupported = false` once and stop silently without retrying or logging spam.

- [ ] **Step 4: Implement `MicPrivacyService.cs`**

- Poll every `1500ms` (paused when `SetPollingActive(false)` e.g. during Game Mode or when disabled).
- Inspect `HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone` (both packaged subkeys and `NonPackaged` subkeys) for entries where `LastUsedTimeStop` is `0` (`long`), ignoring own process if needed; extract friendly app names.
- Read `AudioEndpointVolume.Mute` of default capture device via `NAudio` (`DataFlow.Capture`, `Role.Communications` falling back to `Role.Console`); implement `ToggleDefaultMicMute()` returning the new mute state.
- Raise `StateChanged` only when `IsMicInUse`, `IsMuted`, or `ActiveAppsSummary` actually changes.

- [ ] **Step 5: Implement `BluetoothBatteryService.cs`**

- Query connected Bluetooth PnP devices reporting `DEVPKEY_Bluetooth_Battery` (`{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2`, byte `0–100`) using `SetupAPI`/`CfgMgr32` (or `Windows.Devices.Enumeration.DeviceInformation` with the property key — prefer the cleaner WinRT `DeviceInformation.FindAllAsync` requesting `"System.Devices.Aep.IsConnected"` / `"{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2"`, falling back quietly on any exception or absent adapter).
- Feed results through `BluetoothBatteryAlertTracker.Update(...)`, updating `Devices`, raising `DevicesChanged`, and forwarding each returned `BluetoothBatteryEvent` through `AlertRaised`.
- Refresh every `60s` on a `PeriodicTimer` when started (stopped cleanly on `Stop()`/`Dispose()`).

- [ ] **Step 6: Build solution and run tests**

Run: `dotnet build FloatingIsland.sln -c Debug; dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj`
Expected: 0 build errors, all tests PASS.

- [ ] **Step 7: Commit**

```powershell
git add src/FloatingIsland.Platform/FloatingIsland.Platform.csproj src/FloatingIsland.Platform/SystemFlyouts/
git commit -m "feat(platform): add Volume, Brightness, MicPrivacy, and BluetoothBattery services"
```

---

### Task 6: Capture Overlays & Quick Annotation UI

**Files:**
- Modify: `src/FloatingIsland.App/Theme/LucideIcons.xaml`
- Create: `src/FloatingIsland.App/Services/CapturedImageHelper.cs`
- Create: `src/FloatingIsland.App/Views/RegionSelectWindow.xaml`
- Create: `src/FloatingIsland.App/Views/RegionSelectWindow.xaml.cs`
- Create: `src/FloatingIsland.App/Views/RecordingRegionBorderWindow.xaml`
- Create: `src/FloatingIsland.App/Views/RecordingRegionBorderWindow.xaml.cs`
- Create: `src/FloatingIsland.App/Views/AnnotationWindow.xaml`
- Create: `src/FloatingIsland.App/Views/AnnotationWindow.xaml.cs`

**Interfaces:**
- Consumes: `IScreenshotService`, `CapturedBitmapData`, `PixelRect`, `WindowCaptureCandidate`, `CaptureRectNormalizer`, `WindowAffinityHelper`, `UniqueFilePathResolver`, `ClipboardHistoryStore`.
- Produces:
  - `CapturedImageHelper`: `ToFrozenBitmapSource(CapturedBitmapData data) -> BitmapSource`, `CopyToClipboard(BitmapSource image, ClipboardHistoryStore? suppressStore = null)`, `SavePng(BitmapSource image, string directory, string? fileNamePrefix = "Screenshot") -> string`, `SaveTempPngForLocalSend(BitmapSource image) -> string`, `CleanupTempCaptureFiles()`
  - `enum RegionSelectionMode { ScreenshotRegion, ScreenshotWindow, RecordRegion }`
  - `sealed record RegionSelectionResult(PixelRect BoundsPx, WindowCaptureCandidate? Window = null)`
  - `RegionSelectWindow(RegionSelectionMode mode, IScreenshotService screenshotService, bool hideFromCapture)`: `RegionSelectionResult? Result`, `ShowDialog()`
  - `RecordingRegionBorderWindow(PixelRect regionPx, bool hideFromCapture)`: `UpdateRegion(PixelRect regionPx)`
  - `AnnotationWindow(BitmapSource baseImage, AppSettings settings, Action<string>? sendViaLocalSend = null, Action<BitmapSource>? onCopied = null, Action<string>? onSaved = null)`

- [ ] **Step 1: Add Lucide vector icons to `LucideIcons.xaml`**

Add 24×24 viewBox `StreamGeometry` keys: `IconVolume`, `IconVolumeMute`, `IconSun`, `IconMic`, `IconMicOff`, `IconSquare`, `IconPencil`, `IconSquareDashed`, `IconArrowUpRight`, `IconGridBlur`, `IconUndo`, `IconRedo`, `IconBluetooth`, `IconMonitor`, `IconCrop`.

- [ ] **Step 2: Create `CapturedImageHelper.cs`**

Convert `CapturedBitmapData` (`Bgra32`) to frozen `BitmapSource` (`BitmapSource.Create` + `Freeze()`). Copy to `System.Windows.Clipboard.SetImage` cleanly; save PNG using `PngBitmapEncoder` + `UniqueFilePathResolver.Resolve`. Store temp LocalSend PNGs under `%LOCALAPPDATA%\FloatingIsland\Temp\` and delete stale files (`Screenshot_*.png` / `Annotated_*.png`) in `CleanupTempCaptureFiles()`.

- [ ] **Step 3: Create `RegionSelectWindow.xaml(.cs)`**

- Borderless, topmost, covers virtual desktop bounds (`GetVirtualScreenBounds()` converted with per-window DPI awareness / `SetWindowPos` in pixels so negative multi-monitor origins align pixel-for-pixel).
- Applies `WindowAffinityHelper.Apply(hwnd, hideFromCapture)` on `OnSourceInitialized`.
- Dimmed `#66000000` mask with clear cutout over the active selection rectangle, crisp `1px #F2FFFFFF` outline, and dark pill badge showing `W × H px` (`tabular-nums`).
- `ScreenshotRegion`: free drag across all monitors.
- `RecordRegion`: locks drag rectangle inside the **monitor where mouse-down started** (looks up monitor via `MonitorInfoHelper.GetAllMonitors()`); displays subtle hint `"Giữ trong 1 màn hình"` when cursor tries to leave that monitor; normalizes preview/output via `CaptureRectNormalizer.NormalizeForH264`.
- `ScreenshotWindow`: enumerates `screenshotService.GetVisibleWindows(excludeHwnd)` on load, highlights the topmost candidate under cursor, click selects it immediately.
- `Esc` or right-click cancels with `Result = null`.

- [ ] **Step 4: Create `RecordingRegionBorderWindow.xaml(.cs)`**

- Transparent click-through overlay (`WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`), positioned `2px` outside `regionPx`, dashed `#EF4444` border (`StrokeThickness="2"`), `ShowActivated="False"`, applies `WindowAffinityHelper.Apply(hwnd, hideFromCapture)`.

- [ ] **Step 5: Create `AnnotationWindow.xaml(.cs)`**

- Obsidian Dark (`#0C0C0F`) floating editor centered on screen with top toolbar: 4 tool buttons (`Bút vẽ`, `Khung chữ nhật`, `Mũi tên`, `Làm mờ/Mosaic`), 5 color swatches (`#EF4444`, `#F59E0B`, `#22C55E`, `#4F7CFF`, `#F4F4F7`), 3 stroke sizes (`2 / 4 / 7px`), `Undo`/`Redo` (`Ctrl+Z` / `Ctrl+Y`), and right-side actions (`Copy`, `Lưu PNG`, `Gửi LocalSend`, `Đóng`).
- `Làm mờ/Mosaic` permanently pixelates (`12px` blocks) directly onto a working bitmap layer (pushed to undo stack) so exported PNG/Clipboard permanently obscures sensitive data.
- `Copy` flattens canvas + base image, calls `CapturedImageHelper.CopyToClipboard` + `onCopied`; `Lưu PNG` calls `CapturedImageHelper.SavePng` + `onSaved`; `Gửi LocalSend` exports temp PNG and calls `sendViaLocalSend`.

- [ ] **Step 6: Build solution**

Run: `dotnet build FloatingIsland.sln -c Debug`
Expected: 0 build errors, 0 warnings in new files.

- [ ] **Step 7: Commit**

```powershell
git add src/FloatingIsland.App/Theme/LucideIcons.xaml src/FloatingIsland.App/Services/CapturedImageHelper.cs src/FloatingIsland.App/Views/RegionSelectWindow.* src/FloatingIsland.App/Views/RecordingRegionBorderWindow.* src/FloatingIsland.App/Views/AnnotationWindow.*
git commit -m "feat(app): add RegionSelectWindow, RecordingRegionBorderWindow, AnnotationWindow, and Stage 3 icons"
```

---

### Task 7: Island Tabs & ViewModels — `CaptureTabViewModel`, `ScreenshotTabView`, `RecordTabView` & `NowTab` Bluetooth Chips

**Files:**
- Create: `src/FloatingIsland.App/ViewModels/CaptureTabViewModel.cs`
- Create: `src/FloatingIsland.App/Views/Tabs/ScreenshotTabView.xaml`
- Create: `src/FloatingIsland.App/Views/Tabs/ScreenshotTabView.xaml.cs`
- Create: `src/FloatingIsland.App/Views/Tabs/RecordTabView.xaml`
- Create: `src/FloatingIsland.App/Views/Tabs/RecordTabView.xaml.cs`
- Modify: `src/FloatingIsland.App/ViewModels/NowTabViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/Tabs/NowTabView.xaml`

**Interfaces:**
- Consumes: `AppSettings`, `IScreenshotService`, `IScreenRecorderService`, `CapturedImageHelper`, `RegionSelectWindow`, `RecordingRegionBorderWindow`, `AnnotationWindow`, `LocalSendTabViewModel`, `ClipboardHistoryStore`, `BluetoothBatteryDevice`.
- Produces:
  - `CaptureTabViewModel : ObservableObject, IDisposable`:
    - Properties: `LastScreenshot`, `HasLastScreenshot`, `LastScreenshotDimensionsText`, `LastScreenshotTimeText`, `IsRecordRegionMode`, `RecordSystemAudio`, `RecordMicrophone`, `RecordingFps`, `RecordingQualityText`, `RecordingState`, `IsRecordingActive` (`Recording || Paused`), `IsRecordingPaused`, `RecordingElapsedText` (`"mm:ss"`), `CaptureResult` (`CaptureResultInfo?`), `HasCaptureResult`, `IsResultCardHovering`, `CaptureResultTitle`, `CaptureResultSubtitle`, `ScreenshotHotkeyHint`, `RecordHotkeyHint`.
    - Commands: `CaptureRegionCommand`, `CaptureFullScreenCommand`, `CaptureWindowCommand`, `CopyLastScreenshotCommand`, `AnnotateLastScreenshotCommand`, `SaveLastScreenshotCommand`, `SendLastScreenshotCommand`, `SelectRecordFullScreenCommand`, `SelectRecordRegionCommand`, `ToggleRecordStartStopCommand`, `ToggleRecordPauseCommand`, `StopRecordingCommand`, `OpenCaptureResultFileCommand`, `OpenCaptureResultFolderCommand`, `SendCaptureResultLocalSendCommand`, `DismissCaptureResultCommand`.
    - Methods: `SyncFromSettings()`, `UpdateBorderAffinity()`.
    - Events: `event Func<Task>? RequestCollapseBeforeCapture`, `event Action<string, string, Action>? ScreenshotCopiedToastRequested`, `event Action<string, string, string>? StatusToastRequested`, `event Action? RecordingStateChanged`, `event Action? CaptureResultStateChanged`, `event Action? RequestCloseResultCard`.
  - `NowTabViewModel`: `ObservableCollection<BluetoothBatteryDevice> BluetoothDevices`, `bool HasBluetoothDevices`, `UpdateBluetoothDevices(IReadOnlyList<BluetoothBatteryDevice> devices)`.

- [ ] **Step 1: Implement `CaptureTabViewModel.cs`**

- Screenshot commands: raise `RequestCollapseBeforeCapture`, wait `~60ms` so the island hides before capture, run `RegionSelectWindow` (for `Region`/`Window`) or `CaptureMonitor(_settings.SelectedMonitorDeviceName)` (for `FullScreen`), convert to frozen `BitmapSource`, store as `LastScreenshot`, immediately call `CapturedImageHelper.CopyToClipboard`, optionally call `SavePng` when `_settings.AutoSaveScreenshotPng`, and raise `ScreenshotCopiedToastRequested("Đã copy ảnh", $"{w}×{h}", OpenAnnotationForLastScreenshot)`.
- Recording flow: `FullScreen` records `_settings.SelectedMonitorDeviceName`; `Region` opens `RegionSelectWindow(RecordRegion, ...)`, creates `RecordingRegionBorderWindow`, saves to `CaptureSaveDir/Recording_YYYYMMDD_HHmmss.mp4` via `UniqueFilePathResolver`.
- Maintain a `250ms` `DispatcherTimer` updating `RecordingElapsedText` (`mm:ss`). On `RecordingCompleted`, close border window, populate `CaptureResult`, start an `8s` auto-dismiss timer paused whenever `IsResultCardHovering == true`. On `RecordingFailed`, close border window and raise error toast.
- When `LocalSend` send is triggered for a screenshot or `.mp4`, route through `LocalSendTabViewModel` (if 0 peers online, add temp/saved file to `FileTray` and notify via status toast so the user never loses it).
- `OpenCaptureResultFileCommand` / `OpenCaptureResultFolderCommand` / `DismissCaptureResultCommand` close the card and raise `RequestCloseResultCard` so `NotchWindow` suppresses hover bounce.

- [ ] **Step 2: Create `ScreenshotTabView.xaml(.cs)` and `RecordTabView.xaml(.cs)`**

- Both designed for **`620 × 232 DIP`** (`r = 28` outer shell, `16 DIP` padding, `12 DIP` inner cards, Inter `400/500/600`, `tabular-nums`).
- `ScreenshotTabView`: Top row with 3 action cards (`Vùng chọn`, `Toàn màn hình`, `Cửa sổ`) + hotkey pill hint (`ScreenshotHotkeyHint`). Bottom row with last-capture preview card (rounded thumbnail `r = 8`, dimensions, timestamp, 4 compact pill buttons: `Copy`, `Chú thích`, `Lưu PNG`, `Gửi LocalSend`) or clean empty state.
- `RecordTabView`: Left card selector (`Toàn màn hình` / `Vùng chọn`), right toggles (`Âm thanh hệ thống`, `Microphone`) using existing `ModernToggleSwitch`, footer bar showing `FPS · Quality` + hotkey hint + primary red `#EF4444` pill button `Bắt đầu quay` (switches to `Tạm dừng` / `Dừng` while active).

- [ ] **Step 3: Add Bluetooth Battery chips to `NowTabViewModel.cs` and `NowTabView.xaml`**

- Add `BluetoothDevices` collection, `HasBluetoothDevices`, and `UpdateBluetoothDevices(...)` (raising `LayoutHeightHintChanged` when `HasBluetoothDevices` toggles).
- In `NowTabView.xaml`, add a compact bottom chip row (`Height="24"`, `CornerRadius="12"`, visible only when `HasBluetoothDevices == true`): Bluetooth/device icon + trimmed short name + `% tabular-nums` (colored `#F59E0B` amber when `BatteryPercent < 20`).

- [ ] **Step 4: Build solution and run tests**

Run: `dotnet build FloatingIsland.sln -c Debug; dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj`
Expected: 0 build errors, all tests PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.App/ViewModels/CaptureTabViewModel.cs src/FloatingIsland.App/Views/Tabs/ScreenshotTabView.* src/FloatingIsland.App/Views/Tabs/RecordTabView.* src/FloatingIsland.App/ViewModels/NowTabViewModel.cs src/FloatingIsland.App/Views/Tabs/NowTabView.xaml
git commit -m "feat(app): add Screenshot/Record tabs, CaptureTabViewModel, and NowTab Bluetooth chips"
```

---

### Task 8: Dynamic Island Shell Integration — `NotchViewModel` & `NotchWindow`

**Files:**
- Modify: `src/FloatingIsland.App/ViewModels/NotchViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`

**Interfaces:**
- Consumes: `CaptureTabViewModel`, `WindowAffinityHelper`, `GlobalHotkeyService`, `PillLayoutMath.AddMicIndicatorWidth`, `OuterPillMode.SystemFlyout`, `OuterPillMode.Recording`, `NotchVisualState.CaptureResult`.
- Produces:
  - `NotchViewModel`:
    - Optional constructor parameter `CaptureTabViewModel? captureTab = null`
    - `ShowSystemFlyout(string iconKind, int percent, bool isMuted = false, TimeSpan? duration = null)` (default `1500ms`, suppressed when `IsGameModeActive`)
    - Actionable toast overload/params on `ShowTransientToast(..., Action? clickAction = null)`, `HasActionableToast`, `IsHoveringActionableToast`, `InvokeToastClick()`
    - Mic Privacy properties & command: `IsMicInUse`, `IsMicMuted`, `MicTooltip`, `ToggleMicMuteCommand`, `event Func<bool>? ToggleMicMuteRequested`
    - Passes `HasSystemFlyout`, `IsRecording`, `HasCaptureResult` to `OuterPillModeResolver.Resolve` and `NotchStateMachine.Evaluate`.
  - `NotchWindow`: `AttachGlobalHotkeyService(GlobalHotkeyService? service)` to forward `WM_HOTKEY` from `WndProc`; `CollapseForCaptureAsync()` for clean `~60ms` pre-capture collapse.

- [ ] **Step 1: Extend `NotchViewModel.cs`**

- Add `SystemFlyout` state (`HasSystemFlyout`, `FlyoutIconKind`, `FlyoutPercent`, `FlyoutIsMuted`, `_flyoutExpiresAtUtc`).
- Add actionable toast click support: when `IsHoveringActionableToast == true` in `EvaluateState()`, defer expiration by keeping `_toastExpiresAtUtc` bumped while hovered (or pausing remaining duration).
- Add Mic Privacy state (`IsMicInUse`, `IsMicMuted`, `MicTooltip`, `ToggleMicMuteCommand`).
- Wire `CaptureTab` events (`RecordingStateChanged`, `CaptureResultStateChanged`, `RequestCloseResultCard`, `ScreenshotCopiedToastRequested`, `StatusToastRequested`) into `EvaluateState()` and `ShowTransientToast(...)`.
- Ensure `IsGameModeActive` cancels any active `SystemFlyout` cleanly (just like toasts).

- [ ] **Step 2: Update `NotchWindow.xaml`**

- Inside `FullPillView`:
  - Add **`PillRecordingHost`** (`ActiveOuterMode == Recording`): `8×8` dot (`#EF4444` pulsing storyboard when recording, static `#F59E0B` when paused) + `RecordingElapsedText` (`13px SemiBold tabular-nums`, clickable to open `Record` tab) + `1px` vertical divider + `24×24` circular `Pause/Resume` and `Stop` buttons.
  - Add **`PillSystemFlyoutHost`** (`ActiveOuterMode == SystemFlyout`): `15×15` icon (`IconVolume` / `IconVolumeMute` / `IconSun`) + `RoundedProgressBarStyle` (`Height="4"`, `#26FFFFFF` track, `#F2FFFFFF` fill) + `% tabular-nums` (`12px SemiBold`).
  - Make **`PillToastHost`** clickable (`Cursor="Hand"` when `HasActionableToast`, `MouseLeftButtonUp` invokes toast click).
  - Add **`MicPrivacyButton`** (`20×20` hit area, trailing edge of `FullPillView` and `UltraThinView`, visible when `IsMicInUse == true`, showing `6×6 #F59E0B` dot when live or `12×12 IconMicOff #99FFFFFF` when muted, `ToolTip="{Binding MicTooltip}"`).
- Add **`CaptureResultView`** (`380 × 96 DIP`, `r = 24`, padding `14`, styled identically to `IncomingApprovalView`): `IconVideo`, title + subtitle (`mm:ss · size`), close `×` button, and footer row with 3 pill buttons (`Gửi LocalSend`, `Mở thư mục`, `Mở file`, height `32`, `r = 16`).

- [ ] **Step 3: Update `NotchWindow.xaml.cs`**

- Replace `_screenshotPreview` and `_recordPreview` (`ComingSoonTabView`) with `ScreenshotTabView` and `RecordTabView` bound to `_viewModel.CaptureTab`.
- Add `NotchVisualState.CaptureResult` case in `ApplyVisualState` (`380 × 96`, `corner = 24`, `ear = isPill ? 0 : 12`, `shadowOp = 1`) and `GetActiveContentHost`.
- In `MeasureFullPillTarget`:
  - `OuterPillMode.Recording`: width `196–224 × 36`, `ear = isPill ? 0 : 8`.
  - `OuterPillMode.SystemFlyout`: width `220 × 36`, `ear = isPill ? 0 : 8`.
  - Apply `PillLayoutMath.AddMicIndicatorWidth(w, _viewModel.IsMicInUse, maxW)` to `FullPill` and `UltraThinStrip` when `IsMicInUse == true`.
- In `GetExpandedSizeForTab(NotchTabKind.Now)`: add `+30.0` height when `_viewModel.NowTab.HasBluetoothDevices == true`.
- In `OnPointerTick`:
  - Update `_viewModel.CaptureTab.IsResultCardHovering = isInside && _viewModel.VisualState == NotchVisualState.CaptureResult`.
  - Suppress hover-to-expand on `FullPill` when `ActiveOuterMode == OuterPillMode.Recording` OR (`ActiveOuterMode == OuterPillMode.TransientToast && _viewModel.HasActionableToast`); update `_viewModel.IsHoveringActionableToast` when hovering the actionable toast.
- Handle `MicPrivacyButton_Click`: call `_pointerTracker.SuppressHoverUntilExit()` and execute `ToggleMicMuteCommand`.
- Handle `CaptureResult` dismissal (`RequestCloseResultCard` and `Esc` key): call `_pointerTracker.SuppressHoverUntilExit()`, clear pointer/pin flags, reset collapse delay.
- Apply `WindowAffinityHelper.Apply(_hwnd, _settings.HideIslandFromCapture)` in `OnSourceInitialized` and `RefreshSettings()`.
- Forward `WM_HOTKEY` in `WndProc` to `_globalHotkeyService?.ProcessWndProcMessage(msg, wParam)`.

- [ ] **Step 4: Build solution and run tests**

Run: `dotnet build FloatingIsland.sln -c Debug; dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj`
Expected: 0 build errors, all tests PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.App/ViewModels/NotchViewModel.cs src/FloatingIsland.App/Views/NotchWindow.xaml src/FloatingIsland.App/Views/NotchWindow.xaml.cs
git commit -m "feat(app): integrate Recording, SystemFlyout, Mic Privacy, and CaptureResult into NotchWindow"
```

---

### Task 9: Settings UI, `App.xaml.cs` Full Wiring & End-to-End Verification

**Files:**
- Modify: `src/FloatingIsland.App/ViewModels/SettingsViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/SettingsWindow.xaml`
- Modify: `src/FloatingIsland.App/Views/SettingsWindow.xaml.cs`
- Modify: `src/FloatingIsland.App/App.xaml.cs`

**Interfaces:**
- Consumes: all Stage 3 Platform services and `CaptureTabViewModel` / `NotchViewModel` / `NotchWindow` from Tasks 1–8.
- Produces: complete working Stage 3 app with persisted settings, live hotkey re-registration & conflict reporting, startup registry toggle, clean shutdown disposal, and verified self-contained publish output.

- [ ] **Step 1: Extend `SettingsViewModel.cs`**

- Add `SettingsSection.Capture` and `SettingsSection.SystemFlyouts`.
- Add observable properties & segmented options for: `StartWithWindows`, `CaptureSaveDir`, `AutoSaveScreenshotPng`, `HideIslandFromCapture`, `SelectedRecordingFps` (`30` / `60`), `SelectedRecordingQuality` (`Compact` / `Standard` / `High`), `ScreenshotHotkey`, `RecordHotkey`, `ScreenshotHotkeyStatus`, `RecordHotkeyStatus`, `EnableVolumeFlyout`, `EnableBrightnessFlyout`, `EnableMicPrivacyIndicator`, `EnableBluetoothBattery`.
- Add commands `BrowseCaptureDirCommand`, `OpenCaptureDirCommand`, and live apply hooks invoking `SettingsApplied` / `Stage3SettingsChanged` (including updating `WindowsStartupService` when `StartWithWindows` changes).

- [ ] **Step 2: Update `SettingsWindow.xaml(.cs)`**

- Add sidebar buttons for **`Quay & Chụp`** (`IconCamera`) and **`Tiện ích hệ thống`** (`IconSliders`).
- Add **`Khởi động cùng Windows`** toggle card in the `Dynamic Island` section.
- Add **`Quay & Chụp`** panel: save directory row (`Chọn` / `Mở`), `AutoSaveScreenshotPng` toggle, `HideIslandFromCapture` toggle, `FPS` segmented control (`30 fps` / `60 fps`), `Chất lượng` segmented control (`Nhẹ` / `Chuẩn` / `Cao`), key-capture text boxes for `ScreenshotHotkey` and `RecordHotkey` (pressing a combo formats via `HotkeyParser`, displays conflict warning in `#F87171` if `TryRegister` failed).
- Add **`Tiện ích hệ thống`** panel: 4 clean toggle rows for Volume Flyout, Brightness Flyout, Mic Privacy Indicator, and Bluetooth Battery.

- [ ] **Step 3: Wire Stage 3 services in `App.xaml.cs`**

- On startup: call `CapturedImageHelper.CleanupTempCaptureFiles()`.
- Instantiate `ScreenCaptureService`, `ScreenRecorderLibService`, `VolumeMonitorService`, `BrightnessMonitorService`, `MicPrivacyService`, `BluetoothBatteryService`, `GlobalHotkeyService`, `WindowsStartupService`, and `CaptureTabViewModel`.
- Pass `captureTabVm` to `NotchViewModel`; sync `StartWithWindows` toggle state with `WindowsStartupService.IsEnabled()`.
- Register hotkeys (`IdScreenshot = 1`, `IdRecord = 2`) once `_notchWindow` has its HWND; implement Game Mode gate:
  - When `notchVm.IsGameModeActive`: ignore `IdScreenshot`, and ignore `IdRecord` if idle; if already recording, call `StopRecordingCommand` silently in background (`CaptureResult` appears once Game Mode exits).
- Wire `VolumeChanged` → `ShowSystemFlyout("Volume" / "VolumeMute", percent, isMuted)` when `EnableVolumeFlyout`.
- Wire `BrightnessChanged` → `ShowSystemFlyout("Sun", percent)` when `EnableBrightnessFlyout`.
- Wire `MicPrivacyService.StateChanged` → update `notchVm.IsMicInUse`, `IsMicMuted`, `MicTooltip`; pause polling when `IsGameModeActive` or `!EnableMicPrivacyIndicator`.
- Wire `BluetoothBatteryService.DevicesChanged` → `nowVm.UpdateBluetoothDevices(...)`; wire `AlertRaised` → `notchVm.ShowTransientToast` (amber accent for `LowBattery`).
- Re-apply affinity, hotkeys, and flyout enablement live when Settings change.
- On `OnExit`: gracefully stop active recording (bounded timeout), dispose all Stage 3 services (`GlobalHotkeyService`, `VolumeMonitorService`, `BrightnessMonitorService`, `MicPrivacyService`, `BluetoothBatteryService`, `ScreenRecorderLibService`, `CaptureTabViewModel`), and clean temp capture files.

- [ ] **Step 4: Run full verification (Tests + Release Build + Self-Contained Publish Check)**

Run:
```powershell
dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj -c Release
dotnet build FloatingIsland.sln -c Release
dotnet publish src/FloatingIsland.App/FloatingIsland.App.csproj -c Release -r win-x64 --self-contained true -o publish/stage3-verify
Get-ChildItem publish/stage3-verify -Filter "*ScreenRecorder*" | Select-Object Name, Length
Remove-Item -Recurse -Force publish/stage3-verify
```
Expected: All tests PASS (0 failed), Release build 0 errors, self-contained publish succeeds with `ScreenRecorderLib` binaries present in output.

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.App/ViewModels/SettingsViewModel.cs src/FloatingIsland.App/Views/SettingsWindow.xaml src/FloatingIsland.App/Views/SettingsWindow.xaml.cs src/FloatingIsland.App/App.xaml.cs
git commit -m "feat(app): wire Stage 3 settings, global hotkeys, system flyouts, and startup"
```

---

## Self-Review Checklist (Completed)

- **Spec coverage:** Screenshot (Cách B + instant Copy + clickable `2.5s` toast + optional auto-save PNG + interactive `Cửa sổ` picker), `AnnotationWindow` (4 tools incl. mosaic blur, 5 colors, 3 sizes, Undo/Redo, Copy/Save/LocalSend), Screen Recording `.mp4` (`ScreenRecorderLib` v7.x behind `IScreenRecorderService`, `Recording` `36 DIP` pill with hover-guard, `MakeRoom`/`AutoSlim` keep-visible, `RecordRegion` single-monitor clamp + click-through border, `CaptureResult` `380×96 DIP` card with `8s` hover-paused auto-dismiss), `HideIslandFromCapture` (`WDA_EXCLUDEFROMCAPTURE` / `WDA_NONE`), System Flyouts (Volume/Brightness `220×36` `1.5s`, Mic Privacy Kiểu 1 `6px #F59E0B` dot + click-to-mute, Bluetooth Battery chips in `Now` + `< 20%` / `>= 25%` hysteresis), Global Hotkeys + Game Mode gate, Windows Startup (`HKCU\...\Run`), and 2 new Settings sections (`Quay & Chụp`, `Tiện ích hệ thống`) — every requirement maps to a concrete task.
- **Type consistency:** `NotchVisualState.CaptureResult`, `OuterPillMode.SystemFlyout`/`Recording`, `NotchEnvironmentSnapshot`, `OuterPillModeResolver.Resolve`, `PillLayoutMath.AddMicIndicatorWidth`, `PixelRect`, `CapturedBitmapData`, `IScreenshotService`, `IScreenRecorderService`, `HotkeyParser`, `BluetoothBatteryAlertTracker`, `WindowAffinityHelper`, `GlobalHotkeyService`, `WindowsStartupService`, `CaptureTabViewModel`, `NotchViewModel`, and `SettingsSection` match identically across Tasks 1–9.
- **Review Focus:** All 5 edge-case classes have explicit unit tests in Tasks 1–3.
