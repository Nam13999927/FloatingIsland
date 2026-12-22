# FloatingIsland

A Windows 10/11 Dynamic Island overlay built with **WPF** and **.NET 8** featuring an Obsidian Dark UI, smooth expand/collapse animations, live media controls, LocalSend LAN sharing, clipboard history, quick notes, AI coding agent monitoring, and Game Mode.

## Features

- **Live Media & FFT Spectrum Visualizer:** Displays active media sessions with album-art adaptive colors and a 4-band WASAPI loopback 1024-pt FFT spectrum visualizer.
- **Synced Lyrics:** Supports LRCLIB and Apple Music UI Automation with configurable lead offset and smooth auto-scrolling.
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
- `src/FloatingIsland.Tests/` — Unit and integration test suite.
- `docs/` — Design specs and implementation plans.
