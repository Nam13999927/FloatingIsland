# Native WPF `am-lyrics` Sync & Motion Upgrade — Design Spec

- **Date:** 2026-12-29
- **Status:** Draft (pending user approval)
- **Reference Repo:** `https://github.com/binimum/am-lyrics` (specifically `src/LyricMotion.ts`, `src/InstrumentalMotion.ts`, `src/LyricsSources.ts`, `src/AmLyrics.ts` wipe/scroll/KPoe sections)
- **Target Repo:** `G:\FloatingIsland`

---

## 1. Intent & Why

Two real-world issues affect synced lyrics in FloatingIsland today:

1. **Line-entry sync drifts ahead or behind across tracks.**
   - When `lrc.red` misses, `SyncedLyricsService` falls back to LRCLIB line-only lyrics (`±8.0s` duration match tolerance), which frequently include community-timed offsets or mismatched album/MV masters. `EstimatedWordTimingBuilder` then distributes words using one fixed median tempo for the whole track, pushing slow held lines ahead and lagging fast/rap lines behind.
   - `MediaTimelineClock` currently uses a `100ms` deadband and a `2000ms` slew window (`MaxSlewRateDelta = 0.25`), so moderate drift corrects noticeably slowly or causes visible speed-up/slow-down breathing.
2. **Word sweep and line scrolling feel blocky on both lyric surfaces.**
   - Both `PillLyricStrip` (36px compact pill) and `LyricsCanvas` (expanded Now tab) currently animate whole-word `opacity` instead of a true left-to-right soft-edge horizontal gradient wipe.
   - `PillLyricStrip` jumps horizontal pan target to each active word's center instead of tracking the live wipe wavefront.
   - `LyricsCanvas` reacts *after* a new line begins and scrolls the whole list as one rigid offset instead of pre-scrolling ahead of entry with a staggered per-line spring cascade and Apple Music whole-word spring lift.

**Goal:** Port the core high-impact parts of `binimum/am-lyrics` natively into WPF (`DrawingContext`) and `FloatingIsland.Core`—adding KPoe/LyricsPlus word-synced lyrics, tightening SMTC clock convergence and duration validation, and upgrading both `PillLyricStrip` and `LyricsCanvas`—while keeping RAM overhead under 1–2 MB and idle CPU/GPU at 0%.

---

## 2. Goals, Non-Goals, and Anti-Goals

### Goals
- Add **KPoe / LyricsPlus** public multi-mirror word/syllable-synced provider (`apple,lyricsplus,musixmatch,spotify,qq,deezer,musixmatch-word`, no API key required) ahead of `lrc.red` → `LRCLIB` → `AMLL TTML DB` / `NetEase`, with tighter duration matching and cache bump to `lyrics-cache-v5`.
- Tighten `MediaTimelineClock` convergence (`45ms` deadband, two-tier gentle slew, `1200ms` snap cap) and add a `<= 35ms` micro-jitter forward clamp in both render loops so lyrics track steadily without breathing or backward snaps.
- Implement a true **left-to-right soft-edge horizontal gradient word wipe** (`0.75em` Latin / `0.30em` CJK + long-word feather extension, C0-continuous across adjacent syllables with gap `<= 50ms`) on **both** `PillLyricStrip` and `LyricsCanvas`.
- Upgrade `PillLyricStrip` with continuous wipe-tip horizontal pan (`tau = 0.11s`), smoother `220ms` line transitions (`4.0 DIP` settle), and quantized breathing/countdown interlude dots.
- Upgrade `LyricsCanvas` with pre-scroll lookahead (`getLineChangeLookAheadMs` + `280ms` / `45%` hold gate), per-line staggered cascade spring scroll (`50ms` forward / `25ms` backward or seek, adaptive `getSbsLineSpringParams`), continuous Apple Music whole-word spring lift (`mass=1, stiffness=14, damping=7`, sub-pixel smooth), and `InstrumentalMotion` 3-dot breathing + countdown + 2-stage collapse indicators.

