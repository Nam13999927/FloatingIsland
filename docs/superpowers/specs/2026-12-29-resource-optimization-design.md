# Thiết kế: Tối ưu sâu RAM, CPU & GPU trên C# / .NET 8 + WPF (Hướng 1)

- **Ngày:** 2026-12-29
- **Trạng thái:** Chờ duyệt
- **Phạm vi:** Cỡ dự án vừa (chạm 3 tầng `FloatingIsland.Core`, `FloatingIsland.Platform`, `FloatingIsland.App` + `FloatingIsland.Tests`; giữ nguyên 100% UI/UX và tính năng)

## 1. Mục tiêu & Bối cảnh (Intent & Why)

Người dùng muốn giữ nguyên **100% giao diện, hiệu ứng, animation và toàn bộ tính năng** của FloatingIsland nhưng giảm tối đa mức tiêu thụ **RAM, CPU và GPU** — đặc biệt là để chỉ số RAM hiển thị trong Task Manager nằm ở mức "vài chục MB" như các app desktop gọn nhẹ khác.

### Số đo Baseline thực tế (`v2.4.0`, theme `Obsidian`, chạy thực tế trên máy người dùng)

| Chỉ số | Giá trị đo được | Ghi chú |
|---|---|---|
| Task Manager `Working Set - Private` | **48.4 MB** | Sau ~2.5 giờ Windows nén trang nhớ nhàn rỗi ra pagefile |
| `Private Bytes` (Commit thực tế) | **128.8 MB** | Khi mới mở hoặc vừa tương tác, Task Manager nhảy lên ~**90–135 MB** |
| `Total Working Set` | **194.6 MB** | Bao gồm shared DLLs của OS & driver |
| `Threads` / `Handles` | **36 threads / 969 handles** | — |
| `CPU` liên tục | **~3.0%** (`911.4s` CPU / 2.5h) | 4 threads chiếm ~99% tổng CPU; riêng 1 thread render WPF (`LpcReply`) chiếm ~**49%** |
| `GPU 3D` liên tục | **~1.9%** | Shared GPU Memory: **18.4 MB** |
| Đối chứng C++ trong repo (`FloatingIsland.BatteryHelper.exe`) | **2.0 MB Private WS / 4.2 MB Commit** | `17.7 MB` Total WS, `13 threads` |

Phân bổ DLL đã nạp trong tiến trình (`VirtualMB` tham khảo):

- `D3D11/IntelGPU`: 12 DLLs (177.3 MB virtual — gồm `media_bin_64.dll` 31.3 MB của driver Intel)
- `Windows OS DLLs`: 123 DLLs (113.5 MB)
- `.NET Runtime/BCL`: 102 DLLs (74.6 MB)
- `WPF/D3D9`: 9 DLLs (35.4 MB)
- `ASP.NET/Kestrel`: **21 DLLs (6.3 MB image)** — cộng thêm overhead heap/threadpool/DI/routing khi chạy cả 2 server Kestrel (`LocalSendServer` & `QrShareService`)
- `App/Packages`: 8 DLLs (4.9 MB)

### Nguyên nhân gốc đã xác minh trong mã nguồn

1. **Nhúng nguyên framework `Microsoft.AspNetCore.App` + Kestrel** trong `FloatingIsland.Core.csproj` chỉ để phục vụ 5 route `LocalSendServer` và 3 route `QrShareService` (cũng đang được dùng trong `LocalSendProtocolIntegrationTests.cs`).
2. **Audio Spectrum chạy & đẩy redraw WPF liên tục:** `WasapiSpectrumService` chạy FFT 1024 điểm + `Clone()` `float[4]` + `Dispatcher.BeginInvoke` mỗi callback audio (~100 Hz khi có nhạc) ngay cả khi không có `SpectrumBars` nào hiển thị trên màn hình. Việc vẽ lại `SpectrumBars` buộc WPF phải composite lại cả cửa sổ `AllowsTransparency="True"` cỡ `720×490` qua D3D9/DWM.
3. **Các vòng poll nền chạy liên tục dù app đang rảnh:**
   - `NotchWindow._pointerTimer`: `25ms` (40 Hz) mọi lúc, bất kể chuột ở cách đảo 1000 px.
   - `WindowStateDetector`: gọi `EnumWindows` + cấp phát `new StringBuilder(128)` mỗi cửa sổ mỗi `250ms`.
   - `NotchWindow._clockTimer`: `250ms` liên tục dù không bật giây, không chạy Focus, không có Agent session.
   - `App._updateToastFlushTimer`: `1s` chạy vĩnh viễn kể cả khi không có update toast nào đang chờ.
   - `CameraPrivacyService` & `MicPrivacyService`: poll mỗi `1.5s`; riêng `MicPrivacyService` tạo/hủy `new MMDeviceEnumerator()` **2 lần mỗi tick** (`ReadWasapiCaptureSnapshot` và `ReadDefaultMicMuted`).
   - `LiquidGlassHostController._idleTimer`: `33ms` liên tục kể cả khi desktop đứng yên hoàn toàn.
