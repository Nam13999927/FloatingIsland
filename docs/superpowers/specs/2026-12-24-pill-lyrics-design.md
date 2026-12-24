# Design: Live Word-Synced Lyrics on FullPill Face

**Date:** 2026-12-24  
**Scope:** Small feature addition (Settings toggle + `PillLyricStrip` visual + `NowTabViewModel` / `NotchWindow` gating)

---

## 1. Intent & Why
Allow users who keep FloatingIsland in **FullPill** (`H=36px`) to glance at live, word-synced lyrics directly on the collapsed island face alongside album art and the music spectrum — without opening the expanded `Now` panel — while keeping **UltraThinStrip** (`H=24px`) uncluttered.

## 2. Goals, Non-Goals & Anti-Goals
- **Goals:**
  - Toggleable option in **Settings → Lyrics** (`ShowLyricsOnPill`).
  - Reuses the existing `MediaTimelineClock`, per-app SMTC timing profiles, `LyricsOffsetStore` (Device/App/Track), and `WordTimingEngine` so pill lyrics stay in exact lockstep with the `Now` tab.
  - Zero ambiguity when paused/stopped: because `LiveActivityArbitrator` already gates `OuterPillMode.Media` strictly on `NowTab.IsPlaying`, pausing or stopping media immediately leaves the Media face (returns to Clock or next active state) and halts the lyric render loop.
- **Non-Goals:**
  - No lyrics on `UltraThinStrip` (`H=24px`) or `AutoHidden` (`96×4px`).
  - No per-pill offset controls or click-to-seek on the collapsed pill (clicking the pill keeps its existing behavior).
- **Anti-Goals:**
  - Pill width morphing/jumping on every lyric line change (visually distracting and shoves the satellite pill).
  - Running `CompositionTarget.Rendering` or 500ms SMTC polling when paused, collapsed to `UltraThinStrip`, hidden, or displaying non-Media modes.
  - Clipping Vietnamese diacritics at `H=36px`.

## 3. Approaches Considered
1. **Approach 1 — Word-Synced Highlight + Auto-Pan (Chosen):**  
   Lightweight custom WPF `FrameworkElement` (`PillLyricStrip`) rendering a single `Inter 12px SemiBold` line via `DrawingContext` with cached per-word glyph measurements. Highlights words in real time (sharp contrast for real word timing, softer contrast for syllable-estimated line LRC) and smoothly pans long lines horizontally to keep the active word visible, with subtle edge fade only when overflowing.
   - *Tradeoff:* Runs a lightweight render pass on the ~270×20px text strip while actively playing in `FullPill`, gated off completely when inactive.
2. **Approach 2 — Line-by-Line Crossfade + Marquee:**  
   Uniform-brightness single line that crossfades on line changes and scrolls linearly if overflowing.
   - *Tradeoff:* Slightly lower CPU, but loses the Apple Music word-by-word feel already built into the lyrics engine.
3. **Approach 3 — Static Single Line with Ellipsis (Dropped):**  
   Truncates long lines with `…`, cutting off the second half of most Vietnamese/English chorus lines.

## 4. Design Specification

### 4.1 Settings (`AppSettings` & Settings → Lyrics)
- Add `public bool ShowLyricsOnPill { get; set; } = false;` to `AppSettings` (default `false` — opt-in).
- Place a `ModernToggleSwitch` in **Settings → Lyrics** directly below `LyricsSyncEnabled` (and disable/dim it when `LyricsSyncEnabled == false`):
  - Title (VI): `"Hiện lời bài hát trên mặt đảo"`
  - Caption (VI): `"Thay tên bài trên FullPill (36px) bằng lời chạy theo chữ khi đang phát nhạc"`

### 4.2 FullPill Layout & Stable Width (`NotchWindow.xaml` / `.xaml.cs`)
- Structure inside `PillMediaHost` (`H=36px`) remains identical:
  `[24×24 Album Art]  [Center Slot: Title·Artist OR PillLyricStrip]  [24×14 SpectrumBars (if enabled)]`
- **Width lock when Pill Lyrics is active** (`ShowLyricsOnPill && LyricsSyncEnabled && HasSyncedLyrics && ActiveOuterMode == Media`):
  - `372px` when `EnableMusicSpectrum == true`
  - `340px` when `EnableMusicSpectrum == false`
  - Plus privacy cluster width via `PillLayoutMath.AddMicIndicatorWidth(...)` if Mic/Camera is active.
  - Fits cleanly with any satellite pill (`≤116px` + `8px` gap) inside the `700px` canvas without ever changing width between lyric lines.