### Non-Goals
- No WebView2, Chromium, or JavaScript runtime.
- No changes to island widths (`FullPill`, `UltraThin`, `Satellite`, or `Expanded`).
- No new Settings UI toggles; reuse existing `LyricsSyncEnabled`, `ShowLyricsOnPill`, `EnableEstimatedWordSweep`, `ReducedMotion`, and per-app/device/track offset controls.
- No Spicy Lyrics SDK integration (requires browser challenge + API key; KPoe already covers Apple Music / Musixmatch / QQ / Spotify).
- No WPF `BlurEffect` pixel shaders on inactive lyric lines (preserves crisp small-font ClearType rendering and low VRAM).
- No changes to `MediaAppTimingProfiles` baseline lookahead constants (preserves tested per-app profiles and existing user offsets).

### Anti-Goals
- Never allocate `FormattedText` per frame or leak unfrozen WPF brushes; keep active RAM delta under 1–2 MB (returning to baseline on pause/track stop) and keep strict `CompositionTarget.Rendering` detach when idle (0% CPU/GPU).
- Never regress `ReducedMotion` accessibility behavior (instant line swaps, no wipes/springs/lifts).
- Never break existing lyric click-to-seek, manual mouse-wheel scrolling, or Vietnamese diacritic intactness.

---

## 3. Approaches Considered

| Approach | Summary | Trade-offs | Decision |
| --- | --- | --- | --- |
| **Approach 1: Full native WPF port + KPoe + SMTC tightening** | Port `am-lyrics` math, horizontal gradient wipe, pre-scroll lookahead, per-line staggered cascade, word spring lift, and `InstrumentalMotion` natively into WPF; add KPoe/LyricsPlus stage and tighten duration matching + SMTC clock slew. | Touches `FloatingIsland.Core`, `LyricsCanvas`, and `PillLyricStrip`; moderate implementation scope, fixes both sync quality and visual fluidity across both surfaces at < 1–2 MB RAM. | **Selected by user** |
| **Approach 2: KPoe + gradient wipe only** | Add KPoe/LyricsPlus + tighter duration matching + horizontal gradient word wipe; keep reactive single-block scrolling in `LyricsCanvas`. | Faster/smaller change, but expanded view still scrolls rigidly and lags slightly on line entry. | Not selected |
| **Approach 3: Embed `am-lyrics` via WebView2** | Host the Web Component directly inside a WebView2 control. | Adds ~80–150 MB RAM, risks open-island hitching, cannot serve the 36px native `PillLyricStrip`, and does not fix Windows SMTC drift. | Rejected |

---

## 4. Detailed Technical Design

### 4.1 Pure Core Math (`src/FloatingIsland.Core/Media/`)

All animation/wipe/interlude math lives in pure, WPF-free classes for direct unit testing.

#### `LyricMotionMath.cs`
Exact C# port of the analytical spring and timing helpers from `am-lyrics/src/LyricMotion.ts`:
- `SampleSpring(double position, double velocity, double timeSec, double frequency, double damping)` → `(double Position, double Velocity)`.
  - Handles all three branches: critically damped (`|freq^2 - damp^2| < 1e-6`), overdamped (`< 0`), and underdamped (`> 0`). Returns `(position, velocity)` immediately if `timeSec <= 0`.
- `GetSbsLineSpringParams(double gapSec)` → `(double Frequency, double Damping)`:
  - `clamped = Clamp(gapSec, 0.2, 0.75)`
  - `norm = (clamped - 0.2) / 0.55`
  - `dampingRatio = 0.82 + (1.0 - norm) * 0.1`
  - `response = 0.58 + norm * 0.17`
  - `frequency = 2.0 * Math.PI / response`
  - `damping = dampingRatio * frequency`
- `GetSpringSettlingDurationMs(double frequency, double damping)` → `int`:
  - Underdamped closed-form `round(ln(1000 / sqrt(1 - zeta^2)) / max(1e-6, damping) * 1000)`.
  - Critically damped / overdamped step scan `0.01..3.0s` (step `0.01s`) until `|pos| < 0.001 && |vel / freq| < 0.001`; fallback `3000`.
- `GetLineChangeSettlingDurationMs(double gapSec, bool isWordSynced)` → `int`:
  - Line-synced (`!isWordSynced`): `GetSpringSettlingDurationMs(10.0, 9.0)`.
  - Word-synced: `GetSpringSettlingDurationMs(freq, damp)` from `GetSbsLineSpringParams(gapSec)`.
- `GetLineChangeLookAheadMs(double gapSec, bool isWordSynced)` → `int`:
  - `Math.Round(GetLineChangeSettlingDurationMs(gapSec, isWordSynced) * 0.58)`.
