# FloatingIsland Resource Optimization (Hướng 1) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Giảm sâu mức tiêu thụ RAM, CPU và GPU của FloatingIsland ngay trên C# / .NET 8 + WPF hiện tại xuống vùng ~30–55 MB Private WS / ~50–75 MB Commit, CPU idle < 0.2%, GPU 3D idle ~0%, đồng thời giữ nguyên 100% UI/UX và tính năng.

**Architecture:** Triển khai tuần tự 5 trụ cột: (1) gỡ `Microsoft.AspNetCore.App` / Kestrel và thay bằng `MiniHttpServer` nội bộ trên `TcpListener` + `SslStream`; (2) giới hạn FFT 30 Hz + visibility-gated WASAPI + vẽ `SpectrumBars` tối đa 60 Hz (so delta từ lần vẽ gần nhất) + `RecPulse` 30 FPS; (3) chuyển `WindowStateDetector`, `CameraPrivacyService`, `MicPrivacyService` sang event-driven (`SetWinEventHook` / `RegNotifyChangeKeyValue`) và dùng adaptive timer cho `_pointerTimer`, `_clockTimer`, `_updateToastFlushTimer`, `LiquidGlassHostController`; (4) lazy-create 6 tab, trì hoãn decode thumbnail qua `ClipboardTabViewModel.IsTabActive`, bọc `LazyScreenRecorderService`, tinh chỉnh .NET 8 GC (`ConserveMemory=9`); (5) đo kiểm read-only trước/sau và đóng gói release.

**Tech Stack:** .NET 8 (`net8.0-windows10.0.19041.0`), WPF, `TcpListener` + `SslStream` + `ArrayPool<byte>`, NAudio WASAPI, Direct3D 11 / DirectComposition, Win32 P/Invoke (`SetWinEventHook`, `RegNotifyChangeKeyValue`), xUnit, PowerShell 5.1, Inno Setup 6.

**Spec:** [docs/superpowers/specs/2026-12-29-resource-optimization-design.md](../specs/2026-12-29-resource-optimization-design.md)

## Global Constraints

- Giữ nguyên **100% UI/UX, pixel, bố cục, hiệu ứng, spring morphing 120–165 Hz và toàn bộ tính năng**.
- **Không** gọi `EmptyWorkingSet` cưỡng bức.
- Giữ nguyên kiến trúc fixed-canvas của `NotchWindow` (tuyệt đối không đổi `Window.Width`/`Height` hoặc gọi `SetWindowPos` trong frame spring; bảo toàn toàn bộ ràng buộc của `2026-12-26-smooth-vsync-animations-design.md`).
- Giữ nguyên schema lưu trữ (`settings.json`, `history.json`, `agent-sessions.json`, `localsend-cert.dpapi`).
- Giữ nguyên **100% RAM-only** khi `ClipboardPersistToDisk == false` (không ghi ảnh ra đĩa).
- **Không** thay thế `<ScrollViewer><ItemsControl>` trong `ClipboardTabView.xaml` bằng virtualization.
- Giới hạn vẽ `SpectrumBars` tối đa **60 Hz** (không ảnh hưởng spring morphing 120–165 Hz).
- `_pointerTimer` giữ nguyên **25 ms** trong vùng tiếp cận **`dipY <= 140` DIP** từ mép trên màn hình.
- **Không** tự ý kill tiến trình `FloatingIsland.exe` đang chạy trên máy người dùng khi đo kiểm/kiểm thử.
- Mọi bản hoàn chỉnh phải chạy `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version <version>` theo `AGENTS.md`.

## Review Focus

1. **TLS client không gửi client cert (`LocalSendServer`):** Kết nối HTTPS tới `MiniHttpServer` mà không trình client certificate vẫn phải hoàn tất handshake (`ClientCertificate == null`, parity với `ClientCertificateMode.AllowCertificate`) — ghim ở Task 2.
2. **Upload `Transfer-Encoding: chunked` + `Expect: 100-continue` & hủy giữa chừng:** Server phải gửi `100 Continue`, giải mã stream chunked không nạp toàn bộ payload vào RAM, và khi hủy (`cancel` / ngắt socket) phải xóa sạch file `.part` — ghim ở Task 2 & Task 3.
3. **Release tail của `SpectrumBars` bị kẹt:** Nếu skip `InvalidateVisual()` bằng delta frame-to-frame, các thanh giảm dần chậm sẽ đứng hình trước khi chạm `SettleEpsilon` (`0.004f`); phải so sánh độ lệch pixel với `_lastRenderedLevels` — ghim ở Task 4.
4. **Nhầm lỗi capture/ROI với desktop tĩnh trong `LiquidGlassHostController`:** Bộ đếm `>= 500 ms` trước khi giãn `_idleTimer` từ `33 ms` lên `100 ms` chỉ được tăng khi `LastFrameOutcome == StaticUnchanged`, không bao giờ tăng khi `UnavailableOrFailed` — ghim ở Task 6.
5. **Copy ảnh mới khi tab `Clipboard` đang đóng (`IsTabActive == false`):** Ảnh vẫn phải được lưu vào `ClipboardHistoryStore` (không decode thumbnail lúc đóng) và hiển thị đầy đủ thumbnail ngay khi người dùng mở tab Clipboard — ghim ở Task 7.

## File Structure Map

