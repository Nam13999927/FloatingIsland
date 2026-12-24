# Wave 3 Design — Trusted LAN (3-Tier mTLS) & Drag-and-Drop QR Share (`v2.0.0`)

## Scope
Two features shipped in Wave 3 (Windows per-app notifications explicitly dropped by the user to keep `.exe` / portable packaging free of MSIX or undocumented database dependencies):
1. **Trusted LAN:** Real mTLS identity verification, Windows Public vs Private network detection, 3-tier device trust (`MyDevice` / `Trusted` / `Unknown`), Mark of the Web (`Zone.Identifier`), expanded dangerous file/archive checks, and a dedicated incoming preview privacy toggle.
2. **Drag-and-Drop / Local QR Share:** Share URLs, short text (≤256 UTF-8 bytes), long text, or 1+ files directly from the island via vector QR code, using an ephemeral tokenized HTTP LAN listener with automatic completion/expiry cleanup.

## Approaches Considered
- **Windows per-app notifications:** Dropped per user decision (avoids MSIX Sparse Package and fragile `wpndatabase.db` reads).
- **Network trust on Public Wi-Fi:** Chose 3-tier trust where `MyDevice` auto-accepts everywhere (with mandatory mTLS), `Trusted` always prompts (never auto-accepts, allowed through Public/trusted-only filters with mTLS), and `Unknown` is blocked (`403`) unless temporarily allowed (`Allow new (5m)`).
- **QR file sharing transport:** Chose ephemeral plain HTTP LAN listener (`IPAddress.Any:0`) with 128-bit Base64Url token over reusing LocalSend's self-signed HTTPS port `53317`, because iOS Safari / Android browsers block self-signed HTTPS certificates. Blocked QR file/long-text shares on Public Wi-Fi to stay consistent with private-only Windows Firewall rules.

## Part 1: Trusted LAN (3-Tier mTLS)

### 1.1 Real mTLS Identity Verification
- `LocalSendServer` enables `ClientCertificateMode.AllowCertificate` with `AllowAnyClientCertificate()`.
- On `POST /api/localsend/v2/prepare-upload`, the server retrieves the actual TLS client certificate (`GetClientCertificateAsync`) and verifies its SHA-256 fingerprint (DER/PEM/SPKI via `LocalSendClient.MatchesCertificateFingerprint`) against the claimed `info.fingerprint`.
- **Hard gate across all 3 tiers (including Private Wi-Fi):** If the client certificate is missing (`null`) or does not match `info.fingerprint`, the sender is downgraded to `Unknown` (never auto-accepted, never shown as `My Device` or `Trusted`). Missing client certs (e.g., older LocalSend `≤ v1.17`) show an `"Unverified TLS"` indicator on the approval card.

### 1.2 Network Profile Detection (`INetworkProfileService` / `WindowsNetworkProfileService`)
- Uses Windows COM `INetworkListManager` (`CLSID DCB00C01-570F-4A9B-8D69-199FDBA5723B`) to enumerate connected networks.
- Ignores `NoTraffic` / disconnected virtual VPN adapters (e.g., Radmin VPN reporting `Public` + `NoTraffic`).
- Precedence: active Internet networks first (`Public` beats `Private`/`Domain`), then active local-only networks (`Public` beats `Private`/`Domain`), else `Unknown` (treated as `Private` fallback).
- Debounces `NetworkChange` events (~500 ms) and raises `ProfileChanged`.

### 1.3 Three Device Trust Tiers (`AppSettings.TrustedDevices` + `TrustedDeviceStore`)
- `TrustedDeviceEntry(Fingerprint, Alias, TrustedAtUtc, Tier)` persisted in `AppSettings.TrustedDevices`, synced backward-compatibly with legacy `TrustedFingerprints`.
- Short fingerprint format: uppercase `XXXX…YYYY` (first 4 + last 4 hex chars).

| Tier | LocalSend Badge | Add / Remove | Private & Public Wi-Fi | Incoming Text | Dangerous Files / MotW |
|---|---|---|---|---|---|
| **`MyDevice`** (`Thiết bị của tôi`) | `My Device` | **Settings → LocalSend only** (select discovered/trusted device + confirm full fingerprint). Not available in approval card. | Auto-accepts on both Private & Public when `AutoAcceptMyDevices` is ON and mTLS matches; bypasses `OnlyAcceptTrustedDevices`. | Auto-copies to clipboard, saves to history, shows `"Copied"` toast (respects preview hiding). | Skips MotW. Never auto-runs. Opens compact `Completed` card (`380×104`, 8s auto-close) with `Show in Folder` + `Open` (no amber warning). |
| **`Trusted`** (`Thiết bị tin cậy`) | `Trusted` | Approval card (`Always trust`), peer context menu (`Trust device` / `Remove trust`), or Settings. | Allowed through Public Wi-Fi and `OnlyAcceptTrustedDevices` when mTLS matches, **always prompts** (never auto-accepts). | Only copied when user clicks `Copy` (never overwrites clipboard automatically). | Writes MotW `ZoneId=3`. Never auto-runs. Hides `Open` on dangerous files, showing `Show in Folder` + `"Verify before opening"`. |
| **`Unknown`** (`Máy lạ`) | None | — | Blocked (`403`) on Public Wi-Fi or when `OnlyAcceptTrustedDevices` is ON (unless `Allow new (5m)` is active); quiet throttled toast `"Blocked · <Alias>"` (max 1 / 10s per sender). Default Private prompts with short fingerprint. | Only copied when user clicks `Copy`. | Writes MotW `ZoneId=3`. Never auto-runs. Hides `Open` on dangerous files, showing `Show in Folder` + `"Verify before opening"`. |

