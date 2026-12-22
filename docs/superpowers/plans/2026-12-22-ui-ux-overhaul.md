# FloatingIsland UI/UX Overhaul Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Rebuild FloatingIsland's entire WPF UI/UX layer to achieve CiiBoard-caliber 60–120fps spring motion, zero top-edge (`Y = 0`) hover flicker, Notch & Floating Pill shells, 3-tier outer display priority (Media+Adaptive Spectrum > Transient Toasts like Copy > AI Working/Clock), synced lyrics in `Now`, unified 2-pane tabs, and a modern sidebar `SettingsWindow`.

**Architecture:** Replace the resizing/repositioning `NotchWindow` with a fixed `700 × 460 DIP` layered canvas window using `WM_NCHITTEST` (`HTTRANSPARENT`) pass-through and a pure-geometry Win32 `GetCursorPos` tracker (`IslandPointerTracker`) with `120ms` top-edge dwell and `14 DIP` union hysteresis. Isolate all new business logic (`OuterPillModeResolver`, `IslandPointerTracker`, `AlbumPaletteExtractor`, `LrcParser`, `SyncedLyricsService`) in `FloatingIsland.Core` with full xUnit coverage, then layer GPU spring morphing, geometry clipping, separate shadow rendering, and modern Obsidian WPF views in `FloatingIsland.App`.

**Tech Stack:** C# / .NET 8, WPF (`PerMonitorV2`, ClearType), WinRT SMTC (`GlobalSystemMediaTransportControlsSession`), NAudio WASAPI Loopback, Win32 P/Invoke (`GetCursorPos`, `DwmSetWindowAttribute`, `WM_NCHITTEST`), `CommunityToolkit.Mvvm`, xUnit, LRCLIB read-only HTTPS (`https://lrclib.net/api/get`).

**Spec:** `docs/superpowers/specs/2026-12-22-ui-ux-overhaul-design.md`

## Global Constraints

- **No macOS Top Bar:** Do NOT implement a full-width top AppBar.
- **No Light Theme or Image Skins:** Focus on Obsidian Dark (`#0C0C0F` shell, `#1AFFFFFF` rim, `#131318` sidebar, `#1A1A21` card, `#22222B` hover, `#262836` selected, `#4F7CFF` primary accent, `#252A4A`/`#93A3FF` Working, `#132E20`/`#4ADE80` Done, `#3A171C`/`#F87171` Error/Rec).
- **Fixed-Canvas Law:** NEVER mutate `NotchWindow.Width`, `NotchWindow.Height`, or call `SetWindowPos` inside spring animation callbacks.
- **Zero ClearType Blur:** NEVER apply `DropShadowEffect` to any ancestor containing text; shadow must live on a dedicated sibling `ShadowLayer` behind `NotchChrome` and `ContentHost`.
- **No Layout-Shifting Hover Nav:** Remove `ExpandingPillButton` from the Island top bar; only the active tab displays its text label, inactive tabs stay static icons.
- **Scale Rule:** `IslandScale` (`0.70–1.00`) applies ONLY to resting/collapsed states (`FullPill`, `UltraThinStrip`, `AutoHidden`); `Expanded` and `DropToSend` stay at `100%`.
- **3-Tier Outer Priority:** `P1 (Media/Video IsPlaying) > P2 (Transient Toast ~1.8s: Copy / AI Done / LocalSend Done) > P3 (AI Working / Sending / Clock)`.
- **Privacy & Backwards Compatibility:** Keep 100% local backend (LocalSend v2, hooks, clipboard, notes); LRCLIB lyrics lookup is read-only (`track_name`, `artist_name`, `duration`), locally cached, and toggleable via `LyricsSyncEnabled`; legacy `settings.json` must load cleanly without losing `DisplayMode`.
- **Existing Repo State:** Preserve all existing Stage 2 files in working tree; commit only the files touched by each task.

## Review Focus

1. **Multi-monitor negative coordinates & high DPI (`150%`/`200%`):** Secondary monitor placed to the left of primary (`Left = -1920`, `DpiScale = 1.5`) must map physical cursor pixels to canvas DIPs accurately in `IslandPointerTracker`. *(Pinned in Task 2)*
2. **All-black, all-white, or corrupt/empty thumbnail bytes in `AlbumPaletteExtractor`:** Must never throw or return unreadable dark bars on `#0C0C0F`; must fall back to the 4-color accent ramp. *(Pinned in Task 3)*
3. **Multi-timestamp, metadata-tagged, and unsorted `.lrc` lyrics:** `LrcParser` must expand `[00:12.50][01:02.30]Chorus`, strip `[ar:...]`/`[ti:...]`, sort chronologically, and return `-1` prior to the first timestamp. *(Pinned in Task 3)*
4. **P1 Media vs P2 Copy Toast priority & `MakeRoom` peek:** `IsPlaying == true` must beat an active Copy Toast (`P1 > P2`); when `IsPlaying == false` under `MakeRoom` + `HasMaximizedWindow == true`, a P2 Toast must peek to `FullPill` and revert to `AutoHidden` after expiry. *(Pinned in Task 1)*
5. **Legacy `settings.json` deserialization:** A pre-overhaul `settings.json` with `"DisplayMode": "AutoSlim"` and none of the new properties must keep `AutoSlim` and initialize `IslandShape.Notch`, `IslandScale = 1.0`, `ShowCopyToastOnIsland = true`, `LyricsSyncEnabled = true`, `AdaptiveSpectrumColors = true`. *(Pinned in Task 1)*

---

## File Structure Overview

- **Core (`src/FloatingIsland.Core/`):**
  - `Config/AppSettings.cs` — add `IslandShape`, `IslandScale`, `NotchDisplayMode.MakeRoom`, `ShowCopyToastOnIsland`, `LyricsSyncEnabled`, `AdaptiveSpectrumColors`.
  - `Notch/NotchModels.cs`, `Notch/NotchStateMachine.cs` — add `NotchVisualState.AutoHidden`, `HasTransientToast` peek support, `MakeRoom` resting state, `300ms` default collapse delay.
  - `Notch/OuterPillModeResolver.cs` *(new)* — 3-tier priority resolver (`P1 > P2 > P3`).
  - `Notch/IslandPointerTracker.cs` *(new)* — pure geometry cursor tracker (`120ms` dwell, `14 DIP` union hysteresis, `Y = 0` lock).
  - `Media/AlbumPaletteExtractor.cs` *(new)* — 4-bar HSL-clamped adaptive palette extractor from RGBA bytes.
  - `Media/LrcParser.cs` *(new)* — `.lrc` parser & active line binary search.
  - `Media/SyncedLyricsService.cs` *(new)* — disk cache + LRCLIB read-only fetcher.
- **Platform (`src/FloatingIsland.Platform/`):**
  - `Windowing/NativeMethods.cs`, `Windowing/WindowActivationHelper.cs` — add `GetCursorPos`, `WM_NCHITTEST`/`HTTRANSPARENT`, `DWMWA_USE_IMMERSIVE_DARK_MODE`, `TryGetCursorScreenPosition`, `ApplyDarkTitleBar`.
  - `Media/MediaInfo.cs`, `Media/MediaSessionService.cs`, `Media/WasapiSpectrumService.cs` — add `AlbumTitle`, `TimelineLastUpdatedUtc`, 4 balanced spectrum bands.
- **App (`src/FloatingIsland.App/`):**
  - `Theme/DesignTokens.xaml`, `Theme/LucideIcons.xaml`, `Theme/Styles.xaml` — Obsidian tokens, dark control templates, new Lucide paths.
  - `Controls/ModernToggleSwitch.cs` *(new)*, `Controls/SegmentedControl.cs` *(new)*, `Controls/NotchChrome.cs`, `Controls/SpectrumBars.cs`.
  - `Services/WpfClipboardMonitor.cs` — emit copy-captured metadata event (`CopyToastInfo`) for P2 toast.
  - `ViewModels/NotchViewModel.cs`, `ViewModels/NowTabViewModel.cs`, `ViewModels/LocalSendTabViewModel.cs`, `ViewModels/SettingsViewModel.cs`.
  - `Views/NotchWindow.xaml(.cs)`, `Views/IncomingPopupWindow.xaml(.cs)`, `Views/SettingsWindow.xaml(.cs)`.
  - `Views/Tabs/NowTabView.xaml(.cs)`, `Views/Tabs/ClipboardTabView.xaml(.cs)`, `Views/Tabs/FileTrayTabView.xaml(.cs)` *(new)*, `Views/Tabs/NotesTabView.xaml(.cs)`, `Views/Tabs/LocalSendTabView.xaml(.cs)`, `Views/Tabs/ComingSoonTabView.xaml`.
  - `App.xaml.cs` — wire `SyncedLyricsService`, copy toast, live visual refresh, settings exit command.

