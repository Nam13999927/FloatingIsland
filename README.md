<p align="center">
  <img src="assets/logo/floatingisland-logo-pack/floatingisland-logo-512.png" width="96" alt="FloatingIsland Logo" />
</p>

<h1 align="center">FloatingIsland</h1>

[![Latest Release](https://img.shields.io/github/v/release/Nam13999927/FloatingIsland?label=Download%20Latest&style=for-the-badge)](https://github.com/Nam13999927/FloatingIsland/releases/latest)

A Windows 10/11 Dynamic Island overlay built with **WPF** and **.NET 8** featuring an Obsidian Dark UI, smooth expand/collapse animations, live media controls, LocalSend LAN sharing, clipboard history, quick notes, AI coding agent monitoring, and Game Mode.

## Download (Windows 10/11)

1. Tải **`FloatingIsland-v2.4.1-Setup.exe`** (khuyên dùng — tự cài và hỗ trợ tự cập nhật trong app) hoặc **`FloatingIsland-v2.4.1-win-x64.zip`** (portable) từ mục [Releases](https://github.com/Nam13999927/FloatingIsland/releases/latest).
2. Chạy bộ cài hoặc giải nén rồi mở **`FloatingIsland.exe`** (**không cần cài đặt .NET 8**, đã đóng gói sẵn self-contained).
3. Từ bản **v2.0.0** trở đi, FloatingIsland hỗ trợ **tự kiểm tra và cập nhật ngay trong app** (kèm kiểm tra bắt buộc `SHA256SUMS.txt` và helper giám sát `FloatingIsland.Updater.exe`).

> Nếu Windows SmartScreen hiện cảnh báo cho ứng dụng chưa ký số ở lần chạy đầu, bấm **More info** → **Run anyway**.

### Release Checklist (Maintainers)

Mỗi lần phát hành lên GitHub Release **bắt buộc** chạy `scripts/build-release.ps1 -Version <X.Y.Z>` và đính kèm đủ **3 tệp**:
- `FloatingIsland-vX.Y.Z-Setup.exe`
- `FloatingIsland-vX.Y.Z-win-x64.zip`
- `SHA256SUMS.txt` (chứa mã SHA-256 của cả hai tệp trên — updater trong app sẽ từ chối cài nếu thiếu hoặc sai checksum).

## Features

- **iOS 26 Clock Face Customization (Phông chữ & Màu):** 8 synchronized clock styles across Normal Pill (36px), UltraThin (24px), and Settings Live Preview — 7 isolated open-source static font families (Inter, Nunito, Big Shoulders Stencil, Source Serif 4, Roboto Slab, JetBrains Mono, Barlow Condensed) plus an original vector `Rails` glyph renderer — with 5-step tapered weight slider, Glass (`Thủy tinh`) / Solid (`Khối`) modes, dark/light contrast protection, preset + custom HSV color picker with shade slider, and bundled font license notices.
- **Low-Memory & Idle Resource Optimization:** Replaced ASP.NET Core/Kestrel with lightweight `MiniHttpServer` (TLS + chunked streaming), lazy-loaded expanded tabs/recorder/clipboard thumbnails, visibility-gated WASAPI FFT, event-driven window/privacy monitors, adaptive timer cadences, guarded post-Settings compacting GC, and DXGI idle memory trimming.
- **macOS Tahoe 26 Settings Redesign:** Unified 40px titlebar, floating inset sidebar with semantic muted squircle badges and High Contrast fallback, Vietnamese diacritic-insensitive pill search (`Ctrl+F`), 3×3 symmetrical categories, drill-down sub-pages (`Esc`), centered inset grouped cards, and toggleable State Restoration.
- **Wireless & Laptop Battery Monitor + Extensibility:** Live battery ring popover and header charging/low-battery status for laptops and wireless peripherals via headless GPL-3.0 `FloatingIsland.BatteryHelper.exe`, plus custom HID JSON driver definitions, external file/pipe push gateway with TTL lifecycle, and per-device Settings rules.
- **Native-Hz Zero-Layout Animations & Triple-Buffered Liquid Glass:** Decoupled island and satellite morphs from WPF layout with target-size locking, GPU-scaled cached shadows, exact `NotchChrome` hit-testing, GPU `TranslateTransform` sliding glass pills, per-monitor refresh-rate detection, monotonic `Stopwatch` scheduling, and DirectComposition triple buffering.
- **Liquid Glass Theme & Sliding Glass Buttons:** DirectComposition backdrop renderer with DXGI Duplication / OS-gated WGC capture, precompiled HLSL SM 5.0 Lumen-grade optical shaders, iOS Control Center clear glass buttons (`GlassBorder`), and spring-damped `LiquidGlassSelectionTrack` sliding pills.
- **AI Coding Agent Live Monitoring:** Real-time hook integration for Antigravity, Claude Code, and Codex with `fullyIdle` session state, atomic persistence, 60-minute stale timeout, rotating diagnostic logging, and Settings telemetry.
- **Live Media & FFT Spectrum Visualizer:** Displays active media sessions with album-art adaptive colors and a 4-band WASAPI loopback 1024-pt FFT spectrum visualizer.
- **Synced Lyrics & FullPill Live Lyrics:** Supports Apple Music word-synced (TTML/LRC) and estimated syllable-weighted sweeps with per-app/per-device offset memory, smooth spring scrolling, and optional live lyrics strip directly on the FullPill island.
- **Pill-Only Satellite & Notch Inline Indicators:** Pill shape shows a detached live activity satellite; Notch shape keeps everything ultra-compact inside the main body with a single activity icon and Apple-style privacy dot (Camera green, Mic amber, Recording red).
- **Focus Timer & Trusted LAN / QR Share:** Built-in Focus countdown integrated into the live activity arbitrator/header chip, plus trusted device pinning, safe-file policy, and one-time expiring LAN QR sharing for LocalSend.
- **Multi-Monitor Auto-Primary & Dual Auto-Scale:** Automatically follows the primary monitor on `Win+P` / display changes with mixed-DPI re-centering, plus independent adaptive `CollapsedScale` / `PanelScale` proportions with optional manual `75%–100%` override in Settings.
- **Accessibility, High Contrast & UX Polish:** Keyboard focus visuals and navigation, UI Automation peers with Narrator toast live region, Windows High Contrast and Reduce Transparency fallbacks, non-color-only status glyphs, 11 DIP typography floor with expanded hit targets, and standardized English Island / Vietnamese Settings localization.
- **LocalSend v2 LAN Drop:** Send and receive files and text over the local network with TLS certificate fingerprint verification and drag-and-drop directly onto the island.
- **Clipboard History & Quick Notes:** Built-in tabs for browsing copied items with hover previews and keeping quick notes.
- **AI Coding Agent Watcher:** Tracks active sessions via `FloatingIsland.Hook` (named pipe) and watchers for Codex, Antigravity, Claude, and Gemini, with optional Telegram notifications.
- **Maximized App Display Modes & Quick Toasts:** Choose between `AutoSlim` (thin strip with spectrum or compact clock), `AlwaysFullPill`, and `MakeRoom`, while keeping quick toasts (Copy, AI Done, LocalSend) visible even when apps are maximized.
- **Game Mode:** Manual toggle in Settings / System Tray plus automatic detection for D3D fullscreen and borderless fullscreen windows to suppress the island, toasts, and popups.

## Requirements

- Windows 10 (build 19041+) or Windows 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

## Quick Start

```powershell
# Build Release
dotnet build FloatingIsland.sln -c Release

# Run Release
dotnet run --project src/FloatingIsland.App/FloatingIsland.App.csproj -c Release

# Run Unit Tests
dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj
```

## Project Structure

- `src/FloatingIsland.App/` — WPF application, Dynamic Island window, Settings UI, theme/styles, and view models.
- `src/FloatingIsland.Core/` — Domain models, settings store, DPAPI security helpers, LocalSend v2 client/discovery, clipboard, notes, AI agent store/watchers, and Telegram notifier.
- `src/FloatingIsland.Platform/` — Windows integrations: SMTC media session, WASAPI FFT spectrum capture, Apple Music lyrics automation, clipboard Win32 helper, and window/fullscreen detection.
- `src/FloatingIsland.Hook/` — Lightweight CLI hook forwarding AI agent lifecycle events to the app over a named pipe.
- `src/FloatingIsland.BatteryHelper/` — Headless native C++ battery polling helper wrapping the GUI-free driver core of [Wireless-Device-Battery-Monitor](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor) (GPL-3.0).
- `src/FloatingIsland.Tests/` — Unit and integration test suite.
- `docs/` — Design specs and implementation plans.

## License & Attribution

Distributed builds of `FloatingIsland` are licensed under **GNU GPL-3.0** (see [LICENSE](LICENSE)). The wireless peripheral battery polling core in `src/FloatingIsland.BatteryHelper/upstream/` is derived from [krisgfx9/Wireless-Device-Battery-Monitor](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor) under GPL-3.0; see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
