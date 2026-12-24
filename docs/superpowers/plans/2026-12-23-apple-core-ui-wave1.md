# FloatingIsland Wave 1 — Apple Core UI Overhaul Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Implement Wave 1 of FloatingIsland's Apple HIG redesign: remove Capture annotation, eliminate Tab Bar horizontal shift, ship 3 live-switchable Apple Dark Material themes, upgrade Agent hooks/pill/approval flow, and redesign `Now`, `LocalSend`, `Clipboard`, `File Tray`, and `Notes` with concise Apple English microcopy.

**Architecture:** Pure logic (`ThemePaletteBuilder`, display formatters, `AgentSessionStore`, `HookConfigManager`, `OuterPillModeResolver`, `TelegramNotifier`) lives in `FloatingIsland.Core` with xUnit TDD coverage in `FloatingIsland.Tests`. WPF Views/ViewModels in `FloatingIsland.App` are upgraded in place using `DynamicResource` + `IslandThemeService` for live dark material switching without window reloads or DWM Acrylic artifacts.

**Tech Stack:** C# 12, .NET 8 (`net8.0-windows10.0.19041.0`), WPF, CommunityToolkit.Mvvm, xUnit, Inno Setup 6 (`scripts/build-release.ps1`).

**Spec:** `docs/superpowers/specs/2026-12-23-apple-core-ui-wave1-design.md`

---

## Global Constraints

- Windows WPF `.NET 8` (`net8.0-windows10.0.19041.0`); `NotchWindow` uses fixed `700 × 460` transparent canvas (`Expanded` width `620px`).
- `FloatingIsland.Tests` references `FloatingIsland.Core` and `FloatingIsland.Platform` (not `FloatingIsland.App`) — all unit-testable pure logic must live in `Core`.
- `MenuItem.Tag` holds domain objects across Tab Views — never overwrite `Tag` for UI metadata; use `MenuItemAssist`.
- `FloatingIsland.Hook` must remain a fail-open, non-blocking 1-way Named Pipe client (`FloatingIsland.Hooks`).
- All Island, collapsed pill, toast, and 5-tab UI strings use concise Apple English (Spec §4.10); `SettingsWindow` remains Vietnamese except theme preset labels (`Obsidian`, `Midnight Glass`, `Adaptive Tint`).
- No DWM Acrylic/Mica backdrop blur on `NotchWindow`; keep `SettingsWindow` backgrounds opaque (`A = 0xFF`) under `MidnightGlass`.
- Never kill a running `FloatingIsland.exe` without asking; finish with `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version 2.0.0` (per `AGENTS.md`).

---

## Review Focus

1. **Stale `settings.json` missing `Theme` field:** Loading a pre-Wave-1 `settings.json` must deserialize cleanly with `Theme == IslandTheme.Obsidian` (pinned in Task 1 `SettingsStoreTests`).
2. **`MidnightGlass` breaking `SettingsWindow` DWM caption:** `ThemePaletteBuilder.Build(IslandTheme.MidnightGlass)` must emit translucent `NotchBg` (`0xE0`) while keeping `SettingsBg`/`SettingsSidebar`/`SettingsCard` opaque (`0xFF`) (pinned in Task 1 `ThemePaletteBuilderTests`).
3. **Unknown/stream media duration showing `0:00`:** `IslandDisplayFormatters.FormatTrackDuration` must return `"--:--"` for `TimeSpan.Zero` or negative durations (pinned in Task 2 `IslandDisplayFormattersTests`).
4. **Dismissed running Agent re-appearing on next tool call or silently hiding a new approval request:** `AgentSessionStore.DismissSession` must suppress subsequent `Working` events for that turn, then automatically un-hide on `WaitingApproval` or after `Done -> Working` (pinned in Task 3 `AgentSessionAndHooksTests`).
5. **`WaitingApproval` spamming mislabeled `"Working"` Telegram alerts or disappearing behind playing music:** `TelegramNotifier` must return `false` for `WaitingApproval`, and `OuterPillModeResolver.Resolve(isMediaPlaying: true, ..., hasWaitingApprovalAgent: true)` must return `OuterPillMode.AgentWorking` (pinned in Task 3 `TelegramNotifierTests` & `OuterPillModeResolverTests`).

---

### Task 1: Core Theme Model & `ThemePaletteBuilder` (TDD)

**Files:**
- Modify: `src/FloatingIsland.Core/Config/AppSettings.cs`
- Create: `src/FloatingIsland.Core/Theme/ThemePaletteBuilder.cs`
- Create: `src/FloatingIsland.Tests/Theme/ThemePaletteBuilderTests.cs`
- Modify: `src/FloatingIsland.Tests/Config/SettingsStoreTests.cs`

**Interfaces:**
- Consumes: none.
- Produces:
  - `public enum IslandTheme { Obsidian, MidnightGlass, AdaptiveTint }`
  - `AppSettings.Theme` (`IslandTheme`, default `IslandTheme.Obsidian`)
  - `public readonly record struct ArgbColor(byte A, byte R, byte G, byte B)`
  - `public sealed record IslandThemePalette(ArgbColor NotchBg, ArgbColor ShellRim, ArgbColor SidebarBg, ArgbColor CardBg, ArgbColor MediaCardBg, ArgbColor CardHoverBg, ArgbColor CardSelectedBg, ArgbColor NavTrackBg, ArgbColor NavHoverBg, ArgbColor NavActiveBg, ArgbColor UtilityCircleBg, ArgbColor UtilityCircleHoverBg, ArgbColor InputBg, ArgbColor SettingsBg, ArgbColor SettingsSidebar, ArgbColor SettingsCard, ArgbColor Hairline)`
  - `ThemePaletteBuilder.Build(IslandTheme theme, ArgbColor? tintSource = null) -> IslandThemePalette`
  - `ThemePaletteBuilder.Blend(ArgbColor baseColor, ArgbColor tint, double ratio) -> ArgbColor`