4. **Khởi tạo sẵn UI & overhead RAM:**
   - `NotchWindow` dựng sẵn cả 6 `UserControl` tab (`Now`, `FileTray`, `LocalSend`, `Clipboard`, `Notes`, `Capture` — ~238 KB XAML) ngay trong constructor lúc startup.
   - `ClipboardTabViewModel` giải mã thumbnail `BitmapImage` ngay khi tải danh sách kể cả khi tab `Clipboard` chưa từng được mở; `ClipboardHistoryStore.AddImage()` clone thừa mảng `byte[]` trước khi lưu đĩa (`SaveToDiskLocked()` hiện đã ghi đĩa và set `ImagePngBytes = null` khi `ClipboardPersistToDisk == true`, nhưng khi `ClipboardPersistToDisk == false` hoặc vừa chuyển `true → false`, ảnh gốc vẫn nằm trong RAM).
   - `ScreenRecorderLibService` được khởi tạo ngay lúc startup ở `App.xaml.cs` (dù live PID 2020 xác nhận native `ScreenRecorderLib.dll` chưa nạp sớm, việc bọc lazy đảm bảo không JIT/khởi tạo tài nguyên quay phim cho tới khi người dùng thật sự bấm quay).
   - .NET 8 GC dùng cấu hình workstation mặc định chưa tối ưu ưu tiên thu hồi RAM (`GCConserveMemory`, `RetainVMGarbageCollection`).

## 2. Mục tiêu, Ngoài phạm vi & Phản mục tiêu

### Goals
- Giữ nguyên **100% UI/UX, pixel, bố cục, hiệu ứng, animation và toàn bộ tính năng**.
- Mục tiêu đo lường trên máy người dùng (theme `Obsidian`):
  - **RAM (`Private Working Set` / `Private Bytes`):** khoảng **30–55 MB Private WS / ~50–75 MB Commit** trong điều kiện chạy bình thường.
  - **CPU idle:** **< 0.2%** (giảm từ ~3.0%).
  - **GPU 3D idle:** **~0%** (giảm từ ~1.9%).
  - Giảm đáng kể CPU/GPU khi phát nhạc nền và khi Liquid Glass đứng yên.
- Có báo cáo đo kiểm trước/sau tái lập được qua script `scripts/measure-footprint.ps1`.
- 100% unit/integration tests hiện có + tests mới đều xanh.

### Non-Goals
- Không viết lại bằng C++ hoặc Rust (người dùng đã chọn Hướng 1).
- Không bỏ WPF và không phá kiến trúc fixed-canvas của `NotchWindow`.
- Không cắt giảm, ẩn bớt hay thay đổi hành vi của bất kỳ tính năng nào.
- Không thay đổi định dạng file cấu hình / dữ liệu người dùng.

### Anti-Goals
- **Không** gọi `EmptyWorkingSet` cưỡng bức (gây page-fault khựng khi bung đảo lại).
- **Không** làm giảm độ nhạy hover ở mép trên màn hình (`_pointerTimer` vẫn giữ `25ms` khi chuột tiến vào vùng tiếp cận đảo).
- **Không** phá tương thích giao thức LocalSend v2.1 (iOS/Android/macOS/Windows/Linux) hay QR Share trên trình duyệt điện thoại.
- **Không** ghi ảnh clipboard ra đĩa khi người dùng tắt `ClipboardPersistToDisk`.
- **Không** làm mờ ClearType hoặc gây khựng spring 120–165 Hz đã tối ưu ở [2026-12-26-smooth-vsync-animations-design.md](2026-12-26-smooth-vsync-animations-design.md).