---

### Task 1: Config Model, `NotchStateMachine` (`MakeRoom` + P2 Peek), and `OuterPillModeResolver`

**Files:**
- Modify: `src/FloatingIsland.Core/Config/AppSettings.cs:1-48`
- Modify: `src/FloatingIsland.Core/Notch/NotchModels.cs:1-24`
- Modify: `src/FloatingIsland.Core/Notch/NotchStateMachine.cs:1-60`
- Create: `src/FloatingIsland.Core/Notch/OuterPillModeResolver.cs`
- Modify: `src/FloatingIsland.Tests/Config/SettingsStoreTests.cs:17-30`
- Modify: `src/FloatingIsland.Tests/Notch/NotchStateMachineTests.cs:1-117`
- Create: `src/FloatingIsland.Tests/Notch/OuterPillModeResolverTests.cs`

**Interfaces:**
- Produces:
  - `FloatingIsland.Core.Config.IslandShape { Notch, Pill }`
  - `FloatingIsland.Core.Config.NotchDisplayMode { AutoSlim, AlwaysFullPill, MakeRoom }`
  - `AppSettings`: `DisplayMode = MakeRoom`, `IslandShape = Notch`, `IslandScale = 1.0`, `ShowCopyToastOnIsland = true`, `LyricsSyncEnabled = true`, `AdaptiveSpectrumColors = true`
  - `NotchVisualState { Hidden, AutoHidden, UltraThinStrip, FullPill, Expanded, DropToSend }`
  - `NotchEnvironmentSnapshot(..., bool HasTransientToast = false)` (optional trailing parameter preserving existing positional callers)
  - `OuterPillMode { Media, TransientToast, AgentWorking, ActiveTransfer, Clock }`
  - `OuterPillModeResolver.Resolve(bool isMediaPlaying, bool hasActiveToast, bool hasWorkingAgent, bool hasActiveTransfer) -> OuterPillMode`

- [ ] **Step 1: Write failing unit tests for new defaults, legacy JSON compatibility, `MakeRoom` + P2 peek, and 3-tier priority**

  1. In `src/FloatingIsland.Tests/Config/SettingsStoreTests.cs`:
     - Update `Load_WhenFileDoesNotExist_ReturnsSpecDefaults` to assert `NotchDisplayMode.MakeRoom`, `IslandShape.Notch`, `1.0` (`IslandScale`), `ShowCopyToastOnIsland == true`, `LyricsSyncEnabled == true`, `AdaptiveSpectrumColors == true`.
     - Add `Load_LegacyJsonWithoutUiOverhaulFields_PreservesDisplayModeAndAppliesNewDefaults`: write `{"DisplayMode":0,"LocalSendPort":53318}` (`AutoSlim`) to `_settingsPath`, call `store.Load()`, assert `DisplayMode == NotchDisplayMode.AutoSlim`, `LocalSendPort == 53318`, `IslandShape == IslandShape.Notch`, `IslandScale == 1.0`, `ShowCopyToastOnIsland == true`, `LyricsSyncEnabled == true`, `AdaptiveSpectrumColors == true`.
  2. In `src/FloatingIsland.Tests/Notch/NotchStateMachineTests.cs`:
     - Add `Evaluate_MakeRoom_AutoHidesOnMaximizedAndPeeksOnTransientToast`:
       - `MakeRoom` + `hasMaximizedWindow: false` → `FullPill`
       - `MakeRoom` + `hasMaximizedWindow: true` → `AutoHidden`
       - `MakeRoom` + `hasMaximizedWindow: true` + `hasTransientToast: true` → `FullPill` (P2 peek)
       - `MakeRoom` + `hasMaximizedWindow: true` + `hasTransientToast: false` → `AutoHidden`
       - `MakeRoom` + `hasMaximizedWindow: true` + `isWindowMovingOrResizing: true` + `hasTransientToast: true` → `AutoHidden` (suppresses peek during window drag).
  3. Create `src/FloatingIsland.Tests/Notch/OuterPillModeResolverTests.cs`:
     - `Resolve_MediaPlayingWinsOverCopyToast`: `(true, true, true, true)` → `OuterPillMode.Media`
     - `Resolve_TransientToastWinsOverAgentAndTransfer`: `(false, true, true, true)` → `OuterPillMode.TransientToast`
     - `Resolve_Priority3Order_AgentThenTransferThenClock`: `(false, false, true, true)` → `AgentWorking`, `(false, false, false, true)` → `ActiveTransfer`, `(false, false, false, false)` → `Clock`.

- [ ] **Step 2: Run tests to verify they fail**

  Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~SettingsStoreTests|FullyQualifiedName~NotchStateMachineTests|FullyQualifiedName~OuterPillModeResolverTests" -v minimal`
  Expected: FAIL (compile error — `MakeRoom`, `IslandShape`, `OuterPillModeResolver` not defined).

- [ ] **Step 3: Implement `AppSettings`, `NotchModels`, `NotchStateMachine`, and `OuterPillModeResolver`**

  - `AppSettings.cs`: add `IslandShape`, `NotchDisplayMode.MakeRoom`, update `DisplayMode` default to `MakeRoom`, add `IslandShape`, `IslandScale`, `ShowCopyToastOnIsland`, `LyricsSyncEnabled`, `AdaptiveSpectrumColors`.
  - `NotchModels.cs`: add `AutoHidden` to `NotchVisualState`, add `bool HasTransientToast = false` to `NotchEnvironmentSnapshot`.
  - `NotchStateMachine.cs`:
    - Default `_collapseDelay` to `TimeSpan.FromMilliseconds(300)` (still honoring explicit constructor parameter so existing `350ms` test passes unchanged).
    - Compute `restingState`: `MakeRoom && HasMaximizedWindow` → `AutoHidden`; `AutoSlim && HasMaximizedWindow` → `UltraThinStrip`; otherwise `FullPill`.
    - After `IsPinnedOpen || IsPointerInsideNotch` and collapse-delay checks, if `snapshot.HasTransientToast` (and not moving/resizing or exclusive fullscreen) return `NotchVisualState.FullPill`.
  - `OuterPillModeResolver.cs`: implement `OuterPillMode` enum and static `Resolve(bool isMediaPlaying, bool hasActiveToast, bool hasWorkingAgent, bool hasActiveTransfer)` matching `P1 > P2 > P3`.

- [ ] **Step 4: Run tests to verify they pass**

  Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~SettingsStoreTests|FullyQualifiedName~NotchStateMachineTests|FullyQualifiedName~OuterPillModeResolverTests" -v minimal`
  Expected: PASS (all tests green).

- [ ] **Step 5: Commit Task 1**

  Run:
  ```powershell
  git add src/FloatingIsland.Core/Config/AppSettings.cs src/FloatingIsland.Core/Notch/NotchModels.cs src/FloatingIsland.Core/Notch/NotchStateMachine.cs src/FloatingIsland.Core/Notch/OuterPillModeResolver.cs src/FloatingIsland.Tests/Config/SettingsStoreTests.cs src/FloatingIsland.Tests/Notch/NotchStateMachineTests.cs src/FloatingIsland.Tests/Notch/OuterPillModeResolverTests.cs
  git commit -m "feat(core): add MakeRoom mode, IslandShape settings, and 3-tier OuterPillModeResolver"
  ```

---

### Task 2: Zero-Jitter `IslandPointerTracker` (Core) & Win32 Cursor / DWM Helpers (Platform)

**Files:**
- Create: `src/FloatingIsland.Core/Notch/IslandPointerTracker.cs`
- Modify: `src/FloatingIsland.Platform/Windowing/NativeMethods.cs:1-159`
- Modify: `src/FloatingIsland.Platform/Windowing/WindowActivationHelper.cs:1-50`
- Create: `src/FloatingIsland.Tests/Notch/IslandPointerTrackerTests.cs`