- [ ] **Step 1: Write failing tests**
  - In `ThemePaletteBuilderTests.cs`:
    - `Obsidian_MatchesCanonicalBaseColors`: asserts `NotchBg == (0xFF,0x0C,0x0C,0x0F)`, `ShellRim == (0x14,0xFF,0xFF,0xFF)`, `SidebarBg == (0xFF,0x13,0x13,0x18)`, `CardBg == (0xFF,0x1A,0x1A,0x21)`, `CardHoverBg == (0xFF,0x22,0x22,0x2B)`, `CardSelectedBg == (0xFF,0x26,0x28,0x36)`, `Hairline == (0x12,0xFF,0xFF,0xFF)`.
    - `MidnightGlass_TranslucentIsland_OpaqueSettings`: asserts `NotchBg == (0xE0,0x12,0x12,0x1A)`, `ShellRim == (0x29,0xFF,0xFF,0xFF)`, `SidebarBg == (0xB8,0x18,0x18,0x22)`, `CardBg == (0xC4,0x1E,0x1E,0x28)`, `CardHoverBg == (0xCC,0x26,0x26,0x34)`, `CardSelectedBg == (0xD4,0x2A,0x2D,0x3E)`, `Hairline == (0x1C,0xFF,0xFF,0xFF)`, and `SettingsBg`/`SettingsSidebar`/`SettingsCard` all have `A == 0xFF` (`#FF12121A`, `#FF181822`, `#FF1E1E28`).
    - `AdaptiveTint_BlendsSurface7PercentAndRim18Percent`: passes `tint = (0xFF,0xFF,0x00,0x00)`, asserts `NotchBg` equals `Blend(Obsidian.NotchBg, tint, 0.07)` (preserving `A == 0xFF`) and `ShellRim` equals `Blend(Obsidian.ShellRim, tint, 0.18)`; also asserts `tintSource: null` falls back to `#4F7CFF` (`0xFF,0x4F,0x7C,0xFF`).
  - In `SettingsStoreTests.cs`:
    - `Load_LegacyJsonWithoutTheme_DefaultsToObsidian`: writes a JSON object without `Theme`, loads via `SettingsStore`, asserts `settings.Theme == IslandTheme.Obsidian`.

- [ ] **Step 2: Run tests to verify failure**
  - Run: `dotnet test g:\FloatingIsland\FloatingIsland.sln --filter "FullyQualifiedName~ThemePaletteBuilderTests|FullyQualifiedName~SettingsStoreTests" --nologo -v minimal`
  - Expected: FAIL (missing `IslandTheme` / `ThemePaletteBuilder`).

- [ ] **Step 3: Implement `IslandTheme`, `AppSettings.Theme`, and `ThemePaletteBuilder`**
  - Add `IslandTheme` enum and `public IslandTheme Theme { get; set; } = IslandTheme.Obsidian;` in `AppSettings.cs`.
  - Implement `ArgbColor`, `IslandThemePalette`, and `ThemePaletteBuilder` in `src/FloatingIsland.Core/Theme/ThemePaletteBuilder.cs` with exact ARGB values from Spec §4.3; `AdaptiveTint` blends `0.07` into `NotchBg`, `SidebarBg`, `CardBg`, `MediaCardBg`, `SettingsBg`, `SettingsSidebar`, `SettingsCard`, and `0.18` into `ShellRim` (keeping `Hairline`, `Nav*`, `Utility*`, `InputBg` from `Obsidian`).

- [ ] **Step 4: Run tests to verify pass**
  - Run: `dotnet test g:\FloatingIsland\FloatingIsland.sln --filter "FullyQualifiedName~ThemePaletteBuilderTests|FullyQualifiedName~SettingsStoreTests" --nologo -v minimal`
  - Expected: PASS.

- [ ] **Step 5: Commit**
  - `git add src/FloatingIsland.Core/Config/AppSettings.cs src/FloatingIsland.Core/Theme/ThemePaletteBuilder.cs src/FloatingIsland.Tests/Theme/ThemePaletteBuilderTests.cs src/FloatingIsland.Tests/Config/SettingsStoreTests.cs`
  - `git commit -m "feat(theme): add IslandTheme enum and ThemePaletteBuilder"`

---

### Task 2: Pure Display Formatters in `Core` (TDD)

**Files:**
- Create: `src/FloatingIsland.Core/Formatting/IslandDisplayFormatters.cs`
- Create: `src/FloatingIsland.Tests/Formatting/IslandDisplayFormattersTests.cs`

**Interfaces:**
- Consumes: none.
- Produces:
  - `IslandDisplayFormatters.FormatFileTraySummary(int fileCount, long totalBytes) -> string`
  - `IslandDisplayFormatters.FormatBytes(long bytes) -> string`
  - `IslandDisplayFormatters.FormatTrackDuration(TimeSpan duration) -> string`
  - `IslandDisplayFormatters.FormatNoteSidebarTimestamp(DateTimeOffset updatedAtLocal, DateTimeOffset nowLocal) -> string`
  - `IslandDisplayFormatters.FormatNoteSavedStatus(DateTimeOffset updatedAtLocal) -> string`

- [ ] **Step 1: Write failing tests**
  - In `IslandDisplayFormattersTests.cs`:
    - `FormatFileTraySummary`: `(0, 0) -> "0 files · 0 B"`, `(1, 2048) -> "1 file · 2.0 KB"`, `(3, 14_889_779) -> "3 files · 14.2 MB"`, `(2, 2_147_483_648L) -> "2 files · 2.00 GB"`.
    - `FormatTrackDuration`: `TimeSpan.Zero -> "--:--"`, `TimeSpan.FromSeconds(-5) -> "--:--"`, `TimeSpan.FromSeconds(225) -> "3:45"`, `TimeSpan.FromSeconds(3665) -> "1:01:05"`.
    - `FormatNoteSidebarTimestamp`: same local calendar day -> `"14:05"`; previous day -> `"22/12 09:30"`.
    - `FormatNoteSavedStatus`: returns `"Saved · 14:05"`.

- [ ] **Step 2: Run tests to verify failure**
  - Run: `dotnet test g:\FloatingIsland\FloatingIsland.sln --filter "FullyQualifiedName~IslandDisplayFormattersTests" --nologo -v minimal`
  - Expected: FAIL (`IslandDisplayFormatters` not defined).

- [ ] **Step 3: Implement `IslandDisplayFormatters`**
  - Static helper class in `FloatingIsland.Core.Formatting` implementing all 5 methods using `CultureInfo.InvariantCulture` for decimal numbers so formatting is deterministic across locales.