## 3. Ràng buộc (Constraints)

- Bảo toàn toàn bộ ràng buộc của `2026-12-26-smooth-vsync-animations-design.md` (fixed-canvas `NotchWindow`, không gọi `SetWindowPos` trong từng frame spring, triple-buffered DirectComposition swapchain, cleanup `BitmapCache` tạm thời sau khi morph/reveal).
- Giữ nguyên schema lưu trữ hiện tại (`settings.json`, `history.json`, `agent-sessions.json`, `localsend-cert.dpapi`).
- Không tự ý kill tiến trình `FloatingIsland.exe` đang chạy trên máy người dùng trong quá trình kiểm thử/đo kiểm.
- Mọi bản phát hành hoàn chỉnh phải chạy `scripts/build-release.ps1` theo quy tắc trong `AGENTS.md`.

## 4. Các hướng tiếp cận đã cân nhắc (Approaches)

| Hướng | Mô tả | Đánh đổi | Quyết định |
|---|---|---|---|
| **Hướng 1 — Tối ưu sâu C# / .NET 8 + WPF** | Gỡ ASP.NET/Kestrel thay bằng `MiniHttpServer`, tối ưu Spectrum + Storyboards, chuyển polling sang event-driven/adaptive, lazy-load tab/recorder/thumbnail, tinh chỉnh GC. | Giữ nguyên 100% UI/UX & bộ test, rủi ro thấp, làm nhanh và đo được ngay. Có mức sàn vật lý của .NET + WPF (~30 MB). | **Đã chọn** |
| **Hướng 2 — Viết lại Native C++ (Win32 + DirectComposition + D2D + D3D11)** | Viết lại toàn bộ app + tái hiện 6 tab, Settings, LocalSend, Lyrics, Agents, IME tiếng Việt, OLE drag-drop. | Đạt sàn vật lý Windows (~10–25 MB Obsidian, ~25–45 MB Liquid Glass) nhưng khối lượng ~30.000+ dòng cực lớn, dễ hụt chuẩn UX tinh vi (đặc biệt IME tiếng Việt, layout, kéo-thả). | Loại |
| **Hướng 3 — Lộ trình 2 bước (Hướng 1 → Đo → Cân nhắc Hướng 2)** | Hoàn thành Hướng 1 trước, chỉ cân nhắc viết lại C++ nếu vẫn muốn ép dưới ngưỡng 30 MB. | An toàn nhưng kéo dài quyết định; hiện tại người dùng chốt thẳng Hướng 1. | Dự phòng tương lai |

*(Loại sớm Electron/WebView2 và Avalonia/WinUI 3 .NET vì mức RAM tương đương hoặc cao hơn WPF hiện tại.)*

## 5. Thiết kế chi tiết 5 trụ cột tối ưu

### Trụ cột 1 — Gỡ `Microsoft.AspNetCore.App` / Kestrel, thay bằng `MiniHttpServer` nội bộ (`FloatingIsland.Core`)

