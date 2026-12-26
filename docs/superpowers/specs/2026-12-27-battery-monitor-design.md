# Battery Monitor Status Button & Ring Popover — Design Document

**Date:** 2026-12-27
**Status:** Draft (Pending User Approval)
**Scope:** Native headless battery helper + Core/Platform services + Island status button & ring popover + Settings page + build/packaging + GPL-3.0 licensing.

---

## 1. Intent & Why

`FloatingIsland` keeps its top navigation pill focused on 6 primary work tabs (`Now`, `Clipboard`, `LocalSend`, `File Tray`, `Notes`, `Capture`). Adding a 7th tab for battery would crowd the pill and break Apple HIG's distinction between **primary navigation** (tabs) and **system status** (right-side status items).

Following Apple's macOS menu bar & iOS Batteries widget philosophy:
- Battery becomes a **single monochrome status button** (`[Battery]`) in the right utility cluster, immediately left of `[Settings]`.
- Clicking it opens an **anchored Battery Rings popover** without switching the active tab or taking over the full 620 DIP panel.
- Low-battery alerts arrive as short island toast flyouts at configurable per-device thresholds — never hijacking focus or auto-opening the popover.
- Instead of rewriting 100+ proprietary 2.4 GHz wireless HID protocols from scratch, the backend embeds the proven GUI-free polling core of [`krisgfx9/Wireless-Device-Battery-Monitor`](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor) (Logitech, Razer, SteelSeries, Corsair, HyperX, Glorious, AULA, ATK, VGN/VXE, Kysona, Keychron, NuPhy, Lamzu, Pulsar, AirPods, Galaxy Buds, DualSense, Xbox, etc.) inside an isolated helper process.

---

## 2. Goals, Non-Goals & Anti-Goals

### Goals
- Instant glanceable battery rings in a compact **392 DIP** popover anchored beneath `[Battery]`.
- Broad multi-brand support: **2.4 GHz USB dongles**, **Bluetooth Classic & BLE**, **gamepads** (Xbox, DualSense, DualShock 4, etc.), and **Windows laptop battery**.
- **Per-device low-battery alert thresholds** (Warning % and optional Critical %) in Settings, backed by global defaults and hysteresis.
- **Honest stale/sleeping state**: never disguise cached or sleeping readings as live or charging; dim gently and show exact last-updated timestamp in tooltip.
- **Fault isolation**: a flaky USB HID driver hang or crash in the native helper never crashes or freezes `FloatingIsland.exe`.
- Clean removal of the legacy Now-tab Bluetooth chip row and `btExtra` height padding.

### Non-Goals
- No new navigation tab (`Battery`) in the left tab pill.
- No battery history graphs, discharge curves, runtime estimates, or analytics dashboard inside the popover.
- No taskbar widget/strip, app volume mixer, media controls, or auto-updater ported from upstream `Wireless-Device-Battery-Monitor`.

### Anti-Goals
- Never auto-open the popover when a device hits a low-battery threshold.
- Never pulse, blink, or continuously animate battery icons or badge dots.
- Never reorder rings dynamically when a device runs low (spatial stability matters).
- Never nest an inner card border inside the popover (the popover itself *is* the card).
- Never pretend stale/sleeping readings are fresh or charging.
- Never rely on color alone for low-battery state (pair with badge dot, text, tooltip, and `AutomationProperties.Name`).
- Never copy Apple SF Symbols assets verbatim — draw original geometric vector glyphs following the same minimalist visual language.

---

## 3. License & Attribution Constraints

Integrating driver source files from `krisgfx9/Wireless-Device-Battery-Monitor` subjects distributed builds of `FloatingIsland` to **GNU GPL-3.0**.

- Add a root `LICENSE` file containing the full GNU GPL-3.0 text.
- Add clear upstream attribution to `krisgfx9/Wireless-Device-Battery-Monitor` in `THIRD_PARTY_NOTICES.md` (and link it from `README.md`) as well as on `SettingsWindow` → **About**.
- Isolate copied upstream C++ sources under `src/FloatingIsland.BatteryHelper/upstream/` with all original copyright headers intact so future upstream syncs remain straightforward.

---

## 4. Approaches Considered & Selected