**Interfaces:**
- Consumes: `NotchVisualState` (Task 1)
- Produces:
  - `FloatingIsland.Core.Notch.LogicalRect(double Left, double Top, double Width, double Height)` with `Right`, `Bottom`, `Contains(double x, double y)`, `Union(LogicalRect other)`, `Expand(double left, double top, double right, double bottom)`
  - `FloatingIsland.Core.Notch.IslandPointerInput(double CursorCanvasDipX, double CursorCanvasDipY, double CanvasWidthDip, NotchVisualState CurrentState, LogicalRect CurrentShellRect, LogicalRect TargetShellRect, bool IsWindowMovingOrResizing, bool IsKeepOpenLocked)`
  - `FloatingIsland.Core.Notch.IslandPointerTracker(TimeSpan? autoHiddenDwell = null)` (default `120ms`) with:
    - `bool Evaluate(IslandPointerInput input, DateTimeOffset now)`
    - `static (double CanvasDipX, double CanvasDipY) ScreenPixelsToCanvasDip(int cursorPxX, int cursorPxY, int monitorLeftPx, int monitorTopPx, int monitorWidthPx, double dpiScale, double canvasWidthDip)`
    - `static bool IsPointInteractive(double canvasDipX, double canvasDipY, LogicalRect shellRect, LogicalRect topDragStripRect, bool isWindowMovingOrResizing)`
  - `FloatingIsland.Platform.Windowing.WindowActivationHelper`:
    - `bool TryGetCursorScreenPosition(out int xPx, out int yPx)`
    - `void ApplyDarkTitleBar(IntPtr hwnd)` (`DWMWA_USE_IMMERSIVE_DARK_MODE = 20`)
    - `public const int WmNcHitTest = 0x0084; public const int HtTransparent = -1;`