### 1.4 Settings (`Cài đặt → LocalSend`)
- `Chỉ nhận từ thiết bị tin cậy` (`OnlyAcceptTrustedDevices`, default `false`).
- `Tự động nhận từ Thiết bị của tôi` (`AutoAcceptMyDevices`, default `true`).
- `Ẩn nội dung gửi tới từ điện thoại` (`HideIncomingTransferPreview`, default `true`, applies to ALL 3 tiers; keeps `Show`/`Hide` button on approval card).
- Separate System/Privacy toggle `Che nội dung nhạy cảm mặc định` (`MaskSensitivePreviewsByDefault`) scoped to Copy toasts & outgoing send notifications.
- `Thiết bị của tôi` management card (candidate picker, full fingerprint display, confirm button, mTLS v1.18+ note, remove button).
- `Thiết bị tin cậy` management card (list + remove button).
- Firewall helper command updated to add inbound `profile=private` rule for `FloatingIsland.exe` (never `profile=public`).

### 1.5 Mark of the Web & `SafeFilePolicy`
- Writes NTFS ADS `:Zone.Identifier` (`[ZoneTransfer]\r\nZoneId=3\r\n`) for all files from `Unknown` and `Trusted` senders (gracefully skipped on non-NTFS).
- Dangerous extensions: `.exe`, `.msi`, `.msix`, `.bat`, `.cmd`, `.ps1`, `.vbs`, `.vbe`, `.js`, `.jse`, `.wsf`, `.wsh`, `.scr`, `.com`, `.pif`, `.lnk`, `.hta`, `.reg`, `.cpl`, `.jar`, `.dll`, `.iso`, `.img`, `.url`, `.docm`, `.xlsm`, `.pptm`, `.html`, `.htm`, `.svg`.
- Archives: `.zip` inspected via `ZipArchive` central directory only (no extraction, max 2,000 entries; encrypted/unreadable or containing dangerous extension = dangerous). `.rar` / `.7z` flagged dangerous by default (no external unpacker dependency).

## Part 2: Drag-and-Drop & Local QR Share

### 2.1 Triggers & Drop Zone Layout
- `DropToSendView`: 0–1 peer shows 3 equal dashed tiles (`File Tray`, `LocalSend`, `Share QR`) in `480×120`; ≥2 peers wraps `File Tray`, `Share QR`, and all peer tiles.
- Quick buttons: `Share QR` in `FileTrayTabView` and `QR` button next to `Send` in `LocalSendTabView`.

### 2.2 `QrShareService` & `LanAddressResolver`
- Library: `Net.Codecrete.QrCodeGenerator` (MIT, pure managed).
- Direct QR (no HTTP listener, no expiry, works on Public & Private Wi-Fi): absolute `http`/`https` single-line URLs, or text ≤ `256` UTF-8 bytes.
- Ephemeral HTTP LAN QR (5-minute TTL, single active session, 128-bit Base64Url token, constant-time validation, blocked on Public Wi-Fi with `"QR file share disabled on Public Wi-Fi"`): 1+ files or text > `256` UTF-8 bytes.
- Auto-close on full 100% `GET` completion (`HEAD` probes ignored):
  - Single file (or long text `.txt`): closes after 1 full download (short post-download delay).
  - Multiple files: closes after `Download All (.zip)` completes 100% OR every individual file index has completed 100%.
- `Copy link` on tokenized QR shares calls `SuppressNextHash` before writing to clipboard so token URLs never enter `ClipboardHistoryStore`.

### 2.3 Orchestration & UI (`NotchVisualState.QrShare`, `380×216 DIP`)
- State precedence: `Hidden` > `DropToSend` > `IncomingApproval` > `QrShare` > `CaptureResult` > `WindowMoving` > `Expanded` > `FullPill` > resting.
- `IslandOrchestrator` locks `QrShare` against `IncomingApproval` and `CaptureResult` while open (so scanning is never interrupted):
  - Deferred incoming transfers surface as an amber `● Incoming` pill on the `QrShare` header (click closes QR and opens approval).
  - Deferred `CaptureResult` pauses its 8s auto-dismiss timer until QR closes.
- `QrShareView` does not auto-collapse on mouse leave and blocks `ToggleExpand()` while active.
