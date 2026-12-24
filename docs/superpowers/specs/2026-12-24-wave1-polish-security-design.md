# FloatingIsland — Đợt 1 Tinh Gọn (Cách B) Design Spec

**Date:** 2026-12-24  
**Status:** Approved

## Intent & Scope
Fix six real behavioral, accessibility, animation, and security gaps found during the codebase audit without redoing already-shipped features (`HeaderActivityChip`, single-satellite stateful arbitrator with `1.5s` hysteresis, non-scaling morph content, and `AlbumPaletteExtractor` S/L clamping).

Out of scope for this wave:
- Re-running A/B satellite 4px optical offset renders (keep true centering inside satellite pill).
- Expanding the static 6-label tab bar (preserves `HeaderActivityChip` and deferred pills budget; keep zero-shift hover behavior).
- Putting `Recording` inside the leading privacy icon cluster (avoids duplicating `Recording` indicator).
- Removing volume/brightness flyouts.

## Approved Design Decisions

### 1. Focus Restoration on `Esc` & Password-Manager Clipboard Exclusion
- **Hover does not steal focus:** Keep `ShowActivated="False"` and never call `Activate()`/`Focus()` on hover expand.
- **Restore previous app on `Esc`:** Track `_previousForegroundHwnd` (captured on `WM_ACTIVATE` when `wParam != 0` via `lParam`, and refreshed before `ToggleExpand()`). When `Esc` collapses the panel while `NotchWindow` is foreground, restore focus to `_previousForegroundHwnd` if still a valid visible window.
- **Password-manager clipboard exclusion:** Check native Win32 clipboard formats before calling WPF `Clipboard.*` APIs (to avoid triggering delayed rendering):
  - `ExcludeClipboardContentFromMonitorProcessing` present → exclude
  - `Clipboard Viewer Ignore` present → exclude
  - `CanIncludeInClipboardHistory` DWORD == `0` → exclude
  - Excluded entries never enter `ClipboardHistoryStore` and never emit clipboard toasts.

### 2. State Stack Priority (Cách B) & Toast Coalescing
- **`OuterPillMode` priority order (Cách B):**
  `SystemFlyout > TransientToast > Recording > AgentWaitingApproval > ActiveTransfer > Media > Meeting > AgentWorking > CameraMic > Clock`.
- **`ToastCoalescer` (Core):**
  - Suppresses non-interruptive toasts while the user is interacting with Expanded/Drop/Approval/QR/CaptureResult (buffers at most 1 latest pending toast with a 3s freshness window to flush when interaction ends).
  - Coalesces duplicate active toasts matching `(IconKind, BaseTitle)` (case-insensitive) into `"{BaseTitle} (×{Count})"` and refreshes TTL without flickering `HasActiveToast`.
  - Enforces a `600ms` minimum display floor against non-interruptive replacements by buffering 1 pending toast and promoting it on tick. Interruptive toasts bypass the floor.

### 3. Privacy Cluster Shape Icons (Max 2 Slots: Mic & Camera)
- Replace plain colored dots in `UltraThinView`, `FullPillView`, and `PillCameraMicHost` with distinct `12×12` Lucide shape icons (`IconMic` amber `#F59E0B`, `IconMicOff` muted gray `#9CA3AF`, `IconCamera` green `#22C55E`), `4px` gap.
- Mic click toggles mic mute; Camera click opens `ms-settings:privacy-webcam`.
- Dynamic pill width accounts for 1 vs 2 privacy icons via `PillLayoutMath.AddMicIndicatorWidth(..., hasDualPrivacyIcons)` so slot expand/collapse animates with the shell width spring.

### 4. Reduced Motion, Axis-Specific Overshoot & Contrast ≥ 4.5:1
- Split `SpringScalar` damping:
  - `IslandWidthDamping = 26.5` (~1.7% overshoot on main shell `Width` only)
  - `IslandCriticalDamping = 33.5` (0% overshoot on `Height`, `TopOffset`, `Corner`, `Ear`, and satellite geometry)
- Read `SystemParameters.ClientAreaAnimation` (including live updates via `SystemParameters.StaticPropertyChanged`):
  - When Windows animations are disabled, `SpringAnimator.ReducedMotion = true` snaps geometry channels immediately, keeps opacity fades short without overshoot, skips `ContentSlideTransform` slide in `RevealContentHost`, and snaps `ExpandingNavTabButton` label transitions.
- Raise `TextMutedColor` in `DesignTokens.xaml` from `#66FFFFFF` (~3.4–3.8:1) to `#85FFFFFF` (≥ 5.2:1 on `#0C0C0F` and `#1A1A21`).

### 5. LAN & QR Security Hardening
- **QR single-use immediate invalidation & LAN-only IP guard:**
  - `IsLanOrLoopbackAddress(IPAddress?)` restricts `/q/{tok}`, `/q/{tok}/dl/{index}`, and `/q/{tok}/zip` to loopback, RFC1918, IPv4 link-local, IPv6 link-local, and IPv6 ULA (`fc00::/7`); public IPs return `403`.
  - Set `tokenConsumed = 1` immediately when the session download completes (before the `1.5s` delayed server stop), so a second request is rejected immediately. Multi-file individual downloads also reject re-downloading an already-downloaded file index with `410 Gone`.
- **`MyDevice` quarantine & always-on safety checks:**
  - Auto-accepted `MyDevice` transfers save into `<LocalSendDownloadDir>\MyDevices\`.
  - Write `Mark-of-the-Web` (`Zone.Identifier`) and compute `HasDangerousFile` for every received LAN file, including `MyDevice`.
- **Same-alias / different-fingerprint spoof warning:**
  - `TrustedDeviceStore.FindAliasConflict(alias, fingerprint)` detects saved devices (`Trusted`/`MyDevice`) sharing the same non-empty alias (ignoring generic `"Trusted device"`) with a different fingerprint.
  - `IncomingApprovalView` displays a red warning banner on TLS mismatch or alias/fingerprint conflict, expands height to avoid clipping, and disables 1-click "Trust on accept" on TLS mismatch.

### 6. Verification & Packaging
- Unit tests for clipboard exclusion logic, Cách B priority order, `ToastCoalescer`, dual privacy icon layout math, spring overshoot/critical damping, QR single-use + LAN filter, alias conflict, and `MyDevices` quarantine + dangerous-file detection.
- Clean Release builds (0 errors, 0 warnings), full test suite pass, and mandatory `scripts\build-release.ps1 -Version 2.0.0` packaging.
