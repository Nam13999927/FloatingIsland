# Wave 3 Implementation Plan — Trusted LAN (3-Tier mTLS) & Drag-and-Drop QR Share (`v2.0.0`)

**Goal:** Implement Wave 3 Trusted LAN (3-tier mTLS, Public/Private network detection, MotW, dangerous file/archive checks, incoming preview toggle) and Drag-and-Drop / Local QR Share (256B direct threshold, ephemeral tokenized HTTP LAN listener, auto-close on full download, `● Incoming` defer badge), verified by unit/integration tests and packaged as `v2.0.0`.

**Spec:** [2026-12-23-apple-trusted-lan-qr-wave3-design.md](../specs/2026-12-23-apple-trusted-lan-qr-wave3-design.md)

## Tasks
- [x] **Task 0:** Save Wave 3 design spec and plan docs.
- [x] **Task 1:** Core Trusted LAN models, `AppSettings`, `TrustedDeviceStore`, `LocalSendTrustPolicy` + `TrustedLanPolicyTests`.
- [x] **Task 2:** `SafeFilePolicy` (Mark of the Web `Zone.Identifier`, expanded dangerous extensions, `.zip` central-directory inspection capped at 2,000 entries, `.rar`/`.7z` flagged) + `SafeFilePolicyTests`.
- [x] **Task 3:** Real mTLS verification, trust policy gating, `IncomingTransferBlocked` event, and MotW writing in `LocalSendServer` + `LocalSendProtocolIntegrationTests`.
- [x] **Task 4:** `WindowsNetworkProfileService` (`INetworkListManager` COM + `NoTraffic` filter + 500ms debounce) + `NetworkProfileClassifierTests`.
- [x] **Task 5:** `Net.Codecrete.QrCodeGenerator`, `LanAddressResolver`, `QrShareModels`, `QrShareService` (256B direct threshold, 128-bit token, Public Wi-Fi block for files, `HEAD`-safe full-download auto-close, multi-file zip) + `QrShareServiceTests`.
- [x] **Task 6:** `NotchVisualState.QrShare`, `IslandOrchestrator` defer lock (`IncomingApproval` & `CaptureResult`), `IslandPointerTracker`, `PillLayoutMath` 3-tile drop zone + tests.
- [x] **Task 7:** `QrCodeDrawingHelper`, `QrShareViewModel`, `IncomingPopupViewModel`, `LocalSendTabViewModel`, `NotchViewModel`, `SettingsViewModel`, `NotchWindow`, `LocalSendTabView`, `FileTrayTabView`, `SettingsWindow`, `App.xaml.cs` wiring.
- [x] **Task 8:** Full `dotnet build` (0 warnings, 0 errors), `dotnet test` (333/333 passed), and `scripts\build-release.ps1 -Version 2.0.0`.
