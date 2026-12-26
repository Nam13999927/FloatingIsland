# Island Button Hit-Testing & Agent Session State Reliability Design

**Date:** 2026-12-26  
**Branch:** `feat/liquid-glass-theme`  
**Status:** Approved

## 1. Intent & Why
Two high-impact issues remain after the iOS Control Center clear glass update (`8955dfb`):

1. **Buttons inside selection tracks are hard to click:** Users must hit the thin vector icon stroke or text glyphs instead of the button pill bounds.
2. **Agent session status can be lost, stuck, or prematurely marked `Done`:** Quoting and named-pipe delivery are already fixed and verified in `~/.gemini/config/hooks.json`. The remaining defects live in stdin handling, session state logic, hook event coverage, concurrency, and lack of diagnostics.

## 2. Goals, Non-Goals & Anti-Goals
- **Goals:**
  - Full-bounds WPF hit-testing on all buttons inside `LiquidGlassSelectionTrack` (and `ExpandingNavTabButton` root container).
  - Accurate `Stop` handling using `fullyIdle` (`false` keeps `Working` with secondary label `"Background running"`; `true` or missing marks `Done`).
  - Add Antigravity `PostInvocation` flat hook and auto-migrate legacy `hooks.json` missing it.
  - Never stale-expire `WaitingApproval`; raise `Working` stale threshold to 60 minutes; never toast `"Agent done"` or send Telegram `Done` on `stale_timeout`.
  - Atomic AppData snapshot persistence for `Working`/`WaitingApproval` sessions with 60-minute restore window on startup.
  - Incremental JSON stdin reading in `FloatingIsland.Hook.exe` (no hard 512 KB / 350 ms cutoff); drop Antigravity events still missing `conversationId` instead of hashing workspace/`"default"`.
  - Serialize named-pipe event ingestion via `Channel<AgentHookEvent>` and reject events older than `LastActivityAtUtc`.
  - 1 MB rotating `%LocalAppData%\FloatingIsland\agent-hooks.log` containing safe metadata only, plus `"Sự kiện hook gần nhất"` inside **Settings → AI Agents** status card (Option 1 chosen by user).
- **Non-Goals:**
  - Do not modify hook command quoting or pipe security/ACL delivery (already working).
  - Do not add diagnostic text onto the main Island surface (Option 1 keeps the Island clean).
  - Do not change `LiquidGlass` optical button styling or spring physics.
- **Anti-Goals:**
  - Never log raw hook payloads, tool arguments, prompts, or file contents to `agent-hooks.log`.
  - Never block or fail an AI agent when diagnostic logging, snapshot persistence, or pipe delivery fails.
  - Never kill a running `FloatingIsland.exe` process during build/release.

## 3. Root Causes
1. **Hit-testing:** `GlassBorder.OnRender` returns early when inside `LiquidGlassSelectionTrack` (to avoid double glass) without drawing `Brushes.Transparent`, leaving padding/empty area un-hittable.
2. **Agent state:**
   - `Stop` maps unconditionally to `Done`, ignoring `fullyIdle`.
   - `ExpireStaleWorkingSessions` uses 15 minutes and also expires `WaitingApproval`; `PostInvocation` is not installed to refresh `LastActivityAtUtc`.
   - `AgentSessionStore` is purely in-memory; restart loses active sessions.
   - Missing `conversationId` falls back to workspace hash/`"default"`, colliding multiple conversations in the same workspace; 512 KB / 350 ms stdin cap drops fields after `toolCall`.
   - Concurrent pipe client tasks can deliver an older `Stop` after a newer `PreInvocation`.
   - Exceptions are silently swallowed with zero diagnostics.

## 4. Approaches Considered
- **Approach A (Chosen):** Fix root causes cleanly at each layer (`GlassBorder` transparent hit-test fill, incremental JSON stdin reader, `Channel` single-reader pipe server, hardened `AgentSessionStore` with atomic snapshot, `PostInvocation` migration, shared rotating metadata log, and Settings status line).
- **Approach B (Rejected):** Bump stdin cap (e.g., 2 MB) and rely on regex fallback. Fails on arbitrarily large `toolCall` payloads, leaves races and stale expiry broken, and offers no visibility.
- **Approach C (Rejected):** Add diagnostic status lines onto the Island itself. Rejected by user (chose Option 1: Settings → AI Agents only).

## 5. Key Design Decisions
- **Hit-Testing:** Draw `Brushes.Transparent` over `(0, 0, w, h)` in `GlassBorder.OnRender` when suppressed inside a selection track (zero allocation via frozen singleton), defend `!ShouldRenderGlass` / zero-alpha body branches, and set `Background="Transparent"` on `ExpandingNavTabButton`'s root `Grid`.
- **Stale & Persistence:** `DefaultStaleWorkingThreshold = 60 min`, `SnapshotRestoreWindow = 60 min`, snapshot stored at `%LocalAppData%\FloatingIsland\agent-sessions.json` (atomic `.tmp` + `File.Move`), deleted when no active `Working`/`WaitingApproval` sessions remain.
- **Hook Stdin:** Incremental 64 KB chunks up to 8 MB / 2500 ms timeout; stops immediately once EOF or valid complete JSON object is detected.
- **Diagnostics:** `%LocalAppData%\FloatingIsland\agent-hooks.log`, rotated to `.1` at 1 MB, opened with `FileShare.ReadWrite | FileShare.Delete`. Logs UTC time, source, agent, event, 8-char `sessionId`, `fullyIdle`, outcome, and short sanitized error type/message only.
- **Settings UI (Option 1):** Single line `"Sự kiện hook gần nhất: ..."` inside the existing status border in **Settings → AI Agents**, updated live via `AgentSessionStore.LastHookEventChanged` and unsubscribed on window close.

## 6. Verification Requirements
1. Buttons inside `LiquidGlassSelectionTrack` hit-test at padding/corners far from text glyphs.
2. `Stop` with `fullyIdle=false` keeps `Working` (`"Background running"`, no toast); `fullyIdle=true` or omitted marks `Done`.
3. `PostInvocation` is installed in Antigravity `hooks.json` and `IsAntigravityHookCurrent()` returns `false` if missing.
4. `WaitingApproval` survives 15m and 60m+ stale checks; `Working` stale expires at 60m without Done toast or Telegram notification.
5. Restarting `AgentSessionStore` restores `Working`/`WaitingApproval` within 60 minutes; stale >60m skipped; `Done`/dismiss deletes from snapshot.
6. Two Antigravity conversations in the same workspace stay isolated; missing `conversationId` is dropped and logged.
7. `PreToolUse` payload >512 KB with `conversationId` after `toolCall` delivers the exact session.
8. Older-timestamp `Stop` arriving after newer `PreInvocation` is ignored.
9. Concurrent pipe clients are processed strictly sequentially.
10. `agent-hooks.log` rotates at size limit and never contains payload/tool args.
