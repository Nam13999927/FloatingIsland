# Battery Extensibility Gateway Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a safe, two-layer extensibility gateway so users can import data-only HID JSON device recipes (`family` + `hid_query`) and technical tools/scripts can push battery JSON via drop-in files or a same-user Named Pipe, persisting cleanly across app updates.

**Architecture:** Layer 1 validates and stores JSON recipes under `%LOCALAPPDATA%\FloatingIsland\battery-drivers\` and executes them inside `FloatingIsland.BatteryHelper.exe` (`custom_drivers.cpp`) without touching `upstream/`. Layer 2 adds `ExternalBatteryFileSource` (`battery-external\*.json`) and `ExternalBatteryPipeServer` (`\\.\pipe\FloatingIsland.Battery`), both feeding normalized `ext:*` readings into `BatteryMonitorService` with source-owned TTL lifecycle, surfaced through a new Settings → Battery card.

**Tech Stack:** C# / .NET 8 WPF (`CommunityToolkit.Mvvm`, `System.Text.Json`, `System.IO.Pipes` ACL), C++17 Win32/HID (MSVC x64 `/MT`, zero external JSON dependencies), xUnit.

**Spec:** [docs/superpowers/specs/2026-12-27-battery-extensibility-design.md](../specs/2026-12-27-battery-extensibility-design.md)

## Global Constraints

- Zero edits to any file under `src/FloatingIsland.BatteryHelper/upstream/`.
- `FloatingIsland.BatteryHelper.exe` remains GPL-3.0, MSVC x64 `/MT`, `/SUBSYSTEM:CONSOLE` launched with `CreateNoWindow = true`, zero external C++ JSON library dependencies.
- All user data lives strictly under `%LOCALAPPDATA%\FloatingIsland\battery-drivers\` and `%LOCALAPPDATA%\FloatingIsland\battery-external\` (never inside the app install directory).
- Bounds: driver/external file `<= 64 KB`, max `64` files per directory, Named Pipe line `<= 32 KB` with `2 s` read timeout, C++ JSON nesting depth `<= 16`, HID request `<= 128` bytes, HID timeout `50..1000 ms` (default `250`), `maxReads` `1..8` (default `4`), `ttlSeconds` `15..86400` (default `300`), `expireAction` `"dim"` | `"hide"` (default `"dim"`), Named Pipe ACL restricted strictly to `WindowsIdentity.GetCurrent().User`.
- Keep `"schemaVersion": 1`. Do **not** bump the repository version unless the user explicitly asks.
- Never execute scripts, shell commands, DLLs, or expressions from imported files.
- Never kill a running `FloatingIsland.exe` without asking; verify final release build with `G:\FloatingIsland\scripts\build-release.ps1` using the current version (`2.4.0` unless changed by user).

## Review Focus

1. **Non-atomic / transiently locked drop-in writes:** A script rewriting `battery-external\mouse.json` while `FileSystemWatcher` fires must retry up to 3 times (`50 ms` apart) on `IOException` instead of silently dropping the update or deleting the device. *(Pinned in Task 3: `ExternalBatteryFileSourceTests`.)*
2. **Stale drop-in files omitting `updatedAt`:** A file written hours before app startup that omits `updatedAt` must use `File.GetLastWriteTimeUtc` (not `UtcNow`) so it dims/evicts immediately instead of masquerading as live. *(Pinned in Task 3: `ExternalBatteryFileSourceTests`.)*
3. **Cross-source delete ownership on `ext:*`:** If `phone.json` writes `ext:phone-pixel` at `T1` and the Named Pipe overwrites `ext:phone-pixel` at `T2 > T1`, deleting `phone.json` must leave the newer Named Pipe reading intact. *(Pinned in Task 4: `BatteryMonitorServiceTests`.)*
4. **Malformed/oversized/spoofing payloads:** Deeply nested JSON (depth > 16), oversized files (`> 64 KB`) or pipe lines (`> 32 KB`), invalid `schemaVersion`, or keys attempting `system:laptop` spoofing must be rejected cleanly with explicit errors and zero crashes. *(Pinned in Tasks 1, 2, 3.)*
5. **Unscaled `hid_query` garbage byte & unsafe probing:** Raw extracted percent `> 100` without `percentScale`/`valueMap` must be rejected (never clamped to `100%`), and `autodetect::LooksLikeBootloader` / `autodetect::NeverProbe` devices must be skipped unless `overrideBuiltin: true`. *(Pinned in Task 2: `BatteryHelperCustomDriverSmokeTests` + pure helper test checks.)*

---

### Task 1: Core Custom Driver Validator, External Push Protocol & `AppSettings` Flag

**Files:**
- Create: `src/FloatingIsland.Core/SystemFlyouts/CustomBatteryDriverModels.cs`
- Create: `src/FloatingIsland.Core/SystemFlyouts/ExternalBatteryProtocol.cs`
- Modify: `src/FloatingIsland.Core/Config/AppSettings.cs:145-156`
- Test: `src/FloatingIsland.Tests/SystemFlyouts/CustomBatteryDriverValidatorTests.cs`
- Test: `src/FloatingIsland.Tests/SystemFlyouts/ExternalBatteryProtocolTests.cs`

**Interfaces:**
- Consumes: `BatteryDeviceKind`, `RawBatteryDeviceReading`, `BatteryComponentReading` (from `src/FloatingIsland.Core/SystemFlyouts/BatteryModels.cs`).
- Produces:
  - `CustomBatteryDriverDefinition(int SchemaVersion, string Id, string Name, BatteryDeviceKind Kind, string Via, bool Enabled, bool OverrideBuiltin, CustomBatteryMatchRule Match, string Mode, string? Family, CustomBatteryHidQuery? Query)`
  - `CustomBatteryMatchRule(ushort Vid, IReadOnlyList<ushort> Pids, int Iface, ushort? UsagePage, ushort? Usage, int MinInLen, int MinOutLen, int MinFeatLen)`
  - `CustomBatteryHidQuery(string Transport, string? RequestHex, CustomBatteryChecksum? Checksum, int TimeoutMs, int MaxReads, CustomBatteryResponseRule Response)`
  - `CustomBatteryChecksum(string Type, int StartByte, int EndByte, int TargetByte)`
  - `CustomBatteryResponseRule(byte? FeatureReportId, bool? StripReportId, string? MatchPrefixHex, int PercentByte, int PercentMask, int PercentShift, CustomBatteryScaleRange? PercentScale, IReadOnlyDictionary<int, int>? ValueMap, IReadOnlyList<int> SleepValues, int? ChargingByte, int ChargingMask, int ChargingEquals, int? FullByte, int FullMask, int FullEquals)`
  - `CustomBatteryScaleRange(int MinRaw, int MaxRaw)`
  - `CustomBatteryDriverValidator`:
    - `public const int MaxFileBytes = 64 * 1024;`
    - `public const int MaxDriverFiles = 64;`
    - `public static readonly IReadOnlySet<string> SupportedFamilies` (exact 19 names: `compx`, `raigor`, `nordic`, `launcher`, `darmoshark_nrf`, `nuphy`, `cbmouse`, `holtek`, `icarus`, `sinowealth`, `bitmouse`, `semico`, `telink`, `mchose_g3`, `evision`, `drivercore`, `race`, `nearlink`, `blk`)
    - `public static bool TryValidateJson(string json, out CustomBatteryDriverDefinition? definition, out string? error)`
    - `public static bool TryParseHexId(string? text, out ushort value)` / `TryParseHexBytes(string? hex, out byte[] bytes, out bool[] wildcards, bool allowWildcard)`
    - `public static string CreateSampleRecipeJson()` (valid `schemaVersion: 1`, `enabled: false`, `mode: "family"`, `family: "compx"`)
  - `ExternalBatteryCommandKind` (`Upsert`, `Remove`)
  - `ExternalBatteryReading(string Key, string Name, BatteryDeviceKind Kind, string Via, int Percent, bool IsCharging, bool IsChargeKnown, bool IsFull, bool IsAsleep, bool IsConnected, string Detail, int TtlSeconds, string ExpireAction, DateTimeOffset UpdatedAtUtc, IReadOnlyList<BatteryComponentReading> Batteries)`
  - `ExternalBatteryParseResult(ExternalBatteryCommandKind Kind, IReadOnlyList<ExternalBatteryReading> Readings, string? RemoveKey, string? Error)`
  - `ExternalBatteryProtocol`:
    - `public const int MaxFileBytes = 64 * 1024;`
    - `public const int MaxPipeLineBytes = 32 * 1024;`
    - `public static bool TryParsePayload(string json, DateTimeOffset fallbackUpdatedAtUtc, out ExternalBatteryParseResult result)`
    - `public static bool EvaluateReading(ExternalBatteryReading reading, DateTimeOffset nowUtc, out RawBatteryDeviceReading? output)` (returns `false` when evicted; returns dimmed `IsLive: false, IsDimmed: true` during `ttlSeconds < age <= ttlSeconds + min(ttlSeconds, 600)` when `expireAction == "dim"`)
  - `AppSettings.EnableExternalBatteryGateway` (`bool`, default `true`)

- [ ] **Step 1: Write failing tests in `CustomBatteryDriverValidatorTests.cs` and `ExternalBatteryProtocolTests.cs`**
  - Valid `family` recipe (`"0x3554"`, `["F51A", 62747]`, `family: "compx"`) passes and parses hex/decimal IDs.
  - Valid `hid_query` recipe (`transport: "output_input"`, `checksum.type: "sum8_55"`, wildcard `matchPrefixHex: "AA ?? 04"`) passes.
  - Rejects: wrong `schemaVersion`, invalid `id` regex, unknown `family`, `> 64 KB` JSON, `> 16` nesting depth, out-of-bounds `checksum.targetByte`, mutually exclusive `percentScale` + `valueMap`, `requestHex > 128` bytes, `output_input` missing `requestHex`.
  - `ExternalBatteryProtocol`: accepts single object (optional `schemaVersion`, auto-prefixes `ext:`, defaults `chargeKnown = true` iff `charging` present, clamps `ttlSeconds` to `15..86400`), accepts batch `{ "schemaVersion": 1, "devices": [...] }` (requires `schemaVersion: 1`), accepts `{ "schemaVersion": 1, "action": "remove", "key": "phone" }` (normalized to `ext:phone`).
  - Rejects: `system:laptop` key prefix (and `ext:` not masking `system:` spoof? reject raw key starting with `system:` case-insensitively), future `updatedAt` clamped to `fallbackUpdatedAtUtc + 60 s` (or `nowUtc + 60 s`), `percent` outside `0..100` when `connected && !asleep`, explicit `schemaVersion != 1`.
  - `EvaluateReading`: `age <= ttlSeconds` → `IsLive=true, IsDimmed=false`; `ttl < age <= ttl + min(ttl, 600)` with `"dim"` → `IsLive=false, IsDimmed=true`; past grace window or `"hide"` past `ttl` → returns `false`.
- [ ] **Step 2: Run targeted tests to verify RED**
  - Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "CustomBatteryDriverValidatorTests|ExternalBatteryProtocolTests" --nologo -v minimal`
  - Expected: FAIL (types not defined).
