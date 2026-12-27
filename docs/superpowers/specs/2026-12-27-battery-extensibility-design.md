# Battery Extensibility Gateway — Design Spec

**Date:** 2026-12-27
**Branch:** `feat/battery-monitor`
**Status:** Draft (awaiting user approval)

---

## 1. Intent & Why

FloatingIsland's Battery Monitor currently ships with `FloatingIsland.BatteryHelper.exe`, which bundles 90+ built-in C++ vendor drivers and an 18-family `autodetect` pass. However, new 2.4 GHz wireless mice, keyboards, headsets, gamepads, and non-HID devices (phones, UPS, vendor-software bridges, Home Assistant, custom scripts) appear faster than built-in releases can keep up.

The user wants an **extensibility gateway** serving **both** audiences:
1. **Everyday users:** Download a safe, data-only JSON device definition file from the community, click **Import** in Settings, and see the device's battery ring immediately — no coding, no Python install, no security risk.
2. **Technical users / community tool authors:** Either write a declarative HID recipe (mapping `VID:PID` to a built-in protocol family or describing a custom request/response HID packet) **or** push normalized battery JSON from any external script/tool/phone via a drop-in folder or same-user Named Pipe.

All user-added definitions and external state live under `%LOCALAPPDATA%\FloatingIsland\` so they **survive every app update** (Inno Setup installer, Portable zip replacement, and `FloatingIsland.Updater`) without re-importing.

---

## 2. Goals, Non-Goals, and Anti-Goals

### Goals
- **Data-only HID JSON recipes (`%LOCALAPPDATA%\FloatingIsland\battery-drivers\*.json`)** supporting two modes:
  - `family`: reuse any of the 19 exported protocol-family readers already compiled into `FloatingIsland.BatteryHelper.exe`.
  - `hid_query`: declarative read-only HID `feature` or `output_input` request/response with optional checksum, prefix match, bitmask/shift/scaling/value map, sleep values, charging flag, and full flag.
- **Passive external JSON push gateway** supporting two transports sharing one normalized schema (`schemaVersion: 1`):
  - **File Drop:** `%LOCALAPPDATA%\FloatingIsland\battery-external\*.json` monitored by `FileSystemWatcher` + TTL sweep.
  - **Named Pipe:** `\\.\pipe\FloatingIsland.Battery` restricted to the current Windows user, accepting NDJSON lines and returning JSON acks.
- **Seamless integration:** Custom HID and external devices flow through the existing `BatteryMonitorService` → `BatterySnapshotNormalizer` → status button, anchored Battery Rings popover, and per-device low/critical alert rules.
- **Live reload & self-test:** Import, toggle, test (`--test-driver`), and delete drivers directly from `SettingsSection.Battery` without restarting FloatingIsland.
- **Persistence across updates:** Zero files placed inside the app install directory.
- **Built-in driver priority:** Future official drivers take precedence automatically unless the user explicitly sets `"overrideBuiltin": true`.

### Non-Goals
- Executing arbitrary third-party `.exe` / Python / PowerShell scripts on a schedule from inside FloatingIsland (Approach 2 — may be added later as an opt-in runner on top of this same schema).
- Loading third-party native `.dll` plugins into `FloatingIsland.exe` or `BatteryHelper.exe`.
- Exposing a LAN/localhost HTTP server in this iteration (may be added later if phone/IoT direct push is requested).
- Modifying any vendored file under `src/FloatingIsland.BatteryHelper/upstream/`.

### Anti-Goals (Failure even if technically working)
- Executing code, shell commands, or expressions embedded in imported community `.json` files.
- Hanging or crashing `BatteryHelper.exe` or the WPF UI thread due to malformed JSON, oversized payloads, or unresponsive HID hardware.
- Duplicating two battery rings for the same physical device when a built-in driver already handles it (or is added in a future release).
- Losing user-imported drivers or external settings during app updates.
- Allowing another local Windows user account to inject forged battery devices via the Named Pipe.

---

## 3. Constraints

- **No edits to `upstream/`:** All new C++ code lives cleanly in `src/FloatingIsland.BatteryHelper/custom_drivers.h` and `src/FloatingIsland.BatteryHelper/custom_drivers.cpp`, wired from `src/FloatingIsland.BatteryHelper/main.cpp` and `scripts/build-battery-helper.ps1`.
- **Static CRT & zero external C++ dependencies:** `FloatingIsland.BatteryHelper.exe` stays GPL-3.0, MSVC x64 `/MT`, `/SUBSYSTEM:CONSOLE` launched with `CreateNoWindow = true`. The C++ JSON reader must be a small, strict, self-contained parser with explicit byte-size and nesting-depth limits.
- **User data root:** Strictly under `%LOCALAPPDATA%\FloatingIsland\`:
  - `%LOCALAPPDATA%\FloatingIsland\battery-drivers\`
  - `%LOCALAPPDATA%\FloatingIsland\battery-external\`
  Both `installer/FloatingIsland.iss` and `src/FloatingIsland.Updater/Program.cs` only mutate the install directory and never touch `%LOCALAPPDATA%\FloatingIsland\`.
- **Versioning:** Do **not** bump the repository version unless the user explicitly asks.
- **Schema evolution:** All JSON schemas include `"schemaVersion": 1` so future versions remain backward compatible.

---

## 4. Approaches Considered

| Approach | Summary | Trade-offs | Decision |
| --- | --- | --- | --- |
| **1. Two-layer safe gateway (HID JSON Recipes + Passive External JSON Push)** | Data-only `.json` recipes run inside `BatteryHelper.exe` (`family` + `hid_query`) plus passive `battery-external\*.json` file drop and same-user Named Pipe `FloatingIsland.Battery`. | Zero code execution risk; covers ~90% of 2.4 GHz OEM mice/keyboards/headsets plus any external script/tool/phone pushing JSON. External pull-only CLIs (e.g. `headsetcontrol.exe -b`) need an external loop/script to push. | **Selected** — best balance of safety, everyday usability, and technical flexibility; keeps a clean upgrade path to Approach 2 later. |
| **2. Full Plugin System (Approach 1 + App-managed CLI/Script Runner)** | Adds an opt-in process runner executing user-configured CLI commands on a timer and parsing stdout. | One-time setup for CLI tools, but adds significant complexity (subprocess supervision, hang/timeout handling, security warning UX, missing Python/Node issues, Defender false positives). | Deferred — can layer on top of Approach 1's `ext:` schema later if needed. |
| **3. External Push Only (No HID extension in `BatteryHelper.exe`)** | C#-only file drop / pipe / local HTTP; zero C++ changes. | Fastest to write, good for phones/IoT, but forces everyday users of 2.4 GHz mice/keyboards to install Python or run external background tools for simple HID reads. | Rejected — fails the everyday-user goal. |

---

## 5. Architecture & Data Flow

```text
  %LOCALAPPDATA%\FloatingIsland\battery-drivers\*.json
       │  (validated & imported by C# CustomBatteryDriverStore)
       ▼
  FloatingIsland.BatteryHelper.exe  (main.cpp + custom_drivers.cpp)
       │  1. PollDevicesSnapshot() runs built-in drivers + autodetect
       │  2. Evaluates enabled custom HID recipes (skips built-in VID:PID unless overrideBuiltin)
       │  3. Streams NDJSON lines over stdout; supports stdin "reload" & "--test-driver <file>"
       ▼
  BatteryHelperClient  ─────────────────────────────────┐
                                                        │
  %LOCALAPPDATA%\FloatingIsland\battery-external\*.json │
       │  (FileSystemWatcher + 150 ms debounce + TTL)   │
       ▼                                                ▼
  ExternalBatteryFileSource ────────────────────► BatteryMonitorService
                                                        ▲
  \\.\pipe\FloatingIsland.Battery                       │
       │  (same-user ACL, NDJSON lines, JSON ack)       │
       ▼                                                │
  ExternalBatteryPipeServer ────────────────────────────┘
       │
       ▼  (Merge precedence: Laptop → Built-in/Override → Custom HID → External ext:*)
  BatterySnapshotNormalizer → Status Glyph / Popover Rings / Alert Tracker / Settings Rules
```

---

## 6. Layer 1 — Custom HID JSON Recipes (`battery-drivers\*.json`)

### 6.1 Common Envelope (`schemaVersion: 1`)

```json
{
  "schemaVersion": 1,
  "id": "my-brand-mouse-x1",
  "name": "MyBrand Mouse X1",
  "kind": "mouse",
  "via": "2.4 GHz receiver",
  "enabled": true,
  "overrideBuiltin": false,
  "match": {
    "vid": "0x3554",
    "pids": ["0xF51A", "0xF51B"],
    "iface": 1,
    "usagePage": "0xFF02",
    "usage": "0x0002",
    "minInLen": 17,
    "minOutLen": 17,
    "minFeatLen": 0
  },
  "mode": "family",
  "family": "compx"
}
```

**Field rules:**
- `schemaVersion`: required integer, must be `1`.
- `id`: required string matching `^[a-z0-9][a-z0-9._-]{0,63}$`. Unique across loaded files (duplicate `id` keeps the first loaded alphabetically and reports a validation error for duplicates).
- `name`: required non-empty display string (trimmed, max 80 chars).
- `kind`: required enum (`"laptop" | "headset" | "mouse" | "keyboard" | "gamepad" | "other"`).
- `via`: optional string (default `"Custom HID"`, max 40 chars).
- `enabled`: optional bool (default `true`).
- `overrideBuiltin`: optional bool (default `false`).
- `match`: required object:
  - `vid`: required 16-bit unsigned value (hex string `"0x3554"` or `"3554"`, or decimal integer `1..65535`).
  - `pids`: required non-empty array of 16-bit unsigned values (max 32 entries, each `1..65535`).
  - `iface`: optional integer (`-1` or omitted = any interface; `0..15` = exact `HidColl::iface`).
  - `usagePage`, `usage`: optional 16-bit unsigned values (hex string or integer).
  - `minInLen`, `minOutLen`, `minFeatLen`: optional integers (`>= 0`, default `0`).
- `mode`: required `"family"` or `"hid_query"`.

### 6.2 `family` Mode

Delegates reading directly to one of the 19 exported readers in `src/FloatingIsland.BatteryHelper/upstream/drivers/family_readers.h`:

| `family` value | Upstream function | Notes |
| --- | --- | --- |
| `compx` | `KysonaQuery` | 17-byte report `08` (cmd `03` link, `04` battery) |
| `raigor` | `RaigorQueryBattery` | `FFB5:0001` status page |
| `nordic` | `NordicStatusRead` | `FFA0:0001` feature report `05` cmd `15` |
| `launcher` | `LauncherReadBattery` | `FF0A:0001` 65-byte reports |
| `darmoshark_nrf` | `DarmosharkNrfQuery` | `FF0A:0001` Darmoshark/WAIZOWL frame |
| `nuphy` | `NuphyQueryBattery` | `0001:0000` 65-byte NuPhyIO frame |
| `cbmouse` | `CbmouseReadBattery` | `FF02:0000` 33-byte summed frame |
| `holtek` | `HoltekQueryBattery` | `FF10:0001` feature report `0` cmd `82` |
| `icarus` | `IcarusQueryBattery` | `FFB2:0001` 64-byte `06 05` frame |
| `sinowealth` | `SinowealthQuery` | Feature report `05` cmds `80`/`90` |
| `bitmouse` | `BitmouseQuery` | `FF05:0001` 64-byte report `08` cmds `07`/`0F` |
| `semico` | `SemicoQuery` | `FF02:0002` 65-byte `AA 55 CC 33 0E` frame |
| `telink` | `TelinkStatusRead` | Feature report `51` cmd `06` (passes matched `vid`) |
| `mchose_g3` | `MchoseG3Query` | `FF01:0010` 65-byte `55 30 A5` frame |
| `evision` | `EvisionReadBattery` | `FF1C:0092` 64-byte report `04 ... 1A` |
| `drivercore` | `DriverCoreRead` | Feature report `0` cmd `83` |
| `race` | `RaceReadLevel` | `FF13:0001` 62-byte Airoha RACE get battery |
| `nearlink` | `NearLinkQueryBattery` | `FFA0:0002` output report `A0` cmd `02` |
| `blk` | `BlkQuery` | `FF90:0001` report `55` cmd `65` |

If `match.usagePage` / `match.usage` / `min*Len` are omitted in `family` mode, the helper **enforces the exact collection layout predicate** from `src/FloatingIsland.BatteryHelper/upstream/drivers/autodetect.cpp` (e.g. `Compx`: `FF02:0002`, `17/17`; `DriverCore`: `FFFF:0000`, feature `65`; etc.) so vendor frames are never sent to standard mouse/keyboard interfaces on composite receivers. Explicit `match` fields further narrow (never widen) that layout. Each `family` entry replicates `autodetect.cpp`'s wrapper semantics (e.g. `compx` runs cmd `03` link then `04` battery; `bitmouse` runs `07` then `0F`; `drivercore` treats `percent == 0` as disconnected; feature-only families open with `OpenFeatureOnly`).

### 6.3 `hid_query` Mode

```json
{
  "schemaVersion": 1,
  "id": "custom-mouse-demo",
  "name": "Demo Wireless Mouse",
  "kind": "mouse",
  "via": "2.4 GHz receiver",
  "match": {
    "vid": "0x1234",
    "pids": ["0x5678"],
    "usagePage": "0xFF00",
    "usage": "0x0001",
    "minInLen": 16,
    "minOutLen": 16
  },
  "mode": "hid_query",
  "query": {
    "transport": "output_input",
    "requestHex": "00 55 04 00 00",
    "checksum": {
      "type": "sum8",
      "startByte": 1,
      "endByte": 3,
      "targetByte": 4
    },
    "timeoutMs": 250,
    "maxReads": 4,
    "response": {
      "matchPrefixHex": "55 04",
      "percentByte": 2,
      "percentMask": 127,
      "percentShift": 0,
      "sleepValues": [0],
      "chargingByte": 2,
      "chargingMask": 128,
      "chargingEquals": 128
    }
  }
}
```

**`query` rules:**
- `transport`: required `"feature"` or `"output_input"`.
  - `"feature"`: opens with `OpenFeatureOnly` first (falling back to `Open` if `OpenFeatureOnly` fails). If `requestHex` is present, sends `SetFeature` (zero-padded to `coll.featLen()`), then calls `GetFeature` with `reportId = request[0]` (or `response.featureReportId`, default `0`). If `requestHex` is omitted, only calls `GetFeature`.
  - `"output_input"`: writes `requestHex` (zero-padded to `coll.outLen()`) via `WriteAndRead`; if `WriteAndRead` reports `!writeSucceeded` (devices without an interrupt OUT pipe), falls back once to `SetOutputAndRead`. Reads up to `maxReads` times (default `4`, clamped `1..8`) waiting up to `timeoutMs` total (default `250`, clamped `50..1000`).
- `requestHex`: optional for `"feature"`, required for `"output_input"`. Whitespace/colon-separated hex bytes (max 128 bytes). Leading byte follows `hid.h` convention (`0x00` for unnumbered reports).
- `checksum`: optional object applied to the zero-padded outgoing buffer before send:
  - `type`: `"none" | "sum8" | "xor8" | "neg_sum8" | "sum8_55"` (where `sum8_55` is `(0x55 - sum) & 0xFF`, matching common Compx/Kysona frames).
  - `startByte`, `endByte`, `targetByte`: inclusive slice bounds and destination byte index (validated in-bounds of the request buffer length).
- `response`: required object operating on the response buffer:
  - **Report ID indexing rule:** Matches `upstream/hid.cpp` directly — `output_input` (`WriteAndRead` / `SetOutputAndRead`) strips a leading `0x00` report ID, whereas `feature` (`GetFeature`) leaves `out[0] = reportId` intact. Optional `stripReportId` (`bool`) allows overriding this per recipe when needed.
  - `featureReportId`: optional byte `0..255` (used for `GetFeature` when `requestHex` is omitted or reply uses a different report ID).
  - `matchPrefixHex`: optional hex prefix (supports `??` wildcard bytes, e.g. `"AA ?? 04"`).
  - `percentByte`: required byte index (`0..127`).
  - `percentMask`: optional integer `1..255` (default `255`).
  - `percentShift`: optional integer `0..7` (default `0`).
  - `percentScale`: optional `{ "minRaw": int, "maxRaw": int }` linearly mapped to `0..100` (clamped).
  - `valueMap`: optional dictionary mapping raw integer strings (e.g. `"1": 25, "2": 50, "3": 75, "4": 100`) to `0..100` percent. Mutually exclusive with `percentScale`.
  - `sleepValues`: optional array of raw integers indicating the device behind the dongle is asleep/off (sets `asleep = true`, `live = false`).
  - `chargingByte`, `chargingMask` (default `1`), `chargingEquals` (default `chargingMask`): optional charging detection; if `chargingByte` is omitted, `chargeKnown = false`.
  - `fullByte`, `fullMask`, `fullEquals`: optional full-charge detection.
  - Raw values extracted after `(byte & mask) >> shift` without `percentScale`/`valueMap` are rejected if `> 100` (returns no valid reading instead of clamping garbage bytes to `100%`).

### 6.4 Precedence, Keys, Deduplication & Safety Guardrails

- **Key format:** `custom:<id>:<vid:04x>:<pid:04x>` (all lowercase).
- **Precedence (post-hoc without editing `upstream/`):** Built-in drivers run first in `PollDevicesSnapshot()`. Using `DeviceStatus::vid` / `DeviceStatus::pid`, a custom driver skips any `(vid, pid)` already claimed/returned by a built-in driver (even if asleep, disconnected, or unsupported) **unless** `overrideBuiltin: true`. When `overrideBuiltin: true`, `custom_drivers.cpp` removes the built-in entry for that `(vid, pid)` from the emitted snapshot after polling (no edits to `HKCU\Software\WirelessBattery\IgnoreDevices`, avoiding side effects on external apps).
- **Hardware safety:** Always skip product names matching `autodetect::LooksLikeBootloader(...)` (`boot`, `dfu`, `firmware`, `upgrade`, `updater`, whole-word `isp`/`ota`). Also honor `autodetect::NeverProbe(vid, pid)` by default (`054C`/`045E`/`057E`, `0ECB:20D9`, `03F0:0D93`, `3554:FA09/FB40`, `1915:AC0B`) unless a recipe explicitly sets `overrideBuiltin: true`.
- **Limits & resilience:**
  - Max file size: `64 KB`; max driver files loaded: `64`; max JSON nesting depth: `16`.
  - Malformed or invalid driver files are silently skipped during background polling (never crash the helper) and reported cleanly by `--test-driver` and C# validation.
  - Per-driver failure backoff & retention: after `3` consecutive failed polls (opened collection did not return a valid reply), back off that driver to polling once every `120 s` until a `WM_DEVICECHANGE` event or `reload` command resets its backoff. While the matching `(vid, pid)` remains present in `EnumHid()`, keep emitting its last valid reading as `last_known` (dimmed) for a `1800 s` grace window (matching `autodetect.cpp`); remove immediately on unplug or `reload`.

### 6.5 Helper CLI & Stdin Protocol Extensions

- `--custom-drivers-dir <path>`: overrides the default `%LOCALAPPDATA%\FloatingIsland\battery-drivers` directory (used for tests and portability).
- Stdin command `reload`: reloads all `*.json` files from the custom drivers directory, resets per-driver failure backoff, and triggers an immediate poll.
- Stdin commands `pause` / `resume` (with a `5 s` auto-resume safety timer in `main.cpp`): invoked by `BatteryHelperClient` while running `--test-driver` so the one-shot test process never interleaves HID `Write`/`Read` traffic with the background `--stream` loop.
- One-shot test mode `--test-driver <path-to-json>`:
  - Loads **only** the specified JSON file, runs it once against currently connected HID collections (bypassing built-in skip so authors can test even when a built-in driver exists), and prints a single UTF-8 JSON line to stdout:
    ```json
    {"ok":true,"matchedCollections":1,"device":{"key":"custom:...","name":"...","kind":"mouse","percent":82,"charging":false,"chargeKnown":true,"asleep":false},"error":null}
    ```
  - On parse/validation error, hardware mismatch, or timeout: returns `{"ok":false,"matchedCollections":N,"device":null,"error":"..."}` with exit code `0` (so C# parses the structured error cleanly).

---

## 7. Layer 2 — External JSON Push Gateway

### 7.1 Shared Schema (`schemaVersion: 1`)

Accepts either a single device object OR a batch envelope `{ "schemaVersion": 1, "devices": [ ... ] }`:

```json
{
  "schemaVersion": 1,
  "devices": [
    {
      "key": "ext:phone-pixel",
      "name": "Pixel 9",
      "kind": "other",
      "via": "External",
      "percent": 74,
      "charging": false,
      "chargeKnown": true,
      "full": false,
      "asleep": false,
      "connected": true,
      "detail": "USB bridge",
      "ttlSeconds": 300,
      "expireAction": "dim",
      "updatedAt": "2026-12-27T05:10:00Z",
      "batteries": []
    }
  ]
}
```

**Pipe delete action:**
```json
{ "schemaVersion": 1, "action": "remove", "key": "ext:phone-pixel" }
```

**Validation & normalization:**
- `schemaVersion`: optional in single-device convenience payloads? **Decision (our call):** Required (`1`) in batch envelopes and `action: "remove"`; optional (defaults to `1`) in single-device drop files to keep one-line scripts friendly, while rejecting any explicitly supplied value other than `1`.
- `key`: required, non-empty, sanitized (`[a-zA-Z0-9._:-]`, max 80 chars). If it does not start with `ext:`, automatically prefix with `ext:`. Reject `system:` prefix attempts (never allowed to spoof laptop battery).
- `name`: required non-empty string (max 80 chars).
- `kind`: optional enum (`laptop|headset|mouse|keyboard|gamepad|other`, default `"other"`).
- `via`: optional string (default `"External"`, max 40 chars).
- `percent`: required integer `0..100` (unless `connected == false` or `asleep == true`, in which case `-1` is permitted).
- `charging`: optional bool.
- `chargeKnown`: optional bool (defaults to `true` when `charging` is explicitly present in JSON, `false` otherwise — prevents live Bluetooth/script payloads that omit charging from dimming).
- `full`, `asleep`: optional bools (default `false`).
- `connected`: optional bool (default `true`).
- `detail`: optional string (max 120 chars).
- `ttlSeconds`: optional int (default `300`, clamped `15..86400`).
- `expireAction`: optional `"dim" | "hide"` (default `"dim"`).
- `updatedAt`: optional ISO-8601 UTC timestamp (defaults to receive/file-write UTC time; future timestamps > 60 s ahead are clamped to `nowUtc`).
- `batteries`: optional array of `{ name, percent, charging?, full? }` (reuses existing `BatterySnapshotNormalizer` multi-battery expansion for earbuds/case).

### 7.2 File Drop (`%LOCALAPPDATA%\FloatingIsland\battery-external\*.json`)

- Managed by `ExternalBatteryFileSource` in `FloatingIsland.Platform`:
  - Creates directory on start if missing (when `EnableExternalBatteryGateway == true`).
  - Performs an initial scan of `*.json` on startup.
  - Watches `Created`, `Changed`, `Deleted`, `Renamed` via `FileSystemWatcher` with a `150 ms` debounce per file.
  - Retries file reads up to `3` times (`50 ms` apart) on `IOException` to tolerate non-atomic writers.
  - Enforces max file size `64 KB` and max `64` files.
  - Tracks `filePath -> set of device keys` so deleting/renaming a file only removes keys for which that file is still the winning source (if a Named Pipe push or newer file superseded the key, the newer reading stays).
  - When a drop-in file omits `updatedAt`, uses `File.GetLastWriteTimeUtc(filePath)` (not `UtcNow`) so stale files left over from before app launch never masquerade as live.
  - Runs only while `EnableBatteryMonitor == true && EnableExternalBatteryGateway == true`; clears entries cleanly when either toggle is off.

### 7.3 Named Pipe (`\\.\pipe\FloatingIsland.Battery`)

- Managed by `ExternalBatteryPipeServer` in `FloatingIsland.Platform`:
  - Named `FloatingIsland.Battery` (matches existing `FloatingIsland.Hooks` naming convention).
  - Security: constructs `PipeSecurity` granting `FullControl` **exclusively** to `WindowsIdentity.GetCurrent().User` (blocks other local users/low-integrity injection).
  - Accepts sequential/concurrent short-lived client connections (small fixed listener pool or loop with async `WaitForConnectionAsync`).
  - Reads UTF-8 NDJSON lines up to `32 KB` per line with a `2 s` read timeout per connection.
  - Dispatches each parsed upsert or `remove` command to `BatteryMonitorService` and writes back a single ack line: `{"ok":true}\n` or `{"ok":false,"error":"..."}\n`.
  - Stops cleanly on disposal or when either `EnableBatteryMonitor` or `EnableExternalBatteryGateway` is toggled off.

### 7.4 TTL Lifecycle & Merge Precedence

- Both File Drop and Named Pipe write into the same `ext:` keyspace inside `BatteryMonitorService` (last `updatedAt` wins per key; ties prefer the newest received update; each entry tracks its `sourceId` so file deletion only evicts entries still owned by that file).
- Alert behavior follows the existing `BatteryAlertTracker` unchanged (seeded silently during startup grace; after startup, live drops or newly arriving devices below threshold trigger normal low/critical flyouts unless muted per device).
- Evaluated on every `RecomputeAndPublish` and on a `15 s` timer (integrated with existing loop):
  - `age <= ttlSeconds`: `isLive = true, isDimmed = false`.
  - `ttlSeconds < age <= ttlSeconds + min(ttlSeconds, 600)` and `expireAction == "dim"`: `isLive = false, isDimmed = true` (renders at `Opacity = 0.55` with `"Updated HH:mm"` tooltip).
  - Beyond grace window, or past `ttlSeconds` when `expireAction == "hide"`: omitted from visible devices and evicted from the external cache.
- Overall merge precedence:
  1. `system:laptop` (when `BatteryShowLaptop == true`)
  2. Built-in helper readings (or custom HID reading when `overrideBuiltin == true`)
  3. Custom HID readings (`custom:*`)
  4. External push readings (`ext:*`)

---

## 8. Settings UI (`SettingsSection.Battery`)

Add a new card **"Thiết bị tùy chỉnh & Cổng mở rộng"** in `SettingsWindow.xaml` (inside the Battery page, between *Cảnh báo theo từng thiết bị* and *Diagnostics*):

1. **External Gateway Toggle & Connection Info**
   - `ModernToggleSwitch`: **"Bật cổng đẩy dữ liệu ngoài (File & Named Pipe)"** bound to `EnableExternalBatteryGateway` (default `true`).
   - Compact monospace read-only reference line showing pipe name `\\.\pipe\FloatingIsland.Battery` with a quick **Copy** button and shortcut buttons **Mở thư mục external** / **Mở thư mục driver**.
2. **Action Row for Custom HID Drivers**
   - **Nhập file `.json`…**: Opens `OpenFileDialog` (`*.json`), validates via `CustomBatteryDriverValidator`, saves into `%LOCALAPPDATA%\FloatingIsland\battery-drivers\` (sanitized filename, warns/overwrites if same `id`), refreshes list, and sends `reload` to `BatteryHelper.exe`. Displays clear Vietnamese error message if invalid.
   - **Tạo file mẫu**: Writes an example disabled recipe (`sample-compx-mouse.json.example` or `sample-custom-hid.json` with `enabled: false`) into `battery-drivers\` and opens the folder so authors have an exact template to edit.
3. **Custom HID Driver List (`CustomBatteryDrivers`)**
   - Each row displays: monochrome device icon (`ResolveIconKey(kind)`), Name, `VID:PID · mode`, inline test result badge (e.g. `"OK — 82% · Đang sạc"` or error), **Test** button (runs `BatteryHelper.exe --test-driver <path>`), enable/disable toggle (rewrites `enabled` atomically + sends `reload`), and **Xóa** button (deletes file + sends `reload`).
   - Empty-state caption when no custom drivers are imported.

Also add `EnableExternalBatteryGateway` (`bool`, default `true`) to `AppSettings` (backward compatible via default property value).

---

## 9. Security, Error Handling & Update Compatibility

- **Zero dynamic execution:** No scripts, DLLs, reflection, or shell commands are ever invoked from imported JSON files.
- **Bounded resources:** Strict caps on file size (`64 KB`), file count (`64`), pipe line size (`32 KB`), JSON nesting depth (`16`), request buffer (`128 B`), HID timeout (`50..1000 ms`), and failure backoff (`120 s`).
- **User-scoped IPC:** Named Pipe ACL permits only the current user SID.
- **Atomic writes on import/toggle:** C# writes `.tmp` then replaces target file so `BatteryHelper.exe` never reads a half-written JSON during `reload`.
- **Update safety:** `%LOCALAPPDATA%\FloatingIsland\battery-drivers\` and `battery-external\` are untouched by `installer/FloatingIsland.iss`, portable zip replacement, and `FloatingIsland.Updater`.

---

## 10. Testing Strategy

- **Core unit tests (`FloatingIsland.Tests`):**
  - `CustomBatteryDriverValidatorTests`: valid `family` and `hid_query` configs, hex/decimal VID/PID parsing, invalid `schemaVersion`, bad `id`, unknown `family`, out-of-bounds `checksum`, mutually exclusive `percentScale`/`valueMap`, duplicate `id`.
  - `ExternalBatteryProtocolTests`: single object and batch envelope, auto `ext:` prefix, `system:` rejection, `chargeKnown` defaulting, `ttlSeconds` clamping, `remove` action, oversized/invalid JSON.
- **Platform unit tests (`FloatingIsland.Tests`):**
  - `ExternalBatteryFileSourceTests`: initial load, live create/modify/delete, non-atomic write retry, invalid file ignored, TTL dim → hide transitions.
  - `ExternalBatteryPipeServerTests`: round-trip upsert + ack, `remove` action, malformed JSON ack error, oversize line rejection, stop/dispose idempotency.
  - `BatteryMonitorServiceTests`: merge precedence (built-in beats custom unless override; external `ext:*` updates merge cleanly; `updatedAt` conflict resolution; TTL eviction; `EnableExternalBatteryGateway = false` clears external devices).
- **Helper smoke / verification:**
  - `FloatingIsland.BatteryHelper.exe --test-driver <sample>` returns valid structured JSON (`ok: false` with clear message when hardware absent, `ok: true` when connected).
  - Real `reload` stdin command handled cleanly without restarting helper.
- **UI ViewModel tests:**
  - `SettingsViewModel` custom driver import, toggle enabled, test result display, delete, and external gateway toggle.

---

## 11. Left to the Builder

- Exact implementation of the minimal self-contained C++ JSON parser in `src/FloatingIsland.BatteryHelper/custom_drivers.cpp` (must enforce size/depth limits and avoid external dependencies).
- Exact XAML spacing/typography/icons inside the new Settings card, reusing existing `SettingsCardBrush`, `CardBgBrush`, `HairlineBrush`, `ModernToggleSwitch`, and `PillActionButtonStyle`.
- Exact internal locking/timer consolidation in `BatteryMonitorService` (e.g., sharing the existing 30 s loop bumped to 15 s or adding a lightweight TTL check).
- Exact helper method decomposition for checksum computation and `percentScale`/`valueMap` extraction.

## 12. Engineering Calls Made After Builder Check

These technical details were settled during the builder check against `upstream/hid.cpp`, `upstream/drivers/autodetect.cpp`, `upstream/drivers/autodetect_policy.h`, and `BatteryMonitorService.cs` (flag any you want changed):

1. **Built-in claim & `NeverProbe`:** With `overrideBuiltin: false`, custom drivers skip any `(vid, pid)` already returned by a built-in driver (including asleep/disconnected/unsupported). Always block `LooksLikeBootloader`; block `autodetect::NeverProbe` unless `overrideBuiltin: true`. `overrideBuiltin: true` filters built-in output post-hoc instead of editing `HKCU\Software\WirelessBattery\IgnoreDevices`.
2. **Report-ID indexing & HID fallbacks:** Match `upstream/hid.cpp` verbatim (`output_input` strips leading `0x00`; `feature` keeps `out[0]` = `reportId`), plus optional `stripReportId` override. `feature` tries `OpenFeatureOnly` then `Open`; `output_input` falls back to `SetOutputAndRead` if `!writeSucceeded`.
3. **`family` mode safety:** When `match.usagePage`/`usage`/`min*Len` are omitted, enforce the exact layout predicate and `Read*` wrapper semantics from `autodetect.cpp` so vendor frames are never sent to standard mouse/keyboard interfaces.
4. **Transient misses & backoff:** Retain `last_known` (dimmed) for `1800 s` while `(vid, pid)` stays present in `EnumHid()`; remove immediately on unplug or `reload`.
5. **External push ownership & lifecycle:** File deletion only removes keys still owned by that file; missing `updatedAt` in drop-in files falls back to `File.GetLastWriteTimeUtc`; master `EnableBatteryMonitor == false` stops both File Drop and Named Pipe listeners; alerts follow existing `BatteryAlertTracker` semantics.
6. **Zero-race `--test-driver`:** Add stdin `pause`/`resume` (with `5 s` auto-resume safety timer) so `--test-driver` never interleaves HID frames with the running `--stream` loop.