- `EvaluateNormalWordLiftProgress(double elapsedSec)` → `double`:
  - Native Apple whole-word spring: `mass = 1, stiffness = 14 (freq = sqrt(14)), damping = 7 (half-gamma = 3.5)`, `2.0s` nominal duration.
  - Returns `0.0` for `elapsedSec <= 0`, `1.0` for `elapsedSec >= 2.0`, otherwise `Clamp(1.0 - SampleSpring(1.0, 0.0, elapsedSec, Math.Sqrt(14.0), 3.5).Position, 0.0, 1.0)`.
- `ComputeWordWipeFeatherDip(double fontSizeDip, int charCount, bool isCjk)` → `double`:
  - CJK: `fontSizeDip * 0.30`.
  - Non-CJK: `fontSizeDip * (0.75 + 0.45 * Clamp((charCount - 6) / 10.0, 0.0, 1.0))`.
- `IsCjkText(ReadOnlySpan<char> text)` → `bool`:
  - True if at least half of non-whitespace characters fall in CJK/Hiragana/Katakana/Hangul Unicode blocks (reusing existing CJK ranges from `EstimatedWordTimingBuilder`).

#### `LyricWordWipeMath.cs`
Pure gradient wavefront calculation for both `PillLyricStrip` and `LyricsCanvas`:
- `enum WordWipePhase { Unsung, Wiping, Sung }`
- `readonly record struct WordWipeGradient(WordWipePhase Phase, double LitStop, double DimStop)`
  - `LitStop` and `DimStop` are normalized across `[0, 1]` relative to token width `[0, widthDip]` (values may lie slightly outside `[0, 1]` before clamping brush stops, or the renderer uses absolute `StartPoint`/`EndPoint` coordinates directly).
  - For renderer convenience, also expose `LitEdgeDip` and `DimEdgeDip` (or return `WordWipeGradient(Phase, LitEdgeDip, DimEdgeDip, LitStop, DimStop)` — exact struct fields left to builder) so `LinearGradientBrush` can use `StartPoint = (drawX + litEdgeDip, 0)`, `EndPoint = (drawX + dimEdgeDip, 0)` with fixed stops `0.0` (White) and `1.0` (unsung alpha), completely avoiding edge-clamping distortion when the feather extends past the token's box!
- `EvaluateWordWipe(double posMs, double startMs, double endMs, double widthDip, double featherDip, bool connectedLeft, bool connectedRight)`:
  - `width = Math.Max(1.0, widthDip)`, `feather = Math.Max(1.0, featherDip)`, `duration = Math.Max(1.0, endMs - startMs)`.
  - `tailMs = connectedRight ? Math.Min(120.0, duration * 0.35) : 0.0`.
  - If `posMs <= startMs`: return `Unsung`.
  - If `posMs >= endMs + tailMs`: return `Sung`.
  - `startLitEdge = connectedLeft ? -feather * 0.5 : -feather`
  - `endLitEdge = connectedRight ? width - feather * 0.5 : width`
  - During `[startMs, endMs]`:
    - `t = Clamp((posMs - startMs) / duration, 0.0, 1.0)`
    - `litEdge = startLitEdge + (endLitEdge - startLitEdge) * t`
  - During `(endMs, endMs + tailMs]` (only when `connectedRight` is true):
    - `u = Clamp((posMs - endMs) / tailMs, 0.0, 1.0)`
    - `litEdge = endLitEdge + (width - endLitEdge) * u` (glides the remaining half-feather from `width - 0.5 * feather` to `width` so it reaches 100% lit with zero pop).
  - `dimEdge = litEdge + feather`
  - Check boundary invariants:
    - Isolated word (`connectedLeft=false, connectedRight=false`): at `t=0`, `litEdge = -feather, dimEdge = 0` (100% dim over `[0, width]`); at `t=1`, `litEdge = width, dimEdge = width + feather` (100% lit over `[0, width]`).
    - Connected pair `A` (`connectedRight=true`) → `B` (`connectedLeft=true`) with gap `<= 50ms`: at `t_A = 1` / `t_B = 0`, `A` has `litEdge = widthA - 0.5*feather, dimEdge = widthA + 0.5*feather` (50% lit at seam), and `B` has `litEdge = -0.5*feather, dimEdge = +0.5*feather` (50% lit at seam) — **exact C0 continuity across syllable boundaries**.
  - Connectivity rule when building token lists: adjacent tokens are connected (`prev.ConnectedRight = true`, `curr.ConnectedLeft = true`) when there is no whitespace between them (same word / CJK syllable run) **and** `curr.StartMs - prev.EndMs <= 50.0` (`CONTINUOUS_WIPE_MAX_GAP_MS`).