- [ ] **Step 4: Run tests to verify pass**
  - Run: `dotnet test g:\FloatingIsland\FloatingIsland.sln --filter "FullyQualifiedName~IslandDisplayFormattersTests" --nologo -v minimal`
  - Expected: PASS.

- [ ] **Step 5: Commit**
  - `git add src/FloatingIsland.Core/Formatting/IslandDisplayFormatters.cs src/FloatingIsland.Tests/Formatting/IslandDisplayFormattersTests.cs`
  - `git commit -m "feat(core): add IslandDisplayFormatters for Wave 1 tabs"`

---

### Task 3: Agent Hook Enrichment, `WaitingApproval`, `DismissSession`, `OuterPillModeResolver`, `HookConfigManager` & `TelegramNotifier` (TDD)

**Files:**
- Modify: `src/FloatingIsland.Core/Agents/AgentModels.cs`
- Modify: `src/FloatingIsland.Core/Agents/NamedPipeHookServer.cs`
- Modify: `src/FloatingIsland.Hook/Program.cs`
- Modify: `src/FloatingIsland.Core/Agents/AgentSessionStore.cs`
- Modify: `src/FloatingIsland.Core/Agents/HookConfigManager.cs`
- Modify: `src/FloatingIsland.Core/Notch/OuterPillModeResolver.cs`
- Modify: `src/FloatingIsland.Core/Telegram/TelegramNotifier.cs`
- Modify: `src/FloatingIsland.Tests/Agents/AgentSessionAndHooksTests.cs`
- Modify: `src/FloatingIsland.Tests/Notch/OuterPillModeResolverTests.cs`
- Modify: `src/FloatingIsland.Tests/Telegram/TelegramNotifierTests.cs`

**Interfaces:**
- Consumes: none.
- Produces:
  - `AgentSessionStatus.WaitingApproval`
  - `public sealed record AgentStepEntry(string Label, bool IsCompleted, DateTimeOffset TimestampUtc);`
  - `AgentHookEvent` optional trailing parameters: `string? ToolName = null, string? NotificationType = null, string? Message = null`
  - `AgentSessionInfo.RecentSteps` (`List<AgentStepEntry>`, capped at 5) and `AgentSessionInfo.CurrentActionLabel` (`string?`)
  - `AgentSessionStore.MapEventToStatus(string? eventName, string? notificationType = null) -> AgentSessionStatus`
  - `AgentSessionStore.DismissSession(AgentKind agent, string sessionId) -> void`
  - `AgentSessionStore.WaitingApprovalCount` (`int`), `HasWaitingApprovalSession` (`bool`), `WorkingCount` (includes both `Working` and `WaitingApproval`)
  - `HookConfigManager.InstallClaudeCodeHook()` & `IsClaudeCodeHookCurrent()` registering `PermissionRequest` and `Notification` (Antigravity & Codex unchanged)
  - `OuterPillModeResolver.Resolve(..., bool hasWaitingApprovalAgent = false) -> OuterPillMode`
  - `TelegramNotifier.NotifySessionTransitionAsync` returning `false` on `WaitingApproval`

- [ ] **Step 1: Write failing tests**
  - In `AgentSessionAndHooksTests.cs`:
    - `MapEventToStatus_ApprovalEvents`: asserts `permission_request`, `PermissionRequest`, `approval_required`, `waiting_approval`, `elicitation`, and `("notification", "permission_prompt")` -> `WaitingApproval`; `("notification", "idle_notice")` -> `Working`.
    - `ParseHookEvent_ExtractsToolAndNotificationFields`: JSON with `tool_name`, `notification_type`, `message` populates `AgentHookEvent` fields.
    - `IngestEvent_TracksStepsAndCapsAt5`: 6 `PreToolUse` / `PostToolUse` events populate `"Running <toolName>"`, mark matching completed on `PostToolUse`, and cap `RecentSteps.Count <= 5`.
    - `DismissSession_SuppressesWorking_UnhidesOnApprovalOrNewTurn`: dismiss a `Working` session -> absent from `GetSessions()` even after another `PreToolUse`; un-hides when `WaitingApproval` arrives; also verify `Done -> Working` un-hides a dismissed session.
    - `ExpireStaleWorkingSessions_AlsoExpiresWaitingApproval`: `WaitingApproval` session idle >15m transitions to `Done`.
    - `GetSessions_PrioritizesWaitingApprovalOverWorkingAndDone`: verifies ordering.
    - `InstallClaudeCodeHook_IncludesPermissionRequestAndNotification`: updates existing assertion/test so `InstallClaudeCodeHook()` installs and `IsClaudeCodeHookCurrent()` requires `PermissionRequest` and `Notification`.
  - In `OuterPillModeResolverTests.cs`:
    - `Resolve_WaitingApproval_OutranksMedia`: `(isMediaPlaying: true, hasActiveToast: false, hasWorkingAgent: true, hasActiveTransfer: false, hasWaitingApprovalAgent: true) -> OuterPillMode.AgentWorking`; `(isMediaPlaying: true, ..., hasWaitingApprovalAgent: false) -> OuterPillMode.Media`.
  - In `TelegramNotifierTests.cs`:
    - `NotifySessionTransitionAsync_SkipsWaitingApprovalEvenWhenWorkingEnabled`: asserts returns `false` and sends no HTTP request.

- [ ] **Step 2: Run tests to verify failure**
  - Run: `dotnet test g:\FloatingIsland\FloatingIsland.sln --filter "FullyQualifiedName~AgentSessionAndHooksTests|FullyQualifiedName~OuterPillModeResolverTests|FullyQualifiedName~TelegramNotifierTests" --nologo -v minimal`
  - Expected: FAIL.