| Approach | Summary | Trade-offs | Decision |
| --- | --- | --- | --- |
| **1. Headless C++ Helper EXE (`FloatingIsland.BatteryHelper.exe`)** | Extract upstream GUI-free polling core into a static-CRT (`/MT`) console-less MSVC x64 executable that streams NDJSON over stdout, supervised via a Win32 Job Object. | Adds one small background native process (~2–4 MB RAM) and one C++ build step in `build-release.ps1`. Gains **full crash/hang isolation**, zero P/Invoke ABI risk, easy CLI debugging (`--once`, `--dump-hid`), mirrors existing `FloatingIsland.Hook.exe` packaging, and simplifies upstream syncing. | **Selected** |
| **2. Native C++ DLL (`BatteryEngine.dll`) via P/Invoke** | Compile the same core as a DLL loaded in-process by `FloatingIsland.exe`. | Single process in Task Manager, but any HID deadlock, WinRT/COM clash, or native fault can freeze or crash the entire always-on WPF island. | Rejected |
| **3. Full C# Port of Upstream Protocols** | Rewrite every vendor protocol directly in `FloatingIsland.Platform`. | 100% .NET with no C++ build step, but massive porting effort, high risk of subtle byte-offset bugs across 100+ devices, and painful ongoing maintenance against upstream. | Rejected |

---

## 5. Backend Architecture

### 5.1 Native Helper (`src/FloatingIsland.BatteryHelper/`)

- **Upstream core reused** (isolated in `src/FloatingIsland.BatteryHelper/upstream/`):
  - Core: `devices.cpp`, `devices.h`, `hid.cpp`, `hid.h`, `hid_listener.cpp`, `hid_listener.h`, `battery_state.h`, `reading_freshness.h`, `device_prefs.cpp`, `device_prefs.h`, `report.cpp`, `report.h`, `status_json.cpp`, `status_json.h`, `power_json.h`, `coarse_level.h`, `brands.cpp`, `brands.h`, `labels.cpp`, `labels.h`, `platform_compat.h`, `drivers/*.cpp`, `drivers/*.h`, `drivers/*.inc` (plus any minimal header/unit required strictly by `devices.cpp` / `drivers/*.cpp`, excluding all UI/tray/volume/widget/updater files).
  - *Builder note:* `devices.cpp` includes `battery_history.h` solely for `KeysAtStartup()` — provide a minimal stub returning an empty set so history persistence is not pulled in.
- **Build toolchain:**
  - Compiled via `scripts/build-battery-helper.ps1` using Visual Studio 2022 Build Tools (`vswhere.exe` locating `VC.Tools.x86.x64`, invoking `vcvarsall.bat x64`).
  - Compiler flags: `/std:c++17 /permissive- /O2 /EHsc /utf-8 /MT` (static CRT — zero VC++ Redistributable dependency) plus `/DNOMINMAX /D_CRT_SECURE_NO_WARNINGS /D_UNICODE /DUNICODE /D_WIN32_WINNT=0x0A00 /DWINVER=0x0A00`.
  - Link only non-UI Win32 libraries: `hid.lib setupapi.lib cfgmgr32.lib ole32.lib oleaut32.lib advapi32.lib user32.lib runtimeobject.lib ws2_32.lib bluetoothapis.lib bcrypt.lib`.
  - Output: `src/FloatingIsland.BatteryHelper/bin/Release/FloatingIsland.BatteryHelper.exe`.
- **CLI modes:**
  - `--stream` (default):
    - Creates a hidden message-only window (`HWND_MESSAGE`) listening for `WM_DEVICECHANGE` (debounced **1.5 s**) to detect USB dongle plug/unplug.
    - Starts `HidEventListener` so push-capable wireless devices (e.g., mouse waking behind an already-plugged receiver) trigger an immediate refresh.
    - Runs a periodic **30 s** poll loop.
    - Reads UTF-8 commands line-by-line from stdin on a background thread: `refresh\n` triggers an immediate poll; `quit\n` cleanly stops listeners, calls `ShutdownDevices()`, and exits 0 (EOF on stdin also triggers clean exit).
    - Maintains a per-device `battery_state::Reading` map across polls using `battery_state::Observe` and `battery_state::Resolve` so `live`, `dim`, `asleep`, `state`, `reason`, `last_reading_at`, and `reading_age_seconds` match upstream semantics accurately.
    - Flushes one compact JSON object per line (NDJSON) to UTF-8 stdout after each poll.
  - `--once`: runs a single `PollDevicesSnapshot()`, emits one compact JSON line to stdout, calls `ShutdownDevices()`, and exits 0. Used by `build-release.ps1` smoke test and manual debugging.
  - `--dump-hid`: prints `DumpHidCollections()` as UTF-8 text to stdout and exits 0. Used by **Sao chép chẩn đoán HID** in Settings.