- **Fallback to `MediaTitle · MediaArtist`:**
  - When `ShowLyricsOnPill == false` or `LyricsSyncEnabled == false`
  - When the track has no synced lyrics (plain-only, not found, duration mismatch, or track lyrics disabled)
  - During the intro before the first lyric timestamp (so the user sees the new song title/artist on track start, then smoothly transitions to lyrics on line 1)

### 4.3 `PillLyricStrip` Visual & Motion
- **Typography:** `Inter 12px SemiBold`, vertically centered in a `24px`-tall slot (`H=36px` pill gives 6px top/bottom breathing room — zero Vietnamese diacritic clipping).
- **Word Highlighting:**
  - Real word timing (TTML/YRC): played words `100%` white, unplayed `42%` white, active word smoothly interpolated.
  - Line-only LRC with `EnableEstimatedWordSweep == true`: softer `62% → 100%` contrast (honest to interpolated timing).
  - Line-only LRC with `EnableEstimatedWordSweep == false` or Windows Reduced Motion enabled: uniform `100%` white per active line, instant line switch (no sweep/pan animation).
- **Horizontal Auto-Pan:**
  - Lines narrower than viewport: left-aligned (or centered? **Builder call:** left-aligned inside the center slot to match `MediaTitle` alignment and keep eye anchor steady next to the album art).
  - Lines wider than viewport: smoothly pans horizontally so the active word tracks ~40% from the left edge, clamped to `[0, lineWidth - viewportWidth]`. Soft ~14px alpha fade at whichever edge (left/right) is actually clipped.
- **Transitions & Gaps:**
  - Line change: ~160ms crossfade + 3px upward settle (skipped under Reduced Motion).
  - Instrumental gap > 5s between lines: 3 subtle breathing dots (`• • •`), matching the `Now` tab's interlude indicator.

### 4.4 Lifecycle & Performance Gating (`NowTabViewModel` & `NotchWindow`)
- Extend `NowTabViewModel` visibility tracking with `SetPillLyricsVisibility(bool isPillLyricsVisible)` (true only when `VisualState == FullPill && ActiveOuterMode == Media && Window.Visibility == Visible`).
- `IsPillLyricsActive` = `ShowLyricsOnPill && LyricsSyncEnabled && isPillLyricsVisible && _latestTrack.IsPlaying && _latestTrack.HasSession && HasSyncedLyrics`.
- **SMTC 500ms calibration timer** (`_lyricsCalibrationTimer`) runs when `(IsLyricsCanvasActive || IsPillLyricsActive) && _latestTrack.IsPlaying && _latestTrack.HasSession`.
- **Background lyric fetch:** Already runs on track change when `LyricsSyncEnabled == true`, so lyrics are ready even without opening the `Now` panel.
- When media pauses/stops, `LiveActivityArbitrator` immediately exits `OuterPillMode.Media` → `isPillLyricsVisible` becomes `false` → `PillLyricStrip` unsubscribes `CompositionTarget.Rendering` and `_lyricsCalibrationTimer` stops immediately (0% idle CPU/GPU).

## 5. Calls Made for Your Review
- **Default value:** `ShowLyricsOnPill = false` (opt-in in Settings → Lyrics).
- **Locked width:** `372px` (with spectrum) / `340px` (without spectrum).
- **Intro behavior:** Show `Title · Artist` before line 1 starts, then switch to lyrics on line 1.
- **Alignment:** Short lines left-aligned next to the album art (matching `MediaTitle`).

## 6. Verification Plan
- Unit tests:
  - `AppSettings` round-trip persistence for `ShowLyricsOnPill`.
  - `NowTabViewModel` `IsPillLyricsActive` gating (FullPill + Media + Playing + SyncedLyrics vs UltraThinStrip / Paused / Toast / Disabled / NoLyrics).
  - `PillLyricStrip` / helper pan offset & visibility math (short line = 0 pan, long line clamped to `[0, maxScroll]`, intro fallback, >5s gap dots).
- Manual/live check:
  - FullPill playing song with TTML word-sync & line-only LRC (including Vietnamese diacritics and long chorus lines).
  - Pause/stop media → Media face turns off immediately; resume → returns and syncs.
  - Toast interrupts FullPill → returns to pill lyrics after TTL.
  - Toggle off in Settings or switch to `UltraThinStrip` → clean fallback, idle CPU.