- [ ] **Step 3: Implement Core & Hook updates**
  - `AgentModels.cs`: add `WaitingApproval`, `AgentStepEntry`, optional `AgentHookEvent` properties, `RecentSteps` & `CurrentActionLabel` on `AgentSessionInfo`.
  - `NamedPipeHookServer.cs`: parse optional `tool_name`/`toolName`, `notification_type`/`notificationType`, `message` (case-insensitive).
  - `FloatingIsland.Hook/Program.cs`: extract optional `tool_name`/`toolName`, `notification_type`/`notificationType`, `message` (also in truncated-JSON fallback) and emit them in serialized pipe payload (fail-open preserved).
  - `AgentSessionStore.cs`:
    - Update `MapEventToStatus(eventName, notificationType)`.
    - Track `_dismissedKeys` (`HashSet<string>(StringComparer.OrdinalIgnoreCase)`). Clear key on `WaitingApproval` or `Done -> Working` transition.
    - Update `RecentSteps` on `PreToolUse` (`"Running {toolName}"`, `IsCompleted: false`) and `PostToolUse` (mark latest matching incomplete step completed, or append completed). Cap at 5. Update `CurrentActionLabel` (e.g. `message` on approval or `"Running {toolName}"`).
    - Update `GetSessions()` to filter out `_dismissedKeys` and order `WaitingApproval (0) -> Working (1) -> Done (2)`, then `LastActivityAtUtc` desc.
    - Update `WorkingCount` (includes `WaitingApproval`, excludes dismissed), add `WaitingApprovalCount` / `HasWaitingApprovalSession` (excludes dismissed), and update `ExpireStaleWorkingSessions` to expire both `Working` and `WaitingApproval`.
  - `HookConfigManager.cs`: add `("PermissionRequest", false)` and `("Notification", false)` to `InstallClaudeCodeHook()` and `HasEventWithCurrentExe(...)` checks in `IsClaudeCodeHookCurrent()`. Do NOT alter Antigravity or Codex registrations.
  - `OuterPillModeResolver.cs`: add optional `bool hasWaitingApprovalAgent = false`; check `if (hasWaitingApprovalAgent) return OuterPillMode.AgentWorking;` after `isRecording` and before `isMediaPlaying`.
  - `TelegramNotifier.cs`: immediately `return false;` when `session.Status == AgentSessionStatus.WaitingApproval`.

- [ ] **Step 4: Run tests to verify pass**
  - Run: `dotnet test g:\FloatingIsland\FloatingIsland.sln --filter "FullyQualifiedName~AgentSessionAndHooksTests|FullyQualifiedName~OuterPillModeResolverTests|FullyQualifiedName~TelegramNotifierTests" --nologo -v minimal`
  - Expected: PASS.

- [ ] **Step 5: Commit**
  - `git add src/FloatingIsland.Core/Agents src/FloatingIsland.Hook/Program.cs src/FloatingIsland.Core/Notch/OuterPillModeResolver.cs src/FloatingIsland.Core/Telegram/TelegramNotifier.cs src/FloatingIsland.Tests/Agents src/FloatingIsland.Tests/Notch src/FloatingIsland.Tests/Telegram`
  - `git commit -m "feat(agents): add WaitingApproval, step tracking, dismiss, and Claude approval hooks"`

---

### Task 4: Remove Capture Annotation (`AnnotationWindow` & Toast Action)

**Files:**
- Delete: `src/FloatingIsland.App/Views/AnnotationWindow.xaml`
- Delete: `src/FloatingIsland.App/Views/AnnotationWindow.xaml.cs`
- Modify: `src/FloatingIsland.App/Views/Tabs/CaptureTabView.xaml`
- Modify: `src/FloatingIsland.App/ViewModels/CaptureTabViewModel.cs`
- Modify: `src/FloatingIsland.App/ViewModels/NotchViewModel.cs`

**Interfaces:**
- Consumes: none.
- Produces: `CaptureTabViewModel.ScreenshotCopiedToastRequested` event signature updated to `Action<string, string>?` (non-actionable).

- [ ] **Step 1: Delete `AnnotationWindow.xaml` and `AnnotationWindow.xaml.cs`**
- [ ] **Step 2: Remove `Chú thích` button from `CaptureTabView.xaml`**
- [ ] **Step 3: Clean `CaptureTabViewModel.cs` and `NotchViewModel.cs`**
  - Remove `AnnotateLastScreenshot` command, `OpenAnnotationWindow()`, and the click callback passed to `ScreenshotCopiedToastRequested`.
  - Emit `ScreenshotCopiedToastRequested?.Invoke("Copied", $"{data.Width}×{data.Height}");`.
  - Update `NotchViewModel` subscriber to call `ShowTransientToast(title, sub, "Check", TimeSpan.FromMilliseconds(2500), isInterruptive: true)` with no click action.
- [ ] **Step 4: Build solution to verify zero dangling references**
  - Run: `dotnet build g:\FloatingIsland\FloatingIsland.sln -c Debug --nologo -v minimal`
  - Expected: `Build succeeded.` (0 errors).
- [ ] **Step 5: Commit**
  - `git add -A src/FloatingIsland.App/Views/AnnotationWindow.xaml src/FloatingIsland.App/Views/AnnotationWindow.xaml.cs src/FloatingIsland.App/Views/Tabs/CaptureTabView.xaml src/FloatingIsland.App/ViewModels/CaptureTabViewModel.cs src/FloatingIsland.App/ViewModels/NotchViewModel.cs`
  - `git commit -m "chore(capture): remove AnnotationWindow superseded by Snipping Tool"`

---

### Task 5: Shared UI Infrastructure — Icons, Watermark, `DynamicResource` Theme Conversion, `IslandThemeService` & `SettingsWindow`

