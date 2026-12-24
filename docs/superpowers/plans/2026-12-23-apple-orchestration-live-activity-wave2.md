# FloatingIsland Wave 2 (State Orchestration, Privacy Masking, Standardized Live Activity & Floating Satellite Pill) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Implement Wave 2 of FloatingIsland's Apple Dynamic Island overhaul: interaction-locked state orchestration with transient restoration, default screen-share privacy masking (Mức A), Camera & Meeting detection with iPhone colored-dot pills (Rule 1A), Focus Timer in `Now` tab (`Lyrics | Agent | Focus`), single-canvas floating Satellite Pill (Hướng 2 + Phương án 1), and multi-monitor/DPI/fullscreen hardening.

**Architecture:** Place all pure orchestration, dual-activity arbitration, Focus countdown, meeting classification, privacy formatting, and satellite geometry/hit-testing in `FloatingIsland.Core` (unit-tested in `FloatingIsland.Tests`), add `CameraPrivacyService` and target-monitor fullscreen intersection in `FloatingIsland.Platform`, and host the always-floating `SatelliteContainer` (`NotchChrome Shape="Pill"`) inside `NotchWindow`'s existing `700 × 460 DIP` canvas sharing `SpringAnimator` and `WM_NCHITTEST`.

**Tech Stack:** C# 12 / .NET 8 (`net8.0-windows10.0.19041.0`), WPF, CommunityToolkit.Mvvm, NAudio WASAPI + Windows Registry `ConsentStore`, xUnit.