- `ComputeActiveWipeTipX(IReadOnlyList<WipeTokenSpan> tokens, double posMs)` → `double`:
  - Returns the continuous horizontal wavefront X for `PillLyricStrip` camera panning:
    - Before first token: `tokens[0].X`.
    - Inside a token (`startMs <= posMs <= endMs`): `tok.X + tok.Width * Clamp((posMs - tok.StartMs) / Math.Max(1.0, tok.EndMs - tok.StartMs), 0.0, 1.0)`.
    - In a gap between token `i` and token `i + 1`: linearly interpolate from `tokens[i].X + tokens[i].Width` to `tokens[i + 1].X` across `[tokens[i].EndMs, tokens[i + 1].StartMs]`.
    - After last token: `tokens[^1].X + tokens[^1].Width`.

#### `InstrumentalMotionMath.cs`
Exact C# port of `am-lyrics/src/InstrumentalMotion.ts` (3 dots, quantized breathing + countdown + 2-stage exit):
- `readonly record struct InstrumentalDotState(double Scale, double Opacity)`
- `readonly record struct InstrumentalDotsFrame(double LayerOpacity, InstrumentalDotState Dot0, InstrumentalDotState Dot1, InstrumentalDotState Dot2)`
- Nominal `am-lyrics` constants:
  - `EntryFadeMs = 800`, `DotStaggerMs = 60`, `CountdownStartMs = 1000`, `BreathSettlePadMs = 200`
  - `ExitStage1Ms = 1000`, `ExitScaleStage2Ms = 300`, `ExitOpacityStage2Ms = 500`
  - `BreathMinScale = 0.9`, `BreathMaxScale = 1.2`, `ExitMinScale = 0.2`
- Duration scaling for shorter interludes (`4.5s–7.0s`):
  - Keep existing interlude trigger thresholds unchanged (`LyricsCanvas`: `4500ms`, `PillLyricStrip`: `5000ms`).
  - Scale `exitLead = min(ExitStage1Ms + ExitOpacityStage2Ms, durationMs * 0.30)`, `exitStage1 = exitLead * (1000/1500)`, `exitScaleStage2 = exitLead * (300/1500)`, `exitOpacityStage2 = exitLead * (500/1500)`, and `entryFade = min(EntryFadeMs, exitStart * 0.45)`.
  - For interludes `>= 7000ms`, all stage durations equal the exact `am-lyrics` constants (`exitStart = durationMs - 1500ms`, `entryFade = 800ms`, `countdownStart = 1000ms`).
- Breathing scale: `breathCount = max(1, floor(usableDurSec * 0.25))`, cosine ease between `0.9` and `1.2` with `200ms` settle pads (clamped cleanly for short half-breaths so `animDur >= 100ms`).
- Exit stage 1: cubic-bezier `(0.25, 0.1, 0.25, 1.0)` swell from `breathAtExit` to `1.2`.
- Exit stage 2: cubic-bezier `(0.42, 0.0, 1.0, 1.0)` shrink from `1.2` to `0.2`, paired with layer opacity fade `1.0 → 0.0` over `exitOpacityStage2`.
- Dot opacity timeline: staggered `0 → 0.25` fade-in (`dotDelay = min(exitStart * 0.5, index * 60ms)`), then sequential countdown fill `0.25 → 1.0` across 3 slots starting at `min(exitStart, 1000ms)`.
- Reduced motion mode: returns static scale `1.0` and layer fade-in/out only (no breathing or shrink).

---

### 4.2 KPoe / LyricsPlus Provider & Tighter Duration Matching

