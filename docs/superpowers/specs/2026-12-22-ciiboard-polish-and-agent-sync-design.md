# CiiBoard Polish, Hover Nav/Collapse, Apple Music Lyrics Sync & AI Sessions Integration

**Date:** 2026-12-22
**Branch:** `feat/ui-ux-overhaul`

## Intent & Why

After live-testing the initial UI/UX overhaul against CiiBoard, 6 concrete issues and polish opportunities were identified:

1. **Play/Pause icon clipping & shell framing:** The Play/Pause `<Path>` lacked `Stretch="Uniform"`, clipping half the glyph. The Now tab left column sat bare next to a harsh vertical divider rather than CiiBoard's rounded Obsidian card, soft album art, pill progress bar, double-chevron seek controls, and circular right-side utility icons.
2. **Smooth hover-reveal navigation tab labels:** Inactive nav tabs only revealed their text label when clicked, snapping via `Visibility` instead of smoothly expanding on hover.
3. **Strict hover-to-open & leave-to-collapse:** Clicking a tab pinned the island open (`IsPinnedOpen = true`), and `IsKeyboardFocusWithin` locked it open after clicking any button.
4. **Apple Music Windows lyrics sync:** Apple Music's Windows SMTC concatenates `"Artist — Album"` into the `Artist` field (e.g., `"Wxrdie — CẦN GÌ NÓI IU - Single"`), causing LRCLIB lookups to miss tracks that actually have synced lyrics.
5. **AI sessions replace Lyrics while active:** When an agent is `Working` or recently `Done`, the right column of the `Now` tab should display the clean `AI sessions` list instead of squeezing AI into a tiny bottom strip below Lyrics.
6. **Automatic Antigravity agent detection & 2s interruptive completion toast:** Antigravity hooks were not auto-registered on startup, so users had to discover and toggle them manually. When an agent transitions `Working → Done`, the outer island should briefly interrupt media playback visuals for 2 seconds with an `"AI đã xong"` toast.

## Approaches Considered

- **Apple Music Lyrics — Approach A (Selected):** Normalize SMTC metadata (split `"Artist — Album"`, strip noise suffixes, deduplicate subtitle) + multi-source public lyrics pipeline (**LRCLIB exact → structured search → free-text `q=` → NetEase Cloud Music fallback**) with v2 disk cache. Runs automatically in the background using the SMTC timeline even when Apple Music is minimized, without login or fragile UI scraping.
- **Apple Music Lyrics — Approach B (Rejected):** UI Automation scraping or user `media-user-token`. Requires keeping Apple Music's Lyrics panel open on screen (brittle across app updates) or manually extracting/refreshing cookies.
- **UI & Hover Architecture (Selected):** Native WPF controls on the existing fixed `700×460` canvas — custom `ExpandingNavTabButton` with `180ms` `CubicEase` width/opacity reveal, `TextBoxBase`-scoped focus lock, and `CompositionTarget.Rendering` smooth lyric scrolling.

## Key Decisions

1. **Media Controls & CiiBoard Framing:** Add `Stretch="Uniform"` to `IconPlay`/`IconPause`; add `TryPauseAsync`/`TryPlayAsync` fallback in `MediaSessionService.PlayPauseAsync()`; wrap player in a `#1A1A1E` `CornerRadius="16"` card with `50×50` `CornerRadius="12"` artwork, `5px` rounded pill progress bar, double-chevron rewind/fast-forward icons, `42×42` white Play/Pause circle, and `30×30` circular right-side utility buttons with a hairline divider before Settings.
2. **Hover-Reveal Tabs:** `ExpandingNavTabButton` animates label host width & opacity smoothly (`180ms` / `150ms`) on `IsMouseOver` or `IsActive` without shifting right-side utility buttons. Active `Now` hides its icon to match CiiBoard's `[ Now ]` pill.
3. **Hover Open / Auto-Collapse:** `SelectTab` no longer sets `IsPinnedOpen = true`. `OnPointerTick` keeps the island open only when typing in a `TextBoxBase`, a context menu/popup is open, or an internal drag is active. Hotkey/tray `ToggleExpand` clears `IsPinnedOpen` once the pointer enters and then leaves. Collapsing clears stale keyboard focus.
4. **Metadata Normalization & Multi-Source Lyrics:** `MediaMetadataNormalizer` splits Apple Music's `"Artist — Album"` on `" — "` / `" – "`, cleans title noise, and formats a non-duplicated subtitle. `SyncedLyricsService` switches default cache to `lyrics-cache-v2`, uses `6s` timeout and unique `.tmp` filenames, tries LRCLIB (exact → structured → free-text scored by duration `±8s`) then NetEase Cloud Music fallback, and only negative-caches definitive misses.
5. **AI Sessions Layout:** `ShowAiInRightColumn = HasMedia && (HasWorkingAgent || HasRecentDoneAgent)`, `ShowBottomAiStrip = false`. `Now` tab uses unified compact sizing (`576×268` with media, `556×236` without). Lyrics return automatically once recent `Done` sessions age out.
6. **Auto-Hook & 2s Interruptive Toast:** On startup, auto-install the `"floating-island"` entry into `~/.gemini/config/hooks.json` (preserving `"ciiboard-island"` and other keys) unless `AntigravityHookUserOptedOut` is true. Toggling the hook off in Settings persists opt-out. `Working → Done` triggers an interruptive 2s toast (`"AI đã xong"`) that preempts `Media` on the outer pill and peeks `FullPill` even in `MakeRoom` mode with a maximized window.

## Non-Goals

- No macOS full-width top bar.
- No Apple Music UI Automation scraping or cookie/token authentication.
- No changes to unrelated uncommitted Stage 2 files or `graphify-out/`.

## Verification Criteria

- `dotnet build FloatingIsland.sln -c Debug -v minimal` succeeds with 0 warnings and 0 errors.
- `dotnet test FloatingIsland.sln -c Debug --no-build -v minimal` passes all existing and new unit tests (`MediaMetadataNormalizerTests`, updated `SyncedLyricsServiceTests`, `OuterPillModeResolverTests`, `NotchStateMachineTests`).
- `FloatingIsland.Hook.exe` is present alongside the built app executable.
