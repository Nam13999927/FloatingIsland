# FloatingIsland Polish: Music Spectrum Toggle, Satellite Pill, Volume Flyout & LocalSend Notice

**Date:** 2026-12-23
**Status:** Approved

## Intent
Address four targeted polish and bug items in FloatingIsland:
1. Replace the color-only "Sóng nhạc thích ứng màu ảnh bìa" toggle with a full "Hiển thị sóng nhạc" toggle (keeping album-art adaptive colors always on when enabled, and showing the clock on Ultra-Thin Strip when disabled).
2. Fix satellite pill alignment in Notch mode using an invariant main island, unify Notch ear radius to 6px, add optical hit-target extension upward to `y=0`, add entry/exit motion, and expose Focus timer in the expanded header.
3. Fix intermittent missing volume-up OSD animations caused by pure trailing-edge debounce starvation and synchronous COM re-entrant reattach.
4. Fix the clipped radar icon in LocalSend's empty state when clicking QR with empty input by separating transient notices from active transfers.

## Goals
- Single toggle `EnableMusicSpectrum` (default `true`) starts/stops `WasapiSpectrumService` and shows/hides spectrum bars everywhere (Settings preview, Ultra-Thin Strip, Full Pill Media, Media Satellite, Empty Lyrics fallback).
- Satellite pill stays an independent rounded capsule:
  - **Pill:** height `H`, same `topOffset`, corner `H/2`, horizontal gap `8px`.
  - **Notch (`EarRadius = 6`):** `y = 4..H` (height `H - 4` = `20/32/40`), corner `(H - 4)/2`, bottom locked to Notch bottom, horizontal gap `8px` from Notch vertical body.
  - Content stays truly centered inside the satellite capsule.
  - Shadow is left unclipped with lowered blur/opacity (`BlurRadius="9"`, `Opacity="0.20"`, `ShadowDepth="5"`) so there is no hard horizontal cutoff line on light backgrounds.
  - Hit-test rectangle expanded upward to `y = 0` and `±4px` horizontally (never below the bottom edge), synchronized between `WM_NCHITTEST` and `SatelliteContainer` (`Background="#01000000"` for `WS_EX_LAYERED` hit-testing, `Visibility="Collapsed"` while hidden).
  - Entry/exit: fade + `4px` horizontal slide + scale `0.96 -> 1.0`.
  - Expanded header uses a 2-column layout (`Auto` | `*`) and a Focus chip (`28px` height, `14px` corner, tabular numerals) shown across tabs only while Focus is active; compacts (hides icon, tighter padding) when both `Incoming` and `Saved` deferred pills are visible so it never overlaps the left nav tabs.
- `VolumeMonitorService` emits immediately on leading edge (`>= 25ms` since last emit or mute toggle) with a non-starving trailing flush, and reattaches off-thread for `OnDefaultDeviceChanged`, `OnDeviceStateChanged`, and system resume.
- `WindowStateDetector` no longer short-circuits `QUNS_BUSY` as exclusive fullscreen (Focus Assist / DnD / other-monitor fullscreen falls through to the `coversFullMonitor` geometry check) so system flyouts are not silently suppressed.
- LocalSend separates `IsSending` (progress bar + Cancel), `HasStatusNotice` (compact 1-line notice with auto-clear after 3.5s), and `HasInputValidationMessage` (inline 1-line amber validation directly under the message input inside the Send Card, independent of `IsSending`, auto-clear after 3s or on typing), sizing the expanded tab cleanly so the radar card never clips.

## Non-Goals
- Multi-satellite overflow (`+n`), side-flipping hysteresis, or truncating the main island for satellites (canvas is fixed `700×460` centered).
- Offset inner padding inside the satellite pill.
- Intermediate Pill↔Notch morph geometry.

## Verification
- Unit tests for `AppSettings.EnableMusicSpectrum`, `PillLayoutMath.ComputeSatelliteLayout`, `WindowStateDetector.IsNotificationStateExclusiveFullscreen`, and volume notification throttling.
- Full `dotnet test G:\FloatingIsland\FloatingIsland.sln -c Release --nologo -v minimal`.
- Release build via `scripts/build-release.ps1 -Version 2.0.0`.