**Spec:** [2026-12-23-apple-orchestration-live-activity-wave2-design.md](file:///G:/FloatingIsland/docs/superpowers/specs/2026-12-23-apple-orchestration-live-activity-wave2-design.md)

## Global Constraints

- Target framework: WPF `.NET 8` (`net8.0-windows10.0.19041.0`).
- `FloatingIsland.Tests` references ONLY `FloatingIsland.Core` and `FloatingIsland.Platform` (never `FloatingIsland.App`) — all testable logic must live in `Core` or `Platform`.
- Fixed `NotchWindow` transparent canvas: `700 × 460 DIP` (`FixedCanvasWidth = 700.0`, `FixedCanvasHeight = 460.0`); never animate `Window.Width`/`Height` or call `SetWindowPos` during spring frames.
- Do NOT perform a large refactor/split of `NotchWindow` (explicitly deferred post-`v2.0.0`).
- Satellite Pill is ALWAYS `Shape="Pill"` (`CornerRadius = 18`, `Height = 36`, `TopOffset = 8.0` in `FullPill`; `CornerRadius = 12`, `Height = 24`, `TopOffset = 6.0` in `UltraThinStrip`), NEVER Notch-attached, and Main Island stays centered at `350.0 DIP` (zero horizontal shift).
- `Meeting` and `CameraMic` collapsed pills use pure iPhone `6×6` colored dots (`#22C55E` Camera, `#F59E0B` live Mic, `#6B7280` muted Mic) — NO mic/camera vector icons.
- Keep Apple English microcopy on Island/pill/satellite/toasts/tabs; keep `SettingsWindow` Vietnamese (except proper technical labels / preset names).
- Preserve all 230 existing unit tests, OLE drag-drop, LocalSend v2, and Wave 1 themes (`DynamicResource` / `SetResourceReference` brushes everywhere, never one-shot `FindResource` on theme surface brushes).
- End-of-implementation delivery rule (`AGENTS.md`): always run `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version 2.0.0` and never kill a running `FloatingIsland.exe` without asking. Do not auto-commit changes unless the user asks.

## Review Focus

1. **SystemFlyout interrupting an actionable/dismissible toast (`Approval needed` / `Update`):** Toast countdown must pause while `SystemFlyout` is active and resume for its exact remaining duration afterward — never dropped or silently expired under the flyout. *(Pinned in Task 5: `IslandOrchestratorTests.SystemFlyout_PausesAndResumesActionableToast`.)*
2. **Deferred `IncomingApproval` expiring while `Expanded` is interaction-locked:** When the sender's 60s LAN timeout cancels the incoming prompt while `Expanded` is open, `HasDeferredIncomingApproval` must clear cleanly and queue a quiet `"Missed transfer"` toast when `Expanded` collapses instead of leaving a dead badge. *(Pinned in Task 5: `IslandOrchestratorTests.DeferredIncoming_ExpiredWhileExpanded_ClearsBadgeAndQueuesMissedToast`.)*
3. **Wide dismissible toast in `Notch` mode overflowing `700 DIP` canvas while Satellite is active:** When `MainRight + 10.0 + SatelliteWidth > 684.0`, `PillLayoutMath.ComputeSatelliteRect` must return `Fits = false` so the satellite suppresses cleanly without overlapping Main Island or clipping past the right edge. *(Pinned in Task 4: `PillLayoutMathTests.ComputeSatelliteRect_WideNotchToastOverflows_ReturnsFitsFalse`.)*
4. **Fullscreen game/video on Monitor 1 while FloatingIsland is on Monitor 2:** `WindowStateDetector` must NOT hide the island on Monitor 2 when `QUNS_RUNNING_D3D_FULL_SCREEN` comes from a foreground window whose rect does not intersect Monitor 2's bounds. *(Pinned in Task 5: `Stage3WindowingTests.IsRectIntersectingMonitor_DifferentMonitor_ReturnsFalse`.)*
5. **Solo `Meeting` / `CameraMic` under `AutoSlim` (`24px`) vs `MakeRoom` (`AutoHidden`) and Focus preemption:** Under `AutoSlim` with Focus Idle, solo `Meeting`/`CameraMic` splits onto the `24px` Satellite (`ShowStandaloneMicDot = false`); when Focus starts, Focus preempts the Satellite and restores `ShowStandaloneMicDot = true` on `UltraThinStrip`; under `MakeRoom`, both hide (`SatelliteKind = None`). *(Pinned in Task 4: `LiveActivityArbitratorTests.AutoSlim_SoloMeetingAndFocusPreemption_SplitsAndFallsBackToDot`.)*

---

### Task 1: AppSettings Wave 2 Flags & `PrivacyMaskFormatter`

**Files:**
- Modify: `src/FloatingIsland.Core/Config/AppSettings.cs`
- Create: `src/FloatingIsland.Core/Notch/PrivacyMaskFormatter.cs`
- Modify: `src/FloatingIsland.Tests/Config/SettingsStoreTests.cs`
- Create: `src/FloatingIsland.Tests/Notch/PrivacyMaskFormatterTests.cs`

**Interfaces:**
- Consumes: none.
- Produces:
  - `AppSettings.MaskSensitivePreviewsByDefault` (`bool`, default `true`)
  - `AppSettings.EnableCameraPrivacyIndicator` (`bool`, default `true`)
  - `AppSettings.FocusDefaultMinutes` (`int`, default `25`)
  - `PrivacyMaskFormatter`:
    - `public readonly record struct FormattedToast(string Title, string Subtitle);`
    - `public readonly record struct FormattedIncomingSummary(string Title, string Subtitle, string PreviewText);`
    - `public static FormattedToast FormatClipboardTextToast(int charCount, bool maskByDefault)`
    - `public static FormattedToast FormatClipboardImageToast(int width, int height, bool maskByDefault)`
    - `public static FormattedToast FormatClipboardFilesToast(int fileCount, string? singleFileName, bool maskByDefault)`
    - `public static FormattedIncomingSummary FormatIncomingTextSummary(string senderAlias, string rawPreview, bool isMasked)`
    - `public static FormattedIncomingSummary FormatIncomingFilesSummary(string senderAlias, int fileCount, string? singleFileName, string formattedSize, bool isMasked)`
    - `public static FormattedToast FormatOutgoingSentToast(string peerAlias, int fileCount, string? singleFileName, bool maskByDefault)`

- [ ] **Step 1: Write failing tests**
  - In `SettingsStoreTests.cs`: verify legacy JSON missing the 3 new fields loads `MaskSensitivePreviewsByDefault == true`, `EnableCameraPrivacyIndicator == true`, `FocusDefaultMinutes == 25`.
  - In `PrivacyMaskFormatterTests.cs`: assert exact masked vs unmasked outputs:
    - Masked text toast: `("Copied", "Text")`; unmasked: `("Copied", "Text · 42 chars")`.
    - Masked image toast: `("Copied", "Image")`; unmasked: `("Copied", "Image · 1920 × 1080")`.
    - Masked files toast: 1 → `("Copied", "1 file")`, 3 → `("Copied", "3 files")`; unmasked 1 → `("Copied", "secret.pdf")`.
    - Masked incoming text: `("Incoming text", "iPhone · LAN", "Preview hidden")`; unmasked: `("iPhone sent text", "LocalSend v2 (LAN)", rawPreview)`.
    - Masked incoming files: 1 → `("1 file incoming", "iPhone · 2 MB", string.Empty)`, 3 → `("3 files incoming", "iPhone · 2 MB", string.Empty)`; unmasked 1 → `("secret.pdf", "iPhone · 2 MB", string.Empty)`.
    - Masked outgoing sent: 1 → `("Sent", "1 file → Mac")`, 2 → `("Sent", "2 files → Mac")`; unmasked 1 → `("Sent", "report.xlsx → Mac")`.

- [ ] **Step 2: Run tests to verify failure**
  - Run: `dotnet test G:\FloatingIsland\FloatingIsland.sln --filter "FullyQualifiedName~PrivacyMaskFormatterTests|FullyQualifiedName~SettingsStoreTests" --nologo -v minimal`
  - Expected: FAIL (missing properties/type).

- [ ] **Step 3: Implement `AppSettings` additions and `PrivacyMaskFormatter`**
  - Add the 3 properties to `AppSettings.cs`.
  - Implement `PrivacyMaskFormatter` in `src/FloatingIsland.Core/Notch/PrivacyMaskFormatter.cs` using the exact copy strings asserted in Step 1.

- [ ] **Step 4: Run tests to verify pass**
  - Run: `dotnet test G:\FloatingIsland\FloatingIsland.sln --filter "FullyQualifiedName~PrivacyMaskFormatterTests|FullyQualifiedName~SettingsStoreTests" --nologo -v minimal`
  - Expected: PASS.

---

### Task 2: Focus Timer Engine (`FocusTimerService`)

**Files:**
- Create: `src/FloatingIsland.Core/Focus/FocusTimerService.cs`
- Create: `src/FloatingIsland.Tests/Focus/FocusTimerServiceTests.cs`

**Interfaces:**
- Consumes: none.
- Produces:
  - `public enum FocusTimerStatus { Idle, Running, Paused, Completed }`
  - `public sealed record FocusTimerSnapshot(FocusTimerStatus Status, TimeSpan Remaining, TimeSpan TotalDuration, string FormattedRemaining, bool IsActive);`
  - `public sealed class FocusTimerService`
    - `public const int MinMinutes = 1; public const int MaxMinutes = 180;`
    - `public FocusTimerService(Func<DateTimeOffset>? clock = null)`
    - `public FocusTimerSnapshot Snapshot { get; }`
    - `public event Action<FocusTimerSnapshot>? StateChanged;`
    - `public event Action<TimeSpan>? SessionCompleted;`
    - `public void Start(TimeSpan duration)` (clamps to `[1m, 180m]`)
    - `public void Pause()`
    - `public void Resume()`
    - `public void Reset()`
    - `public void AddMinutes(int delta)` (clamps remaining & total to `[1m, 180m]`)
    - `public void Tick(DateTimeOffset? nowOverride = null)`
    - `public void AcknowledgeCompleted()` (transitions `Completed → Idle`)
    - `public static string FormatRemaining(TimeSpan remaining)` (`MM:ss` under 1h, `H:MM:ss` at ≥ 1h)

- [ ] **Step 1: Write failing tests in `FocusTimerServiceTests.cs`**
  - `Start_ClampsDurationTo1To180Minutes`: 0m → 1m, 300m → 180m, 25m → `"25:00"`.
  - `Tick_CountsDownAndFiresSessionCompletedOnce`: advance fake clock past 25m, verify `Status == Completed`, `Remaining == Zero`, `SessionCompleted` fired once with `25m`; repeated `Tick` does not re-fire; `AcknowledgeCompleted()` returns `Idle`.
  - `PauseAndResume_FreezesRemainingExactly`: tick 5m → `Pause()` → advance clock 10m → remaining still `20:00` → `Resume()` → advance 2m → remaining `18:00`.
  - `AddMinutes_ClampsAndFormatsOverOneHour`: 58m + 5m → `"1:03:00"`; 178m + 10m → clamped `"3:00:00"`; negative delta never drops below `1:00` (if `Running`, clamps safely without firing premature completion).
  - `Reset_ReturnsIdleWithZeroRemaining`.

- [ ] **Step 2: Run tests to verify failure**
  - Run: `dotnet test G:\FloatingIsland\FloatingIsland.sln --filter "FullyQualifiedName~FocusTimerServiceTests" --nologo -v minimal`
  - Expected: FAIL (`FocusTimerService` not found).

- [ ] **Step 3: Implement `FocusTimerService.cs`**
  - Track `_endsAtUtc` when `Running` and `_pausedRemaining` when `Paused`; compute `Remaining` via injected `_clock` for drift-free accuracy. Round displayed seconds up slightly only if `> 0` (`Math.Ceiling(remaining.TotalSeconds)` clamped `>= 0`) so `24:59.2` shows `"25:00"` / `"24:59"` smoothly without lingering on `"00:00"` before completion.

- [ ] **Step 4: Run tests to verify pass**
  - Run: `dotnet test G:\FloatingIsland\FloatingIsland.sln --filter "FullyQualifiedName~FocusTimerServiceTests" --nologo -v minimal`
  - Expected: PASS.

---

### Task 3: Camera Privacy & Meeting Detection (`CameraPrivacyService`, `MeetingDetector`)

**Files:**
- Create: `src/FloatingIsland.Platform/SystemFlyouts/CameraPrivacyService.cs`
- Create: `src/FloatingIsland.Core/SystemFlyouts/MeetingDetector.cs`
- Create: `src/FloatingIsland.Tests/SystemFlyouts/CameraAndMeetingTests.cs`

**Interfaces:**
- Consumes: `MicPrivacyService.IsConsentEntryActive` (internal helper in `FloatingIsland.Platform.SystemFlyouts`).
- Produces:
  - `CameraPrivacyService : IDisposable` in `FloatingIsland.Platform.SystemFlyouts`:
    - `public CameraPrivacyService(Func<List<string>>? readActiveApps = null)`
    - `public bool IsCameraInUse { get; }`
    - `public IReadOnlyList<string> ActiveCameraApps { get; }`
    - `public string ActiveAppsSummary { get; }`
    - `public event Action? StateChanged;`
    - `public void Start()`, `public void Stop()`, `public void SetPollingActive(bool active)`, `internal void PollOnce()`
    - Scans `HKCU` and `HKLM` `SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam` every `1500ms`.
  - `public sealed record MeetingDetectionResult(bool IsInMeeting, string AppDisplayName, bool HasMic, bool HasCamera, DateTimeOffset? StartedAtUtc);`
  - `public sealed class MeetingDetector` in `FloatingIsland.Core.SystemFlyouts`:
    - `public MeetingDetector(Func<DateTimeOffset>? clock = null)`
    - `public MeetingDetectionResult Evaluate(IReadOnlyList<string> activeMicApps, IReadOnlyList<string> activeCameraApps)`
    - Rule 1A: `IsInMeeting == true` when `HasMic || HasCamera` for any known app: `Zoom`→`"Zoom"`, `ms-teams`/`Teams`→`"Teams"`, `Discord`→`"Discord"`, `Zalo`→`"Zalo"`, `CiscoCollabHost`/`Webex`→`"Webex"`, `Slack`→`"Slack"`, `Skype`→`"Skype"`, `WhatsApp`→`"WhatsApp"`, `Telegram`→`"Telegram"` (case-insensitive, strip `.exe` and path). Excludes `obs64`, `FloatingIsland`.
    - Tracks `_startedAtUtc` across polls while meeting stays active; resets to `null` when meeting ends.

- [ ] **Step 1: Write failing tests in `CameraAndMeetingTests.cs`**
  - `CameraPrivacyService_PollsAndClearsOnDeactivate`: injected delegate returns `["Zoom"]` → `IsCameraInUse == true`, `ActiveCameraApps` contains `"Zoom"`; `SetPollingActive(false)` clears state and fires `StateChanged`.
  - `MeetingDetector_MicOnlyDiscordVoice_ReturnsMeeting` (Rule 1A).
  - `MeetingDetector_CameraOnlyTeams_ReturnsMeeting` (Rule 1A).
  - `MeetingDetector_ExcludesObs64AndFloatingIsland_ReturnsNotInMeeting`.
  - `MeetingDetector_TracksSessionStartAndResetsOnLeave`: verify `StartedAtUtc` stays constant across repeated evaluations during the same meeting and resets when both lists become empty.
  - `MeetingDetector_NormalizesExeSuffixAndCase`: `"ms-teams.exe"` → `"Teams"`, `"CiscoCollabHost.exe"` → `"Webex"`.

- [ ] **Step 2: Run tests to verify failure**
  - Run: `dotnet test G:\FloatingIsland\FloatingIsland.sln --filter "FullyQualifiedName~CameraAndMeetingTests" --nologo -v minimal`
  - Expected: FAIL.

- [ ] **Step 3: Implement `CameraPrivacyService.cs` and `MeetingDetector.cs`**
  - Mirror `MicPrivacyService`'s `PeriodicTimer(1500ms)` + `ScanConsentHive` pattern for `ConsentStore\webcam` (reusing `MicPrivacyService.IsConsentEntryActive`).
  - Implement `MeetingDetector` with exact app map and exclusions from Spec §4.4.

- [ ] **Step 4: Run tests to verify pass**
  - Run: `dotnet test G:\FloatingIsland\FloatingIsland.sln --filter "FullyQualifiedName~CameraAndMeetingTests" --nologo -v minimal`
  - Expected: PASS.

---

### Task 4: Standardized Live Activity, `LiveActivityArbitrator`, Satellite Geometry & Hit-Testing

**Files:**
- Modify: `src/FloatingIsland.Core/Notch/OuterPillModeResolver.cs`
- Create: `src/FloatingIsland.Core/Notch/LiveActivityModels.cs`
- Create: `src/FloatingIsland.Core/Notch/LiveActivityArbitrator.cs`
- Modify: `src/FloatingIsland.Core/Notch/PillLayoutMath.cs`
- Modify: `src/FloatingIsland.Core/Notch/IslandPointerTracker.cs`
- Modify: `src/FloatingIsland.Tests/Notch/OuterPillModeResolverTests.cs`
- Create: `src/FloatingIsland.Tests/Notch/LiveActivityArbitratorTests.cs`
- Modify: `src/FloatingIsland.Tests/Notch/PillLayoutMathTests.cs`
- Modify: `src/FloatingIsland.Tests/Notch/IslandPointerTrackerTests.cs`

**Interfaces:**
- Consumes: `OuterPillMode`, `NotchVisualState`, `LogicalRect`.
- Produces:
  - `OuterPillMode` adds `Meeting` and `CameraMic` (preserving existing members).
  - `OuterPillModeResolver.Resolve(..., bool hasWaitingApprovalAgent = false, bool isInMeeting = false, bool hasCameraOrMic = false)` — priority: `SystemFlyout > TransientToast > Recording > AgentWaitingApproval > Media > Meeting > AgentWorking > ActiveTransfer > CameraMic > Clock`.
  - `public enum LiveActivityLeadingKind { None, MediaArt, AgentLogo, RecordingDot, PrivacyDot, FocusTimerIcon, TransferIcon }`
  - `public enum LiveActivityTrailingKind { None, SpectrumBars, ElapsedTime, ReviewBadge, ProgressPercent, CountdownTime }`
  - `public enum SatelliteActivityKind { None, FocusTimer, Recording, AgentWaitingApproval, Media, Meeting, AgentWorking, ActiveTransfer, CameraMic }`
  - `public sealed record LiveActivitySignals(bool HasSystemFlyout, bool HasActiveToast, bool IsFocusActive, bool IsRecording, bool HasWaitingApprovalAgent, bool IsMediaPlaying, bool IsInMeeting, bool HasWorkingAgent, bool HasActiveTransfer, bool HasCameraOrMic);`
  - `public sealed record DualIslandPlan(OuterPillMode MainMode, SatelliteActivityKind SatelliteKind, bool ShowStandaloneMicDot);`
  - `public static class LiveActivityArbitrator`
    - `public static DualIslandPlan Resolve(LiveActivitySignals signals, NotchVisualState visualState)`
  - `PillLayoutMath`:
    - `public const double SatelliteGap = 10.0; public const double SatelliteMaxRight = 684.0;`
    - `public static (bool Fits, LogicalRect Rect) ComputeSatelliteRect(double canvasWidth, double mainWidth, double satelliteWidth, double satelliteHeight, double topOffset, double gap = SatelliteGap, double maxRight = SatelliteMaxRight)`
    - `public static double GetCameraMicSatelliteWidth(bool hasDualDots, bool isUltraThin)` → `(36, 48)` for `FullPill`, `(24, 40)` for `UltraThinStrip`.
  - `IslandPointerTracker.IsPointInteractive(double canvasDipX, double canvasDipY, LogicalRect shellRect, LogicalRect topDragStripRect, bool isWindowMovingOrResizing, LogicalRect? satelliteRect = null)`

- [ ] **Step 1: Write failing tests**
  - `OuterPillModeResolverTests`: verify `Meeting` outranks `AgentWorking`, `ActiveTransfer`, `CameraMic`; `Media` outranks `Meeting`; `CameraMic` outranks `Clock`; all existing calls remain source-compatible.
  - `LiveActivityArbitratorTests`:
    - `FocusActive_AlwaysOwnsSatellite_MainRunsIndependently`: Media + Focus → `(Media, FocusTimer, ShowStandaloneMicDot: false)`.
    - `FocusIdle_DualLongRunning_SplitsTopTwo`: Media + AgentWorking → `(Media, AgentWorking, false)`; Recording + Meeting → `(Recording, Meeting, false)`.
    - `FocusIdle_SingleLongRunning_NoSatelliteInFullPill`: Media only → `(Media, None, false)`.
    - `ToastOrFlyout_KeepsSecondarySatelliteSteady`: Flyout + Media + Meeting → `(SystemFlyout, Meeting, false)`.
    - `AutoSlim_SoloMeetingAndFocusPreemption_SplitsAndFallsBackToDot` *(Review Focus #5)*:
      - `UltraThinStrip` + solo `Meeting` + Focus idle → `SatelliteKind == Meeting`, `ShowStandaloneMicDot == false`.
      - `UltraThinStrip` + solo `Meeting` + Focus active → `SatelliteKind == FocusTimer`, `ShowStandaloneMicDot == true`.
      - `AutoHidden` (`MakeRoom`) + `Meeting` + Focus active → `SatelliteKind == None`.
    - `HiddenOrExpanded_HidesSatellite`: `Expanded` / `Hidden` / `DropToSend` / `IncomingApproval` / `CaptureResult` → `SatelliteKind == None`.
  - `PillLayoutMathTests`:
    - `ComputeSatelliteRect_FitsRightOfCenteredMain`: `canvasWidth=700, mainWidth=280, satW=104, satH=36, top=8` → `Fits == true, Rect.Left == 500, Rect.Top == 8, Rect.Width == 104, Rect.Height == 36`.
    - `ComputeSatelliteRect_WideNotchToastOverflows_ReturnsFitsFalse` *(Review Focus #3)*: `mainWidth=440, satW=112` → `MainRight=570`, `570 + 10 + 112 = 692 > 684` → `Fits == false`.
    - `GetCameraMicSatelliteWidth_MatchesSpec`: single/dual × FullPill/UltraThin → `36, 48, 24, 40`.
  - `IslandPointerTrackerTests`: `IsPointInteractive` returns `true` inside `satelliteRect` and `false` in the gap between Main and Satellite; hovering `satelliteRect` does NOT make `Evaluate(...)` return `true` for Main Island.

- [ ] **Step 2: Run tests to verify failure**
  - Run: `dotnet test G:\FloatingIsland\FloatingIsland.sln --filter "FullyQualifiedName~OuterPillModeResolverTests|FullyQualifiedName~LiveActivityArbitratorTests|FullyQualifiedName~PillLayoutMathTests|FullyQualifiedName~IslandPointerTrackerTests" --nologo -v minimal`
  - Expected: FAIL.

- [ ] **Step 3: Implement Task 4 production files**
  - Extend `OuterPillModeResolver.cs`, create `LiveActivityModels.cs` and `LiveActivityArbitrator.cs`, extend `PillLayoutMath.cs` and `IslandPointerTracker.cs`.
  - Ensure `ShowStandaloneMicDot` is `false` whenever `MainMode is Meeting or CameraMic` OR `SatelliteKind is Meeting or CameraMic`, and `true` only when `signals.HasCameraOrMic` is still active without either pill displaying it.

- [ ] **Step 4: Run tests to verify pass**
  - Run: `dotnet test G:\FloatingIsland\FloatingIsland.sln --filter "FullyQualifiedName~OuterPillModeResolverTests|FullyQualifiedName~LiveActivityArbitratorTests|FullyQualifiedName~PillLayoutMathTests|FullyQualifiedName~IslandPointerTrackerTests" --nologo -v minimal`
  - Expected: PASS.

---

### Task 5: `IslandOrchestrator` & Multi-Monitor Fullscreen Hardening

**Files:**
- Create: `src/FloatingIsland.Core/Notch/IslandOrchestrator.cs`
- Modify: `src/FloatingIsland.Platform/Windowing/WindowStateDetector.cs`
- Create: `src/FloatingIsland.Tests/Notch/IslandOrchestratorTests.cs`
- Modify: `src/FloatingIsland.Tests/Platform/Stage3WindowingTests.cs`

**Interfaces:**
- Consumes: `NotchStateMachine`, `NotchEnvironmentSnapshot`, `NotchVisualState`, `RectPx`.
- Produces:
  - `public sealed record IslandOrchestrationInput(NotchEnvironmentSnapshot Snapshot, bool IsUserInteracting = false, bool HasActionableOrDismissibleToast = false);`
  - `public sealed record IslandOrchestrationResult(NotchVisualState VisualState, bool HasDeferredIncomingApproval, bool HasDeferredCaptureResult, bool PauseToastCountdown, bool PauseCaptureResultTimer, bool EmitMissedTransferToast);`
  - `public sealed class IslandOrchestrator`
    - `public IslandOrchestrator(TimeSpan? collapseDelay = null)`
    - `public NotchVisualState CurrentState { get; }`
    - `public bool HasDeferredIncomingApproval { get; }`
    - `public bool HasDeferredCaptureResult { get; }`
    - `public void ResetCollapseDelay()`
    - `public void NotifyIncomingExpired()` (sets internal pending-missed flag if currently deferred)
    - `public IslandOrchestrationResult Evaluate(IslandOrchestrationInput input, DateTimeOffset now)`
  - `WindowStateDetector`:
    - `internal static bool IsRectIntersectingMonitor(RectPx windowRect, RectPx monitorBounds)`

- [ ] **Step 1: Write failing tests**
  - `IslandOrchestratorTests`:
    - `ExpandedLocked_DefersIncomingApprovalAndCaptureResult`: while `Expanded` (or `DropToSend`), setting `HasIncomingApproval = true` keeps `VisualState == Expanded`, `HasDeferredIncomingApproval == true`; same for `HasCaptureResult` with `PauseCaptureResultTimer == true`.
    - `ExpandedClosed_AutoPromotesDeferredIncomingApproval`: once `IsPinnedOpen = false`, `IsPointerInsideNotch = false`, `IsUserInteracting = false` past collapse delay, promotes to `IncomingApproval` and clears `HasDeferredIncomingApproval`.
    - `SystemFlyout_PausesAndResumesActionableToast` *(Review Focus #1)*: with `HasTransientToast = true`, `HasActionableOrDismissibleToast = true`, `HasSystemFlyout = true` → `PauseToastCountdown == true`; when `HasSystemFlyout = false` → `PauseToastCountdown == false`.
    - `DeferredIncoming_ExpiredWhileExpanded_ClearsBadgeAndQueuesMissedToast` *(Review Focus #2)*: defer incoming under `Expanded` → call `NotifyIncomingExpired()` and evaluate with `HasIncomingApproval = false` → `HasDeferredIncomingApproval == false`, `EmitMissedTransferToast == false` while still expanded → once collapsed, returns `EmitMissedTransferToast == true` exactly once.
    - `GameModeOrExclusiveFullscreen_ClearsDeferredFlagsAndReturnsHidden`.
  - `Stage3WindowingTests`:
    - `IsRectIntersectingMonitor_DifferentMonitor_ReturnsFalse` *(Review Focus #4)*: window `(0, 0, 1920, 1080)` vs Monitor 2 `(1920, 0, 3840, 1080)` → `false`; overlapping window `(1920, 0, 3840, 1080)` → `true`; zero-area edge touch `(0, 0, 1920, 1080)` vs `(1920, 0, 3840, 1080)` → `false`.

- [ ] **Step 2: Run tests to verify failure**
  - Run: `dotnet test G:\FloatingIsland\FloatingIsland.sln --filter "FullyQualifiedName~IslandOrchestratorTests|FullyQualifiedName~Stage3WindowingTests" --nologo -v minimal`
  - Expected: FAIL.

- [ ] **Step 3: Implement `IslandOrchestrator.cs` and update `WindowStateDetector.cs`**
  - `IslandOrchestrator` evaluates interaction lock before forwarding non-locked snapshots to `NotchStateMachine`, passing `HasIncomingApproval: false` / `HasCaptureResult: false` into the underlying machine while locked so the existing `NotchStateMachine` remains untouched and keeps all its unit tests green.
  - In `WindowStateDetector.DetectExclusiveFullscreen`: when `state == NativeMethods.QUNS_RUNNING_D3D_FULL_SCREEN`, if `fg != IntPtr.Zero && fg != _excludedHwnd && !IsIgnoredShellWindow(fg) && !IsOverlayOrToolWindow(fg) && NativeMethods.GetWindowRect(fg, out var d3dRect)`, return `IsRectIntersectingMonitor(new RectPx(d3dRect.Left, d3dRect.Top, d3dRect.Right, d3dRect.Bottom), b)`.

- [ ] **Step 4: Run tests to verify pass**
  - Run: `dotnet test G:\FloatingIsland\FloatingIsland.sln --filter "FullyQualifiedName~IslandOrchestratorTests|FullyQualifiedName~Stage3WindowingTests" --nologo -v minimal`
  - Expected: PASS.

---

### Task 6: Privacy Masking UI (`WpfClipboardMonitor`, `LocalSendTabViewModel`, `IncomingPopupViewModel`, `ClipboardTabView`)

**Files:**
- Modify: `src/FloatingIsland.App/Theme/LucideIcons.xaml`
- Modify: `src/FloatingIsland.App/Services/WpfClipboardMonitor.cs`
- Modify: `src/FloatingIsland.App/ViewModels/LocalSendTabViewModel.cs`
- Modify: `src/FloatingIsland.App/ViewModels/IncomingPopupViewModel.cs`
- Modify: `src/FloatingIsland.App/ViewModels/ClipboardTabViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/Tabs/ClipboardTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml` (only `IncomingApprovalView` `Show`/`Hide` toggle and masked binding)

**Interfaces:**
- Consumes: `AppSettings.MaskSensitivePreviewsByDefault`, `PrivacyMaskFormatter`.
- Produces:
  - Lucide icon resources: `IconTimer`, `IconEye`, `IconEyeOff`.
  - `WpfClipboardMonitor(ClipboardHistoryStore store, Dispatcher dispatcher, AppSettings? settings = null)`
  - `LocalSendTabViewModel`: optional `AppSettings? settings = null` (or `Func<bool>? maskPreviewsProvider`); uses `PrivacyMaskFormatter.FormatOutgoingSentToast`.
  - `IncomingPopupViewModel`: optional `AppSettings? settings = null`; adds `IsPreviewRevealed`, `IsPreviewMasked`, `RevealToggleLabel` (`"Show"` / `"Hide"`), `DisplaySummaryTitle`, `DisplayTextPreview`, `ToggleRevealPreviewCommand`, `event Action? PromptExpiredWhileVisible`, and `CanRevealPreview`.
  - `ClipboardTabViewModel`: adds `[ObservableProperty] private bool _isPrivacyMasked;` (default `false`) and `TogglePrivacyMaskCommand`.

- [ ] **Step 1: Add `IconTimer`, `IconEye`, `IconEyeOff` paths to `LucideIcons.xaml`** (24×24 viewbox stroke icons matching existing Lucide paths).
- [ ] **Step 2: Wire `PrivacyMaskFormatter` into `WpfClipboardMonitor.cs`, `LocalSendTabViewModel.cs`, and `IncomingPopupViewModel.cs`**
  - `WpfClipboardMonitor`: call `FormatClipboardFilesToast`, `FormatClipboardImageToast`, `FormatClipboardTextToast` using `_settings?.MaskSensitivePreviewsByDefault ?? true`.
  - `LocalSendTabViewModel`: call `FormatOutgoingSentToast` on completed transfer toast.
  - `IncomingPopupViewModel`: reset `IsPreviewRevealed = false` at start of `PromptAsync`; keep raw `_rawSummaryTitle`, `_rawTextPreview`, `_fileCount`, `_singleFileName`, `_formattedSize`; recompute `SummaryTitle` / `TextPreview` whenever `IsPreviewRevealed` toggles via `ToggleRevealPreviewCommand`; fire `PromptExpiredWhileVisible` when `request.CancellationToken` cancels while `IsAwaitingDecision`.
  - In `NotchWindow.xaml` `IncomingApprovalView`: add compact `Show`/`Hide` pill button (`RevealToggleLabel`) visible when `CanRevealPreview && IsAwaitingDecision` (allows revealing hidden text preview OR hidden incoming filename(s) before clicking `Accept`).
- [ ] **Step 3: Add `IsPrivacyMasked` toggle & masked row rendering to `ClipboardTabViewModel.cs` and `ClipboardTabView.xaml`**
  - Eye/eye-off button placed right before Pause & Clear in the toolbar (`ToolTip="Mask previews"` / `"Show previews"`, subtle accent tint when active).
  - When `IsPrivacyMasked == true`: text rows display `"••••••••••••"` (preserving timestamp & source app), image thumbnails cover with opaque `{DynamicResource CardHoverBgBrush}` + centered `IconLock` (`14×14`), file rows display `"File hidden"` / `"N files"`.
- [ ] **Step 4: Build solution to verify zero warnings/errors**
  - Run: `dotnet build G:\FloatingIsland\FloatingIsland.sln -c Debug --nologo -v minimal`
  - Expected: `Build succeeded. 0 Warning(s), 0 Error(s)`.

---

### Task 7: Focus Timer UI in `Now` Tab (`Lyrics | Agent | Focus`)

**Files:**
- Modify: `src/FloatingIsland.App/ViewModels/NowTabViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/Tabs/NowTabView.xaml`

**Interfaces:**
- Consumes: `FocusTimerService`, `FocusTimerStatus`, `FocusTimerSnapshot`, `AppSettings.FocusDefaultMinutes`, `IconTimer`.
- Produces:
  - `public enum NowRightPaneKind { Lyrics, Agent, Focus }`
  - `NowTabViewModel` constructor accepts optional `FocusTimerService? focusTimer = null`.
  - Properties: `ActiveRightPane`, `IsLyricsPaneSelected`, `IsAgentPaneSelected`, `IsFocusPaneSelected`, `IsNoMediaFocusSelected`, `ShowAiInRightColumn` (computed getter: `ActiveRightPane == NowRightPaneKind.Agent`), `SelectedFocusMinutes`, `FocusRemainingText`, `FocusStatusText`, `IsFocusRunning`, `IsFocusPaused`, `IsFocusActive`, `IsFocusIdle`.
  - Commands: `SelectLyricsPaneCommand`, `SelectAgentPaneTabCommand`, `SelectFocusPaneCommand`, `SelectFocusPresetCommand` (`string` / `int`), `AdjustFocusMinutesCommand` (`string` / `int` delta), `StartFocusCommand`, `ToggleFocusPauseCommand`, `AddFocusFiveMinutesCommand`, `ResetFocusCommand`.
  - Method: `public void SelectFocusPane()` (switches to `Focus` pane for right-click from Satellite Pill).
  - Events: `event Action<int>? FocusDefaultMinutesChanged;` (persists `AppSettings.FocusDefaultMinutes`), `event Action<string, string>? FocusCompletedToastRequested;`.

- [ ] **Step 1: Extend `NowTabViewModel.cs` with `NowRightPaneKind` and `FocusTimerService` bindings**
  - Keep remembered `ActiveRightPane` when `HasMedia` changes: `IsNoMediaFocusSelected => ActiveRightPane == NowRightPaneKind.Focus`.
  - Sync `FocusTimerService` updates on `Dispatcher` and tick inside `UpdateClock()` / `_positionTimer`.
  - When `FocusTimerService.SessionCompleted` fires: invoke `FocusCompletedToastRequested?.Invoke("Focus complete", $"{(int)Math.Max(1, Math.Round(duration.TotalMinutes))}m session done")` and call `AcknowledgeCompleted()` after emitting.
- [ ] **Step 2: Update `NowTabView.xaml` with shared Focus `DataTemplate` and switchers**
  - Define `FocusPaneTemplate` in `UserControl.Resources`:
    - *Idle:* 3 preset chips (`15m`, `25m`, `45m`), large tabular countdown preview (`25:00`) with `−5` / `+5` buttons, white Apple pill button **`Start Focus`**.
    - *Running / Paused:* large tabular countdown (`24:59`), caption (`Focusing` / `Paused`), compact pills **`Pause`/`Resume`**, **`+5m`**, **`Reset`**.
  - Case 1 (`HasMedia == true`): upgrade `Lyrics | Agent` pill switcher to 3 segments `Lyrics | Agent | Focus`; indigo `6×6` `#6366F1` dot on `Focus` only when `IsFocusActive == true`; keep amber dot + `· Review` on `Agent` only when `HasWaitingApprovalAgent == true`.
  - Case 2 (`HasMedia == false`): keep single-column layout; add compact `Agents | Focus` switcher pill in the card header (switching between the existing agent list and `FocusPaneTemplate` without overwriting remembered `Lyrics`).
- [ ] **Step 3: Build solution to verify zero warnings/errors**
  - Run: `dotnet build G:\FloatingIsland\FloatingIsland.sln -c Debug --nologo -v minimal`
  - Expected: `Build succeeded. 0 Warning(s), 0 Error(s)`.

---

### Task 8: `NotchViewModel` Orchestration, Deferred Pills, iPhone Dot Pills & Single-Canvas Floating Satellite Pill

**Files:**
- Modify: `src/FloatingIsland.App/ViewModels/CaptureTabViewModel.cs`
- Modify: `src/FloatingIsland.App/ViewModels/NotchViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`

**Interfaces:**
- Consumes: `IslandOrchestrator`, `LiveActivityArbitrator`, `LiveActivitySignals`, `DualIslandPlan`, `SatelliteActivityKind`, `MeetingDetector`, `FocusTimerService`, `PillLayoutMath.ComputeSatelliteRect`, `PillLayoutMath.GetCameraMicSatelliteWidth`, `IslandPointerTracker.IsPointInteractive`.
- Produces:
  - `CaptureTabViewModel.SetDeferred(bool isDeferred)` (pauses `_resultAutoDismissTimer` while deferred).
  - `NotchViewModel`:
    - Optional constructor arg `FocusTimerService? focusTimer = null`.
    - `public void SetUserInteracting(bool interacting)`
    - `public void UpdateCameraPrivacy(bool inUse, IReadOnlyList<string> activeApps)`
    - `public void UpdateMicPrivacy(bool inUse, bool isMuted, IReadOnlyList<string> activeApps, string activeAppsSummary)` (keep 3-arg overload if needed).
    - Exposed properties: `ActiveSatelliteKind`, `ShowStandaloneMicDot`, `HasDeferredIncomingApproval`, `HasDeferredCaptureResult`, `IsCameraInUse`, `HasAnyPrivacySensor`, `IsInMeeting`, `MeetingAppName`, `MeetingElapsedText`, `CameraMicLabel`, `HasDualPrivacyDots`, `PrimaryPrivacyDotKind` (`"Camera"` / `"Mic"` / `"MicMuted"`), `IsFocusActive`, `IsFocusPaused`, `FocusRemainingText`, `IsSatelliteUltraThin`.
    - Commands: `OpenDeferredIncomingCommand`, `OpenDeferredCaptureResultCommand`, `OpenFocusPaneCommand`, `HandleSatellitePrimaryClickCommand`, `HandleSatelliteSecondaryClickCommand`.

- [ ] **Step 1: Add `SetDeferred(bool)` to `CaptureTabViewModel.cs`**
  - Include `_isDeferred` in `UpdateResultDismissTimer()` guard so the 8s timer pauses while deferred under `Expanded` / `DropToSend`.
- [ ] **Step 2: Upgrade `NotchViewModel.cs` with `IslandOrchestrator`, `MeetingDetector`, `FocusTimerService`, and `LiveActivityArbitrator`**
  - Wire `IncomingApproval.PromptExpiredWhileVisible += () => _orchestrator.NotifyIncomingExpired()`.
  - Update `EvaluateStateAt(DateTimeOffset now)`:
    - Tick `FocusTimerService`.
    - Evaluate `IslandOrchestrator` with `IsUserInteracting`, `HasActionableOrDismissibleToast = HasActionableToast || HasDismissibleToast`.
    - Pause `_toastTimer` (`isPaused = result.PauseToastCountdown || ((HasActionableToast || HasDismissibleToast) && IsHoveringActionableToast)`).
    - Call `CaptureTab?.SetDeferred(result.PauseCaptureResultTimer)`.
    - If `result.EmitMissedTransferToast`, emit `ShowTransientToast("Missed transfer", "Request expired", "Alert", TimeSpan.FromMilliseconds(2500))`.
    - Evaluate `LiveActivityArbitrator.Resolve(signals, VisualState)` → update `ActiveOuterMode`, `ActiveSatelliteKind`, `ShowStandaloneMicDot`.
  - Wire `OpenDeferredIncomingCommand` / `OpenDeferredCaptureResultCommand` (unpin `Expanded`, set pointer false, evaluate state immediately).
  - Wire satellite click semantics per Spec §4.6 (`FocusTimer`: left Pause/Resume, right `OpenFocusPane`; `AgentWorking`/`AgentWaitingApproval`: left `OpenAgentPane`; `Media`: left Play/Pause, right `Now → Lyrics`; `Meeting`/`CameraMic`: left `ToggleMicMute`; `Recording`: left `Capture`; `ActiveTransfer`: left `LocalSend`).
- [ ] **Step 3: Update `NotchWindow.xaml`**
  - Inside `FullPillView`: add `PillMeetingHost` (`[● 6×6] AppName MM:ss`, click toggles mic mute) and `PillCameraMicHost` (`[●]` or `[● ●]` + `CameraMicLabel`, click toggles mic mute) with **no** mic/camera vector icons; rebind standalone trailing mic dot visibility on `FullPillView` and `UltraThinView` to `ShowStandaloneMicDot` (and use colored privacy dot `#22C55E` / `#F59E0B` / `#6B7280`).
  - Inside `ExpandedView` top bar (right stack next to `BtnSettings`): add clickable deferred pills — amber `● Incoming` (`HasDeferredIncomingApproval`) and blue `● Saved` (`HasDeferredCaptureResult`).
  - Inside `RootGrid` (sibling of `IslandContainer`, `HorizontalAlignment="Left"`, `VerticalAlignment="Top"`, `TranslateTransform x:Name="SatelliteTransform"`): add `SatelliteContainer` containing `SatelliteShadowLayer` + `SatelliteChrome` (hardcoded `Shape="Pill"`, `DynamicResource` brushes) + `SatelliteContentHost` with compact templates for all 8 non-`None` `SatelliteActivityKind`s:
    - `FocusTimer` (`IconTimer` + tabular `MM:ss`, amber/muted when paused)
    - `AgentWorking` (16×16 logo + `MM:ss`)
    - `AgentWaitingApproval` (16×16 logo + amber dot + `Review`)
    - `Media` (20×20 album art + 20×12 `SpectrumBars`)
    - `Meeting` (`6×6` colored dot + `MM:ss`, zero icons, supports `36px` and `24px`)
    - `CameraMic` (pure `6×6` colored dots, `36×36` / `48×36` in `FullPill`, `24×24` / `40×24` in `UltraThinStrip`, zero icons)
    - `Recording` (pulsing red dot + `MM:ss`)
    - `ActiveTransfer` (`IconSend` + `{0:0}%`)
  - Attach `MouseLeftButtonUp` and `MouseRightButtonUp` handlers on `SatelliteContainer`.
- [ ] **Step 4: Update `NotchWindow.xaml.cs`**
  - Register `SpringAnimator` channels: `SatX`, `SatWidth`, `SatHeight`, `SatTop`, `SatCorner`, `SatOpacity`.
  - Add `MeasureFullPillTarget` cases for `OuterPillMode.Meeting` and `OuterPillMode.CameraMic`.
  - Add `ApplySatelliteState(bool snap)` called from `ApplyVisualState` and on `ActiveSatelliteKind` / `ShowStandaloneMicDot` / `HasDualPrivacyDots` / `FocusRemainingText` / `MeetingElapsedText` changes:
    - Compute width/height/topOffset (`Height = 36, Corner = 18, Top = 8` for `FullPill`; `Height = 24, Corner = 12, Top = 6` for `UltraThinStrip`).
    - Call `PillLayoutMath.ComputeSatelliteRect(FixedCanvasWidth, _targetW, satW, satH, satTop)`; if `!Fits` or `SatelliteKind == None`, fade `SatOpacity → 0` and set `SatelliteContainer.IsHitTestVisible = false`.
    - When appearing from hidden (`_curSatOpacity < 0.05`), snap `SatX` to `mainRight - 20.0` before animating to `rect.Left` (liquid split).
  - Pass `GetCurrentSatelliteRect()` (or `null` when hidden/not hit-testable) to `IslandPointerTracker.IsPointInteractive` in `WndProc`. Never include `SatelliteRect` in Main Island's hover-expand `Evaluate` input.
  - Push `_viewModel.SetUserInteracting(keepOpen)` in `OnPointerTick`.
  - Upgrade `_displaySettleTimer` to run two settle passes (`250ms` then `600ms`) after `SystemEvents.DisplaySettingsChanged` for mixed-DPI / `Win+P` reliability.
- [ ] **Step 5: Build solution to verify zero warnings/errors**
  - Run: `dotnet build G:\FloatingIsland\FloatingIsland.sln -c Debug --nologo -v minimal`
  - Expected: `Build succeeded. 0 Warning(s), 0 Error(s)`.

---

### Task 9: App Startup Wiring, Settings Toggles, Full Test Suite & `v2.0.0` Release Build

**Files:**
- Modify: `src/FloatingIsland.Platform/SystemFlyouts/MicPrivacyService.cs`
- Modify: `src/FloatingIsland.App/App.xaml.cs`
- Modify: `src/FloatingIsland.App/ViewModels/SettingsViewModel.cs`
- Modify: `src/FloatingIsland.App/Views/SettingsWindow.xaml`

**Interfaces:**
- Consumes: `CameraPrivacyService`, `FocusTimerService`, `AppSettings.MaskSensitivePreviewsByDefault`, `AppSettings.EnableCameraPrivacyIndicator`, `AppSettings.FocusDefaultMinutes`, Tasks 6–8 constructors/events.
- Produces: complete end-to-end Wave 2 wiring and freshly packaged `v2.0.0` release artifacts.

- [ ] **Step 1: Update `SettingsViewModel.cs` & `SettingsWindow.xaml`**
  - Add `[ObservableProperty]` `MaskSensitivePreviewsByDefault` and `EnableCameraPrivacyIndicator`, initialized from `_settings`, saved on change, triggering `Stage3SettingsChanged` / `VisualSettingsChanged`.
  - Add toggle rows in `SettingsWindow.xaml`:
    - `"Che nội dung nhạy cảm mặc định"` (`MaskSensitivePreviewsByDefault`) with short Vietnamese description (ảnh hưởng copy toast và preview thông báo đến).
    - `"Chỉ báo Camera"` (`EnableCameraPrivacyIndicator`) directly beside `"Chỉ báo micro đang dùng"` (independent toggle).
- [ ] **Step 2: Wire `CameraPrivacyService`, `FocusTimerService`, and `_settings` in `App.xaml.cs`**
  - Instantiate `_cameraPrivacyService = new CameraPrivacyService()` and `_focusTimerService = new FocusTimerService()`.
  - Pass `_settings` to `LocalSendTabViewModel`, `IncomingPopupViewModel`, `WpfClipboardMonitor`, and pass `_focusTimerService` to `NowTabViewModel` and `NotchViewModel`.
  - Persist `nowVm.FocusDefaultMinutesChanged += mins => { _settings.FocusDefaultMinutes = mins; try { _settingsStore.Save(_settings); } catch { } };`.
  - Wire `nowVm.FocusCompletedToastRequested` → `notchVm.ShowTransientToast(title, sub, "Check", TimeSpan.FromMilliseconds(4000))`.
  - Update `ApplyStage3FlyoutStates()` and `_windowStateDetector.StateChanged` so `_micPrivacyService` and `_cameraPrivacyService` poll **independently** (gated by their own settings toggle AND `!notchVm.IsGameModeActive`).
  - Add `public IReadOnlyList<string> ActiveApps { get; }` to `MicPrivacyService` (matching `CameraPrivacyService`, stored alongside `_activeAppsSummary` inside `_gate`).
  - Forward `_cameraPrivacyService.StateChanged` → `notchVm.UpdateCameraPrivacy(...)` and `_micPrivacyService.StateChanged` → `notchVm.UpdateMicPrivacy(..., _micPrivacyService.ActiveApps, ...)`.
  - Dispose `_cameraPrivacyService` in `OnExit`.
- [ ] **Step 3: Run full build and unit test suite**
  - Run: `dotnet build G:\FloatingIsland\FloatingIsland.sln -c Debug --nologo -v minimal; if ($LASTEXITCODE -eq 0) { dotnet test G:\FloatingIsland\FloatingIsland.sln --no-build -c Debug --nologo -v minimal }`
  - Expected: `0 Warning(s), 0 Error(s)` and `Failed: 0, Skipped: 0` (230 existing + all new Wave 2 tests).
- [ ] **Step 4: Build ready-to-install `v2.0.0` release (`AGENTS.md` mandatory)**
  - Run: `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version 2.0.0`
  - Expected: Exit code 0; fresh `publish\FloatingIsland-v2.0.0-Setup.exe`, `publish\FloatingIsland-v2.0.0-win-x64\FloatingIsland.exe`, and `publish\SHA256SUMS.txt`. Never kill a running `FloatingIsland.exe`.
