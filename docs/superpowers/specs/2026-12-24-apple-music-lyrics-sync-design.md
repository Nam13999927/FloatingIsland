# Apple Music–Caliber Word-Synced Lyrics Design

**Date:** 2026-12-24
**Status:** Approved
**Scope:** Project (Core Media/Timeline + Platform SMTC/AudioDevice + WPF Custom Renderer + Settings)

---

## 1. Intent & Why

Upgrade FloatingIsland's Now tab Lyrics pane from basic line-by-line `ItemsControl` highlighting (which currently jumps layout from `11px → 12px`, polls at 33ms even when collapsed, and only reads line-level LRC) into an Apple Music–caliber, data-honest synced lyrics experience:

- **Honest to source data:** Many popular songs have real per-word timestamps (`start_ms` + `end_ms`) via `lrc.red` or `LRCLIB.lyricsfile` — render those with crisp, smooth per-word lighting and held-word micro-lift. Songs that only have line-level LRC render with clean, smooth full-line highlighting (never faking a syllable wipe that drifts on held notes or fast rap).
- **Layout stability & Vietnamese fidelity:** Fixed font size & weight on every line (`Inter 13.5px SemiBold`), word-level drawing with zero clip-rect masking so Vietnamese diacritics (`đến, thế giới sẽ dịu dàng với em hơn`) are never clipped or shifted.
- **Zero idle cost:** Render loop and SMTC calibration polling run **only** when the panel is Expanded, on the `Now` tab, with the `Lyrics` pane active and music playing.

### Verified Codebase Baselines (Audited Before Design)

- **Current lyric sources:** `SyncedLyricsService.cs` currently fetches only line-level LRC from LRCLIB (`syncedLyrics`) and NetEase (`lrc.lyric`); `LrcParser.cs` parses only `[mm:ss.xxx]` line prefixes.
- **Actual Now tab Lyrics viewport:** Expanded panel is `620 × 280px` (`Margin="16"`, nav bar `40px`, Now margin `12px`, left Media card `228px + 12px` gap, right switcher `28px + 8px` margin) → **actual Lyrics viewport is `344 × 160px`** (wider than `290px` assumed, and only `160px` tall).
- **Existing bugs to fix in the same pass:**
  1. `NowTabView.xaml` switches active line from `11px Medium` to `12px SemiBold` (layout jitter).
  2. `NowTabViewModel._positionTimer` runs at `33ms` continuously even when the island is collapsed.
  3. `SyncedLyricsService.cs` does not validate returned duration on Stage 1 (`/api/get`) and only deprioritizes (`diff += 1000`) instead of rejecting mismatched durations on Stage 2 (`freeText: false`), letting remix/live versions silently mis-sync.
  4. `AppSettings.LyricsOffsetSeconds` defaults to `+0.6s` (legacy fudge factor that would skew a calibrated clock).

---

## 2. Goals, Non-Goals & Anti-Goals