#### NDJSON Output Schema
```json
{
  "version": 1,
  "updated": "2026-12-27T02:00:00Z",
  "devices": [
    {
      "key": "logi:046d:c547:1",
      "name": "G PRO X Superlight",
      "kind": "mouse",
      "via": "2.4 GHz receiver",
      "percent": 18,
      "live": true,
      "dim": false,
      "charging": false,
      "chargeKnown": true,
      "full": false,
      "asleep": false,
      "connected": true,
      "detail": "",
      "levelText": "",
      "state": "current",
      "reason": "none",
      "last_reading_at": "2026-12-27T02:00:00Z",
      "reading_age_seconds": 0,
      "batteries": []
    }
  ]
}
```
When upstream populates `DeviceStatus.batteries` (e.g., AirPods, Galaxy Buds, Nothing Ear), each element is serialized as:
```json
{ "name": "Left", "percent": 80, "charging": false, "full": false }
```

### 5.2 Platform Layer (`src/FloatingIsland.Platform/SystemFlyouts/`)

1. **`SystemLaptopBatteryReader`**
   - Uses Win32 `GetSystemPowerStatus`.
   - Returns `null` when the machine has no system battery (`BatteryFlag == 128` or `BatteryLifePercent == 255`).
   - Otherwise returns a `BatteryDeviceSnapshot` with stable key `"system:laptop"`, `Kind = BatteryDeviceKind.Laptop`, `Via = "System"`, `Percent = 0..100`, `IsCharging` (`(BatteryFlag & 8) != 0`), `IsFull` (`ACLineStatus == 1 && Percent >= 100 && !IsCharging`), `IsChargeKnown = true`, `IsLive = true`, `LastReadingAtUtc = DateTimeOffset.UtcNow`.
2. **`BatteryHelperClient`**
   - Launches `FloatingIsland.BatteryHelper.exe --stream` from `AppContext.BaseDirectory` with `CreateNoWindow = true`, `UseShellExecute = false`, redirected UTF-8 stdin/stdout/stderr.
   - Assigns the child process to a Win32 Job Object with `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE` so it is guaranteed to terminate even if `FloatingIsland.exe` terminates unexpectedly.
   - Auto-restarts on unexpected exit with capped exponential backoff: `2 s → 5 s → 15 s → 30 s`. Stops retrying after **5 consecutive rapid crashes** (<5 s uptime) and exposes a concise diagnostic status message for Settings.
   - Sends `refresh\n` via `RequestRefreshAsync()` (debounced **≥ 3 s**).
   - Sends `quit\n` cleanly on `Stop()`/`Dispose()` with a brief wait before forced kill fallback.
   - Provides `DumpHidDiagnosticsAsync()` invoking `--dump-hid` with a 10 s timeout.
   - Tolerates malformed/partial stdout lines gracefully without breaking the reader loop.
3. **`BatteryMonitorService`** (replaces `BluetoothBatteryService`)
   - Merges `SystemLaptopBatteryReader` (when `BatteryShowLaptop` is true and a hardware battery exists) with `BatteryHelperClient` snapshots.
   - **Graceful fallback:** if `FloatingIsland.BatteryHelper.exe` is missing (e.g., dev run before helper build), falls back to Laptop + the existing WinRT PnP `DEVPKEY_Bluetooth_Battery` query and reports helper status as unavailable in Settings.
   - **Multi-battery expansion (TWS earbuds / AirPods):**
     - When `batteries` contains `Left`/`Right` and/or `Case`:
       - Emit **1 ring** for the earbuds (key = `{deviceKey}`, `Percent` = minimum valid `0..100` among Left/Right, `IsCharging` = true if any earbud is charging, `IsFull` = all present earbuds full, `Detail` preserves full breakdown e.g. `"L 80% · R 75%"`).
       - Emit **1 additional ring** for `Case` (key = `{deviceKey}#case`, `Name` = `"{Name} Case"`, `Kind` = `device.Kind`) *only* if Case reports a valid `0..100` percent.
   - **Visibility filtering:** devices with `connected == false` or `percent < 0` (no last-known value) are hidden from the popover, while still recorded in the known-devices list so users can configure or remove their alert rules in Settings.
   - Exposes `Devices`, `KnownDevices`, `HasLaptopBattery`, `HelperStatus`, `DevicesChanged`, and `AlertRaised`.

### 5.3 Core Models, Ordering, Alerts & Settings (`src/FloatingIsland.Core/`)

