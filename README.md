<p align="center">
  <img src="assets/logo/floatingisland-logo-pack/floatingisland-logo-512.png" width="96" alt="FloatingIsland Logo" />
</p>

<h1 align="center">FloatingIsland</h1>

[![Latest Release](https://img.shields.io/github/v/release/Nam13999927/FloatingIsland?label=Download%20Latest&style=for-the-badge)](https://github.com/Nam13999927/FloatingIsland/releases/latest)

A Windows 10/11 Dynamic Island overlay built with **WPF** and **.NET 8** featuring an Obsidian Dark UI, smooth expand/collapse animations, live media controls, LocalSend LAN sharing, clipboard history, quick notes, AI coding agent monitoring, and Game Mode.

## Download (Windows 10/11)

1. Tải **`FloatingIsland-v2.4.3-Setup.exe`** (khuyên dùng — tự cài và hỗ trợ tự cập nhật trong app) hoặc **`FloatingIsland-v2.4.3-win-x64.zip`** (portable) từ mục [Releases](https://github.com/Nam13999927/FloatingIsland/releases/latest).
2. Chạy bộ cài hoặc giải nén rồi mở **`FloatingIsland.exe`** (**không cần cài đặt .NET 8**, đã đóng gói sẵn self-contained).
3. Từ bản **v2.0.0** trở đi, FloatingIsland hỗ trợ **tự kiểm tra và cập nhật ngay trong app** (kèm kiểm tra bắt buộc `SHA256SUMS.txt` và helper giám sát `FloatingIsland.Updater.exe`).

> Nếu Windows SmartScreen hiện cảnh báo cho ứng dụng chưa ký số ở lần chạy đầu, bấm **More info** → **Run anyway**.

### Release Checklist (Maintainers)

Mỗi lần phát hành lên GitHub Release **bắt buộc** chạy `scripts/build-release.ps1 -Version <X.Y.Z>` và đính kèm đủ **3 tệp**:
- `FloatingIsland-vX.Y.Z-Setup.exe`
- `FloatingIsland-vX.Y.Z-win-x64.zip`
- `SHA256SUMS.txt` (chứa mã SHA-256 của cả hai tệp trên — updater trong app sẽ từ chối cài nếu thiếu hoặc sai checksum).

## Hướng dẫn sử dụng (User Guide)

### Thao tác nhanh trên thanh Đảo

- **Mở / Thu gọn:** Di chuột (hover) hoặc bấm vào thanh đảo ở cạnh trên màn hình để mở rộng; di chuột ra ngoài hoặc bấm ra ngoài để thu gọn.
- **Giữ phím để tạm ẩn đảo (Hold-to-Hide):** Khi thanh đảo che tab trình duyệt hoặc nút phía trên, đưa chuột tới vùng thanh đảo và giữ phím **`Z`** (mặc định) để đảo mờ mượt về 0% và **xuyên chuột** xuống nội dung phía dưới; thả phím để đảo hiện lại. Có thể đổi sang `Alt trái`, `Ctrl trái`, `Shift trái`, `CapsLock` hoặc tắt tính năng trong **Cài đặt → Cài đặt chung**.
- **Kéo thả tệp trực tiếp:** Kéo tệp từ File Explorer thả lên thanh đảo để gửi nhanh qua **LocalSend** hoặc giữ tạm trong **File Tray**.
- **Khay hệ thống (System Tray):** Chuột phải biểu tượng FloatingIsland ở góc dưới phải để **Mở / Thu gọn Notch**, bật/tắt **Chế độ chơi game**, mở **Cài đặt…**, **Kiểm tra cập nhật**, hoặc **Thoát FloatingIsland**.

### 6 tab chính khi mở rộng đảo

- **Now:** Điều khiển phát nhạc hiện tại (ảnh bìa bo góc kèm viền kính tinh tế, phát/tạm dừng/chuyển bài, sóng nhạc 6 thanh kiểu Apple Music), lời bài hát đồng bộ từng chữ (bấm câu hát để tua nhanh, cuộn chuột để xem trước), đồng hồ tập trung (**Focus Timer**), vòng theo dõi **Pin thiết bị**, và trạng thái **AI Agents**.
- **Clipboard:** Lịch sử sao chép chữ & ảnh kèm xem trước khi di chuột; bấm để sao chép/dùng lại. Mặc định lưu trong RAM (trần **16 MB**), có thể bật lưu bền vững ra đĩa trong **Cài đặt → Clipboard**.
- **LocalSend:** Gửi/nhận tệp và văn bản trong mạng LAN/Wi-Fi theo giao thức LocalSend v2 (cổng mặc định `53317`), hỗ trợ mã QR chia sẻ 1 lần và danh sách **Thiết bị tin cậy**.
- **File Tray:** Khay giữ tạm tệp để kéo thả nhanh sang ứng dụng khác hoặc gửi qua LocalSend.
- **Notes:** Ghi chú nhanh ngay trên thanh đảo.
- **Capture:** Chụp vùng màn hình và quay video MP4 (tùy chọn ẩn thanh đảo khỏi ảnh chụp/video).

### Phím tắt mặc định

| Phím tắt | Chức năng | Nơi tùy chỉnh |
| --- | --- | --- |
| `Giữ Z` *(khi chuột gần thanh đảo)* | Tạm ẩn đảo & xuyên chuột | Cài đặt chung |
| `Ctrl + Shift + S` | Chụp vùng màn hình | Quay & Chụp |
| `Ctrl + Shift + R` | Bắt đầu / Dừng quay màn hình | Quay & Chụp |
| `Ctrl + F` *(trong cửa sổ Cài đặt)* | Tìm kiếm cài đặt (hỗ trợ gõ tiếng Việt không dấu) | Cửa sổ Cài đặt |
| `Esc` *(trong cửa sổ Cài đặt)* | Quay lại từ trang con | Cửa sổ Cài đặt |

### Tùy chỉnh trong Cài đặt (`Cài đặt…`)

| Mục cài đặt | Nội dung chính |
| --- | --- |
| **Cài đặt chung** | Khởi động cùng Windows, *Chế độ chơi game*, tự ẩn khi toàn màn hình, *Giữ phím để tạm ẩn đảo*, nhớ mục cài đặt mở gần nhất, *Giới thiệu & Cập nhật*. |
| **Giao diện & Đảo** | *Hình thái vỏ* (`Notch` / `Pill`), *Chất liệu đảo* (`Obsidian` / `Midnight Glass` / `Adaptive Tint` / `Liquid Glass`), *Chế độ khi phóng to ứng dụng* (`AutoSlim` / `AlwaysFullPill` / `MakeRoom`), kích thước, màn hình hiển thị và tốc độ lò xo. |
| **Nhạc & Đồng hồ** | Sóng nhạc kiểu Apple Music, đồng bộ lời bài hát (trên mặt đảo & quét mềm từng chữ), *Tinh chỉnh độ lệch lời bài hát*, định dạng đồng hồ 24h/giây/ngày và *Phông chữ & Màu đồng hồ* (iOS 26). |
| **Chỉ báo & Riêng tư** | Thanh âm lượng/độ sáng, chấm báo Micro/Camera, che nội dung nhạy cảm mặc định. |
| **Pin thiết bị** | Vòng pin laptop & thiết bị không dây, ngưỡng cảnh báo pin yếu, thiết bị tùy chỉnh (HID JSON / pipe). |
| **Quay & Chụp** | Thư mục lưu, ẩn đảo khỏi ảnh/video, tự lưu PNG, FPS/chất lượng MP4 và phím tắt chụp/quay. |
| **Clipboard** | Thông báo *"Đã sao chép"*, tùy chọn lưu lịch sử lên ổ đĩa, giới hạn số mục & dung lượng. |
| **LocalSend (LAN)** | Alias, cổng LAN (`53317`), thư mục tải xuống, tự động chấp nhận thiết bị tin cậy và *Thiết bị của tôi & Thiết bị tin cậy*. |
| **AI Agents** | Hook chính thức cho Antigravity, Codex, Claude Code và cấu hình thông báo Telegram Bot. |

## Features

- **Hold-to-Hide Peek (`Z` / Modifier Click-Through):** On-demand regional keyboard hook fades the island, satellite, and Liquid Glass backdrop smoothly to 0% with immediate `HTTRANSPARENT` click-through while preserving Vietnamese IME (UniKey/EVKey) and `Ctrl+Z`.
- **Apple Music / iOS 18.2 6-Band Waveform:** 2048-pt 6-band octave FFT with transient punch, Windows soft bounded auto-gain, 120 Hz damped spring capsules with circular resting dots, and blurred saturation-boosted album-artwork color masking.
- **Native WPF `am-lyrics` Sync & Motion:** KPoe/LyricsPlus multi-mirror word-synced provider, tightened SMTC timeline clock convergence, soft-edge horizontal gradient word wipe on both `LyricsCanvas` and `PillLyricStrip`, pre-scroll lookahead with staggered per-line cascade springs, whole-word spring lift, and 3-dot interlude indicators.
- **Rounded Album Artwork & Concentric Rim:** Dedicated `RoundedArtwork` renderer (`DrawingContext`) with tight corner radii (`8 / 5 / 4 / 3.5 DIP`), `HighQuality` scaling, and theme/High Contrast-aware `1px` translucent inner rim across Now tab, Full Pill, and Satellite.
- **Liquid Glass, Lyrics & Clipboard RAM/GPU Optimization:** Direct `GlyphRun` gradient foreground wipe eliminating per-word `PushOpacityMask` offscreen render targets, lazy 15s-auto-release `LyricsCanvas` cache, 2-tier Liquid Glass GPU cache + DXGI capture release on pause/lock/suspend, 16 MB RAM-only Clipboard cap, and guarded idle compacting GC.

- **iOS 26 Clock Face Customization (Phông chữ & Màu):** 8 synchronized clock styles across Normal Pill (36px), UltraThin (24px), and Settings Live Preview — 7 isolated open-source static font families (Inter, Nunito, Big Shoulders Stencil, Source Serif 4, Roboto Slab, JetBrains Mono, Barlow Condensed) plus an original vector `Rails` glyph renderer — with 5-step tapered weight slider, Glass (`Thủy tinh`) / Solid (`Khối`) modes, dark/light contrast protection, preset + custom HSV color picker with shade slider, and bundled font license notices.
- **Low-Memory & Idle Resource Optimization:** Replaced ASP.NET Core/Kestrel with lightweight `MiniHttpServer` (TLS + chunked streaming), lazy-loaded expanded tabs/recorder/clipboard thumbnails, visibility-gated WASAPI FFT, event-driven window/privacy monitors, adaptive timer cadences, guarded post-Settings compacting GC, and DXGI idle memory trimming.
- **macOS Tahoe 26 Settings Redesign:** Unified 40px titlebar, floating inset sidebar with semantic muted squircle badges and High Contrast fallback, Vietnamese diacritic-insensitive pill search (`Ctrl+F`), 3×3 symmetrical categories, drill-down sub-pages (`Esc`), centered inset grouped cards, and toggleable State Restoration.
- **Wireless & Laptop Battery Monitor + Extensibility:** Live battery ring popover and header charging/low-battery status for laptops and wireless peripherals via headless GPL-3.0 `FloatingIsland.BatteryHelper.exe`, plus custom HID JSON driver definitions, external file/pipe push gateway with TTL lifecycle, and per-device Settings rules.
- **Native-Hz Zero-Layout Animations & Triple-Buffered Liquid Glass:** Decoupled island and satellite morphs from WPF layout with target-size locking, GPU-scaled cached shadows, exact `NotchChrome` hit-testing, GPU `TranslateTransform` sliding glass pills, per-monitor refresh-rate detection, monotonic `Stopwatch` scheduling, and DirectComposition triple buffering.
- **Liquid Glass Theme & Sliding Glass Buttons:** DirectComposition backdrop renderer with DXGI Duplication / OS-gated WGC capture, precompiled HLSL SM 5.0 Lumen-grade optical shaders, iOS Control Center clear glass buttons (`GlassBorder`), and spring-damped `LiquidGlassSelectionTrack` sliding pills.
- **AI Coding Agent Live Monitoring:** Real-time hook integration for Antigravity, Claude Code, and Codex with `fullyIdle` session state, atomic persistence, 60-minute stale timeout, rotating diagnostic logging, and Settings telemetry.
- **Live Media & Apple Music 6-Band Waveform:** Displays active media sessions with rounded album artwork, adaptive album-art colors, and a 2048-pt 6-band WASAPI loopback FFT spectrum visualizer with transient punch and spring capsules.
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