- Xóa `<FrameworkReference Include="Microsoft.AspNetCore.App" />` khỏi `src/FloatingIsland.Core/FloatingIsland.Core.csproj`.
- Thêm `MiniHttpServer` (namespace `FloatingIsland.Core.LocalSend.Http` hoặc `FloatingIsland.Core.Http`):
  - **Transport:** `TcpListener` (DualMode IPv4/IPv6; fallback IPv4 nếu OS/socket không hỗ trợ) + tùy chọn `SslStream` khi chạy HTTPS.
  - **TLS client certificate (cho LocalSend):** `SslServerAuthenticationOptions` với `ClientCertificateRequired = true` và `RemoteCertificateValidationCallback` luôn trả `true` (tương đương Kestrel `ClientCertificateMode.AllowCertificate` + `AllowAnyClientCertificate()`). Truyền `X509Certificate2?` (từ `SslStream.RemoteCertificate`) vào `MiniHttpContext` để `LocalSendServer` xác minh SHA-256 fingerprint giữ nguyên logic cũ.
    - *Lưu ý triển khai:* Một số client (như điện thoại Android/iOS hoặc trình duyệt) có thể gửi hoặc không gửi client cert; `AllowCertificate` không được từ chối kết nối TLS khi client không gửi cert. Chỉ đọc cert khi có, và `LocalSendServer` giữ nguyên `isTlsVerified` / `isTlsMismatch` như hiện tại.
  - **HTTP/1.1 Parser:**
    - Hỗ trợ `GET`, `POST`, `HEAD` (từ chối method khác bằng `405`).
    - Parse request-line, path, query string (URL-decode đầy đủ khóa & giá trị), headers case-insensitive.
    - Giới hạn kích thước header (`32 KB`), connection/header read timeout (ví dụ `15s`) để tránh slowloris/treo socket.
    - Body reader hỗ trợ:
      - `Content-Length` (stream đọc đúng số byte).
      - `Transfer-Encoding: chunked` (stream giải mã chunked trực tiếp, không nạp toàn bộ file lớn vào RAM).
      - `Expect: 100-continue`: gửi `HTTP/1.1 100 Continue\r\n\r\n` trước khi đọc body upload.
    - Hỗ trợ `Connection: close` mặc định (mỗi request/response rõ ràng, tránh giữ idle keep-alive socket/buffer thừa); tương thích đầy đủ với LocalSend client và trình duyệt di động.
    - Graceful shutdown qua `CancellationToken` + hủy các active connection task, giải phóng cổng ngay khi `StopAsync()`.
  - **Response Writer:**
    - Helper cho JSON (`System.Text.Json`), HTML/text UTF-8, empty status, và file/stream streaming dùng `ArrayPool<byte>.Shared` (`64 KB`).
    - Với `HEAD`: ghi đúng `Content-Length` và headers, **không** gửi body.
    - Hỗ trợ đầy đủ status codes đang dùng: `200`, `204`, `400`, `403`, `404`, `405`, `410`, `413`, `499`, `500`.
    - Giữ nguyên toàn bộ security headers của `QrShareService` (`X-Content-Type-Options`, `Cache-Control`, `Content-Disposition`, `Accept-Ranges`, v.v.).
  - **Di trú endpoint & test:**
    - `LocalSendServer.cs`: giữ nguyên 5 route `/api/localsend/v2/info`, `register`, `prepare-upload`, `upload`, `cancel` và toàn bộ logic trust/rate/part-file/Mark-of-the-Web.
    - `QrShareService.cs`: giữ nguyên 3 route `/q/{tok}`, `/q/{tok}/dl/{index}`, `/q/{tok}/zip`, ép port `0` (OS chọn port trống) và trả về `ActualPort` đã bind.
    - `FloatingIsland.Tests/LocalSend/LocalSendProtocolIntegrationTests.cs`: thay phần test stub Kestrel bằng `MiniHttpServer` để giữ nguyên toàn bộ độ phủ tích hợp.

### Trụ cột 2 — Tối ưu Audio Spectrum & WPF Layered Render

- **Visibility-gated WASAPI loopback (`NowTabViewModel` + `NotchWindow`):**
  - Thêm `SetSpectrumVisible(bool visible)` trên `NowTabViewModel`.
  - `NotchWindow` tính toán điều kiện thực tế có ít nhất 1 `SpectrumBars` đang hiển thị (cửa sổ `Visible`, không GameMode, không bị `AutoHidden`/`Hidden`, và trạng thái hiện tại thực sự show một trong các host chứa `SpectrumBars` — bao gồm `OuterSpectrumBars` trên full pill khi không bị che bởi lyric strip, satellite media spectrum, và cả `SpectrumBars` fallback khi không có lyrics trong `NowTabView.xaml`; bỏ qua preview tĩnh trong `SettingsWindow.xaml`).
  - `WasapiSpectrumService` chỉ chạy khi `_settings.EnableMusicSpectrum && _latestTrack.IsPlaying && _latestTrack.HasSession && _isSpectrumVisible`. Khi chuyển `false` → `Stop()` ngay lập tức; khi chuyển `true` → `Start()` ngay lập tức.