- **Models (`SystemFlyouts/BatteryModels.cs`):**
  - `BatteryDeviceKind`: `Laptop`, `Headset`, `Mouse`, `Keyboard`, `Gamepad`, `Other` (maps upstream `"phone"`, `"speaker"`, `"touchpad"`, `"microphone"`, `"other"` to `Other`, while preserving original display hints if desired).
  - `BatteryDeviceSnapshot`: immutable record holding `Key`, `Name`, `Kind`, `Via`, `Percent`, `IsLive`, `IsDimmed`, `IsCharging`, `IsChargeKnown`, `IsFull`, `IsAsleep`, `IsConnected`, `Detail`, `LevelText`, `State`, `Reason`, `LastReadingAtUtc`, `ReadingAgeSeconds`, `EffectiveLowThreshold`, `EffectiveCriticalThreshold`, `IsLow`, `IsCritical`, `AlertsEnabled`.
  - `BatteryAlertKind`: `LowBattery`, `CriticalBattery`.
  - `BatteryAlertEvent`: `(BatteryDeviceSnapshot Device, BatteryAlertKind Kind, int ThresholdPercent)`.
- **Fixed Ring Sort Order:**
  1. `Laptop` (0)
  2. `Headset` (1)
  3. `Mouse` (2)
  4. `Keyboard` (3)
  5. `Gamepad` (4)
  6. `Other` (5)
  - Tie-break: `Name` ordinal ignore-case, keeping earbuds immediately before their `#case` entry (`Key` base comparison).
  - Low-battery devices **never** jump ahead of their fixed slot.
- **`BatteryAlertTracker`** (replaces `BluetoothBatteryAlertTracker`):
  - **Global defaults:** `BatteryDefaultLowThresholdPercent` (default `20`, clamped `5..50`) and `BatteryDefaultCriticalThresholdPercent` (default `10`, clamped `5..30`).
  - **Per-device preference (`BatteryDevicePreference`):**
    - `Key` (`string`)
    - `LastKnownName` (`string`)
    - `Kind` (`BatteryDeviceKind`)
    - `Via` (`string`)
    - `AlertsEnabled` (`bool`, default `true`)
    - `LowThresholdPercent` (`int?`, `null` = follow global default)
    - `CriticalThresholdPercent` (`int?`, `null` = follow global default / auto)
  - **Effective threshold resolution:**
    - `W = Clamp(pref?.LowThresholdPercent ?? defaultLow, 5, 50)`.
    - If `pref?.CriticalThresholdPercent` has a value: `C = (W > 5) ? Clamp(value, 5, W - 1) : null` (disabled when `W == 5`).
    - Otherwise (`null`): `C = (defaultCritical < W) ? defaultCritical : (W >= 10 ? Math.Max(5, W / 2) : null)`.
  - **Unified visual + alert threshold:** a device's red visual state (`IsLow`) uses the **exact same effective `W`** (when `!IsCharging && !IsFull && Percent >= 0 && Percent <= W`), keeping ring color, button fill/badge, footer warning, and toast alerts 100% consistent.
  - **Alert firing & hysteresis:**
    - Alerts fire only when `EnableLowBatteryAlerts` is true, `pref.AlertsEnabled` is true, and the reading is live and confirmed (`IsLive && !IsDimmed && !IsAsleep && !IsCharging && !IsFull`).
    - On **initial startup snapshot**, seed latches silently so the app does not blast toast alerts immediately on launch (visual red state still shows immediately).
    - Fire `CriticalBattery` once when `C != null && Percent <= C` (marking both Critical and Warning latches so dropping straight from 30% → 8% sends only the Critical alert).
    - Fire `LowBattery` once when `Percent <= W` (and not Critical).
    - Reset Warning latch when `Percent >= W + 5` (or charging completes); reset Critical latch when `Percent >= C + 5`.
    - Disconnected devices retain their preference record, while transient alert latches clear after disconnect so reconnecting later re-evaluates cleanly (after the next live reading).
- **`AppSettings` additions (`Config/AppSettings.cs`):**
  ```csharp
  public bool EnableBatteryMonitor { get; set; } = true;
  public bool BatteryShowLaptop { get; set; } = true;
  public bool EnableLowBatteryAlerts { get; set; } = true;
  public int BatteryDefaultLowThresholdPercent { get; set; } = 20;
  public int BatteryDefaultCriticalThresholdPercent { get; set; } = 10;
  public List<BatteryDevicePreference> BatteryDevicePreferences { get; set; } = new();
  ```
  - **Migration:** when loading an older config that explicitly had `EnableBluetoothBattery == false` and lacks `EnableBatteryMonitor`, initialize `EnableBatteryMonitor = false`. Keep `EnableBluetoothBattery` deserializable for backward compatibility (marked obsolete/internal migration source).

