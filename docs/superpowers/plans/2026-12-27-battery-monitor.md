# Battery Monitor Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add an Apple-style `[Battery]` status button, anchored 392 DIP Battery Rings popover, per-device low-battery alerts, and Settings page backed by an isolated headless C++ helper (`FloatingIsland.BatteryHelper.exe`) wrapping `krisgfx9/Wireless-Device-Battery-Monitor` (GPL-3.0) merged with Windows laptop battery telemetry.

**Architecture:** `FloatingIsland.BatteryHelper.exe` (MSVC x64 `/MT` console-less native helper using upstream's GUI-free `devices.cpp`/`hid.cpp`/`hid_listener.cpp`/`drivers/*.cpp`/`battery_state.h` and emitting NDJSON snapshots over stdout) is supervised via a Win32 Job Object by `BatteryMonitorService` (`FloatingIsland.Platform`), normalized and alert-tracked in `FloatingIsland.Core`, and presented in `FloatingIsland.App` as a 32×32 DIP `BtnBattery` beside `BtnSettings` with an unclipped overlay popover inside `MainIslandLayer`, single-click pass-through dismissal, 400 ms hover-leave grace, and scoped non-activating `WH_MOUSE_LL`/`WH_KEYBOARD_LL` hooks.

**Tech Stack:** C++17 (MSVC x64 `/MT`, VS 2022 Build Tools), C# / .NET 8 (`net8.0-windows10.0.19041.0`), WPF, CommunityToolkit.Mvvm, xUnit, PowerShell, Inno Setup 6.

**Spec:** `docs/superpowers/specs/2026-12-27-battery-monitor-design.md`

---

## Global Constraints

- Integrate GPL-3.0: add root `LICENSE` (full GNU GPL-3.0 text), attribution to `krisgfx9/Wireless-Device-Battery-Monitor` in `THIRD_PARTY_NOTICES.md`, `README.md`, and Settings About page; isolate upstream C++ sources under `src/FloatingIsland.BatteryHelper/upstream/` with original copyright headers intact; exclude all upstream GUI/tray/volume/widget/updater/WinHTTP code.
- `NotchWindow` remains strictly `WS_EX_NOACTIVATE` — clicking `[Battery]` never activates `NotchWindow` or steals foreground focus.
- Left 6-tab navigation capsule untouched; `[BtnBattery 32×32]` sits 8 DIP left of `[BtnSettings 32×32]` (hidden when disabled or 0 visible devices exist).
- Popover: 392 DIP wide, CornerRadius 24, Padding 16, max height ~330 DIP, single elevated `GlassBorder` (no nested card), max 4 rings/row, 68 DIP diameter, 6.5 DIP stroke, `#30D158` normal, `#EF4444` low, `Opacity = 0.55` when stale/sleeping, fixed sort order `Laptop → Headset → Mouse → Keyboard → Gamepad → Other` (low devices never jump forward).
- Dismissal: no blocking click-capture scrim over `ExpandedView`; single-click pass-through via `MainIslandLayer.PreviewMouseDown` (`e.Handled = false`); 400 ms hover-leave grace on `[Expanded Shell + Bridge Gap + Popover]`; scoped `WH_MOUSE_LL` (observe-only, never swallows click) + `WH_KEYBOARD_LL` (`Esc`-only single-shot consume) with ultra-light zero-alloc/zero-lock callbacks; fallback to in-island + 400 ms grace if hooks fail; do **not** call `SetPopupOpen(true)` for the Battery popover itself (reserve for right-click `ContextMenu`).
- Draw original geometric vectors only (never copy Apple SF Symbols assets); animations respect `ReducedMotion` (zero continuous pulsing/blinking).
- Per `AGENTS.md`: build ready-to-install `Setup.exe`, portable `FloatingIsland.exe`, and `SHA256SUMS.txt` via `scripts/build-release.ps1` without killing a running `FloatingIsland.exe`.

## Review Focus

1. **Sleeping/stale peripheral at low % or uncertain charging:** Must dim (`Opacity = 0.55`), hide charging bolt when `!IsChargeKnown`, show last-updated timestamp in tooltip, and never fire a low-battery toast. *(Pinned in Task 1 `BatteryAlertTrackerTests` & Task 4 `BatteryPopoverViewModelTests`.)*
2. **Custom per-device Warning % below global Critical % (e.g., Warning = 8%, global Critical = 10%, or Warning = 5%):** Effective Critical must clamp cleanly below Warning (`5%`, or `null` when Warning = `5%`) without throwing or firing Critical before Warning. *(Pinned in Task 1 `BatteryAlertTrackerTests`.)*
3. **Rapid pointer crossing of the gap between `BtnBattery` and popover, or clicking `BtnSettings`/`BtnBattery`/tab while popover is open:** Bridge gap + 400 ms grace prevents flicker-collapse; clicking tab/`BtnSettings` dismisses and passes click through in one click; clicking `BtnBattery` toggles closed without double-toggle reopen. *(Pinned in Task 1 `BatteryPopoverPolicyTests`.)*
4. **Hook installation failure or corrupted/crashing helper stdout:** Partial hook uninstalled cleanly with non-activating fallback; malformed NDJSON lines skipped cleanly; crash-loop backoff caps at 5 rapid crashes (<5 s uptime) and surfaces diagnostic status. *(Pinned in Task 3 `BatteryPopoverDismissGuardTests` & `BatteryHelperProtocolTests`.)*
5. **Legacy `EnableBluetoothBattery = false` migration & battery-less desktop PC:** Existing disabled setting migrates to `EnableBatteryMonitor = false`; desktop with `BatteryFlag == 128` omits Laptop device, hides `Show Laptop`, and hides `BtnBattery` when 0 wireless devices exist. *(Pinned in Task 1 `BatterySettingsMigrationTests` & Task 4 `BatteryPopoverViewModelTests`.)*

---

### Task 1: Core Battery Models, Normalizer, Alert Tracker, Settings & Popover Policy (`FloatingIsland.Core`)

**Files:**
- Create: `src/FloatingIsland.Core/SystemFlyouts/BatteryModels.cs`
- Create: `src/FloatingIsland.Core/SystemFlyouts/BatterySnapshotNormalizer.cs`
- Create: `src/FloatingIsland.Core/SystemFlyouts/BatteryAlertTracker.cs`
- Create: `src/FloatingIsland.Core/Notch/BatteryPopoverPolicy.cs`
- Modify: `src/FloatingIsland.Core/Config/AppSettings.cs`
- Modify: `src/FloatingIsland.Core/Config/SettingsStore.cs`
- Modify: `src/FloatingIsland.Core/Notch/IslandPointerTracker.cs`
- Test: `src/FloatingIsland.Tests/SystemFlyouts/BatteryAlertTrackerTests.cs`
- Test: `src/FloatingIsland.Tests/SystemFlyouts/BatteryOrderingAndGroupingTests.cs`
- Test: `src/FloatingIsland.Tests/Notch/BatteryPopoverPolicyTests.cs`
- Test: `src/FloatingIsland.Tests/Config/BatterySettingsMigrationTests.cs`

**Interfaces:**
- Consumes: `FloatingIsland.Core.Notch.LogicalRect`, `IslandPointerInput`, `IslandPointerTracker`.
- Produces:
  - `BatteryDeviceKind` (`Laptop`, `Headset`, `Mouse`, `Keyboard`, `Gamepad`, `Other`)
  - `BatteryComponentReading(string Name, int Percent, bool IsCharging, bool IsFull)`
  - `RawBatteryDeviceReading(string Key, string Name, BatteryDeviceKind Kind, string Via, int Percent, bool IsLive, bool IsDimmed, bool IsCharging, bool IsChargeKnown, bool IsFull, bool IsAsleep, bool IsConnected, string Detail, string LevelText, string State, string Reason, DateTimeOffset? LastReadingAtUtc, long? ReadingAgeSeconds, IReadOnlyList<BatteryComponentReading> Batteries)`
  - `BatteryDevicePreference` (`Key`, `LastKnownName`, `Kind`, `Via`, `AlertsEnabled = true`, `int? LowThresholdPercent`, `int? CriticalThresholdPercent`)
  - `BatteryDeviceSnapshot` (immutable record matching §5.3 of spec)
  - `BatteryAlertKind` (`LowBattery`, `CriticalBattery`) & `BatteryAlertEvent(BatteryDeviceSnapshot Device, BatteryAlertKind Kind, int ThresholdPercent)`
  - `BatterySnapshotNormalizer.NormalizeAndSort(IEnumerable<RawBatteryDeviceReading> raw, IReadOnlyDictionary<string, BatteryDevicePreference> prefs, int defaultLow, int defaultCritical)` → `(IReadOnlyList<BatteryDeviceSnapshot> VisibleDevices, IReadOnlyList<RawBatteryDeviceReading> KnownDevices)`
  - `BatterySnapshotNormalizer.SelectRepresentative(IReadOnlyList<BatteryDeviceSnapshot> visible)` → `BatteryDeviceSnapshot?`
  - `BatteryAlertTracker.ResolveThresholds(BatteryDevicePreference? pref, int defaultLow, int defaultCritical)` → `(int WarningPercent, int? CriticalPercent)`
  - `BatteryAlertTracker.Update(IReadOnlyList<BatteryDeviceSnapshot> visible, bool globalAlertsEnabled)` → `IReadOnlyList<BatteryAlertEvent>`
  - `BatteryPopoverHoverGraceTracker(TimeSpan? graceDelay = null)` (default `400 ms`) with `Evaluate(bool isInsideCombinedBounds, DateTimeOffset now)` → `bool ShouldCollapse` and `Reset()`
  - `BatteryPopoverClickAction` (`None`, `ToggleButton`, `CloseAndPassThrough`) & `BatteryPopoverPolicy.EvaluateIslandClickDismiss(bool isPopoverOpen, bool hitInsidePopover, bool hitBatteryButton)` → `BatteryPopoverClickAction`
  - `BatteryPopoverPolicy.ComputeCombinedKeepOpenRect(LogicalRect shellRect, LogicalRect popoverRect, LogicalRect batteryButtonRect)` → `LogicalRect`
  - `AppSettings` properties: `EnableBatteryMonitor = true`, `BatteryShowLaptop = true`, `EnableLowBatteryAlerts = true`, `BatteryDefaultLowThresholdPercent = 20`, `BatteryDefaultCriticalThresholdPercent = 10`, `BatteryDevicePreferences = new()`
  - `IslandPointerInput` optional `LogicalRect? PopoverHitRect = null`; `IslandPointerTracker.IsPointInteractive` optional `LogicalRect? popoverRect = null`.

- [ ] **Step 1: Write failing tests**
  - `BatteryAlertTrackerTests.cs`:
    - `GlobalDefaults_FiresLowAt20_CriticalAt10_WithPlus5Hysteresis` (21% → none, 20% → `LowBattery`, 19% → none, 24% → none, 25% → reset, 20% → `LowBattery`, 10% → `CriticalBattery`, 14% → none, 15% → reset)
    - `DirectDropFrom30To8_FiresOnlyCritical`
    - `InitialStartupSnapshot_SeedsLatchesWithoutToast`
    - `PerDeviceOverrides_ClampCriticalBelowCustomWarning_AndDisableAt5` (for `W = 8, defaultCritical = 10` → `(8, null)`; for `W = 10, defaultCritical = 10` → `(10, 5)`; for `W = 5, customCritical = 5` → `(5, null)`; for `W = 15, customCritical = 20` → `(15, 14)`)
    - `SuppressedWhenChargingFullStaleAsleepOrDeviceDisabled`
  - `BatteryOrderingAndGroupingTests.cs`:
    - `FixedSortOrder_LowBatteryDoesNotJumpToFront` (`Laptop, Headset, Mouse, Keyboard, Gamepad, Other` even when `Gamepad` is 5%)
    - `MultiBatteryExpansion_AirPods_EmitsEarbudsMinAndCase` (L=80%, R=75%, Case=40% → earbuds ring 75% with detail containing L/R + `#case` ring 40%; omits `#case` when Case percent < 0)
    - `DisconnectedOrUnknownPercent_ExcludedFromVisible`
    - `SelectRepresentative_PrefersLowestLowNonChargingDevice`
  - `BatteryPopoverPolicyTests.cs`:
    - `HoverGraceTracker_CancelsCollapseWhenReenteringWithin400ms_CollapsesAfter400ms`
    - `EvaluateIslandClickDismiss_InsidePopoverIsNone_BatteryButtonIsToggle_OtherIsCloseAndPassThrough`
    - `ComputeCombinedKeepOpenRect_IncludesBridgeGapBetweenButtonAndPopover`
  - `BatterySettingsMigrationTests.cs`:
    - `Load_LegacyJsonWithEnableBluetoothBatteryFalse_AndMissingEnableBatteryMonitor_MigratesToFalse`
    - `Load_JsonWithExplicitEnableBatteryMonitorTrue_KeepsTrueEvenIfLegacyFalse`

- [ ] **Step 2: Run tests to verify failure**
  Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~Battery"`
  Expected: FAIL (types not defined).

- [ ] **Step 3: Implement the Core files and `AppSettings`/`SettingsStore`/`IslandPointerTracker` updates**
  - Exact threshold formula in `BatteryAlertTracker.ResolveThresholds`:
    - `w = Math.Clamp(pref?.LowThresholdPercent ?? defaultLow, 5, 50)`.
    - If `pref?.CriticalThresholdPercent is int customC`: `c = w > 5 ? Math.Clamp(customC, 5, w - 1) : (int?)null`.
    - Else: `c = defaultCritical < w ? Math.Clamp(defaultCritical, 5, 30) : (w >= 10 ? Math.Max(5, w / 2) : (int?)null)`.
  - `SettingsStore.Load()` detects raw JSON lacking `"enableBatteryMonitor"` (case-insensitive) when `EnableBluetoothBattery == false` and sets `EnableBatteryMonitor = false`.

- [ ] **Step 4: Run tests to verify pass**
  Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~Battery"`
  Expected: PASS.

- [ ] **Step 5: Commit**
  `git add src/FloatingIsland.Core src/FloatingIsland.Tests`
  `git commit -m "feat(battery): add core models, normalizer, alert tracker, settings migration, and popover policy"`

---

### Task 2: Native C++ Headless Helper (`FloatingIsland.BatteryHelper`) & GPL-3.0 Licensing

**Files:**
- Create: `LICENSE`
- Create: `THIRD_PARTY_NOTICES.md`
- Create: `src/FloatingIsland.BatteryHelper/upstream/...` (GUI-free polling core from `krisgfx9/Wireless-Device-Battery-Monitor` shallow clone)
- Create: `src/FloatingIsland.BatteryHelper/shims/battery_history_shim.cpp`
- Create: `src/FloatingIsland.BatteryHelper/shims/report_shim.cpp`
- Create: `src/FloatingIsland.BatteryHelper/main.cpp`
- Create: `scripts/build-battery-helper.ps1`

**Interfaces:**
- Consumes: Shallow clone of `krisgfx9/Wireless-Device-Battery-Monitor` (in scratch dir or fetched cleanly).
- Produces:
  - `src/FloatingIsland.BatteryHelper/bin/Release/FloatingIsland.BatteryHelper.exe`
  - CLI modes:
    - `--stream` (default): `HWND_MESSAGE` `WM_DEVICECHANGE` (debounced 1.5 s), `HidEventListener`, 30 s periodic poll, stdin line commands `refresh` / `quit` / EOF, per-device `battery_state::Reading` map (`Observe` + `Resolve`), compact single-line NDJSON on stdout matching spec §5.1 schema (including `batteries` array), `ShutdownDevices()` on exit.
    - `--once`: single poll → one compact JSON line → exit 0.
    - `--dump-hid`: `DumpHidCollections()` as UTF-8 text → exit 0.

- [ ] **Step 1: Add GPL-3.0 `LICENSE` and `THIRD_PARTY_NOTICES.md`**
  Copy full GNU GPL-3.0 text from upstream `LICENSE` and credit `krisgfx9/Wireless-Device-Battery-Monitor` clearly in `THIRD_PARTY_NOTICES.md`.

- [ ] **Step 2: Copy GUI-free upstream files into `src/FloatingIsland.BatteryHelper/upstream/`**
  Include: `devices.cpp/h`, `hid.cpp/h`, `hid_listener.cpp/h`, `battery_state.h`, `reading_freshness.h`, `device_prefs.cpp/h`, `status_json.cpp/h`, `power_json.h`, `coarse_level.h`, `brands.cpp/h`, `labels.cpp/h`, `event_source.h`, `platform_compat.h`, `voltage_charge.h`, `headset_settings.h`, `drivers/*.cpp`, `drivers/*.h`, `drivers/*.inc` (and any header-only helper strictly included by those files, excluding `report.cpp`, `i18n.cpp`, `battery_history.cpp`, `winhttp`, and all UI files). Preserve all original copyright headers.

- [ ] **Step 3: Write minimal shims (`battery_history_shim.cpp`, `report_shim.cpp`), `main.cpp`, and `scripts/build-battery-helper.ps1`**
  - `scripts/build-battery-helper.ps1` uses `vswhere.exe` → VS 2022 Build Tools `vcvarsall.bat x64`, compiles `/std:c++17 /permissive- /O2 /EHsc /utf-8 /MT` with `/SUBSYSTEM:WINDOWS /ENTRY:wWinMainCRTStartup` (console-less so no flash window ever spawns), links only `hid.lib setupapi.lib cfgmgr32.lib ole32.lib oleaut32.lib advapi32.lib user32.lib runtimeobject.lib ws2_32.lib bluetoothapis.lib bcrypt.lib`.
  - Ensure `main.cpp` writes UTF-8 to stdout handle directly (`WriteFile`) and flushes after every line so redirected pipes never buffer or hang.

- [ ] **Step 4: Build helper and run CLI smoke checks**
  Run:
  `powershell -ExecutionPolicy Bypass -File scripts/build-battery-helper.ps1`
  `$out = & src\FloatingIsland.BatteryHelper\bin\Release\FloatingIsland.BatteryHelper.exe --once; $out | ConvertFrom-Json | Select-Object version, updated, @{N='Count';E={$_.devices.Count}}`
  `& src\FloatingIsland.BatteryHelper\bin\Release\FloatingIsland.BatteryHelper.exe --dump-hid | Select-Object -First 5`
  Expected: Build succeeds with 0 errors; `--once` exits 0 with valid JSON (`version == 1`, `devices` array); `--dump-hid` exits 0 starting with `VID:PID`.

- [ ] **Step 5: Commit**
  `git add LICENSE THIRD_PARTY_NOTICES.md src/FloatingIsland.BatteryHelper scripts/build-battery-helper.ps1`
  `git commit -m "feat(battery): add headless GPL-3.0 C++ battery helper and MSVC build script"`

---

### Task 3: Platform Battery Services, Job-Object Helper Client & Scoped Dismiss Guard (`FloatingIsland.Platform`)

**Files:**
- Create: `src/FloatingIsland.Platform/SystemFlyouts/SystemLaptopBatteryReader.cs`
- Create: `src/FloatingIsland.Platform/SystemFlyouts/BatteryHelperProtocol.cs`
- Create: `src/FloatingIsland.Platform/SystemFlyouts/BatteryHelperClient.cs`
- Create: `src/FloatingIsland.Platform/SystemFlyouts/BatteryMonitorService.cs`
- Create: `src/FloatingIsland.Platform/Windowing/BatteryPopoverDismissGuard.cs`
- Test: `src/FloatingIsland.Tests/Platform/BatteryHelperProtocolTests.cs`
- Test: `src/FloatingIsland.Tests/Platform/BatteryPopoverDismissGuardTests.cs`

**Interfaces:**
- Consumes: `FloatingIsland.Core.SystemFlyouts.*` (Task 1), `FloatingIsland.BatteryHelper.exe` (Task 2).
- Produces:
  - `SystemLaptopBatteryReader.Read()` → `RawBatteryDeviceReading?` (`null` when `BatteryFlag == 128` or `BatteryLifePercent == 255`)
  - `BatteryHelperSnapshot(int Version, DateTimeOffset? UpdatedUtc, IReadOnlyList<RawBatteryDeviceReading> Devices)`
  - `BatteryHelperProtocol.TryParseSnapshotLine(string? line, out BatteryHelperSnapshot? snapshot)` → `bool`
  - `BatteryHelperClient`: `SnapshotReceived`, `StatusChanged`, `HelperStatus`, `IsRunning`, `Start()`, `Stop()`, `RequestRefreshAsync()`, `DumpHidDiagnosticsAsync(CancellationToken ct = default)`, `Dispose()`
  - `BatteryMonitorService`: `Devices`, `KnownDevices`, `HasLaptopBattery`, `HelperStatus`, `DevicesChanged`, `AlertRaised`, `UpdateSettings(AppSettings settings)`, `Start()`, `Stop()`, `RequestRefreshAsync()`, `DumpHidDiagnosticsAsync()`, `Dispose()`
  - `IBatteryDismissHookBackend` (for unit tests) + `BatteryPopoverDismissGuard`: `IsActive`, `IsUsingHooks`, `Activate(ScreenRect keepOpenRect, IntPtr foregroundHwnd, Action onDismiss)`, `UpdateBounds(ScreenRect keepOpenRect)`, `Deactivate()`, `Dispose()`

- [ ] **Step 1: Write failing tests**
  - `BatteryHelperProtocolTests.cs`:
    - `TryParseSnapshotLine_ValidJsonWithBatteriesArray_ParsesAllFields`
    - `TryParseSnapshotLine_MalformedPartialOrWrongVersion_ReturnsFalseWithoutThrow`
  - `BatteryPopoverDismissGuardTests.cs`:
    - `MouseDownOutsideBounds_InvokesDismissAndReturnsFalseToPassClickThrough`
    - `MouseDownInsideBounds_DoesNotDismissAndPassesClickThrough`
    - `EscapeKeyDown_InvokesDismissAndConsumesSingleShot_OtherKeysPassThrough`
    - `HookInstallPartialFailure_UnhooksPartialAndFallsBackWithoutActivating`
    - `DeactivateAndDispose_AreIdempotent`

- [ ] **Step 2: Run tests to verify failure**
  Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~BatteryHelperProtocol|FullyQualifiedName~BatteryPopoverDismissGuard"`
  Expected: FAIL.

- [ ] **Step 3: Implement Platform classes**
  - `BatteryHelperClient`: Win32 Job Object with `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`; backoff `2s → 5s → 15s → 30s`, stop after 5 consecutive crashes with uptime `< 5 s`; debounce `RequestRefreshAsync()` ≥ 3 s; `--dump-hid` timeout 10 s.
  - `BatteryMonitorService`: merges Laptop + Helper; if helper exe missing, falls back to Laptop + WinRT PnP `DEVPKEY_Bluetooth_Battery` query and sets `HelperStatus = "Đang dùng dự phòng Bluetooth"`.
  - `BatteryPopoverDismissGuard`: ultra-light `WH_MOUSE_LL`/`WH_KEYBOARD_LL` callbacks (plain struct rect + `volatile bool` + `Action` async post — zero allocations/locks/WPF/I/O); also monitors `GetForegroundWindow()` change (polled via lightweight timer or `WinEventHook`), `SystemEvents.SessionSwitch` (`SessionLock`), and `SystemEvents.DisplaySettingsChanged`.

- [ ] **Step 4: Run tests to verify pass**
  Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~Battery"`
  Expected: PASS.

- [ ] **Step 5: Commit**
  `git add src/FloatingIsland.Platform src/FloatingIsland.Tests`
  `git commit -m "feat(battery): add platform helper client, monitor service, laptop reader, and scoped dismiss guard"`

---

### Task 4: Original Vector Glyphs, `BatteryStatusGlyph`, `BatteryRingControl` & `BatteryPopoverViewModel` (`FloatingIsland.App`)

**Files:**
- Modify: `src/FloatingIsland.App/Theme/LucideIcons.xaml`
- Create: `src/FloatingIsland.App/Controls/BatteryStatusGlyph.cs`
- Create: `src/FloatingIsland.App/Controls/BatteryRingControl.cs`
- Create: `src/FloatingIsland.App/ViewModels/BatteryPopoverViewModel.cs`
- Test: `src/FloatingIsland.Tests/UI/BatteryPopoverViewModelTests.cs`

**Interfaces:**
- Consumes: `BatteryDeviceSnapshot`, `BatterySnapshotNormalizer`, `AppSettings`.
- Produces:
  - Resource geometries in `LucideIcons.xaml`: `IconLaptop`, `IconHeadphones`, `IconMouse`, `IconKeyboard`, `IconGamepad`, `IconBatteryDeviceGeneric`, `IconChargingBolt`
  - `BatteryStatusGlyph` (DependencyProperties: `Percent`, `IsLow`, `IsCharging`, `Foreground`)
  - `BatteryRingControl` (DependencyProperties: `Percent`, `IsLow`, `IsCharging`, `IconData`, `AnimateOnShow`, `ReducedMotion`; 68 DIP diameter, 6.5 DIP stroke, `#30D158`/`#EF4444`, one-shot ~260 ms ease-out sweep)
  - `BatteryRingItemViewModel` (`Key`, `Name`, `PercentText`, `Percent`, `Kind`, `IsLow`, `IsCharging`, `IsDimmed`, `Opacity`, `TooltipText`, `IconResourceKey`)
  - `BatteryPopoverViewModel`: `Devices`, `IsVisible`, `IsOpen`, `ConnectedCountText`, `RepresentativePercent`, `IsAnyDeviceLow`, `IsRepresentativeCharging`, `ButtonTooltip`, `ButtonAutomationName`, `FooterWarningText`, `HasFooterWarning`, `HasLaptopBattery`, `EnableLowBatteryAlerts`, `ShowLaptop`, `UpdateDevices(IReadOnlyList<BatteryDeviceSnapshot> devices, bool hasLaptopBattery, AppSettings settings)`, commands `TogglePopoverCommand`, `ClosePopoverCommand`, `OpenBatterySettingsCommand`, `ToggleLowAlertsCommand`, `ToggleShowLaptopCommand`.

- [ ] **Step 1: Write failing tests**
  - `BatteryPopoverViewModelTests.cs`:
    - `ZeroDevicesOrDisabled_SetsIsVisibleFalse`
    - `StaleDevice_SetsOpacity055_HidesBoltWhenChargeUnknown_IncludesTimestampInTooltip`
    - `LowDevice_SetsBadgeFlag_FooterWarning_AndFullAutomationName`
    - `DesktopWithoutBattery_SetsHasLaptopBatteryFalse`
    - `UpdateDevices_PreservesFixedSortOrder_AndDoesNotReorderLowDevices`

- [ ] **Step 2: Run tests to verify failure**
  Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~BatteryPopoverViewModel"`
  Expected: FAIL.

- [ ] **Step 3: Add original geometric vector paths, custom WPF controls, and `BatteryPopoverViewModel`**
  Draw original minimal vector geometry (never copied SF Symbols). Keep `BatteryStatusGlyph` crisp at ~20×12 DIP inside the 32 DIP circle. Keep `BatteryRingControl` sweep one-shot only (no looping/pulsing storyboard).

- [ ] **Step 4: Run tests to verify pass**
  Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~Battery"`
  Expected: PASS.

- [ ] **Step 5: Commit**
  `git add src/FloatingIsland.App/Theme/LucideIcons.xaml src/FloatingIsland.App/Controls/BatteryStatusGlyph.cs src/FloatingIsland.App/Controls/BatteryRingControl.cs src/FloatingIsland.App/ViewModels/BatteryPopoverViewModel.cs src/FloatingIsland.Tests/UI/BatteryPopoverViewModelTests.cs`
  `git commit -m "feat(battery): add original vector glyphs, status/ring controls, and popover view model"`

---

### Task 5: NotchWindow `[BtnBattery]`, Ring Popover Overlay, Dismissal Wiring & Legacy Cleanup (`FloatingIsland.App`)

**Files:**
- Modify: `src/FloatingIsland.App/ViewModels/NotchViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`
- Modify: `src/FloatingIsland.App/Views/Tabs/NowTabView.xaml`
- Modify: `src/FloatingIsland.App/ViewModels/NowTabViewModel.cs`

**Interfaces:**
- Consumes: `BatteryPopoverViewModel`, `BatteryStatusGlyph`, `BatteryRingControl`, `BatteryPopoverPolicy`, `BatteryPopoverHoverGraceTracker`, `BatteryPopoverDismissGuard`, `IslandPointerInput.PopoverHitRect`.
- Produces:
  - `NotchViewModel.Battery` (`BatteryPopoverViewModel`), `NotchViewModel.OpenBatterySettingsRequested`
  - `BtnBattery` (32×32 DIP, 8 DIP left of `BtnSettings`, 6 DIP `#EF4444` badge dot, right-click `ContextMenu`)
  - `BatteryPopoverHost` (inside `MainIslandLayer`, sibling above `ExpandedView`, NO blocking scrim over `ExpandedView`, 392 DIP wide, CornerRadius 24, Padding 16, max height 330 DIP, top caret aligned to `BtnBattery`, header, max 4 rings/row + vertical `ScrollViewer`, footer with warning + `"Battery Settings…"`)
  - `GetCurrentBatteryPopoverRect()` integrated into `WM_NCHITTEST` and `OnPointerTick` + 400 ms hover-leave grace timer + `MainIslandLayer.PreviewMouseDown` single-click pass-through + `BatteryPopoverDismissGuard` lifecycle.

- [ ] **Step 1: Add `Battery` property and `OpenBatterySettingsRequested` event to `NotchViewModel`**
- [ ] **Step 2: Add `BtnBattery` and `BatteryPopoverHost` to `NotchWindow.xaml`**
  Right-click `ContextMenu` on `BtnBattery` has `Low Battery Alerts` (checkable), `Show Laptop` (checkable, collapsed when `!HasLaptopBattery`), Separator, `Battery Settings…`.
- [ ] **Step 3: Wire dismissal, hit-testing, 400 ms grace, animations, and single-popover invariant in `NotchWindow.xaml.cs`**
  - Keep `WS_EX_NOACTIVATE` strictly; never call `SetPopupOpen(true)` for the Battery popover itself (only for the right-click `ContextMenu`).
  - Tunneling `PreviewMouseDown` on `MainIslandLayer`: uses `BatteryPopoverPolicy.EvaluateIslandClickDismiss(...)` with `e.Handled = false` so tabs/buttons/`BtnSettings` run in one click; `BtnBattery` double-toggle guard prevents immediate reopen.
  - Activate `BatteryPopoverDismissGuard` on open; deactivate idempotently on close, collapse, tab switch, `Closed`, and `Dispose`.
  - Add popover `Esc` handling ahead of island collapse in `Window_PreviewKeyDown` as fallback when focused.
  - Morph animation (scale `0.94 → 1.0`, opacity `0 → 1`, 160 ms ease-out) and badge one-shot fade-in, skipped when `ReducedMotion` is true.
  - Remove `btExtra` (+36 DIP) from `GetExpandedSizeForTab`.
- [ ] **Step 4: Remove legacy Bluetooth chip row from `NowTabView.xaml` and `BluetoothDevices`/`HasBluetoothDevices`/`UpdateBluetoothDevices` from `NowTabViewModel.cs`**
- [ ] **Step 5: Build and run tests**
  Run: `dotnet build FloatingIsland.sln -c Debug --nologo -v minimal` and `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~Battery"`
  Expected: Build succeeds, tests PASS.
- [ ] **Step 6: Commit**
  `git add src/FloatingIsland.App/Views src/FloatingIsland.App/ViewModels`
  `git commit -m "feat(battery): add NotchWindow status button, ring popover, scoped dismissal, and remove legacy Now chips"`

---

### Task 6: Settings Page (`SettingsSection.Battery`), Per-Device Threshold UI, About Credit & `App.xaml.cs` Wiring

**Files:**
- Modify: `src/FloatingIsland.App/ViewModels/SettingsViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/SettingsWindow.xaml`
- Modify: `src/FloatingIsland.App/Views/SettingsWindow.xaml.cs`
- Modify: `src/FloatingIsland.App/App.xaml.cs`
- Delete: `src/FloatingIsland.Platform/SystemFlyouts/BluetoothBatteryService.cs`
- Delete: `src/FloatingIsland.Core/SystemFlyouts/BluetoothBatteryAlertTracker.cs`
- Delete: `src/FloatingIsland.Core/SystemFlyouts/BluetoothBatteryModels.cs`
- Modify/Delete legacy tests: `src/FloatingIsland.Tests/SystemFlyouts/BluetoothBatteryAlertTrackerTests.cs`, `src/FloatingIsland.Tests/SystemFlyouts/Stage3ReviewFixTests.cs` (note: keep `SettingsStoreTests.cs` passing since `EnableBluetoothBattery` remains deserializable for migration)

**Interfaces:**
- Consumes: `BatteryMonitorService`, `BatteryPopoverViewModel`, `AppSettings`.
- Produces:
  - `SettingsSection.Battery`
  - `BatteryDeviceRuleItemViewModel` (`Key`, `Name`, `Kind`, `Via`, `StatusText`, `IsOnline`, `AlertsEnabled`, `LowThresholdPercent`, `CriticalThresholdPercent`, `IsCustomLow`, `IsCustomCritical`, `RemoveOfflineCommand`)
  - Full `App.xaml.cs` wiring: `BatteryMonitorService` lifecycle, live settings apply, `AlertRaised` → `notchVm.ShowTransientToast(...)` (Warning/Critical, never opening popover), `OpenBatterySettingsRequested` → `OpenSettingsAt(SettingsSection.Battery)`.

- [ ] **Step 1: Update `SettingsViewModel` with `SettingsSection.Battery`, global Warning (5–50%) & Critical (5–30%) defaults, `BatteryDeviceRules` collection, helper status, `RefreshBatteryNowCommand`, `CopyHidDiagnosticsCommand`, and remove old `EnableBluetoothBattery` UI binding**
- [ ] **Step 2: Add `Battery` ("Pin thiết bị") sidebar entry and full Settings page in `SettingsWindow.xaml` / `.xaml.cs`; remove old `"Pin thiết bị Bluetooth"` toggle from `SystemFlyouts`; add `krisgfx9/Wireless-Device-Battery-Monitor` (GPL-3.0) credit to `About` page**
- [ ] **Step 3: Wire `BatteryMonitorService` in `App.xaml.cs` and remove obsolete `BluetoothBattery*` files + migrate/clean legacy tests**
  Keep `AppSettings.EnableBluetoothBattery` property solely for JSON deserialization migration (Task 1).
- [ ] **Step 4: Run full test suite and debug build**
  Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --nologo -v minimal`
  Expected: All tests PASS with 0 failures.
- [ ] **Step 5: Commit**
  `git add -A`
  `git commit -m "feat(battery): add Battery Settings page with per-device thresholds and wire BatteryMonitorService"`

---

### Task 7: Release Pipeline (`build-release.ps1`), Smoke Test & Full Artifact Verification

**Files:**
- Modify: `src/FloatingIsland.App/FloatingIsland.App.csproj`
- Modify: `scripts/build-release.ps1`
- Modify: `README.md`

**Interfaces:**
- Consumes: `scripts/build-battery-helper.ps1` (Task 2), `LICENSE`, `THIRD_PARTY_NOTICES.md`, `installer/FloatingIsland.iss`.
- Produces: `publish/FloatingIsland-v2.4.0-Setup.exe`, `publish/FloatingIsland-v2.4.0-win-x64/FloatingIsland.exe`, `FloatingIsland.BatteryHelper.exe`, `LICENSE`, `THIRD_PARTY_NOTICES.md`, `publish/FloatingIsland-v2.4.0-win-x64.zip`, `publish/SHA256SUMS.txt`.

- [ ] **Step 1: Update `FloatingIsland.App.csproj` to copy `FloatingIsland.BatteryHelper.exe` when built in `AfterTargets="Build"` (mirroring `FloatingIsland.Hook.exe`)**
- [ ] **Step 2: Update `scripts/build-release.ps1` to run `scripts/build-battery-helper.ps1`, copy `FloatingIsland.BatteryHelper.exe`, `LICENSE`, `THIRD_PARTY_NOTICES.md` into `$PublishDir`, and run a post-publish `--once` smoke test asserting exit code 0 and JSON with `"version": 1` and `"devices"` array**
- [ ] **Step 3: Update `README.md` with GPL-3.0 license notice and attribution to `krisgfx9/Wireless-Device-Battery-Monitor`**
- [ ] **Step 4: Run full test suite and release build**
  Run:
  `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --nologo -v minimal`
  `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version 2.4.0`
  Expected: All tests PASS; helper smoke test PASSED; `Setup.exe`, portable `FloatingIsland.exe`, and `SHA256SUMS.txt` generated without killing any running `FloatingIsland.exe`.
- [ ] **Step 5: Commit**
  `git add src/FloatingIsland.App/FloatingIsland.App.csproj scripts/build-release.ps1 README.md`
  `git commit -m "chore(release): bundle FloatingIsland.BatteryHelper.exe, GPL-3.0 license, and smoke test"`