- **Throttle FFT & Coalesce Dispatcher (`WasapiSpectrumService`, `NowTabViewModel`):**
  - Trong `WasapiSpectrumService.OnDataAvailable`: vẫn nạp sample vào ring buffer đầy đủ, nhưng chỉ chạy FFT + phát `SpectrumUpdated` tối đa **~30 Hz** (`>= 33ms` theo `Stopwatch.GetTimestamp()`), tránh chạy ~100 lần/giây.
  - Tái sử dụng 2 mảng double-buffered hoặc copy chỉ khi thực sự emit ở ~30 Hz (thay vì `Clone()` 100 mảng/giây).
  - Trong `NowTabViewModel.OnSpectrumUpdated`: dùng cơ chế latest-frame coalescing (`Interlocked.Exchange` + 1 cờ pending `_spectrumDispatchPending`) để đảm bảo không bao giờ dồn nhiều `Dispatcher.BeginInvoke` nếu UI thread đang bận.
- **Tối ưu vẽ `SpectrumBars` (`SpectrumBars.cs`):**
  - **Giới hạn nhịp vẽ `OnRenderTick` tối đa `60 Hz`** (quyết định đã chốt của người dùng: đủ mượt cho mắt người, cắt hơn nửa số lần composite cửa sổ layered `720×490` trên màn 120–165 Hz; không ảnh hưởng spring morphing 120–165 Hz của đảo).
  - Bỏ qua `InvalidateVisual()` nếu không có thanh nào thay đổi độ cao quy đổi pixel `>= 0.25 px` **so với lần vẽ đã invalidate gần nhất (`lastRenderedLevels`)** (không so delta giữa 2 frame liên tiếp để đuôi thả chậm release tail không bị kẹt trước khi chạm `SettleEpsilon` `0.004f`) và màu không thay đổi.
  - Chỉ tạo frozen `SolidColorBrush` mới khi màu RGB thực sự khác màu hiện tại (đã có check `nextColor != cur`, đảm bảo tiếp tục tránh alloc thừa ở trạng thái tĩnh).
- **Storyboard quay màn hình (`NotchWindow.xaml`):**
  - Đặt `Timeline.DesiredFrameRate="30"` trên 4 `Storyboard` nhấp nháy chậm `0.75s` (`SatRecPulse`, `NotchUltraRecPulse`, `RecPulse`, `NotchFullRecPulse`) — vẫn mượt mắt hoàn toàn nhưng giảm một nửa số lần composite cửa sổ layered `720×490` trong lúc quay.

### Trụ cột 3 — Chuyển các vòng poll nền sang Event-Driven / Adaptive Cadence

- **`WindowStateDetector.cs`:**
  - Bổ sung WinEvent hooks: `EVENT_SYSTEM_MINIMIZESTART`, `EVENT_SYSTEM_MINIMIZEEND`, và `EVENT_OBJECT_LOCATIONCHANGE` (chỉ xử lý `idObject == OBJID_WINDOW && idChild == CHILDID_SELF` và throttle/debounce ~`80–100ms` để không bão event khi kéo cửa sổ).
  - Loại bỏ cấp phát `new StringBuilder(128)` mỗi lần duyệt cửa sổ trong `IsIgnoredShellWindow` — dùng buffer tái sử dụng (`[ThreadStatic] char[]` hoặc `stackalloc char[128]` với overload `GetClassNameW` nhận `char*`/`Span`).
  - Giãn `_pollTimer` dự phòng từ `250ms` → `2000ms` (chỉ đóng vai trò safety-net nếu một app không phát đủ WinEvent).
- **`NotchWindow._pointerTimer` (Adaptive):**
  - Giữ nguyên **`25ms` (40 Hz)** khi: đảo đang mở/hover/kéo-thả/popover pin mở/đang có animation/toast tương tác, **hoặc** con trỏ đang nằm trong vùng tiếp cận `dipY <= 140` DIP từ mép trên màn hình.
  - Giãn lên **`120ms` (~8 Hz)** khi: đảo ở trạng thái thu gọn (`AutoHidden`/`UltraThinStrip`/`FullPill` không hover) và `dipY > 140` DIP.
  - Lập tức chuyển lại `25ms` ngay ở tick đầu tiên `dipY <= 140` hoặc khi sự kiện `MouseEnter` / `DragEnter` / mở popover kích hoạt.
- **`NotchWindow._clockTimer` (Adaptive):**
  - Dùng `250ms` chỉ khi: `_settings.ShowClockSeconds == true`, **hoặc** Focus timer đang chạy, **hoặc** có Agent session active, **hoặc** có toast/system flyout đang đếm thời gian.
  - Các lúc còn lại (hiển thị `HH:mm` bình thường): giãn lên **`1000ms`**.
  - Gọi helper `SyncClockTimerInterval()` mỗi khi đổi trạng thái/settings liên quan để chuyển tức thì.