---

## 6. UI & Interaction Design (`src/FloatingIsland.App/`)

### 6.1 Top Bar Layout (`Views/NotchWindow.xaml`)

```text
[ (Now) Clipboard LocalSend File Tray Notes Capture ]    [Focus 12:30] | [Battery 32] [Settings 32]
                                                                               ▲
                                   ┌───────────────────────────────────────────┴─┐
                                   │ Battery                         4 connected │  392 DIP, r=24, pad=16
                                   │                                             │
                                   │   ╭───╮     ╭───╮     ╭───╮     ╭───╮       │  ≤ 4 rings / row
                                   │  │ 💻  │   │ 🎧  │   │ 🖱  │   │ ⌨  │       │  68 DIP, stroke 6.5
                                   │   ╰─⚡─╯     ╰───╯     ╰───╯     ╰───╯       │  #30D158 / #EF4444
                                   │    86%       72%       18%       64%        │  14pt SemiBold tabular
                                   │  Laptop   AirPods    Mouse   Keychron       │  11pt muted
                                   │                                             │
                                   │  ⚠ Mouse low (18%)       Battery Settings…  │  footer
                                   └─────────────────────────────────────────────┘
```

- Left capsule of 6 `ExpandingNavTabButton` tabs remains completely unchanged.
- Right cluster: `[HeaderActivityChip] [Deferred pills] | [BtnBattery 32×32] [8 DIP gap] [BtnSettings 32×32]`.
- **Design call:** `BtnBattery` uses **32×32 DIP** (`UtilityCircleButtonStyle`, matching existing `BtnSettings`) rather than 38 DIP so the 40 DIP top bar maintains headroom for `HeaderActivityChip` and expanding tab labels.
- **Visibility:** visible when `EnableBatteryMonitor` is true AND at least 1 visible device exists; collapsed when 0 devices exist.

### 6.2 Battery Status Button Icon & Accessibility

- Original geometric horizontal battery vector (`~20×12 DIP` centered inside the 32 DIP circle): rounded body outline, small terminal nub on the right, proportional inner fill bar.
- **Representative device selection:**
  1. Prefer visible non-charging, non-full devices currently at/below their effective Warning threshold (`IsLow`), lowest percentage first.
  2. Otherwise, pick the visible device with the lowest battery percentage (tie-break: fixed sort order).
- **Visual states:**
  - Normal: monochrome white (`TextPrimaryBrush`) outline and fill — **never** permanently green.
  - Low (any visible non-charging device is `IsLow`): red fill (`#EF4444`) + **6 DIP** red dot badge at top-right corner of the button.
  - Charging (representative device has `IsCharging && IsChargeKnown`): small lightning bolt vector overlaid inside the battery body.
  - No percentage text displayed beside the icon on the top bar.
- **Tooltip:** `"Battery — {RepName} {Percent}%"`, appending `" · Charging"` when charging or `" · Updated {HH:mm}"` when stale/sleeping.
- **Screen reader (`AutomationProperties.Name`):** full spoken state, e.g., `"Battery, 4 devices connected. Lowest: Mouse, 18 percent, low battery"` (or `"Laptop, 86 percent, charging"`).

### 6.3 Battery Ring Popover

- **Layering:** hosted as an overlay inside `MainIslandLayer` (sibling *above* `ExpandedView`) with **no blocking click-capture scrim over `ExpandedView`**, so clicks on tabs, buttons, or `BtnSettings` execute in a single click while simultaneously dismissing the popover. This prevents clipping by shorter tab shells (e.g., Now tab at 264 DIP) while staying within `NotchWindow`'s 720×490 DIP canvas.
- **Hit-testing & hover bounds:** while open, `NotchWindow.WndProc` (`WM_NCHITTEST` / `IslandPointerTracker.IsPointInteractive`) and `OnPointerTick` include the union of the expanded shell rect, `GetCurrentBatteryPopoverRect()`, and the small vertical bridge gap between `BtnBattery` and the popover so clicks, scrolling, and hover transitions stay seamless even when the popover extends past a shorter tab shell (e.g., 264 DIP Now tab).
- **Geometry:**
  - Width: **392 DIP**
  - CornerRadius: **24**
  - Padding: **16**
  - Anchored below `BtnBattery`, right-aligned with the `[Battery] [Settings]` utility cluster, with a subtle top caret pointing to `BtnBattery`'s horizontal center.
  - Single elevated `GlassBorder` surface — **no nested card border inside**.
  - Max height capped at **~330 DIP** so content scrolls cleanly within the 490 DIP window on any tab.
