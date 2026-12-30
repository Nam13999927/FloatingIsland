# Native WPF am-lyrics Sync & Motion Upgrade Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Port `binimum/am-lyrics` word-synced KPoe/LyricsPlus sourcing, analytical spring/cascade motion, soft-edge horizontal gradient word wipe, and breathing interlude indicators natively into WPF + `FloatingIsland.Core`, while tightening SMTC clock convergence and duration matching.

**Architecture:** Pure math and JSON parsing live in WPF-free `FloatingIsland.Core.Media` classes (`LyricMotionMath`, `LyricWordWipeMath`, `InstrumentalMotionMath`, `KpoeLyricsParser`) consumed by `SyncedLyricsService`, `MediaTimelineClock`, `PillLyricStrip`, and `LyricsCanvas`. A thin shared WPF helper (`LyricWipeBrushHelper`) builds frozen `LinearGradientBrush` opacity masks only for the 1–2 tokens actively wiping per frame, keeping RAM overhead < 1–2 MB and idle CPU at 0%.

**Tech Stack:** .NET 8, C# 12, WPF (`DrawingContext`, `LinearGradientBrush`, `FormattedText`, `CompositionTarget.Rendering`), `System.Text.Json`, xUnit.

**Spec:** [2026-12-29-am-lyrics-sync-motion-design.md](file:///G:/FloatingIsland/docs/superpowers/specs/2026-12-29-am-lyrics-sync-motion-design.md)

## Global Constraints

- Zero WebView2 / Chromium / JavaScript runtime.
- Zero island width changes (`FullPill`, `UltraThin`, `Satellite`, `Expanded`).
- Zero new Settings UI toggles (reuse existing `LyricsSyncEnabled`, `ShowLyricsOnPill`, `EnableEstimatedWordSweep`, `ReducedMotion`, and per-app/device/track offset controls).
- Zero `MediaAppTimingProfiles` baseline constant changes.
- Zero per-frame `FormattedText` allocations and zero unfrozen WPF brushes left in `DrawingContext`; active RAM delta < 1–2 MB; strict idle render gating (`CompositionTarget.Rendering` detaches when idle).
- `ReducedMotion` accessibility mode stays instant-switch with zero continuous rendering.
- Vietnamese diacritics remain intact across tokenization and wipe rendering.
- Per `AGENTS.md`, final completion runs full Release tests + `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version 2.4.1` without killing any running `FloatingIsland.exe`.

## Review Focus

1. Zero-duration or overlapping syllable spans from KPoe (`duration == 0` or `end <= start`) never produce `NaN`, division by zero, or backward wipe artifacts — pinned in Task 2 (`EvaluateWordWipe_ZeroDurationOrReversedSpan_ReturnsFiniteNoNaN`) and Task 4 (`Parse_ZeroDurationAndOverlappingSyllables_ProducesSafeFiniteSpans`).
2. Tiny or single-char connected tokens (`width < feather * 0.5`, CJK) still yield `LitEdgeDip < DimEdgeDip` and finite gradient stops transitioning cleanly to `Sung` — pinned in Task 2 (`EvaluateWordWipe_TinyConnectedToken_MaintainsOrderedFiniteEdgesAndReachesSung`).
3. Short instrumental gaps (`4500ms–5500ms`) where unscaled entry/exit stages would overlap stay continuous with `LayerOpacity`/`DotOpacities` in `[0, 1]` and `DotScales` in `[0.2, 1.2]` across `[0, durationMs]` — pinned in Task 3 (`EvaluateInstrumentalDots_ShortGaps4500And5000Ms_RemainBoundedAndFinite`).
4. Slow playback rate (`0.5x`) with near-max negative slew (`-1150ms`) in `MediaTimelineClock` stays strictly monotonic (`cur >= prev` every `10ms`) with zero backward tick — pinned in Task 6 (`Reconcile_SlowPlaybackRateWithLargeNegativeSlew_RemainsStrictlyMonotonic`).
5. KPoe mirror returning HTTP 200 with empty `lyrics: []` or mismatched `metadata.title`/`metadata.artist` falls through to subsequent mirrors and `lrc.red`/`LRCLIB` without caching an invalid result — pinned in Task 5 (`GetLyricsAsync_KpoeEmptyOrMismatchedMetadata_FallsThroughToNextMirrorAndLrcRed`).

---

### Task 1: Analytical Spring & Word-Wipe Feather Math (`LyricMotionMath`)

**Files:**
- Create: `src/FloatingIsland.Core/Media/LyricMotionMath.cs`
- Test: `src/FloatingIsland.Tests/Media/LyricMotionMathTests.cs`

**Interfaces:**
- Consumes: none.
- Produces (`namespace FloatingIsland.Core.Media`, `public static class LyricMotionMath`):
  - `public const double ContinuousWipeMaxGapMs = 50.0;`
  - `public const double LineHoldMaxEndOffsetMs = 280.0;`
  - `public const double NormalWordSpringDurationSec = 2.0;`
  - `public static (double Position, double Velocity) SampleSpring(double position, double velocity, double timeSec, double frequency, double damping)`
  - `public static (double Frequency, double Damping) GetSbsLineSpringParams(double gapSec)`
  - `public static int GetSpringSettlingDurationMs(double frequency, double damping)`
  - `public static int GetLineChangeSettlingDurationMs(double gapSec, bool isWordSynced)`
  - `public static int GetLineChangeLookAheadMs(double gapSec, bool isWordSynced)`
  - `public static double EvaluateNormalWordLiftProgress(double elapsedSec)`
  - `public static double ComputeWordWipeFeatherDip(double fontSizeDip, int charCount, bool isCjk)`
  - `public static bool IsCjkText(ReadOnlySpan<char> text)`

- [ ] **Step 1: Write failing tests in `src/FloatingIsland.Tests/Media/LyricMotionMathTests.cs`**

Cover:
- `SampleSpring_AllThreeDampingRegimes_ConvergeTowardZero`:
  - `timeSec <= 0` returns exact `(position, velocity)`.
  - Critically damped (`frequency = 10.0, damping = 10.0`), overdamped (`frequency = 10.0, damping = 14.0`), and underdamped (`frequency = 10.0, damping = 9.0`) all start at `(1.0, 0.0)`, stay finite, and reach `|Position| < 0.01` by `timeSec = 1.5`.
- `GetSbsLineSpringParams_ClampsGapAndMatchesAmLyricsFormula`:
  - `gapSec = 0.0` matches `gapSec = 0.2` (`response = 0.58`, `dampingRatio = 0.92`).
  - `gapSec = 2.0` matches `gapSec = 0.75` (`response = 0.75`, `dampingRatio = 0.82`).
- `GetLineChangeLookAheadMs_WordVsLineSynced`:
  - Line-synced uses `(10.0, 9.0)` settling duration * `0.58` (rounded).
  - Word-synced lookahead increases monotonically from `gapSec = 0.2` to `gapSec = 0.75` and stays in `(250, 900)`.
- `EvaluateNormalWordLiftProgress_BoundedSpringLift`:
  - `elapsedSec <= 0` returns `0.0`; `elapsedSec >= 2.0` returns `1.0`; mid-flight (`0.35s`) is strictly between `0.0` and `1.0` matching `1 - SampleSpring(1, 0, 0.35, Math.Sqrt(14.0), 3.5).Position` clamped to `[0, 1]`.
- `ComputeWordWipeFeatherDip_CjkVsLatinAndLongWordExtra`:
  - CJK at `12.0`: `12.0 * 0.30 = 3.6`.
  - Short Latin (`charCount = 4`) at `12.0`: `12.0 * 0.75 = 9.0`.
  - Long Latin (`charCount >= 16`) at `12.0`: `12.0 * (0.75 + 0.45) = 14.4`.
- `IsCjkText_ClassifiesVietnameseLatinAndCjk`:
  - `"Xin chào thế giới"` → `false`; `"世界你好"` → `true`; `"안녕"` → `true`; `"   "` → `false`.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --filter "FullyQualifiedName~LyricMotionMathTests" --nologo --verbosity minimal`
Expected: FAIL (`LyricMotionMath` does not exist).

- [ ] **Step 3: Implement `src/FloatingIsland.Core/Media/LyricMotionMath.cs`**

Port the exact analytical formulas from Spec §4.1:
- `SampleSpring`: branch on `diff = frequency * frequency - damping * damping` (`Math.Abs(diff) < 1e-6` critically damped, `< 0` overdamped, `> 0` underdamped); return `(position, velocity)` when `timeSec <= 0`.
- `GetSbsLineSpringParams`: `clamped = Math.Clamp(gapSec, 0.2, 0.75)`, `norm = (clamped - 0.2) / 0.55`, `dampingRatio = 0.82 + (1.0 - norm) * 0.1`, `response = 0.58 + norm * 0.17`, `frequency = 2.0 * Math.PI / response`, `damping = dampingRatio * frequency`.
- `GetSpringSettlingDurationMs`: underdamped (`zeta < 1`) closed-form `Math.Round(Math.Log(1000.0 / Math.Sqrt(1.0 - zeta * zeta)) / Math.Max(1e-6, damping) * 1000.0)`; otherwise step `0.01..3.0s` (step `0.01`) until `Math.Abs(pos) < 0.001 && Math.Abs(vel / frequency) < 0.001`, fallback `3000`.
- `GetLineChangeSettlingDurationMs`: line-synced uses `(10.0, 9.0)`; word-synced uses `GetSbsLineSpringParams(gapSec)`.
- `GetLineChangeLookAheadMs`: `(int)Math.Round(GetLineChangeSettlingDurationMs(gapSec, isWordSynced) * 0.58)`.
- `EvaluateNormalWordLiftProgress`: `elapsedSec <= 0` → `0.0`; `>= 2.0` → `1.0`; else `Math.Clamp(1.0 - SampleSpring(1.0, 0.0, elapsedSec, Math.Sqrt(14.0), 3.5).Position, 0.0, 1.0)`.
- `ComputeWordWipeFeatherDip`: CJK → `fontSizeDip * 0.30`; Latin → `fontSizeDip * (0.75 + 0.45 * Math.Clamp((charCount - 6) / 10.0, 0.0, 1.0))`.
- `IsCjkText`: count non-whitespace chars; return `nonWs > 0 && cjk * 2 >= nonWs` using Unicode blocks `0x3040–0x30FF`, `0x3400–0x9FFF`, `0xAC00–0xD7AF`, `0xF900–0xFAFF`.

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --filter "FullyQualifiedName~LyricMotionMathTests" --nologo --verbosity minimal`
Expected: PASS (all tests green).

- [ ] **Step 5: Commit**

Run: `git add src/FloatingIsland.Core/Media/LyricMotionMath.cs src/FloatingIsland.Tests/Media/LyricMotionMathTests.cs && git commit -m "feat(media): add analytical lyric spring and feather math"` *(PowerShell: use `;` instead of `&&`)*

---

### Task 2: Horizontal Soft-Edge Gradient Word Wipe & Active Wipe Tip (`LyricWordWipeMath`)

**Files:**
- Create: `src/FloatingIsland.Core/Media/LyricWordWipeMath.cs`
- Test: `src/FloatingIsland.Tests/Media/LyricWordWipeMathTests.cs`

**Interfaces:**
- Consumes: `LyricMotionMath.ContinuousWipeMaxGapMs` (caller connectivity logic).
- Produces (`namespace FloatingIsland.Core.Media`):
  - `public enum WordWipePhase { Unsung, Wiping, Sung }`
  - `public readonly record struct WordWipeGradient(WordWipePhase Phase, double LitEdgeDip, double DimEdgeDip)`
  - `public readonly record struct WipeTokenSpan(double X, double Width, double StartMs, double EndMs)`
  - `public static class LyricWordWipeMath`:
    - `public static WordWipeGradient EvaluateWordWipe(double posMs, double startMs, double endMs, double widthDip, double featherDip, bool connectedLeft, bool connectedRight)`
    - `public static double ComputeActiveWipeTipX(IReadOnlyList<WipeTokenSpan> tokens, double posMs)`

- [ ] **Step 1: Write failing tests in `src/FloatingIsland.Tests/Media/LyricWordWipeMathTests.cs`**

Cover:
- `EvaluateWordWipe_IsolatedWord_ZeroPopBoundaries`:
  - `posMs <= startMs` → `WordWipePhase.Unsung`.
  - Just past `startMs` (`t ≈ 0`) → `Wiping`, `LitEdgeDip ≈ -feather`, `DimEdgeDip ≈ 0`.
  - Just before `endMs` (`t ≈ 1`) → `Wiping`, `LitEdgeDip ≈ width`, `DimEdgeDip ≈ width + feather`.
  - `posMs >= endMs` → `WordWipePhase.Sung`.
- `EvaluateWordWipe_ConnectedSyllables_AreC0ContinuousAcrossSeam`:
  - Syllable A (`width=40, feather=10, connectedLeft=false, connectedRight=true, [1000, 1400]`) at `posMs = 1400` ends with `LitEdgeDip = 35.0, DimEdgeDip = 45.0` (50% lit at seam `x = 40`).
  - Syllable B (`width=40, feather=10, connectedLeft=true, connectedRight=false, [1400, 1800]`) just after `1400` starts with `LitEdgeDip ≈ -5.0, DimEdgeDip ≈ 5.0` (50% lit at seam `x = 0`).
  - Syllable A glides through tail `[1400, 1520]` (`min(120, 400*0.35) = 120ms`) reaching `LitEdgeDip = 40.0` at `1520` and `Sung` at `>= 1520`.
- `EvaluateWordWipe_ZeroDurationOrReversedSpan_ReturnsFiniteNoNaN`:
  - `endMs == startMs` and `endMs < startMs` never return `NaN`/`Infinity`; `posMs <= startMs` → `Unsung`; `posMs > startMs` → `Sung`.
- `EvaluateWordWipe_TinyConnectedToken_MaintainsOrderedFiniteEdgesAndReachesSung`:
  - `width = 2.0, feather = 9.0, connectedLeft = true, connectedRight = true`: throughout `[startMs, endMs + tailMs]`, `LitEdgeDip` and `DimEdgeDip` are finite, `DimEdgeDip > LitEdgeDip`, and past `endMs + tailMs` phase is `Sung`.
- `ComputeActiveWipeTipX_MonotonicAcrossTokensAndGaps`:
  - Before first token → `tokens[0].X`.
  - Mid token 0 → linearly interpolated `X + Width * t`.
  - Mid gap between token 0 and token 1 → linearly interpolated from `tokens[0].X + tokens[0].Width` to `tokens[1].X`.
  - After last token → `tokens[^1].X + tokens[^1].Width`.
  - Empty list → `0.0`.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --filter "FullyQualifiedName~LyricWordWipeMathTests" --nologo --verbosity minimal`
Expected: FAIL (`LyricWordWipeMath` does not exist).

- [ ] **Step 3: Implement `src/FloatingIsland.Core/Media/LyricWordWipeMath.cs`**

Follow Spec §4.1 exact math:
- Clamp `width = Math.Max(1.0, widthDip)`, `feather = Math.Max(1.0, featherDip)`.
- Handle `endMs <= startMs` cleanly: `posMs <= startMs` → `Unsung`, else `Sung` (avoid `duration == 0` division).
- `tailMs = connectedRight ? Math.Min(120.0, (endMs - startMs) * 0.35) : 0.0`.
- `posMs <= startMs` → `Unsung`; `posMs >= endMs + tailMs` → `Sung`.
- `startLitEdge = connectedLeft ? -feather * 0.5 : -feather`, `endLitEdge = connectedRight ? width - feather * 0.5 : width`.
- During `[startMs, endMs]`, lerp `litEdge` from `startLitEdge` to `endLitEdge`; during `(endMs, endMs + tailMs]`, lerp from `endLitEdge` to `width`. `dimEdge = litEdge + feather`.
- `ComputeActiveWipeTipX`: linear interpolation inside tokens and across gaps.

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --filter "FullyQualifiedName~LyricWordWipeMathTests" --nologo --verbosity minimal`
Expected: PASS.

- [ ] **Step 5: Commit**

Run: `git add src/FloatingIsland.Core/Media/LyricWordWipeMath.cs src/FloatingIsland.Tests/Media/LyricWordWipeMathTests.cs; git commit -m "feat(media): add horizontal gradient word wipe math"`

---

### Task 3: Quantized Breathing & 2-Stage Collapse Interlude Motion (`InstrumentalMotionMath`)

**Files:**
- Create: `src/FloatingIsland.Core/Media/InstrumentalMotionMath.cs`
- Test: `src/FloatingIsland.Tests/Media/InstrumentalMotionMathTests.cs`

**Interfaces:**
- Consumes: none.
- Produces (`namespace FloatingIsland.Core.Media`):
  - `public readonly record struct InstrumentalDotState(double Scale, double Opacity)`
  - `public readonly record struct InstrumentalDotsFrame(double LayerOpacity, InstrumentalDotState Dot0, InstrumentalDotState Dot1, InstrumentalDotState Dot2)`
  - `public static class InstrumentalMotionMath`:
    - `public const double EntryFadeMs = 800.0;`
    - `public const double DotStaggerMs = 60.0;`
    - `public const double CountdownStartMs = 1000.0;`
    - `public const double BreathSettlePadMs = 200.0;`
    - `public const double ExitStage1Ms = 1000.0;`
    - `public const double ExitScaleStage2Ms = 300.0;`
    - `public const double ExitOpacityStage2Ms = 500.0;`
    - `public const double BreathMinScale = 0.9;`
    - `public const double BreathMaxScale = 1.2;`
    - `public const double ExitMinScale = 0.2;`
    - `public static InstrumentalDotsFrame EvaluateInstrumentalDots(double elapsedMs, double durationMs, bool reducedMotion)`

- [ ] **Step 1: Write failing tests in `src/FloatingIsland.Tests/Media/InstrumentalMotionMathTests.cs`**

Cover:
- `EvaluateInstrumentalDots_At8000Ms_UsesExactAmLyricsStageTimings`:
  - At `elapsedMs = 0`: `Dot0.Opacity == 0`, `Dot1.Opacity == 0`, `Dot2.Opacity == 0`, `LayerOpacity == 1.0`.
  - At `elapsedMs = 200`: `Dot0.Opacity > Dot1.Opacity > Dot2.Opacity` (60ms stagger).
  - At `elapsedMs = 1000`: all 3 dots settled around `0.25`.
  - During breathing (`1000..6500`, probed every `50ms`): all dot scales in `[0.9, 1.2]`.
  - Countdown order at `elapsedMs = 3500`: `Dot0.Opacity >= Dot1.Opacity >= Dot2.Opacity`.
  - Exit stage 1 (`elapsedMs = 7500`): `LayerOpacity == 1.0`, scale swells to `1.2`.
  - Exit stage 2 (`elapsedMs = 7950`): `LayerOpacity < 0.2`, scale shrinks toward `0.2`.
- `EvaluateInstrumentalDots_ShortGaps4500And5000Ms_RemainBoundedAndFinite`:
  - Sweep `durationMs` in `{4500.0, 5000.0}` every `25ms` from `0` to `durationMs`: all `LayerOpacity` and `Dot*.Opacity` are finite in `[0.0, 1.0]`, all `Dot*.Scale` are finite in `[0.2, 1.2]`.
- `EvaluateInstrumentalDots_ReducedMotion_StaticScaleAndLayerFadeOnly`:
  - All `Dot*.Scale == 1.0` across entire timeline; `LayerOpacity` fades in `0 -> 1` then out `1 -> 0`.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --filter "FullyQualifiedName~InstrumentalMotionMathTests" --nologo --verbosity minimal`
Expected: FAIL (`InstrumentalMotionMath` does not exist).

- [ ] **Step 3: Implement `src/FloatingIsland.Core/Media/InstrumentalMotionMath.cs`**

Port `am-lyrics/src/InstrumentalMotion.ts` per Spec §4.1:
- Stage scaling:
  - When `durationMs >= 7000.0`: exact `am-lyrics` constants (`exitLead = 1500`, `exitStage1 = 1000`, `exitScaleStage2 = 300`, `exitOpacityStage2 = 500`, `entryFade = 800`, `countdownStart = 1000`).
  - When `durationMs < 7000.0`: `exitLead = Math.Min(1500.0, durationMs * 0.30)`, split proportionally (`1000/1500`, `300/1500`, `500/1500`), `exitStart = Math.Max(1.0, durationMs - exitLead)`, `entryFade = Math.Min(EntryFadeMs, exitStart * 0.45)`, `countdownStart = Math.Min(exitStart, Math.Max(entryFade, CountdownStartMs * (durationMs / 7000.0)))`.
- Quantized cosine breathing with `breathCount = Math.Max(1, (int)Math.Floor((exitStart / 1000.0) * 0.25))` and `animDur = Math.Max(100.0, halfBreathMs - BreathSettlePadMs * 2)`.
- Cubic-bezier Y solver (10-iteration Newton/bisection matching `am-lyrics`): `(0.25, 0.1, 0.25, 1.0)` for exit stage 1, `(0.42, 0.0, 1.0, 1.0)` for exit stage 2.
- Clamp `durationMs <= 0` safely to all-zero frame (no `NaN`).

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --filter "FullyQualifiedName~InstrumentalMotionMathTests" --nologo --verbosity minimal`
Expected: PASS.

- [ ] **Step 5: Commit**

Run: `git add src/FloatingIsland.Core/Media/InstrumentalMotionMath.cs src/FloatingIsland.Tests/Media/InstrumentalMotionMathTests.cs; git commit -m "feat(media): add breathing and collapse interlude motion math"`

---

### Task 4: KPoe / LyricsPlus v2 JSON Parser (`KpoeLyricsParser`)

**Files:**
- Create: `src/FloatingIsland.Core/Media/KpoeLyricsParser.cs`
- Test: `src/FloatingIsland.Tests/Media/KpoeLyricsParserTests.cs`

**Interfaces:**
- Consumes: `LyricLine`, `LyricWord`, `LrcParser.FinalizeLines`.
- Produces (`namespace FloatingIsland.Core.Media`):
  - `public sealed record KpoeParseResult(IReadOnlyList<LyricLine> Lines, bool IsWordSynced, string ProviderLabel, string? Title, string? Artist, double? DurationSeconds)`
  - `public static class KpoeLyricsParser`:
    - `public static KpoeParseResult? Parse(string? json)`
    - `public static double ToMilliseconds(JsonElement element, double fallback = 0.0)`

- [ ] **Step 1: Write failing tests in `src/FloatingIsland.Tests/Media/KpoeLyricsParserTests.cs`**

Cover:
- `Parse_WordSyncedApplePayload_BuildsExactCharSpansAndPartConcatenation`:
  - `syllabus` with `[{"text":"Hel","time":1000,"duration":300,"part":true},{"text":"lo","time":1300,"duration":300,"part":false},{"text":"world","time":1700,"duration":500,"part":false}]`.
  - Asserts `line.Text == "Hello world"`, `Words.Count == 3`, `Words[0]` (`"Hel"`, `CharStart=0`, `CharLength=3`), `Words[1]` (`"lo"`, `CharStart=3`, `CharLength=2`), `Words[2]` (`"world"`, `CharStart=6`, `CharLength=5`).
  - Asserts `IsWordSynced == true`, `ProviderLabel == "Apple Music"`.
- `Parse_AcceptsDataLyricsAndDataArrayShapes`:
  - Tests both `{"data":{"lyrics":[...]}}` and `{"data":[...]}`.
- `Parse_CjkLineWithoutSpaces_DoesNotInsertPhantomSpaces`:
  - CJK characters with `part: true` / `part: false` preserve clean text when `entry.text` has no spaces (or matches `part` flag).
- `Parse_BackgroundVocalAndTransliteration_EmitsBackingLineAndSecondaryText`:
  - Syllable with `isBackground: true` emits a separate `LyricLine` with `IsBackingVocal == true`.
  - `transliteration.text` distinct from primary populates `SecondaryText`; identical text leaves `SecondaryText == null`.
- `Parse_LineTypePayload_SkipsSyllablesAndMarksLineSynced`:
  - `{"type":"Line","lyrics":[...]}` yields `IsWordSynced == false` and `Words == null`.
- `Parse_ZeroDurationAndOverlappingSyllables_ProducesSafeFiniteSpans`:
  - Multi-syllable line containing `duration: 0` and overlapping `time`/`duration` values produces non-empty `Words` with `End >= Start` and zero exceptions.
- `Parse_MalformedOrEmptyJson_ReturnsNull`:
  - `null`, `""`, `"{bad"`, `{"lyrics":[]}` all return `null`.
- `ToMilliseconds_MatchesAmLyricsIntegerVsFractionalSecondsRule`:
  - `1500` (int) → `1500.0`; `1.5` (float) → `1500.0`; `"2400"` (string) → `2400.0`; `-5` → `0.0`.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --filter "FullyQualifiedName~KpoeLyricsParserTests" --nologo --verbosity minimal`
Expected: FAIL (`KpoeLyricsParser` does not exist).

- [ ] **Step 3: Implement `src/FloatingIsland.Core/Media/KpoeLyricsParser.cs`**

Follow Spec §4.2:
- `ToMilliseconds`: exact `am-lyrics` rule (`!IsInteger` → `Math.Round(num * 1000.0)`; integer → `Math.Max(0.0, Math.Round(num))`; string parsed with `NumberStyles.Float, CultureInfo.InvariantCulture`).
- Format `metadata.source`/`metadata.provider` cleanly (`apple` → `"Apple Music"`, `musixmatch` → `"Musixmatch"`, `qq` → `"QQ"`, `spotify` → `"Spotify"`, `deezer` → `"Deezer"`, fallback `"LyricsPlus"`).
- Extract optional `metadata.title`, `metadata.artist`, `metadata.duration` (normalize `>= 10000` ms to seconds).
- Reconstruct text and `LyricWord` spans cleanly from `syllabus[]` / `words[]`, checking `part` and `IsCjkText` so no phantom spaces appear inside compound Latin words or CJK runs.
- For single-syllable `duration == 0`, span to `lineEnd`; for multi-syllable `duration == 0`, set `End = Start`.
- Run final list through `LrcParser.FinalizeLines(list)`.

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --filter "FullyQualifiedName~KpoeLyricsParserTests" --nologo --verbosity minimal`
Expected: PASS.

- [ ] **Step 5: Commit**

Run: `git add src/FloatingIsland.Core/Media/KpoeLyricsParser.cs src/FloatingIsland.Tests/Media/KpoeLyricsParserTests.cs; git commit -m "feat(media): add KPoe v2 lyrics JSON parser"`

---

### Task 5: KPoe Multi-Mirror Stage, Tighter Duration Guard & Cache v5 (`SyncedLyricsService`)

**Files:**
- Modify: `src/FloatingIsland.Core/Media/SyncedLyricsService.cs`
- Modify: `src/FloatingIsland.Tests/Media/SyncedLyricsServiceTests.cs`

**Interfaces:**
- Consumes: `KpoeLyricsParser.Parse`, `MediaMetadataNormalizer`.
- Produces: updated `SyncedLyricsService` (Stage 0 `FetchKpoeAsync` before `lrc.red` → `LRCLIB` → `AMLL TTML DB` / `NetEase`; `DurationMatchToleranceSeconds = 5.0`; `TightWordDurationSeconds = 3.5`; `-12.0 * durDiff` penalty; `lyrics-cache-v5`).

- [ ] **Step 1: Add failing KPoe & tightened-duration tests in `src/FloatingIsland.Tests/Media/SyncedLyricsServiceTests.cs`**

Also add `private static bool IsKpoeUri(string uri) => uri.Contains("lyricsplus") || uri.Contains("lyrics-plus-backend");` and update existing catch-all mock handlers (the ones checking `lrc.red` / `lrclib.net`) to return `404` for KPoe URIs so existing fallback tests isolate their intended stage.

Add tests:
- `GetLyricsAsync_KpoeAppleWordSynced_ReturnsImmediatelyWithoutCallingLrcRed`: primary mirror `lyricsplus.binimum.org` returns Apple Music word-synced payload with matching `metadata.duration = 180`; asserts `Found`, `IsWordSynced`, `ProviderName == "Apple Music"`, and `lrc.red` / `lrclib.net` never called.
- `GetLyricsAsync_KpoePrimaryMirrorFails_FallsBackToSecondMirror`: `lyricsplus.binimum.org` returns 500; second mirror returns valid word-synced lyrics → succeeds.
- `GetLyricsAsync_KpoeEmptyOrMismatchedMetadata_FallsThroughToNextMirrorAndLrcRed`: mirror 1 returns HTTP 200 `{"lyrics":[]}`, mirror 2 returns HTTP 200 with mismatched `metadata.title: "Wrong Track"` → neither is accepted or cached, falls through cleanly to `lrc.red`.
- `GetLyricsAsync_KpoeMissingDuration_CapsAtQuality2AndRejectsLongLastLine`:
  - Subcase A: KPoe word-synced without `metadata.duration` and `lastLineEnd <= target + 5s`, while `lrc.red` returns duration-verified word-synced → `lrc.red` (`Quality = 3`) wins over KPoe (`Quality = 2`).
  - Subcase B: KPoe without `metadata.duration` whose last line ends at `target + 12s` → rejected with `IsDurationMismatch == true` when nothing else matches.
- `GetLyricsAsync_DurationDiff6Seconds_RejectedUnderTight5SecondTolerance`: candidate with `186s` vs `180s` track duration is rejected (previously passed under `8s`).

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --filter "FullyQualifiedName~SyncedLyricsServiceTests" --nologo --verbosity minimal`
Expected: FAIL (KPoe stage not implemented; `8.0s` tolerance still accepts `6.0s` diff).

- [ ] **Step 3: Update `src/FloatingIsland.Core/Media/SyncedLyricsService.cs`**

Per Spec §4.2:
- Change default cache folder from `"lyrics-cache-v4"` to `"lyrics-cache-v5"`.
- Update `DurationMatchToleranceSeconds = 5.0`, `TightWordDurationSeconds = 3.5`, and change duration penalty from `durDiff * 5.0` to `durDiff * 12.0` across candidate scoring.
- Add `KpoeServers` array:
  `["https://lyricsplus.binimum.org", "https://lyricsplus-seven.vercel.app", "https://lyricsplus.prjktla.workers.dev", "https://lyrics-plus-backend.vercel.app"]`.
- Add `KpoeSourceOrder = "apple,lyricsplus,musixmatch,spotify,qq,deezer,musixmatch-word"`.
- Add `FetchKpoeAsync(lookupTitle, lookupArtist, lookupAlbum, duration, ct)` run as **Stage 0** (stage timeout `5.0s`, per-mirror timeout `2.5s`, try `lyricsplus.binimum.org` first then up to 2 fallback mirrors; total max 3 attempts).
- Validate `parsed.Title` / `parsed.Artist` via `IsLooseTitleMatch` whenever present (tolerating collab artist mismatch only when verified `durDiff <= 3.0s`).
- Validate `parsed.DurationSeconds` against `DurationMatchToleranceSeconds` (`5.0s`) when present and `duration.TotalSeconds >= 10`; when absent, reject if `lastLineEndSec > targetSec + 5.0`, otherwise set `durDiff = TightWordDurationSeconds + 1.0` so `Quality` caps at `2`.
- Short-circuit `GetLyricsAsync` immediately when `best is { Quality: >= 3 }`.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --filter "FullyQualifiedName~SyncedLyricsServiceTests" --nologo --verbosity minimal`
Expected: PASS (all existing + new tests green).

- [ ] **Step 5: Commit**

Run: `git add src/FloatingIsland.Core/Media/SyncedLyricsService.cs src/FloatingIsland.Tests/Media/SyncedLyricsServiceTests.cs; git commit -m "feat(media): add KPoe multi-mirror stage and tighten duration guard"`

---

### Task 6: SMTC Clock Convergence & Continuous Monotonic Slew (`MediaTimelineClock`)

**Files:**
- Modify: `src/FloatingIsland.Core/Media/MediaTimelineClock.cs`
- Modify: `src/FloatingIsland.Tests/Media/MediaTimelineClockTests.cs`

**Interfaces:**
- Consumes: none.
- Produces updated `MediaTimelineClock` constants and behavior:
  - `public const long DeadbandTicks = 45L * TicksPerMs;`
  - `public const long SlewMaxTicks = 1_200L * TicksPerMs;`
  - `public const double SmallSlewRateDelta = 0.14;`
  - `public const double ModerateMaxSlewRateDelta = 0.28;`
  - `public const double SlewRateRampSpanMs = 600.0;`
  - Continuous monotonic `ComputeSlewDurationMs(long slewTicks, double rate)` (no hard duration cap).

- [ ] **Step 1: Update & add failing tests in `src/FloatingIsland.Tests/Media/MediaTimelineClockTests.cs`**

- Update `Reconcile_SubDeadbandJitter_Ignored`:
  - Assert `+35ms` and `-45ms` remain ignored (`SlewTargetTicks == 0`).
  - Assert `+60ms` initiates a slew (`SlewTargetTicks != 0`, `SlewDurationMs >= MinSlewDurationMs`).
- Add `Reconcile_DriftOver1200Ms_SnapsImmediately`:
  - Forward drift `+1500ms` snaps immediately (`SlewTargetTicks == 0`, exact target position).
- Add `Reconcile_SlowPlaybackRateWithLargeNegativeSlew_RemainsStrictlyMonotonic`:
  - Start playing at `rate = 0.5`, `rawPosMs = 30_000`.
  - Advance `2000ms`, inject `-1150ms` negative drift at `rate = 0.5`.
  - Probe every `10ms` across `[nowMs, nowMs + anchor.SlewDurationMs + 50]` and assert `cur >= lastRendered` at every step with zero backward tick.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --filter "FullyQualifiedName~MediaTimelineClockTests" --nologo --verbosity minimal`
Expected: FAIL (`+60ms` still ignored under `100ms` deadband; `+1500ms` slews instead of snapping).

- [ ] **Step 3: Update `src/FloatingIsland.Core/Media/MediaTimelineClock.cs`**

Per Spec §4.3:
- Change `DeadbandTicks` to `45L * TicksPerMs` and `SlewMaxTicks` to `1_200L * TicksPerMs`.
- Replace `MaxSlewRateDelta` constant with `SmallSlewRateDelta = 0.14`, `ModerateMaxSlewRateDelta = 0.28`, `SlewRateRampSpanMs = 600.0`.
- Update `ComputeSlewDurationMs`:
  - `double u = Math.Clamp((absSlewMs - 45.0) / SlewRateRampSpanMs, 0.0, 1.0);`
  - `double rateDelta = SmallSlewRateDelta + (ModerateMaxSlewRateDelta - SmallSlewRateDelta) * u;`
  - `double needed = (1.5 * absSlewMs) / (safeRate * rateDelta);`
  - `return Math.Max(MinSlewDurationMs, (long)Math.Ceiling(needed));`
- Keep all other `MediaTimelineClock` logic (coarse stabilizer, buffering freeze, 2-step backward seek, local seek grace) unchanged.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --filter "FullyQualifiedName~MediaTimelineClockTests" --nologo --verbosity minimal`
Expected: PASS.

- [ ] **Step 5: Commit**

Run: `git add src/FloatingIsland.Core/Media/MediaTimelineClock.cs src/FloatingIsland.Tests/Media/MediaTimelineClockTests.cs; git commit -m "feat(media): tighten SMTC deadband and continuous monotonic slew"`

---

### Task 7: Native WPF Renderers (`LyricWipeBrushHelper`, `PillLyricStrip`, `LyricsCanvas`) + Full Verification & Release Build

**Files:**
- Create: `src/FloatingIsland.App/Controls/LyricWipeBrushHelper.cs`
- Modify: `src/FloatingIsland.App/Controls/PillLyricStrip.cs`
- Modify: `src/FloatingIsland.App/Controls/LyricsCanvas.cs`

**Interfaces:**
- Consumes: `LyricMotionMath`, `LyricWordWipeMath`, `InstrumentalMotionMath`, `PillLyricMath`.
- Produces:
  - `internal static class LyricWipeBrushHelper` (`namespace FloatingIsland.App.Controls`):
    - `public static LinearGradientBrush? CreateFrozenWipeMask(double drawX, double litEdgeDip, double dimEdgeDip, double unsungOpacity)` — returns `null` if `dimEdgeDip - litEdgeDip < 0.5`; otherwise returns a frozen `LinearGradientBrush` (`BrushMappingMode.Absolute`, `StartPoint = (drawX + litEdgeDip, 0)`, `EndPoint = (drawX + dimEdgeDip, 0)`, stop `0.0` = `Colors.White`, stop `1.0` = `Color.FromArgb(unsungAlphaByte, 255, 255, 255)`).
  - Upgraded `PillLyricStrip`: soft-edge horizontal gradient wipe, continuous wipe-tip pan (`tau = 0.11s`), `220ms` / `4.0 DIP` line transition, `InstrumentalMotionMath` interlude dots (ignoring `state.InterludeFade`), `<= 35ms` micro-jitter forward clamp.
  - Upgraded `LyricsCanvas`: soft-edge horizontal gradient wipe, pre-scroll lookahead + Gate 2 hold (`min(280ms, 0.45 * lineDurMs)`), per-block `LineScrollSpring` staggered cascade (`steps = requestedDelta >= 0 ? blockIndex - reference : reference - blockIndex`, `0.05s` forward / `0.025s` backward or seek, relative to `_targetScrollY`, mid-flight delay preservation, `HitTestLine` accounts for `CascadeOffsetY`, manual-wheel decay `tau = 0.04s`), continuous sub-pixel word spring lift (`-1.5 DIP` × `block.LiftExitScale`, decaying `tau = 0.080s`), `InstrumentalMotionMath` interlude dots, `<= 35ms` micro-jitter forward clamp, strict idle `CompositionTarget.Rendering` detach.

- [ ] **Step 1: Create `src/FloatingIsland.App/Controls/LyricWipeBrushHelper.cs`**

Implement `CreateFrozenWipeMask` cleanly with `unsungAlphaByte = (byte)Math.Clamp((int)Math.Round(unsungOpacity * 255.0), 0, 255)`, absolute mapping coordinates, `brush.Freeze()`, and returning `null` for degenerate widths (`< 0.5 DIP`) or non-finite inputs.

- [ ] **Step 2: Upgrade `src/FloatingIsland.App/Controls/PillLyricStrip.cs`**

Per Spec §4.4:
- Extend `PillWordToken` with `double FeatherDip`, `bool ConnectedLeft`, `bool ConnectedRight`; cache `WipeTokenSpan[]` per `CachedPillLine` for zero-allocation wipe-tip panning.
- Compute `FeatherDip = LyricMotionMath.ComputeWordWipeFeatherDip(FontSizeDip, text.Length, LyricMotionMath.IsCjkText(text))` and mark adjacent tokens connected when no whitespace intervened and `curr.StartMs - prev.EndMs <= LyricMotionMath.ContinuousWipeMaxGapMs` (both real and estimated word sweeps).
- Tighten `PanEaseTimeConstantSec = 0.11`, `LineTransitionDurationSec = 0.22`, `LineSettleOffsetY = 4.0`.
- Replace `FindActiveWordCenterX` with `LyricWordWipeMath.ComputeActiveWipeTipX(cached.WipeSpans, posMs)`.
- Add `<= 35ms` micro-jitter forward clamp (`_lastSmoothPosMs`), reset on `ResetForNewTrack()`, `NotifyPositionJumped()`, and when paused or backward jump `> 35ms`.
- In `DrawLine(...)`: for `ReducedMotion` or disabled estimated sweep draw plain opacity `1.0`; otherwise call `LyricWordWipeMath.EvaluateWordWipe(...)`. Render `Unsung` via `dc.PushOpacity(unsungOpacity)`, `Sung` via `dc.PushOpacity(1.0)`, and `Wiping` via `LyricWipeBrushHelper.CreateFrozenWipeMask(...)` + `dc.PushOpacityMask(mask)` (always nested inside any outer edge-fade mask).
- In `OnRender` interlude branch: compute `elapsedMs = Math.Clamp(_lastSmoothPosMs - stateWindowStart, 0, stateWindowDuration)` from `PillLyricMath`'s active interlude window (ignore `state.InterludeFade` to avoid double fade-out) and render 3 dots with `InstrumentalMotionMath.EvaluateInstrumentalDots(elapsedMs, durationMs, ReducedMotion)`.

- [ ] **Step 3: Upgrade `src/FloatingIsland.App/Controls/LyricsCanvas.cs`**

Per Spec §4.4:
- Extend `WordToken` with `double FeatherDip`, `bool ConnectedLeft`, `bool ConnectedRight` (computed identically in `BuildWordTokens` and `BuildEstimatedWordTokens`, preserving existing Vietnamese/punctuation handling).
- Add per-block cascade spring struct (`Position`, `Velocity`, `Frequency`, `Damping`, `DelaySec`, `ElapsedSec`, `Active`) stored in `_lineSprings` (sized to `_blocks.Count`) and per-block `double LiftExitScale` in `_liftExitScales`.
- Add `<= 35ms` micro-jitter forward clamp (`_lastSmoothPosMs`), reset on `ResetForNewTrack()`, `NotifyPositionJumped()`, and when paused or backward jump `> 35ms`.
- Compute **scroll target index** separately from highlight `_activeIndex`:
  - Check next line against `LyricMotionMath.GetLineChangeLookAheadMs(gapSec, IsWordSynced)`.
  - Apply Gate 2 hold: keep current active line as scroll target while it has more than `Math.Min(LyricMotionMath.LineHoldMaxEndOffsetMs, lineDurMs * 0.45)` remaining.
- When scroll target changes (auto-scroll, `!ReducedMotion`):
  - Keep `_scrollSpring` snapped to `_targetScrollY` and shift each active/visible block's `Position` by `oldTargetScrollY - newTargetScrollY` so zero pixels jump.
  - Snap immediately on large offscreen jump (`Math.Abs(delta) > ActualHeight`, target outside viewport, not mid-flight).
  - Otherwise drive each block toward `0.0` using `LyricMotionMath.GetSbsLineSpringParams(gapSec)` with `steps = requestedDelta >= 0 ? i - reference : reference - i`, `delay = Math.Max(0, steps) * (requestedDelta < 0 || fromSeek ? 0.025 : 0.05)` (preserving remaining delay when retargeting mid-flight).
- Update `HitTestLine` to test against `b.Top + cascadeOffsetY`.
- On `OnMouseWheel`: decay any remaining non-zero cascade offsets smoothly with `tau = 0.04s` (snapping below `0.2 DIP`) while `_scrollSpring` handles direct wheel scrolling with zero stagger.
- Word rendering: for active-line sweep tokens (`!ReducedMotion`), evaluate `LyricWordWipeMath.EvaluateWordWipe(...)` and render `Unsung`/`Sung` via `dc.PushOpacity` and `Wiping` via `LyricWipeBrushHelper.CreateFrozenWipeMask(...)` + `dc.PushOpacityMask(mask)` (wrapped in outer `dc.PushOpacity(edgeAlpha * backingScale)` when `< 0.999`).
- Whole-word spring lift: for real word-synced tokens (`!tok.IsEstimated && !ReducedMotion`), apply `liftY = -1.5 * LyricMotionMath.EvaluateNormalWordLiftProgress((posMs - tok.StartMs) / 1000.0) * liftExitScale` (sub-pixel smooth, no integer pixel rounding). Keep `LiftExitScale = 1.0` while active; decay exponentially toward `0.0` (`tau = 0.080s`, snap `< 0.005`) after leaving active state. Estimated tokens stay `liftY = 0.0`.
- Interlude rendering: replace linear 3-dot fade with `InstrumentalMotionMath.EvaluateInstrumentalDots(posMs - slot.StartMs, slot.EndMs - slot.StartMs, ReducedMotion)`.
- Keep idle render gating strict: detach `CompositionTarget.Rendering` when `!IsPlaying` and `_scrollSpring.IsSettled && !_hasActiveOpacityTransitions && !_hasActiveCascadeSprings && !_hasActiveLiftDecays`.

- [ ] **Step 4: Build App, run full Release test suite, and build release installer/portable**

Run:
1. `dotnet build G:\FloatingIsland\src\FloatingIsland.App\FloatingIsland.App.csproj -c Release --nologo`
   Expected: Build succeeded, 0 errors.
2. `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --nologo --verbosity minimal`
   Expected: Passed (all existing + new tests, 0 failed).
3. `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version 2.4.1`
   Expected: Exit code 0; generates `Setup.exe`, portable `FloatingIsland.exe`, `.zip`, and `SHA256SUMS.txt` without killing any running `FloatingIsland.exe`.

- [ ] **Step 5: Commit**

Run: `git add src/FloatingIsland.App/Controls/LyricWipeBrushHelper.cs src/FloatingIsland.App/Controls/PillLyricStrip.cs src/FloatingIsland.App/Controls/LyricsCanvas.cs; git commit -m "feat(ui): port soft gradient wipe, cascade scroll, and interlude motion to WPF"`