- **`App._updateToastFlushTimer`:**
  - Chỉ `Start()` khi `UpdateCoordinator` báo có pending toast (`PendingToastReady` / khi hoãn toast vì GameMode/Fullscreen/Expanded), và `Stop()` ngay sau khi flush xong.
- **`CameraPrivacyService.cs` & `MicPrivacyService.cs`:**
  - Dùng Win32 `RegNotifyChangeKeyValue` (bất đồng bộ trên event handle + `WaitHandle` / thread nền gọn) theo dõi thay đổi nhánh `ConsentStore\webcam` và `ConsentStore\microphone` trên cả `HKCU` & `HKLM`, kèm fallback reconcile chậm **`15s`**. (Tự bỏ qua an toàn nếu một hive không có quyền mở key, fallback về timer.)
  - `MicPrivacyService`: tái sử dụng **1 instance `MMDeviceEnumerator`** (tự dispose & tạo lại khi gặp `COMException` hoặc sự kiện đổi thiết bị mặc định) thay vì tạo/hủy 2 lần mỗi `1.5s`. Poll WASAPI capture sessions mỗi **`1.5s`** khi đang có mic hoạt động, giãn lên **`5s`** khi idle (vì bật mic mới thường đồng thời cập nhật Registry `ConsentStore` kích hoạt ngay qua `RegNotifyChangeKeyValue`).
- **`LiquidGlassHostController.cs` & `LiquidGlassRenderer.cs` (Adaptive Idle Timer):**
  - Giữ `_idleTimer` ở **`33ms`** (30 FPS) khi desktop phía sau còn phát sinh dirty rect (ví dụ video/scroll).
  - *Chi tiết kỹ thuật bắt buộc:* `LiquidGlassRenderer.RenderFrame` hiện trả về `false` cho cả trường hợp desktop tĩnh lẫn lỗi capture/ROI; cần tách rõ tín hiệu (ví dụ enum trạng thái kết quả frame hoặc property `LastFrameHadDirtyBackdrop`) để `LiquidGlassHostController` đếm chính xác `>= 500ms` desktop đứng yên hoàn toàn mà không nhầm với lỗi capture.
  - Sau **`>= 500ms`** liên tục desktop đứng yên hoàn toàn (không dirty rect, spring settled, luminance settled), giãn `_idleTimer` lên **`100ms`**.
  - Quay về `33ms` / `CompositionTarget.Rendering` ngay ở tick đầu tiên phát hiện dirty rect, hover, animation hoặc luminance thay đổi.

### Trụ cột 4 — Tối ưu RAM (Lazy Tabs, Clipboard, Lazy Recorder, GC Tuning)

- **Lazy-create 6 tab (`NotchWindow.xaml.cs`):**
  - Thay việc khởi tạo sẵn `_nowTabView`, `_fileTrayTabView`, `_localSendTabView`, `_clipboardTabView`, `_notesTabView`, `_captureTabView` trong constructor bằng `GetOrCreateTabView(NotchTabKind tab)`.
  - Tab được khởi tạo đúng lần đầu người dùng mở/chuyển đến tab đó và cache lại trong phiên để chuyển tab những lần sau vẫn tức thì (0 giật).
  - Gắn các event handler (`InternalDragStateChanged`, `PopupMenuStateChanged`) ngay trong hàm tạo; đảm bảo các thao tác gọi từ bên ngoài khi tab chưa mở (nếu có) vẫn an toàn.
  - Khi đóng `NotchWindow`, chỉ dọn những tab đã tạo.