- **Header:** `"Battery"` (15pt SemiBold) on the left; `"{N} connected"` (11pt muted) on the right.
- **Ring Grid:**
  - Up to **4 rings per row** (`UniformGrid Columns="4"` or wrapped 4-column panel); >4 devices wrap to row 2+ inside a vertical `ScrollViewer`.
  - Each ring tile:
    - **68 DIP** diameter, **6.5 DIP** stroke, subtle low-opacity circular track.
    - Progress arc: `#30D158` normal, `#EF4444` when `IsLow` (not charging/full).
    - Original monochrome vector device icon centered (Laptop, Headset, Mouse, Keyboard, Gamepad, Generic).
    - Small charging lightning bolt badge anchored at bottom-right of the ring when `IsCharging && IsChargeKnown`.
    - Percentage below ring: **14pt SemiBold**, tabular numerals (or `"—"` if unknown).
    - Device name below percentage: **11pt muted**, single-line ellipsis trimming.
  - **Stale / sleeping / uncertain charging:** tile opacity dimmed to **0.55**; bolt badge hidden when `!IsChargeKnown`; tooltip displays full status (`"Last known · Updated HH:mm (X min ago)"`, `"Sleeping · Updated HH:mm"`, plus L/R breakdown like `"L 80% · R 75%"` when available, and current threshold e.g. `"Low alert: ≤ 20%"`).
- **Footer:**
  - Subtle hairline divider.
  - Left: concise warning only when ≥1 device is low (e.g., `"Mouse low (18%)"` or `"2 devices low"`).
  - Right: `"Battery Settings…"` action button — closes popover and opens `SettingsWindow` directly on `SettingsSection.Battery`.

### 6.4 Behavior, Dismissal Architecture, Context Menu & Animations

- **Toggle & Non-Activating Policy:**
  - Left-clicking `BtnBattery` opens the popover; clicking `BtnBattery` again closes it (guarded against `PreviewMouseDown` + `Click` double-toggle).
  - Keeps `ActiveTab` unchanged, triggers a debounced `RequestRefreshAsync()`, and keeps `NotchWindow` strictly `WS_EX_NOACTIVATE` — clicking `[Battery]` **never** activates `NotchWindow` or steals foreground focus from editors, browsers, or fullscreen games.
  - Do **not** pin the island via `SetPopupOpen(true)` for the Battery popover (reserve `SetPopupOpen(true)`/`false` strictly for the right-click `ContextMenu`, matching existing menus).
- **Click Inside the Island (Single-Click Pass-Through):**
  - A tunneling `PreviewMouseDown` handler on `MainIslandLayer` inspects hits while the popover is open:
    - **Inside `BatteryPopoverCard`:** does **not** auto-dismiss. Explicit action buttons inside the popover (such as `"Battery Settings…"`) close the popover first and then run their action.
    - **On `BtnBattery`:** lets the button toggle close cleanly without double-toggling.
    - **Anywhere else on the island (tab, button, `BtnSettings`, or empty space):** closes the popover **immediately** with `e.Handled = false` so tabs, buttons, and `BtnSettings` execute in that **same single click** (no second click required). Clicking empty space closes only the popover; the expanded panel remains open while the pointer stays on the island.
- **Pointer-Leave Auto-Collapse with Grace Delay (400 ms, within 350–500 ms):**
  - When the pointer leaves the combined `[Expanded Island + Bridge Gap + Popover]` bounds, start a **400 ms** grace timer so crossing the gap between the island and popover never flickers.
  - If the pointer re-enters the combined bounds before 400 ms elapses, cancel the timer and keep both open.
  - If 400 ms elapses while still outside (and not pinned / no right-click context menu open), close the popover and allow the island to collapse smoothly back to its prior collapsed state.