#### `KpoeLyricsParser.cs` (`src/FloatingIsland.Core/Media/`)
Parses KPoe v2 JSON responses (same contract as `AmLyrics.convertKPoeLyrics`):
- Accepts line array from `payload.lyrics`, `payload.data.lyrics`, or `payload.data`.
- Extracts `metadata.source` / `metadata.provider` (formatted neatly, e.g., `"Apple Music"`, `"Musixmatch"`, `"QQ"`, `"LyricsPlus"`) and optional `metadata.duration` (for duration guard validation if present).
- Timestamp helper `ToMilliseconds(JsonElement)`: handles both numeric values (seconds if small? No — match `am-lyrics`: KPoe v2 `time` and `duration` are in milliseconds when integer/large; support both ms ints and string numeric ms cleanly. Specifically, inspect `am-lyrics`'s `toMilliseconds` semantics during planning so seconds vs ms is exact!).
- Respects `payload.type`: if `"Line"` (case-insensitive), skips syllable parsing and emits line-synced `LyricLine`s (`IsWordSynced = false`).
- For word/syllable-synced lines (`syllabus[]` or `words[]`):
  - Separates lead syllables (`!isBackground`) from backing-vocal syllables (`isBackground`).
  - Reconstructs `LyricLine.Text` cleanly using `syl.part`: when a syllable has `part == true`, concatenate without inserting a space; otherwise join with a single space only when neither side already has whitespace (preserving exact CJK and Latin spacing).
  - Builds exact `LyricWord(Text, CharStart, CharLength, Start, End)` indices pointing into `LyricLine.Text`.
  - Emits backing-vocal syllables as a separate `LyricLine(..., IsBackingVocal: true)` ordered by its start timestamp (or `lineStart` if absent).
  - Populates `SecondaryText` from `entry.transliteration.text` when non-empty and distinct from `LyricLine.Text`.
- Runs output through `LrcParser.FinalizeLines(...)` for consistent sorting/normalization.

#### `SyncedLyricsService.cs`
- **Cache version bump:** `lyrics-cache-v4` → `lyrics-cache-v5` so old loosely matched LRCLIB entries are invalidated cleanly.
- **Duration tolerance tightening:**
  - `DurationMatchToleranceSeconds`: `8.0` → `5.0`
  - `TightWordDurationSeconds`: `4.0` → `3.5`
  - Candidate duration delta penalty: `-5.0 * durDiff` → `-12.0 * durDiff`
- **New Stage 0 — `FetchKpoeAsync`:**
  - Multi-mirror list (matching `am-lyrics`):
    1. `https://lyricsplus.binimum.org` (preferred primary)
    2. `https://lyricsplus-seven.vercel.app`
    3. `https://lyricsplus.prjktla.workers.dev`
    4. `https://lyrics-plus-backend.vercel.app`
  - Request: `{base}/v2/lyrics/get?title={title}&artist={artist}[&album={album}][&duration={roundedSec}]&source=apple,lyricsplus,musixmatch,spotify,qq,deezer,musixmatch-word`
  - Per-server timeout: `2.5s`; overall KPoe stage timeout: `5.0s`.
  - Calls `lyricsplus.binimum.org` first, then shuffles or tries remaining mirrors sequentially on failure/low quality (max 3 attempts total within the 5s budget).
  - Metadata & duration validation *(author call, matching existing `lrc.red`/LRCLIB stages)*:
    - If `metadata.title` / `metadata.artist` are present, require `IsLooseTitleMatch` (tolerating differing collab artist formatting when duration aligns within `3.0s`, same as `lrc.red`).
    - If `metadata.duration` is present and track duration `>= 10s`, compute `durDiff = Math.Abs(candDur - targetSec)` and reject when `durDiff > DurationMatchToleranceSeconds` (`5.0s`), recording `SawDurationMismatch`.
    - If `metadata.duration` is omitted, perform a one-sided sanity reject only if `lastLineEndSec > targetSec + 5.0`, and set `durDiff = TightWordDurationSeconds + 1.0` so `Quality` caps at `2` (unverified duration still beats line-only LRCLIB, while allowing a duration-verified `lrc.red` / LRCLIB word-sync hit with `Quality = 3` to win).
  - Early exit: returns immediately once a non-model word-synced result with `Quality >= 3` (Apple Music / Musixmatch / QQ / LyricsPlus word-synced within `3.5s` duration diff) is found.
  - Falls through seamlessly to existing Stage 1 `lrc.red` → Stage 2 LRCLIB Exact → Stage 3 LRCLIB Structured Search → Stage 4 LRCLIB Free-Text Search → Stage 5 AMLL TTML DB / NetEase fallback.

---

### 4.3 SMTC Clock Convergence & Render-Loop Jitter Guard

#### `MediaTimelineClock.cs`
- Tighten `DeadbandTicks`: `100ms` → `45ms`.
- Tighten `SlewMaxTicks`: `2000ms` → `1200ms` (real drifts > 1.2s snap immediately instead of dragging).
- Smooth continuous slew rate in `ComputeSlewDurationMs(long slewTicks, double rate)` *(author call — preserves strict monotonicity guaranteed by `MediaTimelineClockTests` with zero discontinuity cliff)*:
  - Constants: `SmallSlewRateDelta = 0.14`, `ModerateMaxSlewRateDelta = 0.28`, `SlewRateRampSpanMs = 600.0` (retain `MinSlewDurationMs = 350L`).
  - Ramp smoothly without a hard duration cap:
    - `u = Clamp((absSlewMs - 45.0) / SlewRateRampSpanMs, 0.0, 1.0)`
    - `rateDelta = SmallSlewRateDelta + (ModerateMaxSlewRateDelta - SmallSlewRateDelta) * u`
    - `needed = (1.5 * absSlewMs) / (safeRate * rateDelta)` (guarantees effective playback rate never drops below `safeRate * (1 - 0.28) = 0.72 * safeRate > 0` during `SmoothStep01` peak slope `1.5`, so the clock never moves backward at any playback rate).
    - `return Math.Max(MinSlewDurationMs, (long)Math.Ceiling(needed))`
  - Example durations at `rate = 1.0`: `100ms` drift → `~980ms` gentle trim; `350ms` → `~2.5s`; `1000ms` → `~5.4s`; `> 1200ms` → instant snap.
- Keep existing `MediaTimelineClock` coarse stabilizer (Apple Music), buffering freeze detection, backward seek 2-step confirmation, and local seek grace unchanged.

#### Monotonic Micro-Jitter Clamp (`LyricsCanvas.cs` & `PillLyricStrip.cs`)
- Add a tiny `_lastSmoothPosMs` state in each control:
  - When playing continuously (no seek/reset), if `rawPosMs < _lastSmoothPosMs && (_lastSmoothPosMs - rawPosMs) <= 35.0`, hold `_lastSmoothPosMs` so tiny backward SMTC jitter never reverses the wipe wavefront.
  - If `rawPosMs < _lastSmoothPosMs - 35.0` (genuine backward seek) or `NotifyPositionJumped()` / `ResetForNewTrack()` is called, snap `_lastSmoothPosMs = rawPosMs` immediately.
  - When paused, use `rawPosMs` directly.

---

### 4.4 Native WPF Renderers

#### Shared Frozen Per-Wiping-Token Mask
To eliminate allocations and keep RAM delta minimal:
- Unsung tokens (`WordWipePhase.Unsung`): plain `dc.PushOpacity(unsungAlpha * extraAlpha)` + `dc.DrawText(...)`.
- Sung tokens (`WordWipePhase.Sung`): plain `dc.PushOpacity(1.0 * extraAlpha)` + `dc.DrawText(...)`.
- Wiping tokens (`WordWipePhase.Wiping` — typically only 1–2 tokens per frame):
  - Helper creates a frozen `LinearGradientBrush` using `BrushMappingMode.Absolute`:
    - `StartPoint = new Point(drawX + litEdgeDip, 0)`
    - `EndPoint = new Point(drawX + dimEdgeDip, 0)`
    - Stop `0.0`: `Colors.White` (alpha 255)
    - Stop `1.0`: `Color.FromArgb(unsungAlphaByte, 255, 255, 255)`
    - Calls `Freeze()`.
  - Applies `dc.PushOpacityMask(mask)` around `dc.DrawText(...)` (nested cleanly inside any outer `dc.PushOpacity(extraAlpha)` for backing vocals / edge fade / line transition).
  - Note: in WPF, `PushOpacityMask` composes multiplicatively with enclosing `PushOpacity` and enclosing `PushOpacityMask` (e.g., `PillLyricStrip`'s viewport left/right edge fade).
  - For tiny tokens or degenerate cases (`dimEdgeDip <= litEdgeDip + 0.5`), fall back to plain `PushOpacity`.

#### `LyricsCanvas.cs`
- **Connectivity pre-computation:** During `RebuildLayout()`, set `ConnectedLeft` and `ConnectedRight` on each `WordToken` when adjacent tokens have no intervening whitespace and `curr.StartMs - prev.EndMs <= 50.0` (applies to both real word-synced tokens and estimated word tokens when `EnableEstimatedWordSweep` is true).
- **Pre-scroll lookahead & Gate 2 hold:**
  - Highlight active index remains `LrcParser.FindActiveIndex(lines, pos)`.
  - Scroll target index checks if the next line is within `LyricMotionMath.GetLineChangeLookAheadMs(gapSec, IsWordSynced)` ahead of `pos`, **subject to Gate 2 hold**: do not pre-scroll away from the current active line while it still has more than `min(280ms, 0.45 * lineDurMs)` remaining.
- **Per-line staggered cascade scroll** *(origin/direction matches `am-lyrics/src/AmLyrics.ts:7169-7181`; relative-offset & handoff model is an author call)*:
  - During auto-scroll (`!_isManualScrolling && !ReducedMotion`), `_targetScrollY` holds the logical scroll position and `_scrollSpring` stays snapped to `_targetScrollY`; each cached block holds a `LineScrollSpring` (`Position` in DIPs relative to its settled position at `_targetScrollY`, `Velocity`, `Frequency`, `Damping`, `DelaySec`, `ElapsedSec`, `Active`).
  - On target change (`requestedDelta = newRefIndex - prevRefIndex`), shift each block's current visual position by `oldTargetScrollY - newTargetScrollY` so zero pixels jump on the transition frame, then drive it toward `0.0` using `LyricMotionMath.GetSbsLineSpringParams(gapSec)`.
  - Stagger anchor (`steps = 0`) is the target `reference` line (and trailing lines behind it in the direction of motion), matching `am-lyrics`:
    - `steps = requestedDelta >= 0 ? blockIndex - reference : reference - blockIndex`
    - `delay = Math.Max(0, steps) * staggerStep` (`staggerStep = 0.05s` forward, `0.025s` backward or click-to-seek).
    - When retargeting mid-flight (any block still moving), preserve each block's remaining delay instead of restarting stagger.
  - Large offscreen jump (`|delta| > viewportHeight` and target line completely outside viewport, not mid-flight): snap `_scrollSpring` and all per-line offsets to `0.0` immediately.
  - Hit-testing (`HitTestLine`) tests against `block.Top + block.CascadeOffsetY` so click-to-seek always matches rendered row positions.
  - Manual mouse-wheel handoff (`OnMouseWheel`): `_scrollSpring` handles direct wheel scrolling with zero stagger, and any non-zero `CascadeOffsetY` decays smoothly to `0.0` (exponential decay `tau = 0.04s`, snapping below `0.2 DIP`) so there is no pop when grabbing the wheel mid-cascade.
- **Continuous Apple Music whole-word spring lift** *(author call for smooth exit)*:
  - For real word-synced lines (`!tok.IsEstimated && !ReducedMotion`), compute lift using `LyricMotionMath.EvaluateNormalWordLiftProgress((posMs - tok.StartMs) / 1000.0)` scaled to `-1.5 DIP` max (`liftY = -1.5 * progress * block.LiftExitScale`). Sub-pixel smooth (no integer pixel rounding).
  - Each `CachedBlock` stores a single `double LiftExitScale` (`1.0` while active; decays exponentially toward `0.0` with `tau = 0.080s` / `~220ms` after leaving active state, snapping to `0.0` below `0.005` or on `ReducedMotion`), preventing an abrupt `1.5 DIP` drop on line change.
  - Estimated word-synced lines keep `liftY = 0.0` (matches existing design decision: never lift estimated timings).
- **Interlude dots:** Use `InstrumentalMotionMath.EvaluateInstrumentalDots(...)` to draw quantized breathing scale, staggered entry, countdown fill, and 2-stage collapse exit.
- **Idle render gating:** Detach `CompositionTarget.Rendering` whenever `!IsPlaying` and all scroll springs, per-line cascade springs, opacity transitions, and `LiftExitScale` decays have settled.

#### `PillLyricStrip.cs`
- **Connectivity pre-computation:** Compute `ConnectedLeft` / `ConnectedRight` and `FeatherDip` (`LyricMotionMath.ComputeWordWipeFeatherDip`) in `RebuildLayout()` for both real and estimated tokens.
- **Soft-edge horizontal gradient wipe:** Render wiping tokens through the shared frozen `LinearGradientBrush` opacity mask inside `DrawLine(...)` (nested cleanly inside existing viewport edge-fade mask). Unsung/sung tokens remain plain `PushOpacity`.
- **Continuous wipe-tip camera pan:** Replace `FindActiveWordCenterX` with `LyricWordWipeMath.ComputeActiveWipeTipX(line.Tokens, posMs)` and tighten `PanEaseTimeConstantSec` from `0.14s` to `0.11s` so long lines track the active singing wavefront seamlessly without jumping between word centers.
- **Line transition & interlude dots:**
  - `LineTransitionDurationSec`: `0.16s` → `0.22s`, `LineSettleOffsetY`: `3.0 DIP` → `4.0 DIP` (ease-out-cubic).
  - Keep `PillLyricMath.EvaluateState` windowing unchanged (preserving `PillLyricMathTests` invariants); pass the active interlude window `[interludeStart, nextStartMs]` to `InstrumentalMotionMath.EvaluateInstrumentalDots(...)` and ignore `state.InterludeFade` during rendering *(author call — avoids double fade-out at interlude end)*.
- **Micro-jitter guard:** Apply the `<= 35ms` forward clamp on `_lastPosMs` during continuous playback, reset on `NotifyPositionJumped()` / `ResetForNewTrack()`.

---

## 5. Testing & Verification Plan

### New Unit Tests (`src/FloatingIsland.Tests/Media/`)
- `LyricMotionMathTests.cs`: analytical spring branches (critical, overdamped, underdamped), `GetSbsLineSpringParams`, `GetSpringSettlingDurationMs`, `GetLineChangeLookAheadMs`, `EvaluateNormalWordLiftProgress`, `ComputeWordWipeFeatherDip`, `IsCjkText`.
- `LyricWordWipeMathTests.cs`: `Unsung`/`Wiping`/`Sung` phase transitions, isolated word zero-pop ends, connected syllable seam C0 continuity (`litEdge` / `dimEdge` exact match at boundary), tail glide completion, and `ComputeActiveWipeTipX` monotonic interpolation across tokens and gaps.
- `InstrumentalMotionMathTests.cs`: entry stagger, breathing scale bounds `[0.9, 1.2]`, sequential countdown fill, 2-stage exit (`1.2 → 0.2`), scaling for `4.5s–6.9s` vs exact `am-lyrics` timing at `>= 7.0s`, and `ReducedMotion` behavior.
- `KpoeLyricsParserTests.cs`: `lyrics` / `data.lyrics` / `data` shapes, `part=true` intra-word concatenation + exact `CharStart`/`CharLength`, CJK spacing, backing vocals (`isBackground`), `transliteration.text` as `SecondaryText`, `type="Line"` fallback, and malformed JSON handling.

### Updated Existing Tests
- `SyncedLyricsServiceTests.cs`: KPoe primary success + early exit, mirror fallback when primary fails/returns 500, duration mismatch rejection (`> 5.0s`), `lyrics-cache-v5` path, existing `lrc.red` / `LRCLIB` / `NetEase` fallback tests green.
- `MediaTimelineClockTests.cs`: updated expectations for `45ms` deadband, continuous monotonic slew ramp (`0.14..0.28`, zero backward reversal at any playback rate), and `1200ms` `SlewMaxTicks` snap threshold.
- `PillLyricMathTests.cs`: verify any updated helper/constant compatibility.

### Build & Release Verification (after implementation)
- `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release --nologo --verbosity minimal` (all tests pass).
- `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version 2.4.1` (deliverable per `AGENTS.md`).

---

## 6. What's Left to the Builder

- Exact class/method visibility (`public` vs `internal`), exact field layout of `WordWipeGradient` and per-line cascade structs, and exact cache dictionary/test fixture helpers.
- Whether to place the shared frozen gradient opacity-mask helper in a small internal WPF helper class (e.g., `Controls/LyricWipeBrushHelper.cs`) or internal static method reused by both `LyricsCanvas` and `PillLyricStrip`.
- Exact KPoe `ToMilliseconds` verification against `am-lyrics` `AmLyrics.toMilliseconds` source during implementation planning.
- Minor constant tuning within documented bounds (e.g., `LineScrollSpring` settle epsilon, `1.5 DIP` word lift cap, `<= 35ms` jitter clamp threshold) if visual/unit testing reveals a sharper feel.