- **Tối ưu ảnh Clipboard (`ClipboardHistoryStore.cs` & `ClipboardTabViewModel.cs`):**
  - *Ghi chú hiện trạng:* `SaveToDiskLocked()` đã ghi PNG xuống `images/<id>.png` và set `ImagePngBytes = null` + `ThumbnailPngBytes = null` khi `ClipboardPersistToDisk == true`.
  - Cải tiến còn thiếu:
    - Tránh `pngBytes.Clone()` dư thừa trong `AddImage()` khi sẽ lưu ra đĩa ngay trong cùng thao tác (chỉ clone nếu caller có thể mutate hoặc giữ RAM-only).
    - Trong `ClipboardTabViewModel`: trì hoãn decode thumbnail `BitmapImage` bằng cờ **`IsTabActive`** (quyết định đã chốt của người dùng) — không decode trong constructor lúc startup và không decode sớm trong `_store.ItemsChanged` khi tab Clipboard chưa mở; chỉ decode khi tab Clipboard được kích hoạt lần đầu / đang mở, đồng thời giải phóng tham chiếu `ImageSource` của item bị xóa/evict khỏi collection.
    - **Không** thay thế `<ScrollViewer><ItemsControl>` trong `ClipboardTabView.xaml` bằng container ảo hóa (virtualization) để bảo toàn 100% layout, cuộn và kéo-thả hiện có.
    - Giữ nguyên **100% RAM-only** khi `ClipboardPersistToDisk == false` (tuyệt đối không ghi ảnh ra đĩa).
- **Lazy `ScreenRecorderLibService` (`App.xaml.cs` / `FloatingIsland.Platform`):**
  - Tạo wrapper nhẹ `LazyScreenRecorderService : IScreenRecorderService` (hoặc khởi tạo `ScreenRecorderLibService` ở lần đầu gọi `StartAsync`) để startup không phải tạo đối tượng hay chạm vào dependency quay phim nếu người dùng chưa từng quay.
  - Forward đầy đủ `State`, `Elapsed`, events (`StateChanged`, `RecordingCompleted`, `RecordingFailed`, `RecordingWarning`), và `Dispose()` an toàn nếu chưa từng tạo instance.
- **Cấu hình `.NET 8` GC tiết kiệm RAM:**
  - Thiết lập trong `src/FloatingIsland.App/FloatingIsland.App.csproj` (và/hoặc `runtimeconfig.template.json` kèm kiểm tra output `FloatingIsland.runtimeconfig.json` sau publish):
    - `ServerGarbageCollection`: `false`
    - `ConcurrentGarbageCollection`: `true`
    - `RetainVMGarbageCollection`: `false`
    - `System.GC.ConserveMemory`: `9` (mức ưu tiên trả lại vùng nhớ trống mạnh nhất của .NET GC workstation)
  - Thu hồi có điều kiện (không dùng `EmptyWorkingSet`): gọi `GC.Collect(2, GCCollectionMode.Optimized, blocking: false)` tối đa 1 lần sau:
    - Đóng `SettingsWindow` (delay `~500ms` qua timer one-shot).
    - Đảo thu gọn & idle liên tục `>= 30s`, **chỉ khi** `GC.GetTotalMemory(forceFullCollection: false) > 25 MB`.

### Trụ cột 5 — Đo kiểm Baseline & Tiêu chuẩn nghiệm thu

- Thêm script đo read-only `scripts/measure-footprint.ps1` (không kill process, chỉ đọc counters cho PID chỉ định):
  - Thu thập: `Working Set - Private`, `Private Bytes`, `Working Set`, `CPU%` (lấy mẫu 5s), `GPU 3D%`, `Shared GPU MB`, `Threads`, `Handles`, `GC Heap MB` (nếu có counter).
- 4 kịch bản đo chuẩn (trước & sau):
  1. **Obsidian Idle (sau 30s thu gọn, không phát nhạc).**
  2. **Obsidian phát nhạc có Spectrum** (so sánh lúc thấy sóng nhạc vs lúc `AutoHidden`/không thấy sóng nhạc).
  3. **Sau khi mở đủ 6 tab + mở/đóng `SettingsWindow`, chờ 30s.**
  4. **Liquid Glass Idle & Active Morph.**