- **Transient Scoped Low-Level Hooks (`BatteryPopoverDismissGuard` in `FloatingIsland.Platform/Windowing/`):**
  - Installed **only** while the Battery popover is open; uninstalled immediately and idempotently on close, island collapse, error, or app shutdown (`IDisposable` + `try/finally`).
  - **`WH_MOUSE_LL` (observe-only, never swallows clicks):** compares cursor screen coordinates against the cached combined island + popover screen bounds. On button-down outside those bounds (`WM_LBUTTONDOWN`, `WM_RBUTTONDOWN`, `WM_MBUTTONDOWN`, `WM_XBUTTONDOWN`), posts immediate popover dismiss asynchronously and **always** returns `CallNextHookEx` so the underlying app receives the click normally.
  - **`WH_KEYBOARD_LL` (`Esc`-only, single-shot consume):** checks only `VK_ESCAPE` on `WM_KEYDOWN` / `WM_SYSKEYDOWN`. When the popover is open, posts immediate popover dismiss asynchronously to the UI thread and **consumes that single `Esc`** (returns `(IntPtr)1`) so the underlying game/editor does not react. All other keys pass straight through via `CallNextHookEx`.
  - **Ultra-light callbacks:** plain integer/rect comparison plus an async UI signal only (zero allocations, zero locks, zero WPF calls, zero I/O) to avoid Windows `LowLevelHooksTimeout` eviction.
  - **Additional automatic dismiss triggers:** foreground window change (`GetForegroundWindow()` change), Windows session lock (`SystemEvents.SessionSwitch` → `SessionLock`), display/DPI change (`DisplaySettingsChanged` / `DpiChanged`), or island collapse.
- **Fallback if Hook Installation Fails:**
  - Immediately unhook any partial hook and rely on the built-in in-island `PreviewMouseDown` pass-through + combined-bounds 400 ms pointer-leave auto-collapse (and focused `Esc`), **never** activating `NotchWindow` or stealing focus.
- **Single popover invariant:** opening the Battery popover closes any active context menu or transient overlay; opening another popover/menu closes the Battery popover.
- **Right-click `BtnBattery` context menu:**
  - `Low Battery Alerts` (checkable, toggles `EnableLowBatteryAlerts`)
  - `Show Laptop` (checkable, toggles `BatteryShowLaptop`; hidden when `HasLaptopBattery == false`)
  - Separator
  - `Battery Settings…` (opens `SettingsWindow` → `SettingsSection.Battery`)
- **Low-battery toast flyout:** calls `NotchViewModel.ShowTransientToast(...)` at Warning and Critical thresholds with concise title/subtitle (e.g., `"Low battery"` / `"Mouse — 18%"`) and does **not** open the popover.
- **Animations** (all respect `ReducedMotion`):
  - Popover morph from `BtnBattery`: scale `0.94 → 1.0`, opacity `0 → 1`, ~160 ms ease-out.
  - Ring arc sweep from 0 to actual value once on open: ~260 ms ease-out.
  - Red badge dot: one-shot fade-in when transitioning from hidden to visible.
  - Zero continuous pulsing or looping animations.

### 6.5 Legacy UI Removal

- Remove the compact Bluetooth battery chip row from `Views/Tabs/NowTabView.xaml`.
- Remove `BluetoothDevices`, `HasBluetoothDevices`, and `UpdateBluetoothDevices(...)` from `ViewModels/NowTabViewModel.cs`.
- Remove `btExtra` (+36 DIP) from `GetExpandedSizeForTab` in `Views/NotchWindow.xaml.cs`.
- Remove the old single `"Pin thiết bị Bluetooth"` toggle from `SettingsSection.SystemFlyouts` in `Views/SettingsWindow.xaml` (superseded by the dedicated `SettingsSection.Battery` page).

### 6.6 Settings Page (`SettingsSection.Battery`)

Add `Battery` to `SettingsSection` enum and a matching nav item + page in `Views/SettingsWindow.xaml`:
1. **General section:**
   - Master toggle: **Theo dõi pin thiết bị** (`EnableBatteryMonitor`)
   - Toggle: **Hiện pin laptop** (`BatteryShowLaptop`; subtitle notes when desktop has no battery)
   - Toggle: **Cảnh báo pin yếu** (`EnableLowBatteryAlerts`)
2. **Global Default Thresholds:**
   - **Ngưỡng cảnh báo mặc định (%)** — 5% to 50% (default `20%`)
   - **Ngưỡng nguy cấp mặc định (%)** — 5% to 30% (default `10%`, constrained `< Warning` when displayed/saved)