| File | Trách nhiệm |
|---|---|
| `scripts/measure-footprint.ps1` (mới) | Script đo read-only RAM/CPU/GPU/Threads/Handles cho tiến trình sống |
| `src/FloatingIsland.Core/LocalSend/MiniHttpServer.cs` (mới) | HTTP/1.1 + optional TLS `SslStream` server gọn nhẹ thay thế ASP.NET Core/Kestrel |
| `src/FloatingIsland.Core/FloatingIsland.Core.csproj` | Gỡ `<FrameworkReference Include="Microsoft.AspNetCore.App" />` |
| `src/FloatingIsland.Core/LocalSend/LocalSendServer.cs` | Di trú 5 route `/api/localsend/v2/*` sang `MiniHttpServer` |
| `src/FloatingIsland.Core/LocalSend/QrShareService.cs` | Di trú 3 route `/q/{tok}*` sang `MiniHttpServer` |
| `src/FloatingIsland.Platform/Media/WasapiSpectrumService.cs` | Throttle FFT + emit tối đa ~30 Hz (`minEmitIntervalMs = 33`), tránh `Clone()` 100 Hz |
| `src/FloatingIsland.App/ViewModels/NowTabViewModel.cs` | `SetSpectrumVisible(bool)`, coalesce `OnSpectrumUpdated` |
| `src/FloatingIsland.App/Controls/SpectrumBars.cs` | Cap `OnRenderTick` tối đa 60 Hz, `_lastRenderedLevels` delta `>= 0.25 px` |
| `src/FloatingIsland.Platform/Windowing/NativeMethods.cs` | Bổ sung WinEvent minimize/restore, `OBJID_WINDOW`, `CHILDID_SELF`, unsafe `GetClassNameW` |
| `src/FloatingIsland.Platform/Windowing/WindowStateDetector.cs` | Event-driven WinEvent hooks + debounce location change + `stackalloc char[128]` + fallback `2000 ms` |
| `src/FloatingIsland.Platform/SystemFlyouts/RegistryKeyChangeMonitor.cs` (mới) | Monitor `RegNotifyChangeKeyValue` trên HKCU/HKLM kèm fallback an toàn |
| `src/FloatingIsland.Platform/SystemFlyouts/CameraPrivacyService.cs` | Kích hoạt bằng `RegistryKeyChangeMonitor` + reconcile `15 s` |
| `src/FloatingIsland.Platform/SystemFlyouts/MicPrivacyService.cs` | `RegistryKeyChangeMonitor` + tái sử dụng `MMDeviceEnumerator` + poll `1.5 s` active / `5 s` idle |
| `src/FloatingIsland.Platform/LiquidGlass/LiquidGlassRenderer.cs` | Expose `LiquidGlassFrameOutcome` (`Rendered`, `StaticUnchanged`, `UnavailableOrFailed`) |
| `src/FloatingIsland.App/Services/LiquidGlassHostController.cs` | Adaptive `_idleTimer` (`33 ms` → `100 ms` sau `>= 500 ms` `StaticUnchanged`) |
| `src/FloatingIsland.Core/Updates/UpdateToastQueue.cs` | Expose `HasPending` |
| `src/FloatingIsland.App/Services/UpdateCoordinator.cs` | Expose `HasPendingToast` + `event Action<bool>? PendingToastChanged` |
| `src/FloatingIsland.App/Views/NotchWindow.xaml` | `Timeline.DesiredFrameRate="30"` cho 4 storyboard `RecPulse` |
| `src/FloatingIsland.App/Views/NotchWindow.xaml.cs` | `IsAnySpectrumHostVisible()`, adaptive `_pointerTimer` & `_clockTimer`, lazy 6 tab, conditional GC sau idle 30s |
| `src/FloatingIsland.App/ViewModels/ClipboardTabViewModel.cs` | Cờ `IsTabActive` + `SetTabActive(bool)` + `_itemsDirty` (không decode khi đóng tab) |
| `src/FloatingIsland.Core/Clipboard/ClipboardHistoryStore.cs` | Tránh clone thừa `byte[]` khi persist ngay ra đĩa |
| `src/FloatingIsland.Platform/Capture/LazyScreenRecorderService.cs` (mới) | Wrapper lazy khởi tạo `ScreenRecorderLibService` ở lần `StartAsync` đầu tiên |
| `src/FloatingIsland.App/App.xaml.cs` | Nối `LazyScreenRecorderService`, on-demand `_updateToastFlushTimer`, conditional GC sau đóng `SettingsWindow` |
| `src/FloatingIsland.App/FloatingIsland.App.csproj` | Cấu hình .NET 8 GC (`ServerGarbageCollection=false`, `RetainVMGarbageCollection=false`, `System.GC.ConserveMemory=9`) |
| `src/FloatingIsland.Tests/...` | Cập nhật `LocalSendProtocolIntegrationTests.cs` + 5 file test mới cho từng trụ cột |

---

### Task 1: Script đo footprint read-only (`scripts/measure-footprint.ps1`)

**Files:**
- Create: `scripts/measure-footprint.ps1`

**Interfaces:**
- Produces: PowerShell script nhận `-ProcessId <int>`, `-ProcessName <string>` (mặc định `"FloatingIsland"`), `-Seconds <int>` (mặc định `5`), `-Label <string>` (mặc định `"snapshot"`). In bảng kết quả (hoặc JSON nếu `-AsJson`) gồm: `Label`, `Pid`, `PrivateWsMB`, `PrivateBytesMB`, `WorkingSetMB`, `AvgCpuPct`, `Gpu3DPct`, `SharedGpuMB`, `Threads`, `Handles`.

- [ ] **Step 1: Tạo `scripts/measure-footprint.ps1`**

  Đọc chỉ số read-only qua `Get-Process` và `Get-Counter` (`\Process(...)\Working Set - Private`, `Working Set`, `Private Bytes`, `\GPU Engine(pid_*)\Utilization Percentage`, `\GPU Process Memory(pid_*)\Shared Usage`). Lấy mẫu CPU trung bình trong `-Seconds` giây. Tuyệt đối không gọi `Stop-Process` hoặc `EmptyWorkingSet`. Xử lý graceful khi không có GPU counter hoặc không tìm thấy process (exit code 1 kèm thông báo rõ).

- [ ] **Step 2: Chạy đo baseline read-only trên `FloatingIsland.exe` hiện tại**

  Run: `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\measure-footprint.ps1 -Seconds 5 -Label "baseline-pre-opt"`
  Expected: In ra đầy đủ các cột (`PrivateWsMB`, `PrivateBytesMB`, `WorkingSetMB`, `AvgCpuPct`, `Gpu3DPct`, `SharedGpuMB`, `Threads`, `Handles`), exit code `0`, process không bị ảnh hưởng.

- [ ] **Step 3: Commit**

  ```bash
  git add scripts/measure-footprint.ps1
  git commit -m "chore: add read-only footprint measurement script"
  ```

---

### Task 2: Xây `MiniHttpServer` nội bộ (`FloatingIsland.Core`)

**Files:**
- Create: `src/FloatingIsland.Core/LocalSend/MiniHttpServer.cs`
- Test: `src/FloatingIsland.Tests/LocalSend/MiniHttpServerTests.cs`