- **Kiểm thử bắt buộc (`dotnet test`):**
  - `MiniHttpServer`: GET/POST/HEAD, query string URL-decode, `Content-Length`, `Transfer-Encoding: chunked`, `Expect: 100-continue`, TLS với client cert hợp lệ / không gửi cert / cert sai fingerprint, header limit > 32 KB → `431`/`400`, timeout, cancel/stop giải phóng cổng, security headers.
  - Toàn bộ `LocalSendProtocolIntegrationTests` (đã di trú khỏi Kestrel) + `QrShareService` (HTML, single file, zip, HEAD, `410 Gone`, `403`).
  - Visibility-gated spectrum (`SetSpectrumVisible(false)` dừng capture; `true` bật lại) + throttle FFT ~30 Hz + coalesce + giới hạn vẽ `SpectrumBars` tối đa `60 Hz` và so delta từ `lastRenderedLevels`.
  - Adaptive intervals cho `_pointerTimer` (`25ms` vs `120ms` theo ngưỡng `140 DIP`), `_clockTimer` (`250ms` vs `1000ms`), `LiquidGlassHostController` (`33ms` vs `100ms`), `App._updateToastFlushTimer` (start/stop theo pending toast).
  - `WindowStateDetector` không cấp phát `StringBuilder` trên hot path và phản hồi đúng WinEvent minimize/restore/location change.
  - Lazy tab creation trong `NotchWindow` (chỉ tạo tab khi truy cập lần đầu, cache lại lần sau, không tạo thừa trong constructor).
  - `LazyScreenRecorderService` chưa tạo inner recorder cho tới khi `StartAsync`.
  - `ClipboardHistoryStore` giữ đúng RAM-only khi tắt `ClipboardPersistToDisk` và không giữ byte ảnh trong RAM khi đã persist ra đĩa; `ClipboardTabViewModel` không decode thumbnail khi `IsTabActive == false` và decode đầy đủ khi mở tab.

## 6. Quyết định đã chốt & Phần để lại cho Builder

### Quyết định người dùng đã chốt
- **Hướng tối ưu:** Hướng 1 — tối ưu sâu ngay trên C# / .NET 8 + WPF hiện tại.
- **Nhịp vẽ `SpectrumBars`:** giới hạn tối đa **60 Hz** (đủ mượt cho mắt người, cắt hơn nửa số lần composite trên màn 120–165 Hz).
- **Tải thumbnail tab `Clipboard`:** chỉ trì hoãn decode bằng cờ **`IsTabActive`** trên `ClipboardTabViewModel`; **không** chuyển `<ScrollViewer><ItemsControl>` sang virtualization để bảo toàn 100% layout/cuộn/kéo-thả.

### Quyết định mình tự chốt (để bạn kiểm tra khi đọc)
- Không dùng `EmptyWorkingSet` cưỡng bức (tránh giật page-fault).
- Cache mỗi tab sau lần mở đầu tiên trong phiên (cân bằng RAM lúc startup và độ mượt 0ms khi đổi tab lặp lại).
- Ngưỡng vùng tiếp cận `_pointerTimer` là `140 DIP` từ mép trên màn hình (`25ms` trong vùng, `120ms` ngoài vùng).
- `Connection: close` mặc định trong `MiniHttpServer` để đơn giản hóa lifecycle và không giữ buffer/socket idle (LocalSend client & trình duyệt đều hỗ trợ chuẩn HTTP/1.1 này).
- `System.GC.ConserveMemory = 9` và chỉ gọi `GC.Collect(2, Optimized, false)` khi managed heap > `25 MB`.
- Tách tín hiệu dirty-rect khỏi lỗi capture/ROI trong `LiquidGlassRenderer.RenderFrame` để bộ đếm idle `500ms` chính xác.
- Trong `SpectrumBars`, theo dõi delta pixel so với lần vẽ đã invalidate gần nhất (`lastRenderedLevels`) thay vì delta giữa 2 frame liên tiếp.
- Thứ tự triển khai từng trụ cột nhỏ kèm đo kiểm sau mỗi chặng để cô lập chính xác mức giảm tài nguyên và tránh hồi quy.

### Phần để lại cho Builder
- Thiết kế nội bộ class/helper của `MiniHttpServer` (`ChunkedReadStream`, `BoundedReadStream`, routing dictionary/regex đơn giản, pooling buffer).
- Cách gói native P/Invoke `RegNotifyChangeKeyValue` + `CreateEvent` / `RegisteredWaitHandle` hoặc thread nền dùng chung cho `CameraPrivacyService` và `MicPrivacyService`.
- Cách xác định chính xác `IsAnySpectrumHostVisible()` trong `NotchWindow` dựa trên các trigger XAML hiện có của `OuterSpectrumBars`, satellite media spectrum, và expanded Now tab spectrum.
- Cấu hình chi tiết `scripts/measure-footprint.ps1` (flag `-Pid`, `-Seconds`, `-Label`, xuất bảng markdown hoặc JSON).