3. **Per-Device Alert Rules list** (shows all connected and previously seen devices):
   - Each row: monochrome device icon, device name, connection badge (`2.4 GHz`, `Bluetooth`, `System`), live `%` or `"Ngoại tuyến"`.
   - Toggle: alerts enabled/disabled for this device.
   - Warning threshold selector: `"Mặc định (20%)"` or custom `%` (`5–50%`).
   - Critical threshold selector: `"Tự động / Mặc định"` or custom `%` (`5..W-1%`).
   - Remove (`×`) button on offline devices to forget stale entries.
4. **Diagnostics row:**
   - Helper status line (e.g., `"Đang chạy"`, `"Đang dùng dự phòng Bluetooth"`, or crash backoff message).
   - **Làm mới ngay** button (triggers immediate refresh).
   - **Sao chép chẩn đoán HID** button (runs `--dump-hid` and copies output to clipboard).

*Note on About page:* add credit line & link to `krisgfx9/Wireless-Device-Battery-Monitor` (GPL-3.0).

---

## 7. Build, Packaging & Verification

### Build & Release Integration
1. **`scripts/build-battery-helper.ps1`:** discovers VS 2022 Build Tools via `vswhere.exe`, compiles `FloatingIsland.BatteryHelper.exe` (x64, `/MT`), outputs to `src/FloatingIsland.BatteryHelper/bin/Release/FloatingIsland.BatteryHelper.exe`.
2. **`scripts/build-release.ps1`:**
   - Calls `build-battery-helper.ps1`.
   - Copies `FloatingIsland.BatteryHelper.exe` into `publish\FloatingIsland-v<version>-win-x64\`.
   - Runs a post-publish smoke test executing `FloatingIsland.BatteryHelper.exe --once` (asserting exit code 0, valid JSON with `"version": 1` and `"devices"` array).
   - Copies `LICENSE` and `THIRD_PARTY_NOTICES.md` into the publish directory.
3. **`installer/FloatingIsland.iss`:** automatically packages the helper and license files via `Source: "{#PublishDir}\*"`.

### Unit & Integration Tests (`src/FloatingIsland.Tests/`)
- **`BatteryAlertTrackerTests`:**
  - Global defaults (20% Warning / 10% Critical), single-shot firing, +5% hysteresis reset.
  - Per-device overrides (custom Warning, custom Critical, auto Critical clamping when `defaultCritical >= customW`, disabled Critical when `W == 5`, per-device `AlertsEnabled = false`).
  - Suppression rules: charging, full, stale/dimmed, asleep, initial startup snapshot seed.
  - Jump from above Warning directly below Critical fires only `CriticalBattery`.
- **`BatteryOrderingAndGroupingTests`:**
  - Fixed sort order (`Laptop → Headset → Mouse → Keyboard → Gamepad → Other`) with low-battery devices staying in place.
  - Multi-battery expansion (AirPods Left/Right/Case → earbuds ring with min % + `#case` ring; omits Case when percent < 0).
  - Representative device selection for the top-bar `[Battery]` button.
- **`BatteryHelperProtocolTests`:**
  - Valid NDJSON parsing, multi-battery JSON array parsing, malformed/partial line resilience.
- **`BatteryPopoverDismissGuardTests`:**
  - Click inside popover/`BtnBattery` bounds vs click outside combined island + popover bounds (never swallows click).
  - `Esc` keydown consumes single shot vs non-`Esc` keys pass through untouched.
  - Idempotent unhook on close, exception/error, and dispose.
  - Fallback behavior when either `WH_MOUSE_LL` or `WH_KEYBOARD_LL` installation fails (partial hook cleaned up, never activates `NotchWindow`).
  - 400 ms hover-leave grace timer: cancels cleanly when pointer re-enters combined bounds within 400 ms, collapses popover + island after 400 ms outside.
  - Single-click pass-through dismissal policy: click on tab/button/`BtnSettings` dismisses popover without blocking the control's click; click on empty island space dismisses only popover; click inside popover keeps it open (except explicit action buttons).

---

## 8. What's Left to the Builder

- Exact SVG/XAML path geometry for the original horizontal battery glyph, lightning bolt, and monochrome device icons (Laptop, Headset, Mouse, Keyboard, Gamepad, Generic).
- Exact MSVC warning suppression flags needed for upstream C++ driver files (keep clean without modifying driver logic).
- Exact `BatteryRingControl` rendering implementation (`PathGeometry`/`ArcSegment` vs custom `FrameworkElement.OnRender`).
- Exact `ScrollViewer` styling (reusing existing scrollbar styles in `Theme/Styles.xaml`) and exact pixel nudging of the popover top caret relative to `BtnBattery`.