**Interfaces:**
- Produces:
  ```csharp
  namespace FloatingIsland.Core.LocalSend;

  public sealed class MiniHttpContext
  {
      public string Method { get; }
      public string Path { get; }
      public string RawTarget { get; }
      public IReadOnlyDictionary<string, string> Query { get; }
      public IReadOnlyDictionary<string, string> RequestHeaders { get; }
      public Stream RequestBody { get; }
      public IPAddress? RemoteIpAddress { get; }
      public X509Certificate2? ClientCertificate { get; }
      public CancellationToken RequestAborted { get; }
      public int StatusCode { get; set; } = 200;
      public string? ContentType { get; set; }
      public long? ContentLength { get; set; }
      public Dictionary<string, string> ResponseHeaders { get; }
      public bool IsHead => string.Equals(Method, "HEAD", StringComparison.OrdinalIgnoreCase);

      public Task WriteStatusAsync(int statusCode, string? textBody = null, CancellationToken ct = default);
      public Task WriteTextAsync(string body, string contentType = "text/plain; charset=utf-8", int statusCode = 200, CancellationToken ct = default);
      public Task WriteJsonAsync<T>(T value, JsonSerializerOptions options, int statusCode = 200, CancellationToken ct = default);
      public Task WriteBytesAsync(ReadOnlyMemory<byte> bytes, string contentType, int statusCode = 200, CancellationToken ct = default);
      public Task StreamFromAsync(Stream source, string contentType, long? contentLength = null, int statusCode = 200, CancellationToken ct = default);
  }

  public sealed class MiniHttpServer : IAsyncDisposable
  {
      public const int MaxHeaderBytes = 32 * 1024;
      public int BoundPort { get; }
      public bool IsRunning { get; }
      public MiniHttpServer(
          Func<MiniHttpContext, Task> handler,
          X509Certificate2? tlsCertificate = null,
          TimeSpan? headerTimeout = null);
      public Task StartAsync(int port, CancellationToken ct = default);
      public Task StopAsync();
      public ValueTask DisposeAsync();
  }
  ```