- [ ] **Step 3: Implement `CustomBatteryDriverModels.cs`, `ExternalBatteryProtocol.cs`, and add `EnableExternalBatteryGateway` to `AppSettings.cs`**
  - Keep Vietnamese validation error messages clear and actionable.
  - Reuse `BatteryDeviceKind` parsing (`laptop|headset|mouse|keyboard|gamepad|other`).
- [ ] **Step 4: Run targeted tests to verify GREEN**
  - Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "CustomBatteryDriverValidatorTests|ExternalBatteryProtocolTests" --nologo -v minimal`
  - Expected: PASS (0 failed).
- [ ] **Step 5: Commit**
  - `git add src/FloatingIsland.Core/SystemFlyouts/CustomBatteryDriverModels.cs src/FloatingIsland.Core/SystemFlyouts/ExternalBatteryProtocol.cs src/FloatingIsland.Core/Config/AppSettings.cs src/FloatingIsland.Tests/SystemFlyouts/CustomBatteryDriverValidatorTests.cs src/FloatingIsland.Tests/SystemFlyouts/ExternalBatteryProtocolTests.cs`
  - `git commit -m "feat(battery): add custom driver validator, external protocol, and settings flag"`

---

### Task 2: C++ Headless Helper Custom HID Engine & CLI/Stdin Extensions

**Files:**
- Create: `src/FloatingIsland.BatteryHelper/custom_drivers.h`
- Create: `src/FloatingIsland.BatteryHelper/custom_drivers.cpp`
- Modify: `src/FloatingIsland.BatteryHelper/main.cpp`
- Modify: `scripts/build-battery-helper.ps1` (add `custom_drivers.cpp` to `$Sources`)
- Test: `src/FloatingIsland.Tests/Platform/BatteryHelperCustomDriverSmokeTests.cs`

**Interfaces:**
- Consumes: `upstream/devices.h`, `upstream/hid.h`, `upstream/drivers/family_readers.h`, `upstream/drivers/autodetect_policy.h` (read-only headers; zero edits in `upstream/`).
- Produces (C++ header `custom_drivers.h`):
  - `class CustomDriverEngine`:
    - `void SetDirectory(const std::wstring& dir);`
    - `void Reload();` (re-reads up to 64 `*.json` files `<= 64 KB`, resets per-driver backoff and `last_known` cache)
    - `void ResetBackoff();` (called on `WM_DEVICECHANGE`)
    - `void ApplyToSnapshot(DevicePollSnapshot& snapshot, const std::vector<HidColl>& colls, std::uint64_t nowTick, const std::string& nowUtc);`
    - `std::string TestSingleFileJson(const std::wstring& filePath);` (single-line UTF-8 JSON `{ok, matchedCollections, device, error}`)
  - Helper CLI flags in `main.cpp`:
    - `--custom-drivers-dir <path>` (defaults to `%LOCALAPPDATA%\FloatingIsland\battery-drivers`)
    - `--test-driver <path-to-json>` (prints single JSON line, exits `0`)
  - Helper stdin commands in `main.cpp`:
    - `reload` → calls `engine.ReloadCustomDrivers()` and requests immediate poll
    - `pause` → pauses background polling with a `5000 ms` auto-resume safety deadline
    - `resume` → clears pause and wakes poll thread
- Key behavior in `custom_drivers.cpp`:
  - Bounded recursive-descent JSON parser (`<= 64 KB`, depth `<= 16`, handles `\uXXXX`, escapes, ints, bools, null, strings, arrays, objects; zero external deps).
  - Exact `autodetect.cpp` layout predicates and `Read*` wrapper semantics for all 19 `family_readers.h` families when optional `match.usagePage`/`usage`/`min*Len` are omitted; explicit `match` fields narrow only.
  - `hid_query`: `feature` opens `OpenFeatureOnly` → fallback `Open`, keeps `out[0] = reportId` unless `stripReportId: true`; `output_input` calls `WriteAndRead` → fallback `SetOutputAndRead` if `!writeSucceeded`, strips leading `0x00` unless `stripReportId: false`. Supports `none`, `sum8`, `xor8`, `neg_sum8`, `sum8_55`; wildcard `matchPrefixHex`; `percentScale` / `valueMap` / `sleepValues` / charging / full; rejects unscaled raw value `> 100`.
  - Precedence: key `custom:<id>:<vid:04x>:<pid:04x>`; skips `(vid, pid)` already present in `snapshot.devices` unless `overrideBuiltin: true` (post-hoc removal of matching built-in entry, no registry edits).
  - Safety: always skips `autodetect::LooksLikeBootloader(productName)`; skips `autodetect::NeverProbe(vid, pid)` unless `overrideBuiltin: true`.
  - Failure backoff: 3 consecutive failures → `120 s` backoff; retains `last_known` (dimmed) up to `1800 s` while `(vid, pid)` remains in `colls`; removes immediately on unplug or `Reload()`.
  - `main.cpp` preserves `DeviceStatus::vid`/`pid` inside `PollEngine::PollOnceLine()` and calls `customEngine_.ApplyToSnapshot(snapshot, EnumHid(), nowTick, nowUtc)` right after `PollDevicesSnapshot()`.

- [ ] **Step 1: Write failing smoke tests in `BatteryHelperCustomDriverSmokeTests.cs`**
  - Locate built helper (`src\FloatingIsland.BatteryHelper\bin\Release\FloatingIsland.BatteryHelper.exe`).
  - Test 1: `--test-driver <malformed.json>` exits `0` and returns `ok: false` with non-empty `error`.
  - Test 2: `--test-driver <deeply_nested_depth_20.json>` exits `0` and returns `ok: false`.
  - Test 3: `--test-driver <valid_unconnected_1234_5678.json>` exits `0` and returns `ok: false`, `matchedCollections: 0`.
  - Test 4: `--once --custom-drivers-dir <tempDir>` exits `0` and outputs valid v1 NDJSON line.
  - Test 5: `--test-driver <unscaled_invalid_driver_or_neverprobe.json>` rejects `percentMask > 255` / verifies NeverProbe `045E:0B12` without `overrideBuiltin` returns `ok: false` mentioning blocked/protected device when matched (or skips cleanly when absent).
- [ ] **Step 2: Run smoke tests (or verify helper lacks `--test-driver`)**
  - Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter BatteryHelperCustomDriverSmokeTests --nologo -v minimal`
  - Expected: FAIL (helper doesn't recognize `--test-driver` yet).
- [ ] **Step 3: Implement `custom_drivers.h`, `custom_drivers.cpp`, wire `main.cpp`, and add `custom_drivers.cpp` to `scripts/build-battery-helper.ps1`**
  - Note: in `main.cpp`, reuse `EnumHid()` (or call `PollDevicesSnapshot()` then `EnumHid()` only when custom drivers exist, keeping zero overhead when `battery-drivers\` is empty).
  - Run `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-battery-helper.ps1 -Configuration Release` and confirm exit `0`.
- [ ] **Step 4: Run `BatteryHelperCustomDriverSmokeTests` to verify GREEN**
  - Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter BatteryHelperCustomDriverSmokeTests --nologo -v minimal`
  - Expected: PASS (0 failed).
- [ ] **Step 5: Commit**
  - `git add src/FloatingIsland.BatteryHelper/custom_drivers.h src/FloatingIsland.BatteryHelper/custom_drivers.cpp src/FloatingIsland.BatteryHelper/main.cpp scripts/build-battery-helper.ps1 src/FloatingIsland.Tests/Platform/BatteryHelperCustomDriverSmokeTests.cs`
  - `git commit -m "feat(battery): add custom HID JSON driver engine and test/reload commands"`

---

### Task 3: Platform External Push Sources, `CustomBatteryDriverStore` & `BatteryHelperClient` Extensions

**Files:**
- Create: `src/FloatingIsland.Platform/SystemFlyouts/ExternalBatteryFileSource.cs`
- Create: `src/FloatingIsland.Platform/SystemFlyouts/ExternalBatteryPipeServer.cs`
- Create: `src/FloatingIsland.Platform/SystemFlyouts/CustomBatteryDriverStore.cs`
- Modify: `src/FloatingIsland.Platform/SystemFlyouts/BatteryHelperClient.cs`
- Test: `src/FloatingIsland.Tests/Platform/ExternalBatteryFileSourceTests.cs`
- Test: `src/FloatingIsland.Tests/Platform/ExternalBatteryPipeServerTests.cs`
- Test: `src/FloatingIsland.Tests/Platform/CustomBatteryDriverStoreTests.cs`

**Interfaces:**
- Consumes: `CustomBatteryDriverValidator`, `CustomBatteryDriverDefinition`, `ExternalBatteryProtocol`, `ExternalBatteryReading`, `ExternalBatteryCommandKind` (Task 1).
- Produces:
  - `ExternalBatteryFileSource : IDisposable`:
    - `public static string GetDefaultDirectory()` → `%LOCALAPPDATA%\FloatingIsland\battery-external`
    - `public string DirectoryPath { get; }`
    - `public ExternalBatteryFileSource(string? directoryPath = null)`
    - `public void Start()` / `public void Stop()` / `public void Dispose()`
    - `public event Action<string, IReadOnlyList<ExternalBatteryReading>>? FileReadingsUpdated;` (arg1 = normalized filePath)
    - `public event Action<string>? FileRemoved;` (arg1 = normalized filePath)
    - Debounces `FileSystemWatcher` `150 ms` per file; retries `IOException` up to 3× (`50 ms` apart); caps at `64` files and `64 KB`/file; omits `updatedAt` → passes `File.GetLastWriteTimeUtc(path)` as fallback.
  - `ExternalBatteryPipeServer : IDisposable`:
    - `public const string DefaultPipeName = "FloatingIsland.Battery";`
    - `public string PipeName { get; }`
    - `public ExternalBatteryPipeServer(string pipeName = DefaultPipeName)`
    - `public void Start()` / `public void Stop()` / `public void Dispose()`
    - `public event Action<IReadOnlyList<ExternalBatteryReading>>? ReadingsReceived;`
    - `public event Action<string>? KeyRemoved;`
    - Uses `NamedPipeServerStreamAcl.Create` granting `PipeAccessRights.FullControl` **only** to `WindowsIdentity.GetCurrent().User`; reads UTF-8 NDJSON lines up to `32 KB` with `2 s` timeout; writes `{"ok":true}\n` or `{"ok":false,"error":"..."}\n`.
  - `CustomBatteryDriverEntry(string FilePath, CustomBatteryDriverDefinition Definition)`
  - `CustomBatteryDriverImportResult(bool Ok, CustomBatteryDriverEntry? Entry, string? Error, bool OverwroteExisting)`
  - `CustomBatteryDriverStore`:
    - `public static string GetDefaultDirectory()` → `%LOCALAPPDATA%\FloatingIsland\battery-drivers`
    - `public string DriversDirectory { get; }`
    - `public CustomBatteryDriverStore(string? directoryPath = null)`
    - `public IReadOnlyList<CustomBatteryDriverEntry> ListDrivers()` (alphabetical, skips invalid files)
    - `public CustomBatteryDriverImportResult ImportFromFile(string sourcePath)` (validates `<= 64 KB` + schema, writes atomically via `.tmp` + move using sanitized `<id>.json`, reports `OverwroteExisting`)
    - `public bool SetEnabled(string filePath, bool enabled)` (updates `"enabled"` property preserving JSON fields, atomic replace)
    - `public bool Delete(string filePath)`
    - `public string CreateSampleFile()` (writes `sample-compx-mouse.json` with `enabled: false`, returns full path)
  - `BatteryCustomDriverTestResult(bool Ok, int MatchedCollections, int? Percent, bool? Charging, bool? Asleep, string? DeviceName, string? Error)`
  - `BatteryHelperClient`:
    - Optional `string? customDriversDir = null` ctor arg (passes `--custom-drivers-dir "<dir>"` when starting helper).
    - `public Task ReloadCustomDriversAsync()` (sends stdin `reload`, guarded with `_stdinLock` + `ObjectDisposedException`).
    - `public Task<BatteryCustomDriverTestResult> TestCustomDriverAsync(string driverPath, CancellationToken ct = default)` (sends stdin `pause`, runs `--test-driver "<driverPath>"` with 10 s timeout inside Job Object, sends stdin `resume` in `finally`, parses single-line JSON result).

- [ ] **Step 1: Write failing tests in `ExternalBatteryFileSourceTests.cs`, `ExternalBatteryPipeServerTests.cs`, `CustomBatteryDriverStoreTests.cs`**
  - `ExternalBatteryFileSourceTests`: initial scan picks up valid file; stale file omitting `updatedAt` uses `File.GetLastWriteTimeUtc`; live create/modify/delete raises events; transient write lock retries succeed; `> 64 KB` / invalid JSON ignored; `Stop()` stops firing.
  - `ExternalBatteryPipeServerTests`: unique pipe name per test; round-trip upsert returns `{"ok":true}` and raises `ReadingsReceived`; `remove` action returns `{"ok":true}` and raises `KeyRemoved`; malformed JSON & `system:laptop` & `> 32 KB` line return `{"ok":false,...}`; `Stop()`/`Dispose()` are idempotent.
  - `CustomBatteryDriverStoreTests`: import valid recipe writes `<id>.json`, duplicate `id` overwrites with `OverwroteExisting=true`, invalid file rejected without writing, `SetEnabled(false)` persists across `ListDrivers()`, `Delete` removes file, `CreateSampleFile` passes `CustomBatteryDriverValidator.TryValidateJson`.
- [ ] **Step 2: Run targeted tests to verify RED**
  - Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "ExternalBatteryFileSourceTests|ExternalBatteryPipeServerTests|CustomBatteryDriverStoreTests" --nologo -v minimal`
  - Expected: FAIL (types not defined).
- [ ] **Step 3: Implement `ExternalBatteryFileSource.cs`, `ExternalBatteryPipeServer.cs`, `CustomBatteryDriverStore.cs`, and update `BatteryHelperClient.cs`**
  - Keep `NamedPipeServerStreamAcl.Create` with `PipeTransmissionMode.Byte`, `PipeOptions.Asynchronous`, `maxNumberOfServerInstances: 4`.
- [ ] **Step 4: Run targeted tests to verify GREEN**
  - Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "ExternalBatteryFileSourceTests|ExternalBatteryPipeServerTests|CustomBatteryDriverStoreTests" --nologo -v minimal`
  - Expected: PASS (0 failed).
- [ ] **Step 5: Commit**
  - `git add src/FloatingIsland.Platform/SystemFlyouts/ExternalBatteryFileSource.cs src/FloatingIsland.Platform/SystemFlyouts/ExternalBatteryPipeServer.cs src/FloatingIsland.Platform/SystemFlyouts/CustomBatteryDriverStore.cs src/FloatingIsland.Platform/SystemFlyouts/BatteryHelperClient.cs src/FloatingIsland.Tests/Platform/ExternalBatteryFileSourceTests.cs src/FloatingIsland.Tests/Platform/ExternalBatteryPipeServerTests.cs src/FloatingIsland.Tests/Platform/CustomBatteryDriverStoreTests.cs`
  - `git commit -m "feat(battery): add external file/pipe sources, driver store, and helper reload/test client"`

---

### Task 4: `BatteryMonitorService` Integration (Source-Keyed External Merge, TTL & Gateway Lifecycle)

**Files:**
- Modify: `src/FloatingIsland.Platform/SystemFlyouts/BatteryMonitorService.cs`
- Test: `src/FloatingIsland.Tests/Platform/BatteryMonitorServiceTests.cs`

**Interfaces:**
- Consumes: `ExternalBatteryFileSource`, `ExternalBatteryPipeServer`, `ExternalBatteryProtocol`, `BatteryHelperClient` (Tasks 1 & 3).
- Produces (on `BatteryMonitorService`):
  - Constructor extended with optional args:
    `public BatteryMonitorService(AppSettings settings, string? helperPath = null, string? customDriversDir = null, string? externalDir = null, string? externalPipeName = null)`
  - Properties: `CustomDriversDirectory`, `ExternalDirectory`, `ExternalPipeName`
  - Methods: `Task ReloadCustomDriversAsync()`, `Task<BatteryCustomDriverTestResult> TestCustomDriverAsync(string driverPath, CancellationToken ct = default)`
  - Internal test helpers (matching existing `ApplyTestReadings` pattern):
    - `internal void ApplyExternalReadingsForTest(string sourceId, IReadOnlyList<ExternalBatteryReading> readings, DateTimeOffset receivedUtc)`
    - `internal void RemoveExternalSourceForTest(string sourceId)`
    - `internal void RemoveExternalKeyForTest(string key)`
    - `internal void RecomputeAtForTest(DateTimeOffset nowUtc)`
  - Merge & lifecycle rules:
    - `_externalEntries` dictionary maps `ext:*` key → `(ExternalBatteryReading Reading, string SourceId, DateTimeOffset ReceivedUtc)`.
    - Incoming upsert overwrites only if `reading.UpdatedAtUtc > existing.Reading.UpdatedAtUtc` or (`==` and `receivedUtc >= existing.ReceivedUtc`).
    - File deletion removes only keys where `entry.SourceId == fileSourceId`.
    - Periodic loop ticks every `15 s` to evaluate TTL transitions (`live` → `dim` → evicted) via `ExternalBatteryProtocol.EvaluateReading`.
    - External sources (`_fileSource` and `_pipeServer`) run **only** when `_settings.EnableBatteryMonitor && _settings.EnableExternalBatteryGateway`; turning either off stops both and clears `_externalEntries`.
    - Merge order into `BatterySnapshotNormalizer`: laptop (if `BatteryShowLaptop`) → helper readings (built-in + custom HID) → active external readings.

- [ ] **Step 1: Write failing tests in `BatteryMonitorServiceTests.cs`**
  - `ExternalReading_MergesWithHelperDevices_AndTransitionsLiveToDimToEvictedByTtl`
  - `FileDelete_DoesNotRemoveKeySupersededByNewerPipeReading`
  - `FileDelete_RemovesKeyStillOwnedByThatFile`
  - `DisablingExternalGatewayOrMasterBattery_ClearsExternalDevices`
- [ ] **Step 2: Run targeted tests to verify RED**
  - Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter BatteryMonitorServiceTests --nologo -v minimal`
  - Expected: FAIL (new methods/ctor args not defined).
- [ ] **Step 3: Update `BatteryMonitorService.cs`**
  - Wire `_fileSource` and `_pipeServer` in `Start()`, `UpdateSettings()`, `Stop()`, and `Dispose()`.
  - Keep `DevicesEqual` checking `IsLive`, `IsDimmed`, `IsCharging`, `SameDisplayMinute` (already implemented).
- [ ] **Step 4: Run targeted tests to verify GREEN**
  - Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter BatteryMonitorServiceTests --nologo -v minimal`
  - Expected: PASS (0 failed).
- [ ] **Step 5: Commit**
  - `git add src/FloatingIsland.Platform/SystemFlyouts/BatteryMonitorService.cs src/FloatingIsland.Tests/Platform/BatteryMonitorServiceTests.cs`
  - `git commit -m "feat(battery): integrate external push gateway and TTL lifecycle into BatteryMonitorService"`

---

### Task 5: Settings UI ("Thiết bị tùy chỉnh & Cổng mở rộng"), App Wiring & Final Verification

**Files:**
- Modify: `src/FloatingIsland.App/ViewModels/SettingsViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/SettingsWindow.xaml` (insert new card inside Battery section between lines ~2078 and ~2082)
- Modify: `src/FloatingIsland.App/Views/SettingsWindow.xaml.cs` (add `ImportCustomBatteryDriver_Click` OpenFileDialog handler)
- Test: `src/FloatingIsland.Tests/UI/CustomBatteryDriverSettingsTests.cs`

**Interfaces:**
- Consumes: `CustomBatteryDriverStore`, `BatteryMonitorService.ReloadCustomDriversAsync` / `TestCustomDriverAsync`, `AppSettings.EnableExternalBatteryGateway` (Tasks 1, 3, 4).
- Produces:
  - `CustomBatteryDriverItemViewModel : ObservableObject`:
    - Properties: `FilePath`, `Id`, `Name`, `Kind`, `IconResourceKey`, `SummaryText` (`"{VID}:{PIDs} · {mode}"`), `Enabled` (setter persists via store + invokes `onReload`), `TestResultText`, `IsTesting`
    - Commands: `TestCommand`, `DeleteCommand`
  - On `SettingsViewModel`:
    - `[ObservableProperty] private bool _enableExternalBatteryGateway = true;`
    - `public string ExternalPipeDisplayPath => $@"\\.\pipe\{_batteryMonitorService?.ExternalPipeName ?? ExternalBatteryPipeServer.DefaultPipeName}";`
    - `public ObservableCollection<CustomBatteryDriverItemViewModel> CustomBatteryDrivers { get; } = new();`
    - `[ObservableProperty] private bool _hasNoCustomBatteryDrivers = true;`
    - `[ObservableProperty] private string _customDriverStatusText = string.Empty;`
    - `public void AttachCustomBatteryDriverStore(CustomBatteryDriverStore store)` (optional helper for tests; constructor defaults to `new CustomBatteryDriverStore()`)
    - Methods/Commands: `RefreshCustomDrivers()`, `ImportCustomDriverFromPath(string sourcePath)`, `CreateSampleCustomDriverCommand`, `OpenCustomDriversFolderCommand`, `OpenExternalBatteryFolderCommand`, `CopyExternalPipeNameCommand`
    - Persists `EnableExternalBatteryGateway` in `SaveAsync()` and pushes immediate update to `_batteryMonitorService?.UpdateSettings(_settings)` so toggling stops/starts pipe & file watcher without needing app restart.
  - Note: reuse existing `BatteryRuleIcon_Loaded` in `SettingsWindow.xaml.cs` for driver row monochrome icons.

- [ ] **Step 1: Write failing tests in `CustomBatteryDriverSettingsTests.cs`**
  - Verify `ImportCustomDriverFromPath` adds valid recipe to `CustomBatteryDrivers`, sets `HasNoCustomBatteryDrivers = false`, and reports clear Vietnamese error on invalid JSON without crashing.
  - Verify toggling `Enabled` on `CustomBatteryDriverItemViewModel` persists to disk in temp `CustomBatteryDriverStore`.
  - Verify `DeleteCommand` removes the file, updates `CustomBatteryDrivers`, and restores `HasNoCustomBatteryDrivers = true`.
  - Verify `CreateSampleCustomDriverCommand` creates a valid disabled sample JSON in the temp drivers directory.
- [ ] **Step 2: Run targeted tests to verify RED**
  - Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter CustomBatteryDriverSettingsTests --nologo -v minimal`
  - Expected: FAIL (types/properties not defined).
- [ ] **Step 3: Implement ViewModel, XAML card, and `SettingsWindow.xaml.cs` handler**
  - Reuse existing card styles (`SettingsCardBrush`, `CardBgBrush`, `HairlineBrush`, `ModernToggleSwitch`, `PillActionButtonStyle`, `CaptionTextStyle`, `TitleTextStyle`).
  - Card title: `"Thiết bị tùy chỉnh & Cổng mở rộng"`, placed above `"Chẩn đoán"`.
  - Wire `EnableExternalBatteryGateway` in `SettingsViewModel` load/save paths and `BatterySettingsChanged` callback.
- [ ] **Step 4: Run targeted tests, full test suite, and release build (preserving current version — do NOT bump)**
  - `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --nologo -v minimal` → all tests PASS (0 failed, 0 skipped).
  - `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version 2.4.0` → Exit 0, Hook smoke test PASSED, BatteryHelper `--once` smoke test PASSED, `Setup.exe`, portable `FloatingIsland.exe`, `.zip`, and `SHA256SUMS.txt` generated without killing any running `FloatingIsland.exe`.
- [ ] **Step 5: Commit**
  - `git add src/FloatingIsland.App/ViewModels/SettingsViewModel.cs src/FloatingIsland.App/Views/SettingsWindow.xaml src/FloatingIsland.App/Views/SettingsWindow.xaml.cs src/FloatingIsland.Tests/UI/CustomBatteryDriverSettingsTests.cs`
  - `git commit -m "feat(battery): add custom driver and external gateway Settings UI"`