### Goals
- Fetch real word-level (`start_ms` + `end_ms`) synced lyrics from `lrc.red` and `LRCLIB.lyricsfile` (plus Enhanced LRC `<mm:ss.xx>` when encountered), with strict duration matching across all stages.
- Drive lyric playback from a monotonic `MediaTimelineClock` (inspired by `datpusheen/Dynamic-Island-for-Windows`'s `MediaTimelineCore`) that absorbs SMTC jitter smoothly without backward jumps and resists Spotify/Chrome stale `LastUpdatedTime` bugs.
- Render lyrics in a dedicated WPF custom control (`LyricsCanvas`) with cached per-word layout, critically-damped `SpringScalar` scrolling, per-line edge fade (zero `OpacityMask`), 3-dot interlude indicator, manual-scroll handoff + `↺ Sync` button, click-to-seek (when player supports it), and Windows Reduced Motion support.
- Persist additive `DeviceOffset` (per Windows audio output device) + `TrackOffset` (per track + source app) in `±100ms` steps, plus per-track disable for mismatched remixes/live versions.

### Non-Goals
- No third-party paid/BYOK API integrations (e.g., Spicy Lyrics / Musixmatch) in this phase.
- No panel height increase (keep Now tab at `620 × 280px` with `13.5px` text showing 4–5 lines).
- No karaoke wipe on the collapsed outer pill (keep outer pill clean per existing spec).
- No blurred album-art background behind lyrics (keep solid black FloatingIsland surface).

### Anti-Goals
- Never claim 100% word-sync coverage; player SMTC rarely provides ISRC, so title/artist/duration matching must strictly enforce duration tolerance rather than silently playing out-of-sync lyrics.
- Never fake per-word wiping on line-only lyrics.
- Never change `FontSize`, `FontWeight`, or apply `ScaleTransform` to the active line.
- Never clip across glyph boundaries with horizontal clip rects.
- Never use WPF `OpacityMask` on the scrolling lyrics surface.

---

## 3. Approaches Considered

| Approach | Summary | Trade-offs | Decision |
|---|---|---|---|
| **Approach 1 (Selected): Real Word-Timing (`lrc.red` + `LRCLIB.lyricsfile`) + Honest Full-Line Fallback + Custom WPF `LyricsCanvas`** | Fetch real word timestamps when available (`lrc.red` YAML + `LRCLIB.lyricsfile` + Enhanced LRC); render crisp per-word sweep for word-synced tracks and clean smooth full-line highlight for line-only tracks. | Some rare/new/indie tracks stay line-synced, which matches real Apple Music behavior and guarantees zero fake-sweep drift. | **Selected** |
| **Approach 2: Syllable-Interpolated Soft Sweep on Line-Only LRC** | Estimate per-word timing from vowel/syllable heuristics and render a softer opacity gradient on line-only tracks. | Still drifts noticeably on held notes, syncopation, and rubato vocals; adds heuristic complexity without real ground truth. | Rejected |
| **Approach 3: Single-Line Direct2D Shrink-to-Fit (like `datpusheen`)** | Keep each lyric line on a single unwrapped row, shrinking font size to fit width, using clip-rect wipe. | Unreadable in a `344px` narrow column on long Vietnamese/English lines; violates fixed-font-size and no-clip-mask constraints. | Rejected |

---

## 4. Detailed Architecture & Design

### 4.1 Data Models, Providers & Strict Duration Guard (`FloatingIsland.Core.Media`)

#### Models (`LyricModels.cs` / `LrcParser.cs`)
```csharp
public sealed record LyricWord(
    string Text,
    int CharStart,
    int CharLength,
    TimeSpan Start,
    TimeSpan? End);

public sealed record LyricLine(
    TimeSpan Timestamp,
    string Text,
    TimeSpan? EndTimestamp = null,
    IReadOnlyList<LyricWord>? Words = null,
    string? SecondaryText = null,
    bool IsBackingVocal = false);

public sealed record LyricsResult(
    IReadOnlyList<LyricLine> SyncedLines,
    string? PlainLyrics,
    bool IsSynced,
    bool Found,
    bool IsWordSynced = false,
    string ProviderName = "",
    bool IsDurationMismatch = false);
```

- **Secondary / bilingual lines:** When two consecutive parsed lines share the exact same timestamp (within `<= 20ms`), merge the second into `SecondaryText` of the primary line (rendered smaller/dimmer beneath it without independent word-sweeping).
- **Backing vocals:** Parenthetical lines `(ooh...)` or trailing parenthetical segments are flagged (`IsBackingVocal` / dimmed token style) for lighter rendering.
- **Parsers:**
  1. `LyricsFileYamlParser`: Bounded, allocation-light YAML parser for the `lines / words / start_ms / end_ms` schema served by `lrc.red` and `LRCLIB.lyricsfile` (caps: `MaxLines = 5000`, `MaxWordsPerLine = 300`, `MaxTotalWords = 40000`, rejects negative/out-of-range timestamps, maps each word to its exact UTF-16 `CharStart`/`CharLength` in `line.Text`).
  2. `LrcParser`: Preserves existing `[mm:ss.xxx]` + `[offset:]` parsing, and adds Enhanced LRC `<mm:ss.xx>` inline word-timestamp extraction when present.

#### Provider Pipeline (`SyncedLyricsService.cs`)
Quality ranking: `3` = verified word-synced (`durDiff <= 4s`, not `byModel`), `2` = word-synced (`byModel` or `4s < durDiff <= 8s`), `1` = line-synced (`durDiff <= 8s`), `0` = plain lyrics.

1. **Stage 1 — `lrc.red`:**
   - `GET https://lrc.red/match.json?title=...&artist=...&album=...&duration=...` (fallback `GET https://lrc.red/search.json?q=...`) with `User-Agent: FloatingIsland/2.0 (+https://github.com/FloatingIsland)`.
   - Score candidates by title/artist match and duration difference. **Hard reject any candidate with `|candDuration - trackDuration| > 8.0s`** (when `trackDuration >= 10s`).
   - For the best ISRC candidate: fetch `/s/{isrc}.lyricsfile.yaml` first; if unavailable, fallback to `/s/{isrc}.lrc`.
   - If `byModel: true` or `durDiff > 4s`, cap quality at `2` (still allows LRCLIB to win if it has a tighter match).
2. **Stage 2 — `LRCLIB` (`/api/get`, structured `/api/search`, free-text `/api/search`):**
   - Check `lyricsfile` YAML field first; fallback to `syncedLyrics`, then `plainLyrics`.
   - **Fix existing Stage 1 & Stage 2 duration loopholes:** validate returned `duration` against `trackDuration` on **all** LRCLIB stages; hard reject `|diff| > 8.0s` (never accept mismatched remixes/live edits via `diff += 1000`). If candidates exist on title/artist but ALL fail duration tolerance, return `LyricsResult` with `IsDurationMismatch = true` so the UI shows a clear status (`"Lyrics skipped (duration mismatch)"`) instead of spinning or drifting silently.
3. **Stage 3 — `NetEase` fallback (`lrc.lyric`):**
   - Kept as last resort with the same `<= 8.0s` duration check.
4. **Disk Cache (`lyrics-cache-v3`):**
   - Persist full structured `SyncedLines` (including `Words`, `EndTimestamp`, `SecondaryText`, `IsWordSynced`, `ProviderName`, `IsDurationMismatch`) as JSON so cached word-level tracks keep `start_ms`/`end_ms` across restarts. Keep 24h negative cache TTL.

---

### 4.2 Monotonic Playback Clock & SMTC (`MediaTimelineClock` + `MediaSessionService` + `AudioOutputDeviceMonitor`)

#### `MediaTimelineClock` (`FloatingIsland.Core.Media`, pure & unit-tested)
Ports the proven `MediaTimelineCore` state machine into C#:

- **Anchor state:** `bool IsPlaying`, `long PositionTicks`, `long EndTicks`, `long AnchorMonotonicMs`, `double PlaybackRate` (`[0.25, 4.0]`), `long SlewTargetTicks`, `long SlewDurationMs`, `ulong ScrubSeq`.
- **Evaluation at frame time `nowMonoMs`:**
  - If paused/stopped: returns clamped `PositionTicks`.
  - If playing: `PositionTicks + round(elapsedMs * 10000 * PlaybackRate) + round(SlewTargetTicks * SmoothStep01(elapsedMs / SlewDurationMs))`, clamped to `[0, EndTicks]`.
- **Reconcile rules on each SMTC event or 500ms calibration poll:**
  - **Unchanged sample** (`timelineStamp == lastAcceptedStamp && rawPos == lastAcceptedRawPos` and rate unchanged): **ignore** (keeps smooth monotonic run without false buffering freeze on Spotify/Chrome).
  - **Fresh timestamp but stuck position** (`timelineStamp > lastAcceptedStamp` by `>= 450ms` while `rawPos == lastAcceptedRawPos` and `IsPlaying`): freeze anchor at `rawPos` (real buffering detected) until position advances again.
  - **Deadband (`|delta| <= 100ms`):** ignore SMTC jitter.
  - **Moderate drift (`100ms < |delta| <= 2000ms`):** smooth monotonic `SmoothStep` slew with max rate adjustment `±25%` (`[0.75x, 1.25x]`, min duration `350ms`) — absorbs `300ms` in `~1.8s` with **strictly non-decreasing output** (zero visible backward jump).
  - **Forward seek (`delta > 2000ms`):** snap immediately.
  - **Backward seek (`delta < -2000ms`):** require 2-step confirmation (`hasPendingBackwardSeek`: confirmed either by a second advancing SMTC update matching the new timeline within `500ms`, or a static new `rawPos != lastAcceptedRawPos` held `>= 400ms`). Prevents Spotify stale timestamps from rewinding lyrics while still confirming real user seeks within one poll.
  - **Local UI seek (`ApplyLocalSeek`):** snaps anchor to target line timestamp, clears pending slew/seek, increments `ScrubSeq` so in-flight pre-seek SMTC polls cannot revert it.

#### `MediaSessionService` (`FloatingIsland.Platform.Media`)
- Extend `MediaTrackInfo` with `double PlaybackRate = 1.0` and `bool CanSeek = false` (`playback.Controls?.IsPlaybackPositionEnabled ?? false`).
- Read `playback.PlaybackRate ?? 1.0` on every refresh.
- Add `Task<bool> TrySeekAsync(TimeSpan position)` wrapping `session.TryChangePlaybackPositionAsync(position.Ticks)`.
- Add `Task RefreshTimelineOnlyAsync()` (metadata-free, reads only `GetPlaybackInfo()` + `GetTimelineProperties()`), called by a `500ms` timer **only while the Lyrics pane is visibly active and music is playing**.

#### `AudioOutputDeviceMonitor` (`FloatingIsland.Platform.Media`)
- Lightweight independent NAudio `MMDeviceEnumerator` + `IMMNotificationClient` (works even when `EnableVolumeFlyout` is off).
- On `OnDefaultDeviceChanged(DataFlow.Render, Role.Multimedia, ...)`: dispatches off the COM callback thread to read `device.ID` and `device.FriendlyName`, firing `OutputDeviceChanged(deviceId, friendlyName)`.

---

### 4.3 Offset Persistence & Explicit Sign Convention (`LyricsOffsetStore`)

- **Sign Convention (Mandatory & Explicit Everywhere):**
  $$\text{lyricPosition} = \text{mediaPosition} + \text{totalOffset}$$
  - **Positive (`+0.1s`, `+0.2s`, ...)** → **Lyrics appear EARLIER** (use when lyrics are late behind audio, e.g., Bluetooth output latency).
  - **Negative (`-0.1s`, `-0.2s`, ...)** → **Lyrics appear LATER** (use when lyrics appear too early).
- **Additive Calculation:**
  $$\text{totalOffset} = \text{DeviceOffset}[\text{outputDeviceId}] + \text{TrackOffset}[\text{trackKey} \mid \text{sourceApp}]$$
  - Step size: **`100ms` (`0.1s`)**, each clamped to `[-5.0s, +5.0s]`.
  - Default for any new device or track: **`0.0s`** (`AppSettings.LyricsOffsetSeconds` default updated from `0.6` → `0.0`).
  - Per-track disable flag: `DisabledTracks` set keyed by `trackKey | sourceApp`.
- **Storage:** Atomic JSON file at `%AppData%\FloatingIsland\lyrics-offsets.json` (bounded LRU: up to 500 tracks, 50 output devices, 200 disabled tracks).
- **Clean UX in Settings (keeps Now tab 100% clutter-free):**
  - **Now tab Lyrics header (`Lyrics | Agent | Focus` row):** Completely clean — **no** offset buttons or extra controls on the header. Hovering the `Lyrics` pill shows a concise tooltip with provider & sync mode (e.g., `lrc.red · Word sync · +0.2s` or `LRCLIB · Line sync`).
  - **Settings → Lyrics:**
    - **Output Device Offset (`−  0.0s  +`, step `±0.1s`):** Shows the currently active Windows audio output device name (e.g., `AirPods Pro` / `Speakers`) and adjusts `DeviceOffset` for that device (click value to reset to `0.0s`). Automatically switches when Windows changes output devices.
    - **Current Track Offset (`−  0.0s  +`, step `±0.1s`) + Disable toggle** (visible when a media track is active): Adjusts `TrackOffset` for the current `trackKey + sourceApp`, or disables lyrics for a mismatched remix/live track. Clear Vietnamese sign hint: `"Tăng (+) để lời hiện sớm hơn, giảm (−) nếu lời chạy nhanh hơn nhạc."`

---

### 4.4 Custom WPF Renderer (`LyricsCanvas`) & Apple Music Visual Spec

Replaces `LyricsScrollViewer` + `ItemsControl` in [NowTabView.xaml](file:///G:/FloatingIsland/src/FloatingIsland.App/Views/Tabs/NowTabView.xaml).

#### Typography & Geometry (`344 × 160px` Viewport)
- **Primary font:** `Inter`, **`13.5px`**, **`SemiBold` (600)** — strictly invariant across active and inactive lines (zero size/weight/scale change).
- **Secondary / bilingual / backing-vocal font:** `Inter`, **`11.5px`**, **`Medium` (500)**, capped at `0.68` opacity when active.
- **Spacing:** `LineHeight = 19.0 DIP`, `ParagraphGap = 10.0 DIP`, horizontal padding `Left = 2, Right = 6`.
- **Focal anchor:** **`38%` of viewport height** (`~61 DIP`), aligned to the **vertical center of the active block** (whether 1 row or multi-row wrapped), clamped to `[0, maxScrollY]`.

#### Cached Word Layout Engine
- Rebuilt **only** when the lyric list changes, viewport width changes by `> 0.5 DIP`, or monitor DPI changes.
- Each `LyricLine` is broken into word tokens (`LyricWord` when word-synced, or whitespace-delimited tokens for line-synced) without ever splitting inside a word or separating Vietnamese diacritics.
- Each word is measured once with `FormattedText` (using `VisualTreeHelper.GetDpi(this).PixelsPerDip` and `TextFormattingMode.Ideal` / standard DirectWrite shaping) and wrapped greedily to `availableWidth`, storing exact `(X, Y, Width, Height)` per word plus block `(Top, Height, CenterY)` and interlude slot geometry.
- On track change: synchronously clear layout cache, reset scroll state, and detach `CompositionTarget.Rendering` **before** async fetch begins (zero stale-lyrics flash).

#### Per-Frame Rendering (`OnRender`)
- **Viewport culling:** Only iterate blocks overlapping `[scrollY - 24, scrollY + viewportH + 24]` (~5–7 lines, ~35–55 words; `< 0.2ms/frame`).
- **No `OpacityMask`:** Compute per-row smooth edge-fade directly in `OnRender` across the top `20px` and bottom `20px` of the viewport (`edgeAlpha = SmoothStep(distFromEdge / 20.0)`), multiplied with each line's opacity. Zero intermediate WPF opacity-mask render target!
- **Opacity hierarchy (smoothly interpolated over ~`220ms`):**
  - Active line — sung words (or whole line in line-sync mode): **`1.00`**
  - Active line — unsung words (word-sync mode only): **`0.38`**
  - Active word (word-sync mode): smooth `0.38 → 1.00` over `[word.Start, effectiveEnd]`, where:
    - If `word.End` is provided: `effectiveEnd = min(word.End, nextWord.Start)` (or `word.End` on last word).
    - If `word.End` is absent: `effectiveEnd = min(nextWord.Start, word.Start + 300ms + syllableCount * 550ms)`.
  - Next line (`k + 1`): **`0.55`**
  - Previous line (`k - 1`): **`0.38`**
  - Distant lines (`|Δ| >= 2`): **`0.34`**
  - **Manual-scroll browsing state:** Active line remains **`1.00`**; all non-active lines smoothly lift to **`0.70`** so the user can scan ahead/back without losing the active line.
  - **Hover state (when `CanSeek == true`):** Hovered line gets a subtle rounded highlight (`#12FFFFFF`, `CornerRadius = 6`) and text opacity boosted to `0.88`.
- **Held-Word Micro-Lift (Refined):**
  - Enabled **only** on real word-synced words whose duration `>= 250ms` (fast/short words only brighten — no wave jitter).
  - Peak upward Y offset scales linearly with word duration from `0px` at `250ms` to **`-1.0px`** at `>= 450ms`, modulated by a smooth bell/hold curve over the word's sung progress and pixel-snapped to avoid subpixel text blur.
  - Completely disabled under Windows Reduced Motion.
- **3-Dot Interlude Indicator (`gap > 4.5s`):**
  - Rendered as an inline left-aligned row of 3 circles (`6px` diameter, `6px` spacing) whenever `firstLine.Timestamp > 4.5s` or `nextLine.Timestamp - prevEffectiveEnd > 4.5s`.
  - Progress across the gap lights dots 1, 2, 3 sequentially (`0–33%`, `33–66%`, `66–100%`) from `0.25 → 0.95` opacity with a subtle breathing pulse, fading out cleanly `250ms` before the next line begins.

#### Spring Scroll, Interactions & Render Loop Gate
- **Spring scroll:** Reuses `SpringScalar` (`IslandCriticalDamping = 33.5`, 0% overshoot, settle ~`320ms`).
- **Manual scroll:** Mouse wheel scrolls smoothly within `[0, maxScrollY]`, immediately switches to `IsManualScrolling = true`, and reveals the floating **`↺ Sync`** pill at bottom-right. Auto-scroll stays yielded until the user clicks `↺ Sync` (or switches tracks).
- **Click-to-seek:** Clicking a lyric block when `CanSeek == true` invokes `SeekToLyricLineCommand` → `MediaTimelineClock.ApplyLocalSeek(line.Timestamp)` + `MediaSessionService.TrySeekAsync(line.Timestamp)` and exits manual scroll if desired. When `CanSeek == false`, cursor remains `Arrow` and click is a no-op.
- **Render & Polling Lifecycle Gate:**
  - `IsLyricsVisuallyActive` = `NotchVisualState == Expanded && ActiveTab == Now && ActiveRightPane == Lyrics && HasSyncedLyrics && !IsWindowHidden`.
  - `CompositionTarget.Rendering` is subscribed **only** while `IsLyricsVisuallyActive && (IsPlaying || springNotSettled || fadesNotSettled)`.
  - `500ms` SMTC calibration timer runs **only** while `IsLyricsVisuallyActive && IsPlaying`.
  - On Pause: allow spring/fades to settle (~350ms), then unsubscribe immediately.
  - On Tab Switch / Collapse / Track Change: unsubscribe immediately.
  - Replace the legacy `33ms` `_positionTimer` in `NowTabViewModel` with a lightweight `250ms` progress-bar timer that runs **only** when `Expanded && ActiveTab == Now && IsPlaying` (and `0Hz` when collapsed!), eliminating idle background timer wakeups.
- **Windows Reduced Motion (`!SystemParameters.ClientAreaAnimation`):**
  - Snap scroll offset directly to target (no spring).
  - Disable held-word micro-lift and smooth per-frame fade transitions.
  - Advance highlights via boundary timer (next word/line start) instead of 60 FPS `CompositionTarget.Rendering`.

---

### 4.5 Empty, Loading & Error States

- **Searching:** Adaptive `SpectrumBars` (or music icon when spectrum disabled) + `"Searching lyrics…"`.
- **Instrumental / No lyrics found:** Concise `"No lyrics available"` (never infinite spinner).
- **Duration mismatch (remix / live):** `"Lyrics skipped · duration mismatch"` (with no silent wrong-sync playback).
- **Disabled for track:** `"Lyrics off for this track"` + one-click **`Re-enable`** pill.
- **Plain lyrics only (unsynced):** Clean scrollable plain text at `12.5px` Medium, no fake sync controls.

---

## 5. Verification Plan

### Automated Unit Tests (`FloatingIsland.Tests`)
1. `LyricsFileYamlParserTests`: Parses `lrc.red` / `LRCLIB.lyricsfile` YAML including Vietnamese UTF-16 word offsets (`"đến, thế giới sẽ dịu dàng với em hơn"`), `start_ms` + `end_ms`, missing `end_ms` fallback, malformed/oversized input bounds, and duplicate-timestamp secondary line merging.
2. `LrcParserTests`: Enhanced LRC `<mm:ss.xx>` word parsing + backward compatibility with standard LRC.
3. `SyncedLyricsServiceTests`: Priority `lrc.red` (quality 3) > `LRCLIB.lyricsfile` > `LRCLIB` LRC > `NetEase`; strict `<= 8s` duration rejection on ALL stages (including `/api/get` and structured search); `IsDurationMismatch` flag; `lyrics-cache-v3` round-trip preserving `Words` and `EndTimestamp`.
4. `MediaTimelineClockTests`: Deadband `<= 100ms` ignored; `100ms–2000ms` monotonic `SmoothStep` slew (strictly non-decreasing across every 10ms step); Spotify stale `LastUpdatedTime` never rewinds; genuine backward seek confirms; forward seek snaps; playback rate change (`1.25x → 0.75x`) continuous; `ApplyLocalSeek` (`scrubSeq`) resists stale pre-seek SMTC polls; real buffering freeze vs unchanged `LastUpdatedTime`.
5. `LyricsOffsetStoreTests`: Additive `DeviceOffset + TrackOffset` sign convention (`+` = earlier), `±100ms` clamping, per-track disable toggle, LRU persistence round-trip.

### Live Desktop Verification
- Compare a word-synced song (`lrc.red` / `LRCLIB.lyricsfile`, including Vietnamese with full diacritics) vs a line-only song: word-synced sweeps cleanly per word with held-word micro-lift (`>= 250ms` only); line-only highlights whole line cleanly without fake sweep.
- Scrub forward/backward, pause/resume, change playback speed: immediate convergence, no backward visual jitter on minor drift.
- Switch audio output device (wired ↔ Bluetooth): `DeviceOffset` switches automatically; Now tab Lyrics header stays clean while Settings → Lyrics shows live `− 0.0s +` controls for active output device and current track.
- Multi-row wrapped Vietnamese lines: no clipped diacritics, no column overflow, centered on block midpoint at `38%`.
- Manual mouse-wheel scroll: auto-scroll yields immediately, active line stays `100%`, other lines rise to `70%`, `↺ Sync` button restores lock; clicking a line seeks when player supports it.
- Toggle Windows Reduce Motion: spring scroll and micro-lift disable cleanly while active highlight stays clear.
- Collapse island / switch tab / pause: verify `CompositionTarget.Rendering` and SMTC poll unsubscribe cleanly (idle CPU/GPU unchanged).

---

## 6. Addendum (2026-12-24 — Hướng A + B & Review Hardening)

User-approved refinements after real-world multi-player testing and independent code review:

1. **Baseline SMTC Lookahead (`+0.49s`):** When media is playing, apply a built-in `+0.49s` lookahead (`BaselineLookaheadSeconds`) on top of the reconciled SMTC clock position, separate from user offsets (`0.0s` default).
2. **Synchronous Timeline Capture & Zero-Stamp Safety:** Read `GetPlaybackInfo()` and `GetTimelineProperties()` *after* async metadata/thumbnail fetches, capturing `(CapturedUtc, CapturedMonotonicMs)` immediately. Leave `TimelineLastUpdatedUtc = default` (`0` ticks) when players omit `LastUpdatedTime` so calibration polls never trigger false buffering freezes.
3. **3-Tier Additive Offset Model:**
   $$\text{effectivePos} = \text{clockPos} + (\text{isPlaying} ? 0.49\text{s} : 0) + \text{DeviceOffset} + \text{AppOffset} + \text{TrackOffset}$$
   - `DeviceOffset`: auto-switched per Windows render device.
   - `AppOffset`: remembered per `sourceAppId` (Apple Music, Spotify, Chrome/YouTube, etc.).
   - `TrackOffset`: per-track fine trim (for intro/master differences).
4. **Hover-Revealed Quick Track Offset Pill:** Keep the `Lyrics | Agent | Focus` header completely clean. Show a compact `− 0.0s +` track-offset pill at bottom-right of the Now tab Lyrics viewport (beside `↺ Sync`) only when hovering the lyrics area or when `TrackOffset != 0`. Settings → Lyrics hosts all three offset steppers (`Device`, `App`, `Track`), per-track disable/re-enable, and the `EnableEstimatedWordSweep` toggle.
5. **Increased Free Word-Sync Coverage & Matcher Upgrades:**
   - Upgrade `lrc.red` lookup with `CleanLookupTitle` (strip `feat.`/remaster/live/radio edit), `ExtractPrimaryArtist`, Unicode `FormC` normalization, collab tolerance when `durDiff <= 3s`, `search.json` fallback when `acceptable.Count == 0`, and probing up to the top 3 acceptable ISRCs.
   - After a strict NetEase song-ID match (`<= 8s`), probe **AMLL TTML DB** (`cdn.jsdelivr.net/gh/amll-dev/amll-ttml-db@main/ncm-lyrics/{songId}.ttml`) via the new `TtmlLyricsParser` before falling back to line-level NetEase LRC.
   - Bump disk cache to `lyrics-cache-v4`.
6. **Optional Soft Syllable-Weighted Sweep (`EnableEstimatedWordSweep`, default `true`):** For line-only LRC tracks, estimate word timing using Vietnamese-aware syllable weights, punctuation pause bonuses (`, +0.35`, `.?! +0.60`), held last-word bonus (`+0.50`), and learned song median pace (`0.12–0.65s/syl`) capped `>= 120ms` before the next line. Render with softer contrast (`0.58 → 1.00`, narrowing up to `0.78 → 1.00` on fast/rap lines), **zero micro-lift**, and disabled under Windows Reduced Motion.
7. **Review Fixes:** Fix `LyricsCanvas` blank/frozen initial load (`SizeChanged`/`Loaded` state + render loop subscription), backward click-to-seek bounce (`LocalSeekGraceMs = 700ms` + `ClearLocalSeekGuard` + offset-aware seek target), Play→Pause stale-snapshot backward jump, punctuation preservation & CJK `MaxTextWidth` wrapping, Enhanced LRC trailing `EndTimestamp`, stable bilingual sort (`OrderBy`), duration-race re-fetch & disabled-track Settings bypass, paused hover / Reduced Motion manual scroll opacities, `AudioOutputDeviceMonitor` COM STA/MTA worker lifetime, YAML inline `MaxWordChars` / `\Uxxxxxxxx`, temp file cleanup on write errors, and removal of unused legacy `LyricLines` / `LyricsOffsetLabel`.

---

## 7. Addendum (2026-12-24 — Per-App SMTC Profiles, Coarse Timeline Stabilizer & Clean Lyrics Viewport)

User-approved refinements (**Phương án 2**) after live testing Apple Music Windows (`+1.0s` adjustment needed on top of `+0.49s`) and YouTube Music Web (`-0.3s` adjustment needed on top of `+0.49s`):

1. **Per-App Baseline SMTC Profiles (`MediaAppTimingProfiles`):**
   Replace the single global `+0.49s` baseline with automatic `SourceAppId` resolution (browser tokens checked first so web players never inherit native desktop offsets):
   - **Apple Music Windows** (`applemusic`): **`+1.50s`**, `UseCoarseTimelineStabilizer = true`, `BufferingStuckThresholdMs = 1500`.
   - **Spotify Desktop** (`spotify`): **`+0.45s`**, standard clock (`450ms`).
   - **Browsers & Web Players / PWA** (Chrome, Edge, Brave, Firefox, Zen, Arc, Opera, Vivaldi, Floorp, Waterfox, LibreWolf, Cốc Cốc, YTM Desktop, Cider): **`+0.20s`**.
   - **Native Desktop Players & Default** (Windows Media Player / `ZuneMusic`, VLC, foobar2000, MusicBee, PotPlayer, TIDAL, Qobuz, Deezer, NetEase/QQMusic, unknown): **`+0.20s`**.
   - Formula stays additive: `LyricPos = ClockPos + (IsPlaying ? Profile.BaselineLookaheadSeconds : 0) + DeviceOffset + AppOffset + TrackOffset`.
2. **Coarse Timeline Stabilizer (Apple Music Windows):**
   For profiles with `UseCoarseTimelineStabilizer = true`, maintain an 8-sample monotonic-origin ring buffer across distinct `(RawPosition, LastUpdatedTime)` updates to smooth integer-second quantization jitter. Duplicate snapshots never pollute the ring; track changes, Play/Pause, rate changes, local seeks, buffering resets, and jumps `>= 1.5s` immediately clear the buffer. Buffering detection uses `1500ms` instead of `450ms` to prevent false freezes between whole-second ticks.
3. **Clean Lyrics Viewport & Settings Clarity:**
   Remove the hover-revealed `QuickOffsetPill` (`− 0.0s +`) from the Now tab lyrics viewport, keeping only `↺ Sync` when manually scrolled. Keep all three user offset steppers (`Device`, `App`, `Track`) strictly in **Settings → Lyrics**, and append the active baseline hint to the app row label (e.g. `AppleMusic · tự bù +1.5s`).