- [ ] **Step 1: Write failing unit tests in `src/FloatingIsland.Tests/Notch/IslandPointerTrackerTests.cs`**

  Pin all critical behaviors:
  - `Evaluate_TopEdgeYZeroDuringExpandMorph_NeverDropsPointerInside`: start in `FullPill` (`[248, 0, 204, 32]`) at `X = 350, Y = 0` → `true`; switch to `Expanded` with mid-morph `CurrentShellRect = [200, 0, 300, 120]` and `TargetShellRect = [70, 8, 560, 304]` (even Pill mode `Top = 8`!) holding `X = 350, Y = 0` → remains `true` on every frame.
  - `Evaluate_PillModeCeilingYZeroAbovePill_TriggersImmediately`: `FullPill` with `Top = 8` (`[252, 8, 196, 32]`), cursor at `(350, 0)` → `true` (top edge locked to `Y = 0`).
  - `Evaluate_ExpandedHysteresis14Dip_StaysOpenInsideMarginAndExitsOutside`: cursor `12 DIP` outside right/bottom edge → `true`; `16 DIP` outside → `false`.
  - `Evaluate_AutoHidden_Requires120MsDwellAtTopCenterAndSuppressesDuringWindowDrag`: cursor at `(350, 2)` at `t0` → `false`; at `t0 + 80ms` → `false`; at `t0 + 130ms` → `true`; reset if `IsWindowMovingOrResizing == true` → `false`.
  - `Evaluate_KeepOpenLocked_StaysTrueWhenCursorOutside`: `IsKeepOpenLocked = true` (keyboard focus / popup menu / internal drag) → `true` even at `(0, 400)`.
  - `Evaluate_NegativeMonitorLeftAndHighDpi_MapsCoordinatesAccurately` *(Review Focus #1)*: `monitorLeftPx = -1920, monitorTopPx = 0, monitorWidthPx = 1920, dpiScale = 1.5, canvasWidthDip = 700`, cursor at `(-960, 15)` → `(350.0, 10.0)`.
  - `IsPointInteractive_OutsideShellAndDragStrip_ReturnsFalseForClickThrough`: verifies `WM_NCHITTEST` hit logic inside shell (`true`), inside top `220×3` drag strip (`true` unless `isWindowMovingOrResizing`), and outside (`false`).

- [ ] **Step 2: Run tests to verify they fail**

  Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~IslandPointerTrackerTests" -v minimal`
  Expected: FAIL (`IslandPointerTracker` not defined).

- [ ] **Step 3: Implement `IslandPointerTracker` and Win32 Platform helpers**

  - Implement `src/FloatingIsland.Core/Notch/IslandPointerTracker.cs` following the exact rules in Spec §5.2 (`120ms` dwell on `[CenterX - 110, CenterX + 110] × [0, 4]` for `AutoHidden`, `±4 DIP` + `Y = 0` lock for collapsed, `Union(CurrentShellRect, TargetShellRect)` + `14 DIP` left/right/bottom + `Y = 0` lock for `Expanded`/`DropToSend`).
  - In `src/FloatingIsland.Platform/Windowing/NativeMethods.cs`: add `DWMWA_USE_IMMERSIVE_DARK_MODE = 20`, `WM_NCHITTEST = 0x0084`, `HTTRANSPARENT = -1`, `GetCursorPos(out POINT lpPoint)`, and `DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute)`.
  - In `src/FloatingIsland.Platform/Windowing/WindowActivationHelper.cs`: expose `WmNcHitTest`, `HtTransparent`, `TryGetCursorScreenPosition(out int xPx, out int yPx)`, and `ApplyDarkTitleBar(IntPtr hwnd)` (gracefully ignoring OS versions that don't support attribute 20).

- [ ] **Step 4: Run tests to verify they pass**

  Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~IslandPointerTrackerTests" -v minimal`
  Expected: PASS.

- [ ] **Step 5: Commit Task 2**

  Run:
  ```powershell
  git add src/FloatingIsland.Core/Notch/IslandPointerTracker.cs src/FloatingIsland.Platform/Windowing/NativeMethods.cs src/FloatingIsland.Platform/Windowing/WindowActivationHelper.cs src/FloatingIsland.Tests/Notch/IslandPointerTrackerTests.cs
  git commit -m "feat(notch): add geometric IslandPointerTracker with hysteresis and Win32 cursor/DWM helpers"
  ```

---

### Task 3: Album-Art Palette Extractor & Synced Lyrics Core

**Files:**
- Create: `src/FloatingIsland.Core/Media/AlbumPaletteExtractor.cs`
- Create: `src/FloatingIsland.Core/Media/LrcParser.cs`
- Create: `src/FloatingIsland.Core/Media/SyncedLyricsService.cs`
- Modify: `src/FloatingIsland.Platform/Media/MediaInfo.cs:1-22`
- Modify: `src/FloatingIsland.Platform/Media/MediaSessionService.cs:112-145`
- Modify: `src/FloatingIsland.Platform/Media/WasapiSpectrumService.cs:5-15`
- Create: `src/FloatingIsland.Tests/Media/AlbumPaletteExtractorTests.cs`
- Create: `src/FloatingIsland.Tests/Media/LrcParserTests.cs`
- Create: `src/FloatingIsland.Tests/Media/SyncedLyricsServiceTests.cs`

**Interfaces:**
- Produces:
  - `FloatingIsland.Core.Media.RgbColor(byte R, byte G, byte B)`
  - `AlbumPaletteExtractor.ExtractFourBarGradient(ReadOnlySpan<byte> bgra32Pixels, int width, int height) -> RgbColor[]` (always length 4; fallback `[#60A5FA, #818CF8, #A78BFA, #34D399]`)
  - `FloatingIsland.Core.Media.LyricLine(TimeSpan Timestamp, string Text)`
  - `LrcParser.Parse(string? lrcText) -> IReadOnlyList<LyricLine>`
  - `LrcParser.FindActiveIndex(IReadOnlyList<LyricLine> lines, TimeSpan position) -> int` (`-1` if before first line or empty)
  - `FloatingIsland.Core.Media.LyricsResult(IReadOnlyList<LyricLine> SyncedLines, string? PlainLyrics, bool IsSynced, bool Found)`
  - `SyncedLyricsService(AppSettings settings, string? cacheDir = null, HttpClient? httpClient = null)` with `Task<LyricsResult> GetLyricsAsync(string title, string artist, TimeSpan duration, CancellationToken ct)`
  - `MediaTrackInfo`: add optional trailing `string AlbumTitle = ""`, `DateTimeOffset TimelineLastUpdatedUtc = default`
  - `WasapiSpectrumService`: `BandCount = 4` (balanced 4-bar visualizer)

- [ ] **Step 1: Write failing unit tests for palette extraction, LRC parsing, and cached/offline lyrics lookup**

  1. `src/FloatingIsland.Tests/Media/AlbumPaletteExtractorTests.cs`:
     - `ExtractPalette_AllBlackOrInvalidBuffer_ReturnsReadableFallback` *(Review Focus #2)*: empty span, 0×0, and 16×16 all-black `#000000` → returns exact 4-color fallback `[#60A5FA, #818CF8, #A78BFA, #34D399]`.
     - `ExtractPalette_BlueAndOrangeImage_ProducesBrightReadableGradient`: left half `#1E64C8` (blue), right half `#C86E28` (warm orange) → returns 4 colors whose HSL lightness is within `[0.45, 0.76]` and bar[0] has stronger blue channel while bar[3] has stronger red/orange channel.
  2. `src/FloatingIsland.Tests/Media/LrcParserTests.cs`:
     - `Parse_MultiTimestampAndMetadataTags_ExpandsAndSortsCorrectly` *(Review Focus #3)*: input contains `[ti:Test]`, `[ar:marzuz]`, `[01:02.30][00:12.50]Chorus`, `[00:05.100]Intro` → 3 sorted `LyricLine`s (`5.1s`, `12.5s`, `62.3s`), metadata stripped.
     - `FindActiveIndex_TracksTimestampsAccurately`: returns `-1` at `00:02`, `0` at `00:05.1`, `1` at `00:20`, `2` at `02:00`.
  3. `src/FloatingIsland.Tests/Media/SyncedLyricsServiceTests.cs`:
     - `GetLyricsAsync_WhenDisabledInSettings_MakesNoHttpCallAndReturnsNotFound`: stub `HttpMessageHandler` that throws if called; `LyricsSyncEnabled = false` → returns `Found == false`.
     - `GetLyricsAsync_FetchesFromLrclibThenServesFromDiskCache`: stub handler returns JSON with `syncedLyrics`; first call hits HTTP once and returns `IsSynced == true`; second call on new service instance with same temp `cacheDir` makes **0** HTTP calls and returns identical lines.
     - `GetLyricsAsync_404FallsBackToSearchWithCleanedTitle`: `GET /api/get` returns 404 for `"Song Name (Official MV)"` → falls back to `/api/search` with cleaned `"Song Name"` and parses returned synced lyrics.

- [ ] **Step 2: Run tests to verify they fail**

  Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~Media." -v minimal`
  Expected: FAIL (classes not defined).

- [ ] **Step 3: Implement `AlbumPaletteExtractor`, `LrcParser`, `SyncedLyricsService`, and Platform Media updates**

  - `AlbumPaletteExtractor.cs`: sample pixels across stride into hue buckets (ignoring `L < 0.12` or `L > 0.92` or `S < 0.12`), pick up to 2 dominant separated hues (or 1 dominant + analogous shift), clamp HSL (`L ∈ [0.48, 0.72]`, `S ∈ [0.35, 0.85]`), linearly interpolate across 4 bars in RGB/HSL; return fallback if no chromatic pixels found.
  - `LrcParser.cs`: regex `\[(\d{1,2}):(\d{2})(?:\.(\d{1,3}))?\]` matching all leading timestamps on each line; pad 2-digit centiseconds (`* 10`) and 1-digit deciseconds (`* 100`) to ms; ignore lines with empty text after timestamps; sort by `Timestamp`.
  - `SyncedLyricsService.cs`: SHA-256 key of normalized `title|artist`; cache JSON in `%LOCALAPPDATA%\FloatingIsland\lyrics-cache\{hash}.json` (24h TTL on misses); `GET https://lrclib.net/api/get?track_name=...&artist_name=...&duration=...` with `User-Agent: FloatingIsland/1.0` and `4s` linked timeout; fallback to `/api/search` stripping `(Official ...)`, `[MV]`, `| ...` suffixes.
  - `MediaInfo.cs` & `MediaSessionService.cs`: add `AlbumTitle` (`props?.AlbumTitle ?? string.Empty`) and `TimelineLastUpdatedUtc` (`timeline.LastUpdatedTime == default ? DateTimeOffset.UtcNow : timeline.LastUpdatedTime.ToUniversalTime()`).
  - `WasapiSpectrumService.cs`: change `BandCount` from `5` to `4` (verify any existing `WasapiSpectrumService` test in `FloatingIsland.Tests` still passes!).

- [ ] **Step 4: Run tests to verify they pass**

  Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj -v minimal`
  Expected: PASS (all Core, Platform, and new Media tests green).

- [ ] **Step 5: Commit Task 3**

  Run:
  ```powershell
  git add src/FloatingIsland.Core/Media/ src/FloatingIsland.Platform/Media/ src/FloatingIsland.Tests/Media/
  git commit -m "feat(media): add AlbumPaletteExtractor, LrcParser, SyncedLyricsService, and 4-band spectrum"
  ```

---

### Task 4: Obsidian Design System & Reusable Modern WPF Controls

**Files:**
- Modify: `src/FloatingIsland.App/Theme/DesignTokens.xaml`
- Modify: `src/FloatingIsland.App/Theme/LucideIcons.xaml`
- Modify: `src/FloatingIsland.App/Theme/Styles.xaml`
- Create: `src/FloatingIsland.App/Controls/ModernToggleSwitch.cs`
- Create: `src/FloatingIsland.App/Controls/SegmentedControl.cs`
- Modify: `src/FloatingIsland.App/Controls/NotchChrome.cs`
- Modify: `src/FloatingIsland.App/Controls/SpectrumBars.cs`

**Interfaces:**
- Consumes: `IslandShape` (Task 1), `RgbColor` (Task 3)
- Produces:
  - `DesignTokens.xaml` brushes: `NotchBgBrush` (`#0C0C0F`), `ShellRimBrush` (`#1AFFFFFF`), `SidebarBgBrush` (`#131318`), `CardBgBrush` (`#1A1A21`), `CardHoverBgBrush` (`#22222B`), `CardSelectedBgBrush` (`#262836`), `HairlineBrush` (`#12FFFFFF`), `DashedBorderBrush` (`#2AFFFFFF`), `DashedHoverBrush` (`#60A5FA`), `AccentPrimaryBrush` (`#4F7CFF`), `WorkingBgBrush` (`#252A4A`), `WorkingFgBrush` (`#93A3FF`), `DoneBgBrush` (`#132E20`), `DoneFgBrush` (`#4ADE80`), `DangerBgBrush` (`#3A171C`), `DangerFgBrush` (`#F87171`).
  - `LucideIcons.xaml` new keys: `IconBookmark`, `IconLyrics`, `IconTransfer`, `IconInfo`, `IconLogOut`, `IconChevronDown`, `IconSliders`.
  - `Styles.xaml`: dark `ComboBox` (`DarkComboBoxStyle`), dark `Slider` (`DarkSliderStyle`), dark `TextBox` (`DarkTextBoxStyle`), dark `PasswordBox` (`DarkPasswordBoxStyle`), slim dark `ScrollBar` implicit style, `NavIconButtonStyle`, `SubtleActionPillStyle`.
  - `ModernToggleSwitch` (`ToggleButton` subclass): `IsChecked` (two-way), smooth `160ms` thumb translation, `#4F7CFF` checked / `#2A2C36` unchecked.
  - `SegmentedControl` (`Control` subclass): `ItemsSource` / `SelectedIndex` / `SelectedValue` (`IList<SegmentOption>` with `Label`, `Value`), animated or crisp active pill `#262836` on `#15151B` track.
  - `NotchChrome`: `Shape` (`IslandShape`), `CreateClipGeometry()` returning frozen `Geometry` matching current `Width`, `Height`, `CornerRadius`, `EarRadius`, `Shape`; renders open-top rim in `Notch` mode and full 4-sided rounded rectangle with rim in `Pill` mode.
  - `SpectrumBars`: `BarColors` (`IReadOnlyList<Color>?`), smooth color transition toward target colors (~`250ms` lerp) and fallback to `BarBrush`.

- [ ] **Step 1: Update `DesignTokens.xaml`, `LucideIcons.xaml`, and `Styles.xaml`**

  - Add all Obsidian elevation and semantic status tokens from Spec §6.1 while keeping existing keys (`NotchBgBrush`, `CardBgBrush`, `AccentGreenBrush`, `AccentBlueBrush`, `AccentAmberBrush`, `AccentRedBrush`, etc.) intact so views don't break mid-migration.
  - Add new Lucide 24×24 `StreamGeometry` icons (`IconBookmark`, `IconLyrics`, `IconTransfer`, `IconInfo`, `IconLogOut`, `IconChevronDown`, `IconSliders`).
  - Add dark WPF templates in `Styles.xaml` for `ComboBox` (including dark `Popup` + `ComboBoxItem` hover/selection), `Slider` (thin `#262632` track, `#4F7CFF` fill/thumb), `TextBox`, `PasswordBox`, and thin dark `ScrollBar` (`6px` thumb).

- [ ] **Step 2: Create `ModernToggleSwitch.cs` and `SegmentedControl.cs`**

  - `ModernToggleSwitch`: `38 × 21 DIP` pill track, `15 × 15 DIP` white thumb (`Margin 3`), animates `TranslateTransform.X` (`0 ↔ 17`) in `150ms` CubicEaseOut on `Checked`/`Unchecked`, updates background between `#4F7CFF` and `#2A2C36`, `Cursor = Hand`.
  - `SegmentedControl`: binds `Options` (`IReadOnlyList<SegmentOption>`) and `SelectedValue` (TwoWay `DependencyProperty`); renders pill container `#14141A` (`CornerRadius = 9`) with equal-width segment buttons where selected item has `#262836` pill background and `#F4F4F7` SemiBold text.

- [ ] **Step 3: Upgrade `NotchChrome.cs` and `SpectrumBars.cs`**

  - `NotchChrome.cs`: add `ShapeProperty` (`IslandShape`, default `Notch`); add public `Geometry CreateClipGeometry(double width, double height)` (and parameterless overload using `ActualWidth`/`ActualHeight`); in `Pill` mode draw rounded rect with radius `Math.Min(CornerRadius, Math.Min(w, h) / 2.0)` and 4-sided stroke; in `Notch` mode draw existing concave ears + open-top 3-sided stroke.
  - `SpectrumBars.cs`: add `BarColorsProperty` (`IReadOnlyList<Color>?`); when `BarColors` is set, paint bar `i` with a smoothly lerped brush per bar (clamped to `BarColors.Count - 1`); default `Levels` length to 4 (`{ 0.22f, 0.55f, 0.72f, 0.35f }`).

- [ ] **Step 4: Build and run tests to verify zero regressions**

  Run: `dotnet build src/FloatingIsland.App/FloatingIsland.App.csproj -v minimal; dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj -v minimal`
  Expected: Build succeeds with 0 errors; all tests PASS.

- [ ] **Step 5: Commit Task 4**

  Run:
  ```powershell
  git add src/FloatingIsland.App/Theme/ src/FloatingIsland.App/Controls/ModernToggleSwitch.cs src/FloatingIsland.App/Controls/SegmentedControl.cs src/FloatingIsland.App/Controls/NotchChrome.cs src/FloatingIsland.App/Controls/SpectrumBars.cs
  git commit -m "feat(ui): add Obsidian tokens, dark WPF templates, ModernToggleSwitch, SegmentedControl, and Pill-capable NotchChrome"
  ```

---

### Task 5: Fixed-Canvas `NotchWindow`, Fluid Spring Morph, P1/P2/P3 Outer Pill & Copy Toast

**Files:**
- Modify: `src/FloatingIsland.App/Services/WpfClipboardMonitor.cs`
- Modify: `src/FloatingIsland.App/ViewModels/NotchViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`
- Modify: `src/FloatingIsland.App/Views/IncomingPopupWindow.xaml`
- Modify: `src/FloatingIsland.App/Views/IncomingPopupWindow.xaml.cs` *(if anchor math needs updating)*

**Interfaces:**
- Consumes: `IslandPointerTracker` (Task 2), `OuterPillModeResolver`, `NotchDisplayMode.MakeRoom`, `NotchVisualState.AutoHidden` (Task 1), `NotchChrome.CreateClipGeometry`, `SpectrumBars.BarColors` (Task 4)
- Produces:
  - `WpfClipboardMonitor.ItemCaptured` event: `event Action<ClipboardToastPayload>? ItemCaptured` (`ClipboardToastPayload(string Title, string Subtitle)` — e.g. `("Đã copy", "Văn bản · 13 ký tự")`, `("Đã copy", "Ảnh · 1920 × 1080")`, `("Đã copy", "3 tệp")`)
  - `NotchTabKind`: `{ Now, Clipboard, FileTray, Notes, LocalSend, Screenshot, Record }`
  - `NotchViewModel`:
    - `OuterPillMode ActiveOuterMode`
    - `bool HasActiveToast`, `string ToastTitle`, `string ToastSubtitle`, `string ToastIconKind`
    - `bool IsPopupOpen` (collapse lock for context menus / pickers)
    - `void ShowTransientToast(string title, string subtitle, string iconKind = "Copy", TimeSpan? duration = null)` (default `1.8s`, cancels/replaces prior timer)
  - `NotchWindow`: fixed `700 × 460 DIP` canvas, `WM_NCHITTEST` pass-through, `25ms` pointer polling via `IslandPointerTracker`, zero `SetWindowPos` during animation, `ShadowLayer` separated from clipped `ContentHost`.

- [ ] **Step 1: Emit `ItemCaptured` from `WpfClipboardMonitor.cs`**

  - Add `public sealed record ClipboardToastPayload(string Title, string Subtitle);` and `public event Action<ClipboardToastPayload>? ItemCaptured;`.
  - After `_store.AddText`, `_store.AddImage`, `_store.AddFiles` succeed (only when store actually added an entry and wasn't suppressed):
    - Text: `("Đã copy", $"Văn bản · {text.Length} ký tự")`
    - Image: `("Đã copy", $"Ảnh · {image.PixelWidth} × {image.PixelHeight}")`
    - Files: `("Đã copy", paths.Count == 1 ? Path.GetFileName(paths[0]) : $"{paths.Count} tệp")`
  - Fire `ItemCaptured?.Invoke(...)` cleanly on the dispatcher.

- [ ] **Step 2: Upgrade `NotchViewModel.cs`**

  - Add `NotchTabKind.FileTray` to `NotchTabKind`.
  - Update `NotchStateMachine` initialization to default `300ms`.
  - Add transient toast properties (`HasActiveToast`, `ToastTitle`, `ToastSubtitle`, `ToastIconKind`, `_toastExpiresAtUtc`) and `ShowTransientToast(string title, string subtitle, string iconKind = "Copy", TimeSpan? duration = null)`.
  - Add `OuterPillMode ActiveOuterMode` updated inside `EvaluateState()` via `OuterPillModeResolver.Resolve(NowTab.IsPlaying, HasActiveToast, NowTab.HasWorkingAgent, LocalSendTab.IsSending)`.
  - Add `IsPopupOpen` property so child tabs with `ContextMenu` can lock the Island open.
  - Pass `HasTransientToast: HasActiveToast` into `NotchEnvironmentSnapshot`.

- [ ] **Step 3: Rewrite `NotchWindow.xaml` and `NotchWindow.xaml.cs` on Fixed-Canvas Architecture**

  - **Window:** Fixed `Width="700" Height="460"`, `AllowsTransparency="True"`, `Background="Transparent"`, `Topmost="True"`, `ShowInTaskbar="False"`, `ShowActivated="False"`, `AllowDrop="True"`. **Remove** `MouseEnter` / `MouseLeave` handlers from `<Window>`.
  - **Visual Tree (inside `RootCanvas` / `Grid`):**
    1. `TopDragCatchStrip`: `Border` `Width="220" Height="3" Background="#01000000" HorizontalAlignment="Center" VerticalAlignment="Top"` (receives `DragEnter` even in `AutoHidden`; `IsHitTestVisible` disabled when `IsWindowMovingOrResizing`).
    2. `IslandContainer` (`HorizontalAlignment="Center"`, `VerticalAlignment="Top"`, positioned vertically via `TranslateTransform` bound to animated `TopOffset`):
       - **Layer 1 (`ShadowLayer`):** `NotchChrome` with `Fill="#0C0C0F"` and subtle `DropShadowEffect` (`BlurRadius="22" ShadowDepth="6" Opacity="0.42"`), opacity animated (visible in `Pill` mode and `Expanded`/`DropToSend`, `0` in `AutoHidden`/`UltraThinStrip`).
       - **Layer 2 (`Chrome`):** `NotchChrome` (`Fill="{StaticResource NotchBgBrush}"`, `BorderBrush="{StaticResource ShellRimBrush}"`, `Shape` synced to `_settings.IslandShape`).
       - **Layer 3 (`ContentHost`):** `Grid` clipped by `Chrome.CreateClipGeometry(w, h)` updated each animation frame, holding:
         - `UltraThinView` (compact status dot for legacy `AutoSlim`)
         - `FullPillView` (switches cleanly by `ActiveOuterMode`: **P1 Media** `[AlbumArt 20×20 bo 5px] + [Title Bold] + [Artist Muted] + [4-bar adaptive SpectrumBars]`; **P2 Toast** `[#22222A circle + Copy/Check icon] + [ToastTitle Bold] + [ToastSubtitle Muted]`; **P3 Working/Sending/Clock**)
         - `ExpandedView` (with `ContentOpacity` + `ContentTranslateY` spring transform):
           - Top `44 DIP` static nav bar: left capsule `#15151B` (`Now`, `Clipboard`, `File Tray`, `Notes` — active pill shows `[Icon + Label]`, inactive tabs static `30×30` icons with tooltips); right circular `28×28` icons (`LocalSend` with green online dot when `Peers.Count > 0`, `Chụp`, `Quay`, `Cài đặt`).
           - `TabContentHost` filling row 1.
         - `DropToSendView` (wired to receive external drags; detailed card styling completed in Task 7).
  - **Code-behind (`NotchWindow.xaml.cs`):**
    - `HwndSource.AddHook` for `WM_NCHITTEST`: call `IslandPointerTracker.ScreenPixelsToCanvasDip` + `IsPointInteractive`; return `(IntPtr)WindowActivationHelper.HtTransparent` when outside shell & drag strip.
    - `25ms` `DispatcherTimer` polling `WindowActivationHelper.TryGetCursorScreenPosition` → `IslandPointerTracker.Evaluate(...)` with `IsKeepOpenLocked: IsKeyboardFocusWithin || _viewModel.IsPopupOpen || IsInternalDragActive` → updates `_viewModel.IsPointerInsideNotch` and calls `EvaluateState()` / `ApplyVisualState(...)`.
    - `SpringAnimator` channels: `Width`, `Height`, `TopOffset`, `Corner`, `Ear`, `ShellOpacity` (`380, 30`) and `ContentOpacity`, `ContentTranslateY` (`460, 36`). **Zero `Window.Width`/`Height` or `SetWindowPos` calls inside callbacks!**
    - Dynamic target dimensions matching Spec §5.4 (`IslandScale` multiplied ONLY on resting states `AutoHidden`, `UltraThinStrip`, `FullPill`; `100%` on `Expanded` and `DropToSend`; adaptive width for P1 Media & P2 Toast; adaptive height for `Expanded` per active tab and `NowTab.HasMedia` / `HasAgentSessions`).
    - Handle `PreviewKeyDown` for `Key.Escape` to collapse smoothly.
    - `GetNotchAnchorPixels()` returns `(centerXPx, bottomPx, scale)` computed from `monitorTop + Math.Max(12, TopOffset + Chrome.Height) * scale` so `IncomingPopupWindow` anchors accurately in `Notch`, `Pill`, and `AutoHidden`.
    - Wire `_clipboardMonitor.ItemCaptured` → if `_settings.ShowCopyToastOnIsland`, call `_viewModel.ShowTransientToast(payload.Title, payload.Subtitle, "Copy")`.

- [ ] **Step 4: Polish `IncomingPopupWindow.xaml` to match Obsidian tokens & separate shadow layer**

  - Move shadow onto a sibling background `Border` behind text content so ClearType stays crisp; update border/surface brushes to `NotchBgBrush`, `ShellRimBrush`, `CardBgBrush`, `AccentPrimaryBrush` / `DoneFgBrush`.

- [ ] **Step 5: Build and run tests**

  Run: `dotnet build src/FloatingIsland.App/FloatingIsland.App.csproj -v minimal; dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj -v minimal`
  Expected: Build succeeds with 0 errors; all tests PASS.

- [ ] **Step 6: Commit Task 5**

  Run:
  ```powershell
  git add src/FloatingIsland.App/Services/WpfClipboardMonitor.cs src/FloatingIsland.App/ViewModels/NotchViewModel.cs src/FloatingIsland.App/Views/NotchWindow.xaml src/FloatingIsland.App/Views/NotchWindow.xaml.cs src/FloatingIsland.App/Views/IncomingPopupWindow.xaml src/FloatingIsland.App/Views/IncomingPopupWindow.xaml.cs
  git commit -m "feat(notch): migrate NotchWindow to Fixed-Canvas with WM_NCHITTEST, cursor hysteresis, Pill shape, and 3-tier outer display"
  ```

---

### Task 6: Tab `Now` Redesign (Media + Synced Lyrics 2-Column & Spacious AI Sessions)

**Files:**
- Modify: `src/FloatingIsland.App/ViewModels/NowTabViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/Tabs/NowTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/Tabs/NowTabView.xaml.cs`

**Interfaces:**
- Consumes: `AlbumPaletteExtractor`, `LrcParser`, `SyncedLyricsService`, `LyricLine`, `MediaTrackInfo.AlbumTitle`, `MediaTrackInfo.TimelineLastUpdatedUtc` (Task 3), `SpectrumBars.BarColors` (Task 4)
- Produces:
  - `NowTabViewModel` new observable properties:
    - `string MediaSubtitle` (`"Artist — Album · App"` or `"Artist · App"`)
    - `string MediaArtistShort` (for outer P1 pill, empty when no artist)
    - `bool HasMediaArtist`
    - `string ElapsedTimeText`, `string DurationTimeText` (`"1:04"`, `"3:28"`)
    - `IReadOnlyList<Color> AdaptiveSpectrumColors`
    - `ObservableCollection<LyricLineViewModel> LyricLines` (`Text`, `IsActive`)
    - `int ActiveLyricIndex`, `bool HasSyncedLyrics`, `bool HasPlainLyrics`, `string PlainLyricsText`, `string LyricsStatusText`
    - `event Action<AgentSessionInfo>? AgentSessionCompleted` (lets `App` / `NotchViewModel` trigger P2 `"AI xong"` toast)
    - `event Action? LayoutHeightHintChanged` (notifies `NotchWindow` when `HasMedia` or `HasAgentSessions` changes so height morphs smoothly)

- [ ] **Step 1: Upgrade `NowTabViewModel.cs` with timeline interpolation, album palette extraction, and synced lyrics**

  - Inject optional `SyncedLyricsService? lyricsService = null` into `NowTabViewModel`.
  - On `OnTrackChanged(MediaTrackInfo track)`:
    - Update `HasMedia`, `IsPlaying`, `MediaTitle`, `MediaArtist`, `MediaSubtitle`, `HasMediaArtist`, `AlbumArt`.
    - When thumbnail bytes change (hash check to avoid redundant work) and `_settings.AdaptiveSpectrumColors`: decode bitmap to `FormatConvertedBitmap(..., PixelFormats.Bgra32)`, copy BGRA bytes, run `AlbumPaletteExtractor.ExtractFourBarGradient`, convert to `IReadOnlyList<Color>` on UI thread; otherwise use fallback accent colors.
    - When `(Title, Artist)` changes: cancel previous `_lyricsCts`, clear `LyricLines`, set `LyricsStatusText = "Đang tìm lời bài hát..."`, and fire `Task.Run` calling `_lyricsService.GetLyricsAsync(track.Title, track.Artist, track.Duration, ct)` → populate `LyricLines` / `PlainLyricsText` / `LyricsStatusText = "Chưa có lời bài hát"`.
    - Raise `LayoutHeightHintChanged` whenever `HasMedia` flips.
  - Add a `100ms` `DispatcherTimer` active ONLY while `IsPlaying && HasMedia` (zero idle CPU!):
    - Compute `interpolated = Clamp(track.Position + (DateTimeOffset.UtcNow - track.TimelineLastUpdatedUtc), TimeSpan.Zero, track.Duration)`.
    - Update `ElapsedTimeText`, `DurationTimeText`, `MediaProgressPercent`.
    - Call `LrcParser.FindActiveIndex(_rawLyricLines, interpolated)` → when index changes, flip `IsActive` on old/new `LyricLineViewModel` and update `ActiveLyricIndex`.

- [ ] **Step 2: Redesign `NowTabView.xaml` and `NowTabView.xaml.cs`**

  - **`HasMedia == true` panel (Spec §6.3 Case 1):**
    - 2-column grid (`216 DIP` | `14 DIP` gap | `*`):
      - Left: `44×44` rounded-8 album art + Title (Bold `#F4F4F7`, ellipsis) + `MediaSubtitle` (Muted `#9A9AA8`, clickable to focus source app); thin `3px` progress bar + tabular `ElapsedTimeText` / `DurationTimeText`; centered controls with `Prev`, prominent **`34×34` white circular `Play/Pause` button** (`#F4F4F7` bg, `#0C0C0F` icon), `Next`.
      - Right: header `≡ Lyrics` + `ScrollViewer` (hidden scrollbar, vertical `OpacityMask` gradient fading top 18% and bottom 18% to transparent) displaying `LyricLines` where `IsActive == true` is `#FFFFFF SemiBold 12px` and inactive lines are `#6E6E7D 11.5px`. In `NowTabView.xaml.cs`, listen to `ActiveLyricIndex` changes and smoothly scroll the active `FrameworkElement` to vertical center of the `ScrollViewer`. If no lyrics and `HasAgentSessions == true`, show the AI Sessions list in the right column; otherwise show quiet `LyricsStatusText`.
    - Bottom compact AI Sessions strip (visible when `HasMedia && HasAgentSessions && HasSyncedLyrics`) so AI status stays 1-click accessible even while lyrics are open.
  - **`HasMedia == false` panel (Spec §6.3 Case 2):**
    - Top `36px` quiet bar: tabular `ClockTime · ClockDate` on left, green/amber dot + `LocalSendStatusText` on right.
    - Spacious full-width `AI sessions` list (`Working` badge `#252A4A`/`#93A3FF`, `Done` badge `#132E20`/`#4ADE80`, agent icon badge, workspace bold, IDE subtitle, elapsed time, click focuses window, footer hint `"Nhấn vào phiên để chuyển tới cửa sổ."`).

- [ ] **Step 3: Build and run tests**

  Run: `dotnet build src/FloatingIsland.App/FloatingIsland.App.csproj -v minimal; dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj -v minimal`
  Expected: Build succeeds with 0 errors; all tests PASS.

- [ ] **Step 4: Commit Task 6**

  Run:
  ```powershell
  git add src/FloatingIsland.App/ViewModels/NowTabViewModel.cs src/FloatingIsland.App/Views/Tabs/NowTabView.xaml src/FloatingIsland.App/Views/Tabs/NowTabView.xaml.cs
  git commit -m "feat(ui): redesign Now tab with Apple-style Media + Synced Lyrics 2-column layout and adaptive spectrum"
  ```

---

### Task 7: Unified 2-Pane Tabs (`Clipboard`, `File Tray`, `Notes`), `LocalSend`, & `Drop-to-Send`

**Files:**
- Modify: `src/FloatingIsland.App/ViewModels/LocalSendTabViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/Tabs/ClipboardTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/Tabs/ClipboardTabView.xaml.cs`
- Create: `src/FloatingIsland.App/Views/Tabs/FileTrayTabView.xaml`
- Create: `src/FloatingIsland.App/Views/Tabs/FileTrayTabView.xaml.cs`
- Modify: `src/FloatingIsland.App/Views/Tabs/NotesTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/Tabs/NotesTabView.xaml.cs`
- Modify: `src/FloatingIsland.App/Views/Tabs/LocalSendTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/Tabs/LocalSendTabView.xaml.cs`
- Modify: `src/FloatingIsland.App/Views/Tabs/ComingSoonTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml` (DropToSendView tiles + wire `FileTrayTabView`)
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`

**Interfaces:**
- Consumes: `NotchTabKind.FileTray`, `NotchViewModel.IsPopupOpen`, `NotchViewModel.ShowTransientToast` (Task 5), Obsidian styles & `DashedBorderBrush` (Task 4)
- Produces:
  - `LocalSendTabViewModel`:
    - `LocalSendPeer? SelectedPeer` (auto-selected when `Peers.Count == 1`, cleared if selected peer leaves)
    - `bool HasPeers`, `int TrayItemCount`, `string TraySummaryText`
    - `SendQuickTextCommand`, `BrowseAndSendFilesCommand`, `SendAllTrayCommand` (use `SelectedPeer`; if `null` and `Peers.Count >= 2`, raise `PeerPickerRequested` event with callback action)
    - `event Action<string, string>? TransferCompletedToast` (triggers P2 `"Đã gửi"` toast on completion)
  - `FileTrayTabView` (`DataContext = LocalSendTabViewModel`) with `InternalDragStateChanged` and `PopupMenuStateChanged` events.

- [ ] **Step 1: Add `SelectedPeer`, tray helpers, and completion toast event to `LocalSendTabViewModel.cs`**

  - Add `[ObservableProperty] private LocalSendPeer? _selectedPeer;`.
  - In `RefreshPeers()`: preserve `SelectedPeer` by fingerprint if still present; if `Peers.Count == 1`, auto-assign `SelectedPeer = Peers[0]`.
  - Add `AddFilesViaDialogCommand` (for the dashed `+ Thêm tệp` card in `FileTrayTabView`), `SendAllTrayCommand`, `SendQuickTextCommand`, `BrowseAndSendFilesCommand`, and `event Action<Action<LocalSendPeer>>? PeerPickerRequested` so views can pop a dark `ContextMenu` when `SelectedPeer == null && Peers.Count >= 2`.
  - Fire `TransferCompletedToast` when a send finishes cleanly.

- [ ] **Step 2: Redesign `ClipboardTabView.xaml` & `.xaml.cs` (2-pane CiiBoard pattern)**

  - Left `132 DIP` sidebar (`SidebarBgBrush`, rounded-10): `"Thư mục"` header + `+` button (inline dark input when adding) + vertical folder list (`All`, `Pinned`, custom folders) with right-aligned item counts + bottom storage mode caption (`RAM` / `Ổ đĩa`).
  - Right canvas: top compact row (`Search` input + `Pause` toggle + `"Xóa"` subtle text button) + flat `#1A1A21` rounded-10 cards (`Hover: #22222B`, no heavy outer border), `44×32` image thumbnails, and **hover-revealed** (`Opacity 0 → 1`) row action buttons (`Pin`, `LocalSend`, `Xóa`).
  - Wire `ContextMenu.Opened` / `Closed` to notify `PopupMenuStateChanged` so `NotchViewModel.IsPopupOpen` locks the Island open.

- [ ] **Step 3: Create `FileTrayTabView.xaml` & `.xaml.cs` (Promoted First-Class Tab)**

  - Left `132 DIP` sidebar: `"File Tray"` header, item count (`TraySummaryText`), primary pill button **`Gửi tất cả`** (`SendAllTrayCommand`), subtle **`Xóa khay`** button, quiet note `"Không nhân bản tệp gốc"`.
  - Right canvas (`AllowDrop="True"`): `WrapPanel` of draggable file tiles (`118 × 82 DIP`, `#1A1A21`, file type icon, filename ellipsis, hover remove `×`, `PreviewMouseLeftButtonDown` / `MouseMove` drag-out raising `InternalDragStateChanged`) + a dashed **`+ Thêm tệp hoặc thả vào đây`** card (`StrokeDashArray="4 3"`, `AddFilesViaDialogCommand`).
  - Wire `PeerPickerRequested` to a dark `ContextMenu` listing `Peers` (locking `IsPopupOpen` while open).

- [ ] **Step 4: Redesign `NotesTabView.xaml`, `LocalSendTabView.xaml`, `ComingSoonTabView.xaml`, and `DropToSendView`**

  - `NotesTabView.xaml`: `132 DIP` clean note list sidebar (`SidebarBgBrush`, active `#262836`, no loud blue outline) | borderless right editor (title + body + subtle bottom `"Đã lưu tự động"` + `Copy / LocalSend / Pin / Xóa` icons); empty state shows centered dashed `+ Ghi chú mới` card.
  - `LocalSendTabView.xaml`: focused single-pane transfer workspace — top LAN status bar + refresh icon; quick-send bar (`DarkTextBoxStyle` + `Gửi chữ` + `Chọn tệp`); selectable LAN device cards (click card sets `SelectedPeer`, highlighted with `#262836`, per-row `Khay` / `Thư mục` / `Gửi tệp` pills); active transfer progress footer.
  - `ComingSoonTabView.xaml`: sleek Obsidian centered card matching the new visual tokens.
  - `DropToSendView` in `NotchWindow.xaml` & `.xaml.cs`: large tactile dashed/filled drop tiles (`File Tray` + each online LAN peer, `132 × 106 DIP`) with `DragEnter`/`DragLeave` visual highlight (`DashedHoverBrush` `#60A5FA` + `#22222B` bg); instantiate and wire `_fileTrayTabView` in `NotchWindow.xaml.cs`.

- [ ] **Step 5: Build and run tests**

  Run: `dotnet build src/FloatingIsland.App/FloatingIsland.App.csproj -v minimal; dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj -v minimal`
  Expected: Build succeeds with 0 errors; all tests PASS.

- [ ] **Step 6: Commit Task 7**

  Run:
  ```powershell
  git add src/FloatingIsland.App/ViewModels/LocalSendTabViewModel.cs src/FloatingIsland.App/Views/Tabs/ src/FloatingIsland.App/Views/NotchWindow.xaml src/FloatingIsland.App/Views/NotchWindow.xaml.cs
  git commit -m "feat(ui): redesign Clipboard, Notes, LocalSend, Drop-to-Send and promote File Tray to unified 2-pane tabs"
  ```

---

### Task 8: Modern `SettingsWindow` Redesign (Sidebar, Live Preview, Custom Controls, Live Apply) & `App.xaml.cs` Wiring

**Files:**
- Modify: `src/FloatingIsland.App/ViewModels/SettingsViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/SettingsWindow.xaml`
- Modify: `src/FloatingIsland.App/Views/SettingsWindow.xaml.cs`
- Modify: `src/FloatingIsland.App/App.xaml.cs`

**Interfaces:**
- Consumes: `ModernToggleSwitch`, `SegmentedControl`, `NotchChrome`, `DarkComboBoxStyle`, `DarkSliderStyle`, `DarkTextBoxStyle`, `DarkPasswordBoxStyle` (Task 4), `WindowActivationHelper.ApplyDarkTitleBar` (Task 2), `SyncedLyricsService` (Task 3), `NotchViewModel.ShowTransientToast` (Task 5)
- Produces:
  - `SettingsViewModel`:
    - `SettingsSection { DynamicIsland, LocalSend, Clipboard, AiAgents, Telegram, About }`
    - Observable visual properties with live apply + `250ms` debounced disk save: `SelectedIslandShape`, `IslandScale`, `SelectedDisplayMode`, `HideOnExclusiveFullscreen`, `ShowCopyToastOnIsland`, `LyricsSyncEnabled`, `AdaptiveSpectrumColors`, `Use24HourClock`, `ShowClockSeconds`, `AnimationSpeed`, `SelectedMonitorDeviceName`
    - `event Action? VisualSettingsChanged` (immediate refresh on `NotchWindow` without restarting LocalSend server)
    - `event Action? ExitApplicationRequested`

- [ ] **Step 1: Upgrade `SettingsViewModel.cs` for sidebar navigation and live visual settings**

  - Add `SettingsSection` enum and `[ObservableProperty] private SettingsSection _activeSection = SettingsSection.DynamicIsland;` + `SelectSectionCommand`.
  - Add visual properties (`SelectedIslandShape`, `IslandScale`, `SelectedDisplayMode`, `ShowCopyToastOnIsland`, `LyricsSyncEnabled`, `AdaptiveSpectrumColors`) and segment option lists (`ShapeOptions`: `Pill | Notch`, `DisplayModeOptions`: `Make room | Auto-Slim | Luôn hiện`).
  - Whenever any visual property changes (after initial load), immediately copy visual properties onto `_settings`, invoke `VisualSettingsChanged?.Invoke()`, and schedule a `250ms` debounced `_settingsStore.Save(_settings)` so dragging `IslandScale` or toggling `Pill | Notch` feels instant without disk thrashing.
  - Keep `SaveAndApplyCommand` for network / hooks / clipboard / Telegram changes (LocalSend port/alias/enable, hooks install/uninstall, DPAPI token).
  - Add `ExitApplicationCommand` raising `ExitApplicationRequested`.

- [ ] **Step 2: Redesign `SettingsWindow.xaml` and `SettingsWindow.xaml.cs`**

  - Window: `840 × 620`, `Background="#0B0C10"`, call `WindowActivationHelper.ApplyDarkTitleBar(hwnd)` in `OnSourceInitialized`.
  - Left `200 DIP` sidebar (`#0E0F14`, right hairline `#12FFFFFF`):
    - App header (`FloatingIsland` + `"100% cục bộ · LAN"`).
    - 6 nav items with Lucide icons (`Dynamic Island`, `LocalSend (LAN)`, `Clipboard`, `AI Agents`, `Telegram`, `Giới thiệu`), active item `#1D1F2A` pill + `#F4F4F7` text.
    - Bottom pinned `Thoát FloatingIsland` button + muted caption `"Đóng cửa sổ vẫn chạy dưới khay hệ thống."`.
  - Right scrollable content area (`Padding="28,22"`):
    - **`Dynamic Island` page:**
      - Top **Live Preview Card**: rounded-16 soft light-gradient backdrop (`#F2F5FA → #E4EBF7`) containing a centered miniature `NotchChrome` reflecting `SelectedIslandShape` (`Notch` flush at top edge vs `Pill` floating inside with soft shadow) and scaled by `IslandScale`, showing mock album art + `"Ca Khúc Cuối"` + 4-bar colorful spectrum!
      - Grouped Obsidian cards (`#13141B`, corner `14`, internal dividers `#10FFFFFF`) with **`SegmentedControl`** (`Pill | Notch`, `Make room | Auto-Slim | Luôn hiện`), **`DarkSliderStyle`** (`IslandScale` `70%–100%`, `AnimationSpeed`), **`ModernToggleSwitch`** (Make room / Fullscreen hide / Copy toast / Synced lyrics LRCLIB / Adaptive spectrum / 24h clock / Seconds), and **`DarkComboBoxStyle`** (Monitor selector).
    - **`LocalSend (LAN)`, `Clipboard`, `AI Agents`, `Telegram`, `Giới thiệu` pages:** clean grouped cards using `ModernToggleSwitch`, `DarkTextBoxStyle`, `DarkPasswordBoxStyle`, status banners, and section `Lưu & Áp dụng` pill button.
  - Dispose debounce timer cleanly in `OnClosed`.

- [ ] **Step 3: Wire everything together in `App.xaml.cs`**

  - Instantiate `SyncedLyricsService(_settings)` and pass into `NowTabViewModel`.
  - Subscribe `nowVm.AgentSessionCompleted` → show P2 toast (`"AI đã xong"`, workspace name, `"Check"`).
  - Subscribe `localSendVm.TransferCompletedToast` → show P2 toast (`title`, `subtitle`, `"Check"`).
  - Subscribe `settingsVm.VisualSettingsChanged` → `_notchWindow.RefreshSettings()` & `_windowStateDetector.UpdateTargetMonitor(...)`.
  - Subscribe `settingsVm.ExitApplicationRequested` → `Shutdown()`.

- [ ] **Step 4: Build and run tests**

  Run: `dotnet build src/FloatingIsland.App/FloatingIsland.App.csproj -v minimal; dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj -v minimal`
  Expected: Build succeeds with 0 errors; all tests PASS.

- [ ] **Step 5: Commit Task 8**

  Run:
  ```powershell
  git add src/FloatingIsland.App/ViewModels/SettingsViewModel.cs src/FloatingIsland.App/Views/SettingsWindow.xaml src/FloatingIsland.App/Views/SettingsWindow.xaml.cs src/FloatingIsland.App/App.xaml.cs
  git commit -m "feat(settings): redesign SettingsWindow with sidebar, Live Island Preview, custom controls, and live apply"
  ```

---

### Task 9: Cleanup & Full Verification Gate

**Files:**
- Remove (if unreferenced): `src/FloatingIsland.App/Controls/ExpandingPillButton.cs`

- [ ] **Step 1: Verify no stale references to `ExpandingPillButton` and remove it cleanly**

  Run: `Select-String -Path src\FloatingIsland.App\**\* -Pattern "ExpandingPillButton"`
  If zero references remain outside `ExpandingPillButton.cs`, delete `src/FloatingIsland.App/Controls/ExpandingPillButton.cs`.

- [ ] **Step 2: Run full solution build & test suite**

  Run:
  ```powershell
  dotnet build FloatingIsland.sln -c Debug -v minimal
  dotnet test FloatingIsland.sln -c Debug --no-build --verbosity normal
  ```
  Expected: 0 build errors, all unit tests PASS (`SettingsStoreTests`, `NotchStateMachineTests`, `OuterPillModeResolverTests`, `IslandPointerTrackerTests`, `AlbumPaletteExtractorTests`, `LrcParserTests`, `SyncedLyricsServiceTests`, and all existing Stage 1/2 tests).

- [ ] **Step 3: Verify anti-goal invariants via static search**

  Run:
  ```powershell
  Select-String -Path src\FloatingIsland.App\Views\NotchWindow.xaml.cs -Pattern "SetWindowPos|Window_MouseEnter|Window_MouseLeave"
  Select-String -Path src\FloatingIsland.App\Views\SettingsWindow.xaml -Pattern "<CheckBox"
  ```
  Expected:
  - `NotchWindow.xaml.cs`: zero `Window_MouseEnter` / `Window_MouseLeave`; `RepositionCenteredOnMonitor` / `SetWindowPositionPixels` only called on init/display/settings change (never inside `_animator.Register`).
  - `SettingsWindow.xaml`: zero raw `<CheckBox` elements.

- [ ] **Step 4: Commit cleanup**

  Run:
  ```powershell
  git add -A src/FloatingIsland.App/Controls/ExpandingPillButton.cs
  git commit -m "chore(ui): remove obsolete ExpandingPillButton after UI/UX overhaul"
  ```