**Files:**
- Modify: `src/FloatingIsland.App/Theme/LucideIcons.xaml`
- Create: `src/FloatingIsland.App/Controls/TextBoxAssist.cs`
- Modify: `src/FloatingIsland.App/Theme/Styles.xaml`
- Create: `src/FloatingIsland.App/Services/IslandThemeService.cs`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml` (surface brushes -> `DynamicResource`)
- Modify: `src/FloatingIsland.App/Views/SettingsWindow.xaml` (surface brushes -> `DynamicResource` + theme `SegmentedControl`)
- Modify: `src/FloatingIsland.App/Views/Tabs/*.xaml` (surface brushes -> `DynamicResource`)
- Modify: `src/FloatingIsland.App/ViewModels/SettingsViewModel.cs`
- Modify: `src/FloatingIsland.App/App.xaml.cs`

**Interfaces:**
- Consumes: `IslandTheme`, `AppSettings.Theme`, `ArgbColor`, `ThemePaletteBuilder.Build` (Task 1).
- Produces:
  - `IconLock`, `IconRadar`, `IconInbox` `StreamGeometry` resources in `LucideIcons.xaml`
  - `TextBoxAssist.Placeholder` attached property (`string`) in `FloatingIsland.App.Controls`
  - `IslandThemeService` (`Apply(IslandTheme theme, Color? tintOverride = null)`) updating frozen `SolidColorBrush` entries in `Application.Current.Resources`

- [ ] **Step 1: Add `IconLock`, `IconRadar`, and `IconInbox` to `LucideIcons.xaml`** (24×24 stroke Lucide geometry matching existing icons).
- [ ] **Step 2: Create `TextBoxAssist.cs` and add watermark overlay template to `DarkTextBoxStyle` (and a borderless `WatermarkTextBoxStyle` for transparent editors/search boxes) in `Styles.xaml`** using `TextBoxAssist.Placeholder` rendered with `TextMutedBrush`, visible only when `Text` is empty.
- [ ] **Step 3: Create `Services/IslandThemeService.cs`**
  - Converts `ArgbColor` -> frozen `SolidColorBrush` for all 17 surface keys (`NotchBgBrush`, `ShellRimBrush`, `SidebarBgBrush`, `CardBgBrush`, `MediaCardBgBrush`, `CardHoverBgBrush`, `CardSelectedBgBrush`, `NavTrackBgBrush`, `NavHoverBgBrush`, `NavActiveBgBrush`, `UtilityCircleBgBrush`, `UtilityCircleHoverBgBrush`, `InputBgBrush`, `SettingsBgBrush`, `SettingsSidebarBrush`, `SettingsCardBrush`, `HairlineBrush`).
  - For `AdaptiveTint`: uses `tintOverride` (from `NowTab.AdaptiveSpectrumColors[0]` when `NowTab.IsPlaying`) or falls back to `SystemParameters.WindowGlassColor` (with `#4F7CFF` fallback if alpha == 0).
- [ ] **Step 4: Convert surface brush references across `Styles.xaml`, `NotchWindow.xaml`, `SettingsWindow.xaml`, and `Views/Tabs/*.xaml`** from `StaticResource` to `DynamicResource` (only the 17 themeable surface/hairline keys).
- [ ] **Step 5: Wire `IslandThemeService` in `App.xaml.cs` & add Theme selector in `SettingsViewModel.cs` / `SettingsWindow.xaml`**
  - Apply initial theme on startup in `App.xaml.cs`; re-apply on `VisualSettingsChanged`, `NowTab.IsPlaying` / `NowTab.AdaptiveSpectrumColors` changes (only when `_settings.Theme == IslandTheme.AdaptiveTint`).
  - Add `ThemeOptions` (`"Obsidian"`, `"Midnight Glass"`, `"Adaptive Tint"`) and `SelectedTheme` (`object`) in `SettingsViewModel.cs` wired to `ApplyVisualLive()`.
  - Add Vietnamese label row `"Chất liệu đảo"` + 3-option `SegmentedControl` in `SettingsWindow.xaml` Appearance card.
- [ ] **Step 6: Build solution**
  - Run: `dotnet build g:\FloatingIsland\FloatingIsland.sln -c Debug --nologo -v minimal`
  - Expected: `Build succeeded.` (0 errors).
- [ ] **Step 7: Commit**
  - `git add src/FloatingIsland.App/Theme src/FloatingIsland.App/Controls/TextBoxAssist.cs src/FloatingIsland.App/Services/IslandThemeService.cs src/FloatingIsland.App/Views src/FloatingIsland.App/ViewModels/SettingsViewModel.cs src/FloatingIsland.App/App.xaml.cs`
  - `git commit -m "feat(theme): add IslandThemeService, DynamicResource surfaces, and Settings selector"`

---

### Task 6: Redesign Tab `Now` (`NowTabViewModel.cs`, `NowTabView.xaml`)

**Files:**
- Modify: `src/FloatingIsland.App/ViewModels/NowTabViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/Tabs/NowTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/Tabs/NowTabView.xaml.cs` (if needed for right-column auto-scroll / agent switcher)

**Interfaces:**
- Consumes: `AgentSessionStatus.WaitingApproval`, `AgentStepEntry`, `AgentSessionInfo.RecentSteps`, `AgentSessionStore.DismissSession`, `WaitingApprovalCount`, `HasWaitingApprovalSession` (Task 3); `IslandDisplayFormatters.FormatTrackDuration` (Task 2); `IconCheck` / agent logos.
- Produces:
  - `NowTabViewModel.HasWaitingApprovalAgent` (`bool`)
  - `NowTabViewModel.WaitingApprovalCount` (`int`)
  - `NowTabViewModel.PrimaryAgentSession` (`AgentSessionItemViewModel?`)
  - `NowTabViewModel.ExtraActiveAgentCount` (`int`)
  - `NowTabViewModel.IsAgentPaneSelected` (`bool`)
  - `NowTabViewModel.SelectAgentPane()` (`void`)
  - `NowTabViewModel.AgentSessionApprovalRequested` (`event Action<AgentSessionInfo>?`)
  - `NowTabViewModel.DismissAgentSessionCommand` (`IRelayCommand<AgentSessionItemViewModel?>`)
  - `AgentSessionItemViewModel`: `IsWaitingApproval`, `IsDone`, `StatusLabel` (`"Running"` / `"Review"` / `"Done"`), `ElapsedPillText` (`MM:ss`), `DisplaySteps` (up to 3 most recent `AgentStepEntry`), `PrimaryActionLabel` (`"Review"` when `WaitingApproval`, else `"Open"`).

- [ ] **Step 1: Upgrade `AgentSessionItemViewModel` & `NowTabViewModel`**
  - Use `IslandDisplayFormatters.FormatTrackDuration` in `UpdateTimelineUi` (unknown/zero total duration renders `"--:--"`).
  - Switch `LyricsStatusText` / empty / clock / LAN strings to crisp Apple English (`"No media playing"`, `"Searching lyrics…"`, `"No lyrics"`, `"No active agents"`, `"Clear done"`, `"LAN :{port} · {peerCount}"`, `"Port {port} in use"`, `"LocalSend off"`).
  - Track `IsAgentPaneSelected` (default `false` -> `Lyrics` when playing). When any session transitions into `WaitingApproval`, set `IsAgentPaneSelected = true` and raise `AgentSessionApprovalRequested?.Invoke(session)`.
  - On `WaitingApproval -> Done` or `Working -> Done`, raise `AgentSessionCompleted?.Invoke(session)`.
  - Implement `PrimaryAgentSession` (first item from `AgentSessions`, already ordered `WaitingApproval -> Working -> Done`), `ExtraActiveAgentCount = Math.Max(0, WorkingAgentCount - 1)`, and `DismissAgentSessionCommand` calling `_agentSessionStore?.DismissSession(item.Info.Agent, item.Info.SessionId)`.
  - Add `SelectNextAgentSessionCommand` / `SelectedAgentSession` so user can switch between sessions when `AgentSessions.Count > 1`.
  - Keep `ShowAiInRightColumn` driven by `IsAgentPaneSelected` so manual toggle `Lyrics | Agent` works cleanly.

- [ ] **Step 2: Redesign `NowTabView.xaml`**
  - **When `HasMedia == true` (2-column: `228px` | `12px` | `*`):**
    - Left column: `48×48` album art (`CornerRadius="10"`), 2-line `MediaTitle` (`TextWrapping="Wrap"`, `TextTrimming="CharacterEllipsis"`), artist + compact `SourceAppLabel` chip (collapsed when empty), rounded progress bar + elapsed / duration (`--:--` supported), centered Prev / Play-Pause / Next buttons.
    - Right column: top switcher `Lyrics | Agent` (compact segmented pill; `Agent` shows amber dot + `"Review"` only when `HasWaitingApprovalAgent == true`).
      - *Lyrics pane:* synced lyrics (active prominent, neighbors muted + opacity mask), plain fallback, and empty-lyrics fallback with larger centered `SpectrumBars` tinted by `AdaptiveSpectrumColors` + `LyricsStatusText` (never blank black).
      - *Agent pane:* focused card showing agent logo badge, workspace/task name, tabular `ElapsedPillText`, status pill (`Running` / amber `Review` / green `Done`), up to 3 step lines (`✓` / `●`), NO progress bar, action buttons **`Open`** (amber **`Review`** when `WaitingApproval`) + **`Hide`**, compact session switcher when >1 session, `"Clear done"` when recent done exists, and empty state `"No active agents"`.
  - **When `HasMedia == false`:** sleek clock + LAN bar and spacious Agent sessions list using the same updated status/steps/`Open`/`Hide` card.

- [ ] **Step 3: Build solution**
  - Run: `dotnet build g:\FloatingIsland\FloatingIsland.sln -c Debug --nologo -v minimal`
  - Expected: `Build succeeded.` (0 errors).

- [ ] **Step 4: Commit**
  - `git add src/FloatingIsland.App/ViewModels/NowTabViewModel.cs src/FloatingIsland.App/Views/Tabs/NowTabView.xaml src/FloatingIsland.App/Views/Tabs/NowTabView.xaml.cs`
  - `git commit -m "feat(now): redesign split media/lyrics/agent tab with approval flow"`

---

### Task 7: Zero-Shift Apple Tab Bar (Hướng A) + Quiet Agent Collapsed Pill (`NotchWindow` & `App.xaml.cs`)

**Files:**
- Modify: `src/FloatingIsland.App/Controls/ExpandingNavTabButton.cs`
- Modify: `src/FloatingIsland.App/ViewModels/NotchViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`
- Modify: `src/FloatingIsland.App/App.xaml.cs`

**Interfaces:**
- Consumes: `OuterPillModeResolver.Resolve(..., hasWaitingApprovalAgent)` (Task 3); `NowTabViewModel.HasWaitingApprovalAgent`, `PrimaryAgentSession`, `ExtraActiveAgentCount`, `SelectAgentPane()`, `AgentSessionApprovalRequested` (Task 6).
- Produces: zero-shift `ExpandingNavTabButton`, quiet `PillAgentHost`, clickable `"Approval needed"` & `"Agent done"` toasts.

- [ ] **Step 1: Make `ExpandingNavTabButton` zero-shift (Hướng A)**
  - Remove `SuppressActiveLabelProperty`, `HoverStateChanged` event, and hover-triggered width changes in `OnMouseEnter` / `OnMouseLeave`.
  - `showLabel = IsActive && !string.IsNullOrEmpty(Label)`.
  - Inactive tabs remain fixed `32×32` (`CornerRadius="16"`) icon-only; hover changes pill background to `NavHoverBgBrush` only. Width animates smoothly on click (`IsActive` change) only.
  - Remove `OnNavTabHoverStateChanged` / `UpdateNavTabLabelSuppression` from `NotchWindow.xaml.cs`.

- [ ] **Step 2: Add amber approval dot on `BtnNow` & redesign `PillAgentHost` in `NotchWindow.xaml`**
  - Update `BtnNow` style to bind `ShowBadgeDot` -> `NowTab.HasWaitingApprovalAgent` (amber dot via `BadgeDotBrush` or template trigger — keep `BtnLocalSend` green dot for peers > 0).
  - Redesign `PillAgentHost` as a 3-column horizontal pill (`MouseLeftButtonUp` -> opens expanded `Now → Agent`):
    - Left: `18×18` agent logo (`antigravity.png` / `codex.png` / `IconClaudeLogo`) matching `NowTab.PrimaryAgentSession.Agent`.
    - Center: `NowTab.PrimaryAgentSession.WorkspaceName` (1 line, ellipsis).
    - Right:
      - When `NowTab.HasWaitingApprovalAgent == true`: amber dot + `"Review"` pill.
      - When `NowTab.HasWaitingApprovalAgent == false`: tabular `NowTab.PrimaryAgentSession.ElapsedPillText` (`MM:ss`), **NO status dot**, plus subtle `+{ExtraActiveAgentCount}` when `ExtraActiveAgentCount > 0`.

- [ ] **Step 3: Wire `WaitingApproval` precedence and English toasts in `NotchViewModel.cs` & `App.xaml.cs`**
  - In `NotchViewModel.EvaluateStateAt`: pass `hasWaitingApprovalAgent: NowTab.HasWaitingApprovalAgent` into `OuterPillModeResolver.Resolve(...)`.
  - Add `OpenAgentPane()` helper on `NotchViewModel` (sets `ActiveTab = NotchTabKind.Now`, calls `NowTab.SelectAgentPane()`, pins/expands notch) and invoke it from `PillAgentHost` click & `"Approval needed"` toast click.
  - In `App.xaml.cs`:
    - Update `nowVm.AgentSessionCompleted` toast title from `"AI đã xong"` to `"Agent done"`.
    - Subscribe `nowVm.AgentSessionApprovalRequested` to show clickable interruptive toast `"Approval needed"` (subtitle = workspace/title, icon = `"Alert"`, click action opens `Now → Agent`).

- [ ] **Step 4: Build solution**
  - Run: `dotnet build g:\FloatingIsland\FloatingIsland.sln -c Debug --nologo -v minimal`
  - Expected: `Build succeeded.` (0 errors).

- [ ] **Step 5: Commit**
  - `git add src/FloatingIsland.App/Controls/ExpandingNavTabButton.cs src/FloatingIsland.App/ViewModels/NotchViewModel.cs src/FloatingIsland.App/Views/NotchWindow.xaml src/FloatingIsland.App/Views/NotchWindow.xaml.cs src/FloatingIsland.App/App.xaml.cs`
  - `git commit -m "feat(notch): zero-shift tab bar and quiet agent pill with approval priority"`

---

### Task 8: Redesign Tab `LocalSend` & Tab `File Tray`

**Files:**
- Modify: `src/FloatingIsland.App/ViewModels/LocalSendTabViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/Tabs/LocalSendTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/Tabs/LocalSendTabView.xaml.cs`
- Modify: `src/FloatingIsland.App/Views/Tabs/FileTrayTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/Tabs/FileTrayTabView.xaml.cs`

**Interfaces:**
- Consumes: `IslandDisplayFormatters.FormatFileTraySummary` (Task 2); `TextBoxAssist.Placeholder`, `IconRadar`, `IconInbox` (Task 5).
- Produces: `LocalSendTabViewModel.HasTrayItems`, `ServerPort`, `StatusHeadline`, `StatusDetail`, `PeerCountStatusText`, updated `TraySummaryText`.

- [ ] **Step 1: Update `LocalSendTabViewModel.cs`**
  - Add `HasTrayItems` (`TrayItemCount > 0`), `StatusHeadline` (`"Ready to receive"` / `"Port {port} in use"` / `"LocalSend off"`), `StatusDetail` (`"Same Wi-Fi · :{port}"`), `PeerCountStatusText` (`"No devices"` / `"{n} online"`).
  - Compute `TraySummaryText` using `IslandDisplayFormatters.FormatFileTraySummary(items.Count, items.Sum(i => i.SizeBytes))`.
  - Keep existing commands (`RefreshDiscoveryCommand`, `SendQuickTextCommand`, `BrowseAndSendFilesCommand`, `SendFilesToPeerCommand`, `SendTrayToPeerCommand`, `SendFolderToPeerCommand`, `SendAllTrayCommand`, `ClearTrayCommand`, `AddFilesViaDialogCommand`, `RemoveTrayItemCommand`), converting user-facing tab/toast messages in this VM to concise English (`"Sent"`, `"Queued in File Tray"`, etc.).

- [ ] **Step 2: Redesign `LocalSendTabView.xaml` & `.xaml.cs`**
  - Row 0: status dot (green, amber on warning) + **`Ready to receive`** + muted **`Same Wi-Fi · :{port}`**; right corner **`Scan`** pill button with `IconRefresh`.
  - Row 1: unified Send card (`CardBgBrush`, `CornerRadius="12"`, `Padding="10"`):
    - Top row: `TextBox` with `controls:TextBoxAssist.Placeholder="Message to send…"` + primary blue **`Send`** button.
    - Bottom row (compact `44px` height): dashed drop zone (`AllowDrop="True"`, highlights `AccentPrimaryBrush` on `DragOver`/`DragLeave`, calls `SendPaths`/`AddPaths`) with **`Drop files here`** + inline **`Browse`** button on right.
  - Row 2: header **`Nearby devices`** + muted `PeerCountStatusText`.
    - Empty state: centered compact card with `IconRadar`, **`Scanning nearby`**, and **`"Open LocalSend on your phone on the same Wi-Fi."`**.
    - Populated state: clean peer card with device icon, `Alias`, muted **`LocalSend · Same Wi-Fi`**, and **1 button `Send`**; secondary **`Send File Tray`** and **`Send Folder`** moved to right-click `ContextMenu` (wired with `PopupMenuStateChanged`).
  - Row 3: keep Active Transfer footer with `"Cancel"`.

- [ ] **Step 3: Redesign `FileTrayTabView.xaml` & `.xaml.cs`**
  - Left column (`144px`): **`File Tray`**, `TraySummaryText`, **`Send All`** (`IsEnabled="{Binding HasTrayItems}"`, dimmed when disabled), **`Clear`** (`IsEnabled="{Binding HasTrayItems}"`), bottom note **`No duplicates`**.
  - Right pane:
    - When `HasTrayItems == false`: full-area dashed drop zone filling nearly the entire right pane with `IconInbox`, **`Drop files here`**, **`Hold temporarily to send or drag into any app`**, and **`Browse`** pill button.
    - When `HasTrayItems == true`: hint **`"Drag files out to any app"`** + draggable file tiles + compact dashed **`+ Add files`** tile.
  - Update peer-picker menu header in `.xaml.cs` to `"Send to {peer.Alias} ({peer.IpAddress})"`.

- [ ] **Step 4: Build solution**
  - Run: `dotnet build g:\FloatingIsland\FloatingIsland.sln -c Debug --nologo -v minimal`
  - Expected: `Build succeeded.` (0 errors).

- [ ] **Step 5: Commit**
  - `git add src/FloatingIsland.App/ViewModels/LocalSendTabViewModel.cs src/FloatingIsland.App/Views/Tabs/LocalSendTabView.xaml src/FloatingIsland.App/Views/Tabs/LocalSendTabView.xaml.cs src/FloatingIsland.App/Views/Tabs/FileTrayTabView.xaml src/FloatingIsland.App/Views/Tabs/FileTrayTabView.xaml.cs`
  - `git commit -m "feat(localsend,filetray): redesign tabs with Apple AirDrop clarity and English copy"`

---

### Task 9: Redesign Tab `Clipboard` & Tab `Notes`

**Files:**
- Modify: `src/FloatingIsland.App/ViewModels/ClipboardTabViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/Tabs/ClipboardTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/Tabs/ClipboardTabView.xaml.cs`
- Modify: `src/FloatingIsland.App/ViewModels/NotesTabViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/Tabs/NotesTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/Tabs/NotesTabView.xaml.cs`

**Interfaces:**
- Consumes: `IslandDisplayFormatters.FormatNoteSidebarTimestamp`, `FormatNoteSavedStatus` (Task 2); `TextBoxAssist.Placeholder`, `IconLock` (Task 5).
- Produces: `ClipboardFilterPillViewModel.Count` (`int`), `ClipboardTabViewModel` English labels (`"All"`, `"Pinned"`, `"Clipboard is empty"`), `NotesTabViewModel` note sidebar timestamp & `"Saved · HH:mm"` status.

- [ ] **Step 1: Update `ClipboardTabViewModel.cs`**
  - Add `int Count` property to `ClipboardFilterPillViewModel` and compute counts for `"All"`, `"Pinned"`, and each custom folder from `_store.GetItems(...)` on refresh.
  - Switch filter labels and status banner messages to concise English (`"All"`, `"Pinned"`, `"Copied"`, `"No LocalSend devices found."`, etc.).

- [ ] **Step 2: Redesign `ClipboardTabView.xaml` & `.xaml.cs`**
  - Sidebar (`140px`): **`Folders`** + `+` button; each filter pill displays `Label` left + tabular `Count` right; footer shows `IconLock` + **`Local only`**.
  - Toolbar: search box with `IconSearch` + `controls:TextBoxAssist.Placeholder="Search clipboard…"`; two separate `32×32` icon buttons on right: **`Pause`/`Resume`** (`IconPause`/`IconPlay`, amber tint when paused) and **`Clear unpinned`** (`IconTrash`).
  - Rows (~`56px` height): `40×40` `CornerRadius="8"` thumbnail/icon tile; up to 2-line preview (`TextWrapping="Wrap"`, `TextTrimming="CharacterEllipsis"`, `MaxHeight="34"`); meta line `RelativeTimeText · SourceAppLabel` + optional folder badge.
  - Row interaction: click row = Copy. Pinned items always display amber `IconPin`. On hover, reveal **`Copy`** and **`Pin`** icon buttons on the right.
  - Right-click `ContextMenu`: **`Copy`**, **`Pin`/`Unpin`**, **`Move to Folder`**, **`Send via LocalSend`** (1-peer direct send or submenu with `PopupMenuStateChanged`), separator, destructive **`Delete`** (`controls:MenuItemAssist.IsDestructive="True"`). Keep `MenuItem.Tag` for domain objects.
  - Empty state: **`Clipboard is empty`** / **`Copy text, images, or files to keep them here.`**

- [ ] **Step 3: Update `NotesTabViewModel.cs`, `NotesTabView.xaml`, & `.xaml.cs`**
  - Add `NoteListItemViewModel` wrapper (or formatted timestamp property / converter) exposing `TimestampText` via `IslandDisplayFormatters.FormatNoteSidebarTimestamp(item.UpdatedAt.ToLocalTime(), DateTimeOffset.Now)`.
  - Update `SaveStatusText` to `"Saved · HH:mm"` (via `FormatNoteSavedStatus`) / `"Saving…"` / `"Copied"` / `"Empty note"`; footer count text `"{n} notes"` (singular `"1 note"`).
  - Sidebar (`152px`): **`Notes`** + `+` button; each row shows `Title`, 1-line `Content` preview, compact `TimestampText`, and amber `IconPin` when pinned; bottom count.
  - Editor: large title (`FontSize="16"`, `SemiBold`, `controls:TextBoxAssist.Placeholder="Title…"`), content (`controls:TextBoxAssist.Placeholder="Write a note…"`), footer with `SaveStatusText` left, 3 icon buttons (`Copy`, `Pin` — amber when pinned, `Delete`) + labeled **`Send`** pill (`IconSend` + `"Send"`).
  - Empty state dashed card: **`New note`**.
  - Update peer-picker menu header in `NotesTabView.xaml.cs` to `"Send to {peer.Alias} ({peer.IpAddress})"`, error `"No LocalSend devices"`.

- [ ] **Step 4: Build solution**
  - Run: `dotnet build g:\FloatingIsland\FloatingIsland.sln -c Debug --nologo -v minimal`
  - Expected: `Build succeeded.` (0 errors).

- [ ] **Step 5: Commit**
  - `git add src/FloatingIsland.App/ViewModels/ClipboardTabViewModel.cs src/FloatingIsland.App/Views/Tabs/ClipboardTabView.xaml src/FloatingIsland.App/Views/Tabs/ClipboardTabView.xaml.cs src/FloatingIsland.App/ViewModels/NotesTabViewModel.cs src/FloatingIsland.App/Views/Tabs/NotesTabView.xaml src/FloatingIsland.App/Views/Tabs/NotesTabView.xaml.cs`
  - `git commit -m "feat(clipboard,notes): redesign tabs with counts, timestamps, and English copy"`

---

### Task 10: Full Verification & Release Build (`AGENTS.md`)

**Files:**
- Verify: `FloatingIsland.sln`, `publish/FloatingIsland-v2.0.0-Setup.exe`, `publish/FloatingIsland-v2.0.0-win-x64/FloatingIsland.exe`, `publish/SHA256SUMS.txt`

- [ ] **Step 1: Full Debug build**
  - Run: `dotnet build g:\FloatingIsland\FloatingIsland.sln -c Debug --nologo -v minimal`
  - Expected: `Build succeeded. 0 Warning(s), 0 Error(s)` (or zero new warnings/errors).
- [ ] **Step 2: Full unit test suite**
  - Run: `dotnet test g:\FloatingIsland\FloatingIsland.sln --no-build -c Debug --nologo -v minimal`
  - Expected: All existing 206 tests + all new Wave 1 tests pass (`Failed: 0`).
- [ ] **Step 3: Build ready-to-install release artifacts (do NOT kill running `FloatingIsland.exe`)**
  - Run: `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version 2.0.0`
  - Expected: Exit code 0; generates `FloatingIsland-v2.0.0-Setup.exe`, `FloatingIsland-v2.0.0-win-x64\FloatingIsland.exe`, `.zip`, and `SHA256SUMS.txt`.
- [ ] **Step 4: Report clickable `file:///` links** to `Setup.exe`, `FloatingIsland.exe`, and `SHA256SUMS.txt` per `AGENTS.md`.