- [ ] **Step 1: Viết các failing tests trong `src/FloatingIsland.Tests/LocalSend/MiniHttpServerTests.cs`**

  Viết các `[Fact]` tests:
  - `GetAndHead_RespectsContentLengthAndOmitsBodyOnHead`
  - `QueryString_UrlDecodesKeysAndValues`
  - `UnsupportedMethod_Returns405`
  - `HeaderExceeding32Kb_Returns431`
  - `ChunkedUploadWithExpect100Continue_StreamsExactPayload` (dùng raw `TcpClient` gửi `Expect: 100-continue` + `Transfer-Encoding: chunked`, assert nhận `100 Continue` trước khi gửi chunk và body nhận được khớp byte-for-byte)
  - `TlsServer_AcceptsClientWithoutClientCertificate` *(Review Focus #1 — verify TLS handshake thành công, `ctx.ClientCertificate` là `null`)*
  - `TlsServer_ExposesClientCertificateWhenProvided` (gửi self-signed client cert, verify `ctx.ClientCertificate.Thumbprint` khớp)
  - `SecurityHeadersAndCustomHeaders_AreWrittenVerbatim`
  - `StopAsync_ReleasesPortAndCancelsInFlightRequest`

- [ ] **Step 2: Chạy test để xác nhận fail**

  Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "FullyQualifiedName~MiniHttpServerTests" -v minimal`
  Expected: FAIL (type `MiniHttpServer` chưa tồn tại).

- [ ] **Step 3: Cài đặt `MiniHttpServer` và `MiniHttpContext` trong `src/FloatingIsland.Core/LocalSend/MiniHttpServer.cs`**

  - Bind `TcpListener(IPAddress.IPv6Any, port)` với `DualMode = true`, fallback `IPAddress.Any` nếu OS từ chối.
  - Khi `tlsCertificate != null`, dùng `SslStream` với `SslServerAuthenticationOptions { ServerCertificate = tlsCertificate, ClientCertificateRequired = true, RemoteCertificateValidationCallback = (_, _, _, _) => true, CertificateRevocationCheckMode = X509RevocationMode.NoCheck }`. Copy `SslStream.RemoteCertificate` sang `new X509Certificate2(...)` an toàn nếu không null và dispose sau khi handler xong.
  - Parser đọc header tới `\r\n\r\n` tối đa `MaxHeaderBytes` (`32 * 1024`), quá ngưỡng trả `431 Request Header Fields Too Large`, quá `headerTimeout` (mặc định `15s`) đóng socket.
  - Cho phép `GET`, `POST`, `HEAD`; method khác trả `405 Method Not Allowed`.
  - Hỗ trợ `Expect: 100-continue` (ghi `HTTP/1.1 100 Continue\r\n\r\n` + flush trước khi expose `RequestBody`), `BoundedReadStream` cho `Content-Length`, `ChunkedReadStream` cho `Transfer-Encoding: chunked` (stream từng chunk, không buffer toàn bộ body vào RAM).
  - Mọi response ghi `Connection: close`; dùng `ArrayPool<byte>.Shared.Rent(64 * 1024)` trong `StreamFromAsync` và bỏ qua ghi body khi `IsHead`.
  - Ngăn ghi header lặp lại (`_headersSent`). Khi `StopAsync()` được gọi: hủy server CTS, dừng listener, await ngắn các connection task đang chạy (timeout 2s) để giải phóng port ngay.

- [ ] **Step 4: Chạy test để xác nhận pass**

  Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "FullyQualifiedName~MiniHttpServerTests" -v minimal`
  Expected: PASS toàn bộ.

- [ ] **Step 5: Commit**

  ```bash
  git add src/FloatingIsland.Core/LocalSend/MiniHttpServer.cs src/FloatingIsland.Tests/LocalSend/MiniHttpServerTests.cs
  git commit -m "feat(core): add lightweight MiniHttpServer with TLS and chunked streaming"
  ```

---

### Task 3: Di trú `LocalSendServer`, `QrShareService` & `LocalSendProtocolIntegrationTests` khỏi ASP.NET Core / Kestrel

**Files:**
- Modify: `src/FloatingIsland.Core/FloatingIsland.Core.csproj`
- Modify: `src/FloatingIsland.Core/LocalSend/LocalSendServer.cs`
- Modify: `src/FloatingIsland.Core/LocalSend/QrShareService.cs`
- Modify: `src/FloatingIsland.Tests/LocalSend/LocalSendProtocolIntegrationTests.cs`

**Interfaces:**
- Consumes: `MiniHttpServer`, `MiniHttpContext` (Task 2)
- Produces: Public API hiện tại của `LocalSendServer` và `QrShareService` giữ nguyên **100%**, nhưng không còn phụ thuộc `Microsoft.AspNetCore.*`.

- [ ] **Step 1: Bổ sung test hủy upload giữa chừng / chunked vào `LocalSendProtocolIntegrationTests.cs`**

  Đảm bảo có test:
  - `Upload_ChunkedAndCancelled_DeletesPartFile` *(Review Focus #2 — gửi `prepare-upload`, bắt đầu `upload` chunked, gọi `/api/localsend/v2/cancel`, assert không còn file `*.part` trong `_downloadDir`)*
  - Và di trú mọi Kestrel stub trong `LocalSendProtocolIntegrationTests.cs` sang `MiniHttpServer`.

- [ ] **Step 2: Gỡ `<FrameworkReference Include="Microsoft.AspNetCore.App" />` khỏi `FloatingIsland.Core.csproj` và xác nhận build fail ở 2 file server**

  Run: `dotnet build G:\FloatingIsland\src\FloatingIsland.Core\FloatingIsland.Core.csproj --no-restore`
  Expected: FAIL với lỗi thiếu namespace `Microsoft.AspNetCore.*` chỉ tại `LocalSendServer.cs` và `QrShareService.cs`.

- [ ] **Step 3: Di trú `LocalSendServer.cs` và `QrShareService.cs` sang `MiniHttpServer`**

  - `LocalSendServer.cs`: thay `_app` (`WebApplication?`) bằng `MiniHttpServer? _server`; map đủ 5 route `/api/localsend/v2/info` (`GET`), `register` (`POST`), `prepare-upload` (`POST`), `upload` (`POST`), `cancel` (`POST`); lấy `ctx.ClientCertificate` trực tiếp thay cho `ctx.Connection.GetClientCertificateAsync()`; đọc query từ `ctx.Query`; giữ nguyên toàn bộ trust policy, `MaxTextBytes`, Mark-of-the-Web, quarantine `MyDevices`, `BufferSize` streaming, và cleanup `.part` file khi cancel/error.
  - `QrShareService.cs`: thay `_app` (`WebApplication?`) bằng `MiniHttpServer? _server`; match `/q/{tok}`, `/q/{tok}/dl/{index}` (parse int >= 0), `/q/{tok}/zip` cho `GET`/`HEAD`; giữ nguyên toàn bộ security headers, `IsLanOrLoopbackAddress`, `FixedTimeEquals` token check, `410 Gone`, `Accept-Ranges: none`, `Content-Disposition`, zip caching, auto-close delay, và TTL expiry.

- [ ] **Step 4: Verify 0 tham chiếu `Microsoft.AspNetCore` trong `src/` và chạy toàn bộ test LocalSend & QrShare**

  Run:
  ```powershell
  Select-String -Path (Get-ChildItem G:\FloatingIsland\src -Recurse -Include *.cs,*.csproj | Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' }).FullName -Pattern "Microsoft\.AspNetCore"
  dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "FullyQualifiedName~LocalSend|FullyQualifiedName~QrShare" -v minimal
  ```
  Expected: 0 kết quả grep, tất cả tests PASS.

- [ ] **Step 5: Commit**

  ```bash
  git add src/FloatingIsland.Core/FloatingIsland.Core.csproj src/FloatingIsland.Core/LocalSend/LocalSendServer.cs src/FloatingIsland.Core/LocalSend/QrShareService.cs src/FloatingIsland.Tests/LocalSend/LocalSendProtocolIntegrationTests.cs
  git commit -m "perf(core): replace ASP.NET Core/Kestrel with MiniHttpServer"
  ```

---

### Task 4: Audio Spectrum visibility-gated, FFT 30 Hz, `SpectrumBars` 60 Hz & `RecPulse` 30 FPS

**Files:**
- Modify: `src/FloatingIsland.Platform/Media/WasapiSpectrumService.cs`
- Modify: `src/FloatingIsland.App/ViewModels/NowTabViewModel.cs`
- Modify: `src/FloatingIsland.App/Controls/SpectrumBars.cs`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`
- Test: `src/FloatingIsland.Tests/Platform/SpectrumOptimizationTests.cs`

**Interfaces:**
- Produces:
  - `WasapiSpectrumService` constructor overload nội bộ chấp nhận `int minEmitIntervalMs = 33`.
  - `NowTabViewModel.SetSpectrumVisible(bool visible)` và `internal bool IsSpectrumVisible { get; }`.
  - `SpectrumBars.MinRenderIntervalSeconds = 1.0 / 60.0` và helper `internal static bool ShouldInvalidateBars(ReadOnlySpan<float> currentLevels, ReadOnlySpan<float> lastRenderedLevels, double barMaxHeightPx, bool colorsChanged, double pixelThreshold = 0.25)`.
  - `NotchWindow.IsAnySpectrumHostVisible()` (internal helper dùng được từ test nếu tách pure predicate hoặc static method `ShouldSpectrumBeVisible(...)`).

- [ ] **Step 1: Viết failing tests trong `src/FloatingIsland.Tests/Platform/SpectrumOptimizationTests.cs`**

  - `WasapiSpectrumService_ThrottlesEmitToApprox30Hz`: bơm 10 buffer liên tiếp cách nhau 5 ms qua fake `ILoopbackCaptureSession`, assert `SpectrumUpdated` chỉ bắn 1–2 lần (không phải 10 lần).
  - `NowTabViewModel_VisibilityGate_StopsAndRestartsSpectrumService`: gọi `SetSpectrumVisible(false)` khi đang playing + `EnableMusicSpectrum == true` → fake capture stopped; gọi `SetSpectrumVisible(true)` → capture started.
  - `SpectrumBars_ShouldInvalidateBars_ComparesAgainstLastRenderedLevels` *(Review Focus #3)*: nhiều step thả chậm mỗi step `0.1 px` (nhỏ hơn `0.25 px` giữa 2 frame liên tiếp) nhưng tổng lệch so với `lastRenderedLevels` đạt `>= 0.25 px` → assert trả về `true`! Và khi `colorsChanged == false` + tổng lệch `< 0.25 px` → trả về `false`.
  - `SpectrumBars_FrameGate_CapsAt60Hz`: kiểm tra các timestamp `< 16.66 ms` bị bỏ qua (không chạy render tick).

- [ ] **Step 2: Chạy test xác nhận fail**

  Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "FullyQualifiedName~SpectrumOptimizationTests" -v minimal`
  Expected: FAIL.

- [ ] **Step 3: Cài đặt 4 thay đổi tối ưu Spectrum & Storyboards**

  - `WasapiSpectrumService.cs`: lưu `_lastEmitTimestamp` (`Stopwatch.GetTimestamp()`). Trong `OnDataAvailable`, luôn push sample vào `_ringBuffer`, nhưng chỉ chạy `ComputeBandsCore` và gọi `SpectrumUpdated` khi thời gian từ lần emit trước `>= _minEmitIntervalMs` (mặc định `33 ms`). Dùng 2 mảng luân phiên (`_emitBuffers[2]`) thay vì `_bands.Clone()` mỗi lần.
  - `NowTabViewModel.cs`: thêm `_isSpectrumVisible` (mặc định `true` để tương thích test cũ không gọi `SetSpectrumVisible`), `SetSpectrumVisible(bool visible)`, `SyncSpectrumServiceState()` (chạy khi `_settings.EnableMusicSpectrum && _latestTrack.IsPlaying && _latestTrack.HasSession && _isSpectrumVisible`). Trong `OnSpectrumUpdated`, coalescing latest-frame bằng `Interlocked.Exchange(ref _pendingSpectrumBands, bands)` + `Interlocked.CompareExchange(ref _spectrumDispatchPending, 1, 0)`.
  - `SpectrumBars.cs`: thêm `_lastRenderTicks` để giới hạn `OnRenderTick` tối đa **60 Hz** (`1.0 / 60.0`); thêm `_lastRenderedLevels` và `_lastColorsDirty`; chỉ gọi `InvalidateVisual()` khi `ShouldInvalidateBars(...)` trả `true` **hoặc** frame vừa settle (`!anyMoving`, để luôn vẽ đúng giá trị nghỉ cuối cùng). Cập nhật `_lastRenderedLevels` ngay khi invalidate.
  - `NotchWindow.xaml`: thêm `Timeline.DesiredFrameRate="30"` lên 4 `Storyboard` (`SatRecPulse`, `NotchUltraRecPulse`, `RecPulse`, `NotchFullRecPulse`).
  - `NotchWindow.xaml.cs`: thêm `SyncSpectrumVisibility()` gọi từ `ApplyVisualState`, `UpdateActiveTabContent`, `OnIsVisibleChanged`, `OnNowTabPropertyChanged` (khi đổi `HasSyncedLyrics`/`HasPlainLyrics`/`IsLyricsPaneSelected`/`HasMedia`/`IsMusicSpectrumEnabled`/`ShowSpectrumOnUltraThin`), và `RefreshSettings`. Bao gồm cả 4 host thật: (1) Satellite media (`ActiveSatelliteKind == Media && IsMusicSpectrumEnabled`), (2) UltraThinStrip (`VisualState == UltraThinStrip && ShowSpectrumOnUltraThin`), (3) FullPill `OuterSpectrumBars` (`VisualState == FullPill && ActiveOuterMode == Music && IsMusicSpectrumEnabled`), (4) `NowTabView` empty-lyrics fallback (`VisualState == Expanded && ActiveTab == Now && HasMedia && IsLyricsPaneSelected && !HasSyncedLyrics && !HasPlainLyrics && IsMusicSpectrumEnabled`). Không tính preview tĩnh trong `SettingsWindow.xaml`.

- [ ] **Step 4: Chạy test xác nhận pass**

  Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "FullyQualifiedName~SpectrumOptimizationTests|FullyQualifiedName~WindowAndSpectrumTests" -v minimal`
  Expected: PASS.

- [ ] **Step 5: Commit**

  ```bash
  git add src/FloatingIsland.Platform/Media/WasapiSpectrumService.cs src/FloatingIsland.App/ViewModels/NowTabViewModel.cs src/FloatingIsland.App/Controls/SpectrumBars.cs src/FloatingIsland.App/Views/NotchWindow.xaml src/FloatingIsland.App/Views/NotchWindow.xaml.cs src/FloatingIsland.Tests/Platform/SpectrumOptimizationTests.cs
  git commit -m "perf(media): visibility-gate WASAPI, throttle FFT 30Hz, cap SpectrumBars 60Hz"
  ```

---

### Task 5: Event-Driven `WindowStateDetector` & Registry-Notified `CameraPrivacyService` / `MicPrivacyService`

**Files:**
- Modify: `src/FloatingIsland.Platform/Windowing/NativeMethods.cs`
- Modify: `src/FloatingIsland.Platform/Windowing/WindowStateDetector.cs`
- Create: `src/FloatingIsland.Platform/SystemFlyouts/RegistryKeyChangeMonitor.cs`
- Modify: `src/FloatingIsland.Platform/SystemFlyouts/CameraPrivacyService.cs`
- Modify: `src/FloatingIsland.Platform/SystemFlyouts/MicPrivacyService.cs`
- Test: `src/FloatingIsland.Tests/Platform/BackgroundPollingOptimizationTests.cs`

**Interfaces:**
- Produces:
  - `NativeMethods`: `EVENT_SYSTEM_MINIMIZESTART = 0x0016`, `EVENT_SYSTEM_MINIMIZEEND = 0x0017`, `OBJID_WINDOW = 0`, `CHILDID_SELF = 0`, unsafe `GetClassNameW(IntPtr hWnd, char* lpClassName, int nMaxCount)`.
  - `RegistryKeyChangeMonitor : IDisposable` với constructor `(RegistryHive hive, string subKeyPath, Action onChanged)` và `bool IsWatching { get; }`.
  - `MicPrivacyService` tái sử dụng 1 `MMDeviceEnumerator? _deviceEnumerator` (recreate nếu `COMException`), `internal static TimeSpan ComputePollInterval(bool isMicInUse)` (`1.5 s` khi active, `5 s` khi idle).
  - `WindowStateDetector.SafetyPollIntervalMs = 2000`, `LocationDebounceMs = 90`.

- [ ] **Step 1: Viết failing tests trong `src/FloatingIsland.Tests/Platform/BackgroundPollingOptimizationTests.cs`**

  - `WindowStateDetector_IsIgnoredShellWindow_RecognizesShellClassesWithoutAllocation`: gọi `IsIgnoredShellWindow` (hoặc helper `IsIgnoredShellClassName`) với `"Shell_TrayWnd"`, `"Progman"`, `"Chrome_WidgetWin_1"`.
  - `MicPrivacyService_ComputePollInterval_Uses5sWhenIdleAnd1_5sWhenActive`: assert `TimeSpan.FromSeconds(5)` khi `false`, `TimeSpan.FromMilliseconds(1500)` khi `true`.
  - `CameraPrivacyService_ReactsToRegistrySignalCallback`: test constructor/trigger signal nội bộ kích hoạt `PollOnce()` ngay mà không cần đợi timer `15 s`.
  - `RegistryKeyChangeMonitor_MissingKey_DoesNotThrowAndReportsNotWatching`.

- [ ] **Step 2: Chạy test xác nhận fail**

  Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "FullyQualifiedName~BackgroundPollingOptimizationTests" -v minimal`
  Expected: FAIL.

- [ ] **Step 3: Cài đặt `NativeMethods`, `WindowStateDetector`, `RegistryKeyChangeMonitor`, `CameraPrivacyService`, `MicPrivacyService`**

  - `WindowStateDetector.cs`:
    - Đăng ký thêm `EVENT_SYSTEM_MINIMIZESTART`..`EVENT_SYSTEM_MINIMIZEEND` và `EVENT_OBJECT_LOCATIONCHANGE`.
    - Trong `OnWinEvent`, với `EVENT_OBJECT_LOCATIONCHANGE` bỏ qua nếu `idObject != OBJID_WINDOW || idChild != CHILDID_SELF || hwnd == _excludedHwnd`, rồi debounce qua one-shot `Timer` `90 ms`.
    - Thay `new StringBuilder(128)` trong `IsIgnoredShellWindow` bằng `stackalloc char[128]` gọi unsafe `GetClassNameW` và so sánh `ReadOnlySpan<char>` với các tên class bỏ qua (zero heap allocation).
    - Giãn `_pollTimer` từ `250 ms` lên `2000 ms`.
  - `RegistryKeyChangeMonitor.cs`: dùng `RegOpenKeyExW` + `CreateEventW` + `RegNotifyChangeKeyValue(key, bWatchSubtree: true, REG_NOTIFY_CHANGE_LAST_SET | REG_NOTIFY_CHANGE_NAME, eventHandle, fAsynchronous: true)` đăng ký với `ThreadPool.RegisterWaitForSingleObject`; tự re-arm sau mỗi signal, cleanup sạch trong `Dispose()`. Bỏ qua an toàn (`IsWatching = false`) nếu key không tồn tại hoặc access denied.
  - `CameraPrivacyService.cs`: gắn `RegistryKeyChangeMonitor` cho `HKCU` & `HKLM` nhánh `ConsentStore\webcam`; signal kích hoạt `PollOnce()` ngay (debounce ngắn `100 ms`), fallback reconcile `15 s`.
  - `MicPrivacyService.cs`: gắn `RegistryKeyChangeMonitor` cho `HKCU` & `HKLM` nhánh `ConsentStore\microphone`; tái sử dụng 1 `MMDeviceEnumerator` (tự tạo lại khi `COMException` và dispose trong `Dispose()`); poll WASAPI `1.5 s` khi `_isMicInUse`, giãn `5 s` khi idle; fallback reconcile `15 s`.

- [ ] **Step 4: Chạy test xác nhận pass**

  Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "FullyQualifiedName~BackgroundPollingOptimizationTests|FullyQualifiedName~CameraAndMeetingTests" -v minimal`
  Expected: PASS.

- [ ] **Step 5: Commit**

  ```bash
  git add src/FloatingIsland.Platform/Windowing/NativeMethods.cs src/FloatingIsland.Platform/Windowing/WindowStateDetector.cs src/FloatingIsland.Platform/SystemFlyouts/RegistryKeyChangeMonitor.cs src/FloatingIsland.Platform/SystemFlyouts/CameraPrivacyService.cs src/FloatingIsland.Platform/SystemFlyouts/MicPrivacyService.cs src/FloatingIsland.Tests/Platform/BackgroundPollingOptimizationTests.cs
  git commit -m "perf(platform): switch window/privacy monitors to event-driven and adaptive polling"
  ```

---

### Task 6: Adaptive Timers (`NotchWindow`, `App`, `UpdateCoordinator`, `LiquidGlassHostController`)

**Files:**
- Modify: `src/FloatingIsland.Platform/LiquidGlass/LiquidGlassRenderer.cs`
- Modify: `src/FloatingIsland.App/Services/LiquidGlassHostController.cs`
- Modify: `src/FloatingIsland.Core/Updates/UpdateToastQueue.cs`
- Modify: `src/FloatingIsland.App/Services/UpdateCoordinator.cs`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`
- Modify: `src/FloatingIsland.App/App.xaml.cs`
- Test: `src/FloatingIsland.Tests/UI/AdaptiveTimersTests.cs`

**Interfaces:**
- Produces:
  - `public enum LiquidGlassFrameOutcome { UnavailableOrFailed, StaticUnchanged, Rendered }` trong `FloatingIsland.Platform.LiquidGlass`.
  - `LiquidGlassRenderer.LastFrameOutcome { get; private set; }` (và `RenderFrame(...)` giữ nguyên return `bool` để không vỡ caller/test cũ).
  - `LiquidGlassHostController`: `internal static TimeSpan ComputeIdleTimerInterval(bool isDesktopQuietOver500Ms)` (`33 ms` vs `100 ms`).
  - `NotchWindow`: `internal static TimeSpan ComputePointerTimerInterval(bool isActiveOrInteractive, double cursorDipY)` (`25 ms` nếu active hoặc `cursorDipY <= 140.0`, else `120 ms`).
  - `NotchWindow`: `internal static TimeSpan ComputeClockTimerInterval(bool showClockSeconds, bool hasActiveFocus, bool hasActiveAgent, bool hasActiveToastOrFlyout)` (`250 ms` vs `1000 ms`).
  - `UpdateToastQueue.HasPending`, `UpdateCoordinator.HasPendingToast`, `UpdateCoordinator.PendingToastChanged` (`event Action<bool>?`).

- [ ] **Step 1: Viết failing tests trong `src/FloatingIsland.Tests/UI/AdaptiveTimersTests.cs`**

  - `PointerTimerInterval_Keeps25msWithin140DipOrWhenInteractive_And120msOtherwise`
  - `ClockTimerInterval_Uses250msOnlyWhenNeeded_And1000msIdle`
  - `LiquidGlassIdleTimer_Stays33msOnUnavailableOrFailed_AndSlowsTo100msOnlyAfter500msStaticUnchanged` *(Review Focus #4)*
  - `UpdateToastQueue_HasPending_TransitionsCorrectlyOnEnqueueDequeueClear`

- [ ] **Step 2: Chạy test xác nhận fail**

  Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "FullyQualifiedName~AdaptiveTimersTests" -v minimal`
  Expected: FAIL.

- [ ] **Step 3: Cài đặt adaptive timers**

  - `LiquidGlassRenderer.cs`: set `LastFrameOutcome = LiquidGlassFrameOutcome.UnavailableOrFailed` cho mọi return lỗi/thiếu capture/ROI; `StaticUnchanged` ở early-return khi `!acquire.HasIntersectingDirtyRect && IsLuminanceSettled && !blurParamsChanged && !forceRedraw`; `Rendered` khi present thành công.
  - `LiquidGlassHostController.cs`: lưu `_staticSinceStopwatchTicks`. Khi `OnIdleTimerTick` thấy `LastFrameOutcome == StaticUnchanged && _renderer.IsLuminanceSettled`, bắt đầu đếm; sau `>= 500 ms` đổi `_idleTimer.Interval = TimeSpan.FromMilliseconds(100)`. Khi `Rendered` hoặc `UnavailableOrFailed` hoặc quay về ActiveMode: reset counter và trả `_idleTimer.Interval = TimeSpan.FromMilliseconds(33)`.
  - `NotchWindow.xaml.cs`:
    - Cập nhật `_pointerTimer.Interval` qua `ComputePointerTimerInterval(...)` (chỉ gán khi giá trị khác interval hiện tại); lập tức đưa về `25 ms` trên `MouseEnter`, `DragEnter`, mở popover pin, hoặc khi `dipY <= 140.0`.
    - Cập nhật `_clockTimer.Interval` qua `SyncClockTimerInterval()` mỗi khi trạng thái/settings liên quan đổi.
  - `UpdateToastQueue.cs` / `UpdateCoordinator.cs` / `App.xaml.cs`: chỉ `Start()` `_updateToastFlushTimer` khi `PendingToastChanged(true)` và `Stop()` ngay khi `PendingToastChanged(false)`.

- [ ] **Step 4: Chạy test xác nhận pass**

  Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "FullyQualifiedName~AdaptiveTimersTests|FullyQualifiedName~UpdateSystemTests" -v minimal`
  Expected: PASS.

- [ ] **Step 5: Commit**

  ```bash
  git add src/FloatingIsland.Platform/LiquidGlass/LiquidGlassRenderer.cs src/FloatingIsland.App/Services/LiquidGlassHostController.cs src/FloatingIsland.Core/Updates/UpdateToastQueue.cs src/FloatingIsland.App/Services/UpdateCoordinator.cs src/FloatingIsland.App/Views/NotchWindow.xaml.cs src/FloatingIsland.App/App.xaml.cs src/FloatingIsland.Tests/UI/AdaptiveTimersTests.cs
  git commit -m "perf: add adaptive timer cadences and on-demand update toast flushing"
  ```

---

### Task 7: Tối ưu RAM (Lazy 6 Tabs, `ClipboardTabViewModel.IsTabActive`, `LazyScreenRecorderService`, GC Tuning)

**Files:**
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`
- Modify: `src/FloatingIsland.App/ViewModels/ClipboardTabViewModel.cs`
- Modify: `src/FloatingIsland.Core/Clipboard/ClipboardHistoryStore.cs`
- Create: `src/FloatingIsland.Platform/Capture/LazyScreenRecorderService.cs`
- Modify: `src/FloatingIsland.App/App.xaml.cs`
- Modify: `src/FloatingIsland.App/FloatingIsland.App.csproj`
- Test: `src/FloatingIsland.Tests/UI/LazyMemoryOptimizationTests.cs`

**Interfaces:**
- Produces:
  - `ClipboardTabViewModel.IsTabActive { get; }` và `public void SetTabActive(bool isActive)`.
  - `LazyScreenRecorderService : IScreenRecorderService` nhận `Func<IScreenRecorderService> factory` và có `internal bool IsInnerCreated { get; }`.
  - `NotchWindow.GetOrCreateTabView(NotchTabKind tab)` thay thế khởi tạo eager 6 field trong constructor.
  - Conditional GC helper: `internal static bool ShouldTriggerOptimizedGc(long totalMemoryBytes, long thresholdBytes = 25L * 1024 * 1024)`.

- [ ] **Step 1: Viết failing tests trong `src/FloatingIsland.Tests/UI/LazyMemoryOptimizationTests.cs`**

  - `LazyScreenRecorderService_DoesNotInvokeFactoryUntilStartAsync`: kiểm tra `IsInnerCreated == false` sau khi dựng + đọc `State`/`Elapsed`/gắn event; chỉ gọi factory khi `StartAsync` được gọi; `Dispose()` khi chưa tạo không gọi factory.
  - `ClipboardTabViewModel_DefersThumbnailDecodeUntilIsTabActive` *(Review Focus #5)*: thêm entry ảnh vào `ClipboardHistoryStore` (đã persist ra đĩa), dựng `ClipboardTabViewModel` → assert `Items` chưa decode thumbnail (`Items.Count == 0` hoặc `Thumbnail == null` cho tới khi mở tab); thêm thêm 1 ảnh mới lúc `IsTabActive == false`; gọi `SetTabActive(true)` → assert cả 2 mục đều xuất hiện và có `Thumbnail != null`.
  - `ClipboardHistoryStore_PersistDisabled_KeepsImagesInRamAndWritesNoFiles`.
  - `ShouldTriggerOptimizedGc_OnlyWhenHeapAbove25Mb`.

- [ ] **Step 2: Chạy test xác nhận fail**

  Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "FullyQualifiedName~LazyMemoryOptimizationTests" -v minimal`
  Expected: FAIL.

- [ ] **Step 3: Cài đặt 4 tối ưu RAM**

  - `NotchWindow.xaml.cs`: đổi 6 field tab sang nullable (`NowTabView? _nowTabView;`, v.v.); xóa khởi tạo 6 tab khỏi constructor; tạo `GetOrCreateTabView(NotchTabKind)` (gắn `InternalDragStateChanged` / `PopupMenuStateChanged` 1 lần khi tạo, cache lại trong phiên). Trong `UpdateActiveTabContent()`, chỉ gắn `TabContentHost.Content = GetOrCreateTabView(_viewModel.ActiveTab)` khi đảo thực sự `Expanded`, và gọi `_viewModel.ClipboardTab?.SetTabActive(isExpanded && _viewModel.ActiveTab == NotchTabKind.Clipboard)`. Thêm one-shot idle timer `30 s` sau khi đảo thu gọn gọi `GC.Collect(2, GCCollectionMode.Optimized, blocking: false)` nếu `ShouldTriggerOptimizedGc(GC.GetTotalMemory(false))`.
  - `ClipboardTabViewModel.cs`: thêm `_isTabActive = false`, `_itemsDirty = true`; bỏ gọi `RefreshItems()` decode ảnh trong constructor (chỉ `RebuildFilters()`). Trong `OnStoreChanged()`, `OnFoldersChanged()`, `OnSearchQueryChanged()`, nếu `!_isTabActive` thì đánh dấu `_itemsDirty = true` và chỉ cập nhật count nếu cần (không decode `BitmapImage`); khi `SetTabActive(true)` và `_itemsDirty`, gọi `RefreshItems()` ngay. **Giữ nguyên** `<ScrollViewer><ItemsControl>` trong `ClipboardTabView.xaml`.
  - `ClipboardHistoryStore.cs`: trong `AddImage()`, khi `_settings.ClipboardPersistToDisk == true`, lưu thẳng ra đĩa mà không giữ bản clone dư thừa trên `entry.ImagePngBytes`; khi `ClipboardPersistToDisk == false`, giữ nguyên clone RAM-only như cũ.
  - `LazyScreenRecorderService.cs` + `App.xaml.cs`: thay `new ScreenRecorderLibService()` bằng `new LazyScreenRecorderService(() => new ScreenRecorderLibService())`. Forward toàn bộ `State`, `Elapsed`, events (`StateChanged`, `RecordingCompleted`, `RecordingFailed`, `RecordingWarning`), và `Pause`/`Resume`/`Stop`/`Dispose`. Sau khi `SettingsWindow.Closed`, hẹn one-shot `DispatcherTimer` `500 ms` gọi `GC.Collect(2, GCCollectionMode.Optimized, blocking: false)` nếu `ShouldTriggerOptimizedGc(GC.GetTotalMemory(false))`.
  - `FloatingIsland.App.csproj`: thêm trong `<PropertyGroup>`:
    ```xml
    <ServerGarbageCollection>false</ServerGarbageCollection>
    <ConcurrentGarbageCollection>true</ConcurrentGarbageCollection>
    <RetainVMGarbageCollection>false</RetainVMGarbageCollection>
    ```
    và thêm `<RuntimeHostConfigurationOption Include="System.GC.ConserveMemory" Value="9" />` trong `<ItemGroup>`.

- [ ] **Step 4: Chạy test xác nhận pass**

  Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj --filter "FullyQualifiedName~LazyMemoryOptimizationTests|FullyQualifiedName~Clipboard" -v minimal`
  Expected: PASS.

- [ ] **Step 5: Commit**

  ```bash
  git add src/FloatingIsland.App/Views/NotchWindow.xaml.cs src/FloatingIsland.App/ViewModels/ClipboardTabViewModel.cs src/FloatingIsland.Core/Clipboard/ClipboardHistoryStore.cs src/FloatingIsland.Platform/Capture/LazyScreenRecorderService.cs src/FloatingIsland.App/App.xaml.cs src/FloatingIsland.App/FloatingIsland.App.csproj src/FloatingIsland.Tests/UI/LazyMemoryOptimizationTests.cs
  git commit -m "perf(app): lazy-load tabs/recorder/clipboard thumbnails and tune .NET GC"
  ```

---

### Task 8: Verification toàn diện, Đóng gói Release (`AGENTS.md`) & Đo kiểm Trước/Sau

**Files:**
- Không sửa code sản phẩm (chỉ verify, build release, và báo cáo).

- [ ] **Step 1: Chạy toàn bộ test suite Release**

  Run: `dotnet test G:\FloatingIsland\src\FloatingIsland.Tests\FloatingIsland.Tests.csproj -c Release -v minimal`
  Expected: 100% PASS (0 failed).

- [ ] **Step 2: Chạy release script theo `AGENTS.md`**

  Run: `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version 2.4.0`
  Expected: Build thành công `FloatingIsland-v2.4.0-Setup.exe`, portable `FloatingIsland.exe` và `SHA256SUMS.txt`.

- [ ] **Step 3: Xác minh artifact không còn `Microsoft.AspNetCore.*` và có `System.GC.ConserveMemory: 9`**

  Run:
  ```powershell
  $pub = "G:\FloatingIsland\publish\FloatingIsland-v2.4.0-win-x64"
  "AspNetCore DLLs: " + (Get-ChildItem $pub -Filter "Microsoft.AspNetCore*" | Measure-Object).Count
  Select-String -Path "$pub\FloatingIsland.runtimeconfig.json" -Pattern "ConserveMemory|Server|RetainVM"
  ```
  Expected: `AspNetCore DLLs: 0`, và runtimeconfig có `System.GC.ConserveMemory: 9`, `System.GC.Server: false`, `System.GC.RetainVM: false`.

- [ ] **Step 4: Hướng dẫn người dùng khởi chạy bản mới & đo lại bằng `scripts/measure-footprint.ps1`**

  Không tự ý kill `FloatingIsland.exe` đang chạy. Báo cáo rõ kết quả build, link clickable `file:///` tới `Setup.exe`, `FloatingIsland.exe`, và `SHA256SUMS.txt`, kèm lệnh đo lại 4 kịch bản bằng `scripts/measure-footprint.ps1` sau khi người dùng mở bản mới (để so sánh trực tiếp với baseline `48.4 MB Private WS / 128.8 MB Commit / 3.0% CPU / 1.9% GPU`).
