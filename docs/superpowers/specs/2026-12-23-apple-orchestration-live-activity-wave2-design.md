# FloatingIsland — Thiết kế Đợt 2: Điều phối trạng thái, Riêng tư mặc định, Live Activity 2 đầu & Pill vệ tinh

**Ngày:** 2026-12-23  
**Trạng thái:** Chờ duyệt (Pending Review)  
**Phạm vi:** Đợt 2 / 3 (State Orchestration, Privacy Masking, Standardized Live Activity & Floating Satellite Pill)

---

## 1. Mục tiêu, Lý do & Phạm vi Đợt 2 / 3

Tiếp nối lộ trình nâng cấp FloatingIsland theo ngôn ngữ thiết kế **Apple Dynamic Island + macOS HIG**:
- **Đợt 1 (đã hoàn thành):** Gỡ chú thích Capture, thanh tab không xê dịch (**Hướng A**), 3 chất liệu tối Apple (`Obsidian`, `Midnight Glass`, `Adaptive Tint`), hiển thị Agent yên tĩnh + mở rộng hook Claude Code, và làm lại 5 tab (`Now`, `LocalSend`, `Clipboard`, `File Tray`, `Notes`). Xem [2026-12-23-apple-core-ui-wave1-design.md](file:///G:/FloatingIsland/docs/superpowers/specs/2026-12-23-apple-core-ui-wave1-design.md).
- **Đợt 2 (tài liệu này):**
  1. **Lớp điều phối trạng thái & Riêng tư mặc định:** `IslandOrchestrator` khóa bảo vệ tương tác/kéo thả, hàng đợi chen ngang tự khôi phục đúng trạng thái trước, `PrivacyMaskFormatter` che preview mặc định (**Mức A**), và siết các ca đa màn hình / mixed-DPI / fullscreen đúng màn hình đích.
  2. **Live Activity 2 đầu đảo chuẩn hóa + Phát hiện Camera & Cuộc họp:** `CameraPrivacyService` (`ConsentStore\webcam`), `MeetingDetector`, mô hình 3 slot thống nhất (`[Icon chủ thể trái] — [Nội dung chính giữa] — [Trạng thái phải]`).
  3. **Chế độ tập trung (Focus Timer) + Pill vệ tinh đa năng trên cùng canvas:** `FocusTimerService`, tab `Now` mở rộng 3 mục (`Lyrics | Agent | Focus`), và `SatelliteContainer` dạng pill nổi 4 góc tách bên cạnh đảo chính (**Hướng 2 + Phương án 1**).
- **Đợt 3 (ngoài phạm vi):** LAN tin cậy (phát hiện hồ sơ mạng Public vs Private Wi-Fi & cảnh báo chặt, không tự mở file), kéo thả / mã QR chia sẻ nhanh sang điện thoại, và thông báo Windows theo từng app (đánh giá MSIX / Sparse Package cho WinRT `UserNotificationListener`).

---

## 2. Mục tiêu, Phi mục tiêu, Chống mục tiêu & Ràng buộc

### Mục tiêu (Goals)
- Điều phối ưu tiên chặt chẽ: thao tác người dùng đang làm (`Expanded`, `DropToSend`) **không bao giờ bị giật mất** bởi thông báo thường hay yêu cầu nhận file đến; chen ngang ngắn (`SystemFlyout`, `TransientToast`) tự khôi phục đúng trạng thái trước đó.
- Che nội dung nhạy cảm mặc định khi chia sẻ màn hình (**[User Decision: Mức A]**): toast copy & thông báo đến mặc định ẩn chi tiết chữ/tên file (có nút `Show` khi cần); tab Clipboard giữ đọc được ngay kèm nút mắt **`Mask`** trên thanh công cụ.
- Phát hiện **Camera** (`ConsentStore\webcam`) và **Cuộc họp** (Zoom, Teams, Discord, Zalo, Webex, Slack, Skype, WhatsApp, Telegram) và chuẩn hóa mọi Live Activity về cùng khuôn 2 đầu.
- Bộ đếm **Focus** nằm trong tab `Now` (`Lyrics | Agent | Focus`) luôn hiển thị trên **pill vệ tinh nổi**; khi không bật Focus mà có ≥ 2 hoạt động dài hạn chạy song song thì hoạt động thứ 2 tự tách sang pill vệ tinh (**[User Decision: Hướng 2]**).
- Chống ẩn nhầm khi game/video fullscreen chạy ở màn hình khác; căn lại tọa độ chuẩn xác khi đổi màn hình / mixed-DPI (`Win+P`, `WM_DPICHANGED`).

### Phi mục tiêu (Non-Goals)
- Không triển khai các tính năng Đợt 3 trong tài liệu này.
- Không refactor/tách lớn `NotchWindow` (người dùng đã yêu cầu ưu tiên hoàn thiện `v2.0.0` trước, tách module để sau khi phát hành).
- Không tạo cửa sổ `SatelliteWindow` WPF độc lập (đã loại Phương án 2).

### Chống mục tiêu (Anti-Goals)
- Toast, flyout hệ thống, hoặc yêu cầu LocalSend đến cướp focus hoặc thu gọn `Expanded` / `DropToSend` khi người dùng đang thao tác.
- Pill vệ tinh dính mép trên màn hình kiểu tai thỏ Notch — vệ tinh **bắt buộc** luôn là pill nổi bo tròn 4 góc có khoảng hở mép trên (`8 DIP` ở `FullPill`, `6 DIP` ở `UltraThinStrip`), kể cả khi `AppSettings.IslandShape == IslandShape.Notch`.
- Copy toast hoặc thông báo nhận file/chữ LocalSend làm lộ nội dung văn bản hoặc tên tệp chính xác mặc định.
- Đảo chính bị xê dịch ngang khi pill vệ tinh xuất hiện hoặc biến mất (*zero horizontal shift* cho đảo chính).
- Lệch frame, nhấp nháy Z-order hoặc lệch DPI giữa đảo chính và pill vệ tinh.
- Làm gãy 230 unit test hiện có, luồng OLE drag-drop, LocalSend v2, hoặc giao diện/theme Đợt 1.

### Ràng buộc kỹ thuật (Constraints)
- Nền tảng: WPF `.NET 8` (`net8.0-windows10.0.19041.0`).
- `FloatingIsland.Tests` chỉ tham chiếu `FloatingIsland.Core` và `FloatingIsland.Platform` (không tham chiếu `FloatingIsland.App`) — toàn bộ logic điều phối, phân bổ 2 đảo, Focus timer, nhận diện cuộc họp, che preview, toán tọa độ vệ tinh và hit-testing **phải** nằm trong `Core` kèm unit test.
- Canvas `NotchWindow` giữ cố định `700 × 460 DIP` (`FixedCanvasWidth = 700.0`, `FixedCanvasHeight = 460.0`); tuyệt đối không animate `Window.Width/Height` hay gọi `SetWindowPos` trong từng frame lò xo.
- Giữ microcopy tiếng Anh gọn kiểu Apple trên Đảo chính / pill / vệ tinh / toast / các tab; giữ `SettingsWindow` tiếng Việt (trừ nhãn kỹ thuật / preset tên riêng).

---

## 3. Các hướng tiếp cận đã cân nhắc (Approaches)

### Phương án 1 — Pill vệ tinh cùng canvas với `NotchWindow` + Bộ điều phối thuần trong `Core` *(**[User Decision: Đã chọn]**)*
- **Mô tả:** Đặt các module thuần có thể unit-test vào `FloatingIsland.Core` (`IslandOrchestrator`, `PrivacyMaskFormatter`, `FocusTimerService`, `MeetingDetector`, `LiveActivityModels`, `LiveActivityArbitrator`) và `CameraPrivacyService` vào `FloatingIsland.Platform`. Vẽ pill vệ tinh bằng `NotchChrome` thứ 2 (`SatelliteContainer`, `Shape="Pill"`) nằm ngay trong canvas `700 × 460` của `NotchWindow`, chạy chung `SpringAnimator` và mở rộng hit-test ở `IslandPointerTracker`.
- **Ưu điểm:** Lò xo đảo chính ↔ vệ tinh khóa chặt từng khung hình; không race Z-order / DPI giữa 2 cửa sổ; tự động hưởng chung `WindowAffinityHelper` (ẩn khỏi quay màn hình); tuân thủ quyết định chưa tách lớn `NotchWindow` trước `v2.0.0`.
- **Đánh đổi:** Pill vệ tinh ẩn mượt khi đảo chính đang mở rộng `Expanded` (`620 DIP`).

### Phương án 2 — Cửa sổ WPF thứ 2 độc lập (`SatelliteWindow`) *(Đã loại)*
- **Mô tả:** Tạo thêm một cửa sổ `Window` trong suốt `Topmost` riêng, định vị cạnh `NotchWindow` bằng `SetWindowPos`.
- **Lý do loại:** Dễ lệch 1–2 frame khi đảo chính co giãn; phức tạp khi đổi màn hình / mixed-DPI / `Win+P`; phải nhân đôi xử lý `WS_EX_TOOLWINDOW`, `WM_NCHITTEST` và `WindowAffinityHelper`.

---

## 4. Đặc tả thiết kế chi tiết

*(Chú thích: **[User Decision]** là quyết định đã chốt trực tiếp với người dùng; **[Designer Call]** là lựa chọn kỹ thuật/thẩm mỹ do người thiết kế quyết định để giữ nhất quán Apple HIG.)*

### 4.1. Lớp điều phối trạng thái (`IslandOrchestrator`) & Hàng đợi chen ngang (`FloatingIsland.Core/Notch/`)
- Tạo `IslandOrchestrator` bọc quanh `NotchStateMachine` và `OuterPillModeResolver` (giữ nguyên toàn bộ API cũ của `NotchStateMachine` / `OuterPillModeResolver` để bảo toàn unit test Đợt 1; `NotchViewModel` chuyển sang chạy qua pipeline của `IslandOrchestrator`).
- **Thứ tự ưu tiên nghiêm ngặt:**
  1. **`Hidden`:** Bật Game Mode thủ công (`IsGameModeManual`) **hoặc** Fullscreen độc quyền trên đúng màn hình đích (`IsExclusiveFullscreen && HideOnExclusiveFullscreen`). Tự động xóa/chặn toast & flyout và ẩn cả Đảo chính lẫn Pill vệ tinh.
  2. **Khóa thao tác người dùng đang làm (Interaction Lock):**
     - `DropToSend` (`IsDragOverDropZone && !IsWindowMovingOrResizing`) — ưu tiên tương tác cao nhất.
     - `Expanded` khi đang tương tác (`IsPinnedOpen || IsPointerInsideNotch || IsUserInteracting` — `IsUserInteracting` bao phủ lúc đang gõ trong ô nhập Notes/Clipboard/LocalSend, đang mở `ContextMenu`, hoặc đang kéo thả trong tab).
     - **Trì hoãn thông báo quyết định khi đang khóa (`[Designer Call]`):** Nếu `HasIncomingApproval` hoặc `HasCaptureResult` phát sinh khi `CurrentState` đang là `Expanded` hoặc `DropToSend`, `IslandOrchestrator` **giữ nguyên khóa**, không cướp đảo, và bật cờ `HasDeferredIncomingApproval = true` (hoặc `HasDeferredCaptureResult = true`).
     - Trên thanh trên cùng của `ExpandedView` (cạnh `BtnSettings`), hiển thị một pill nhỏ bấm được: vàng amber `● Incoming` (khi có yêu cầu nhận file chờ) hoặc xanh dương `● Saved` (khi có kết quả quay/chụp chờ). Bấm vào sẽ gỡ pin `Expanded` và chuyển thẳng sang `IncomingApproval` / `CaptureResult`.
     - Khi người dùng tự đóng/thu `Expanded` (hoặc thả xong file), `IslandOrchestrator` tự động đẩy `IncomingApproval` (hoặc `CaptureResult`) lên ở lần đánh giá kế tiếp.
     - **Xử lý timeout khi đang trì hoãn (`[Designer Call]`):** Tạm dừng bộ đếm tự đóng `8s` của `CaptureResult` trong suốt thời gian bị trì hoãn để không làm mất thẻ kết quả quay/chụp. Với `IncomingApproval` (sender LAN giữ timeout `60s` ở phía gửi), nếu quá hạn trước khi người dùng mở xem thì xóa pill `● Incoming` và xếp toast ngắn `"Missed transfer"` để báo khi đóng `Expanded`.
  3. **Quyết định cần xác nhận (khi không bị khóa tương tác):** `IncomingApproval`, tiếp theo là `CaptureResult`.
  4. **Chen ngang ngắn (`TransientInterruptStack` — `[Designer Call]`):**
     - `SystemFlyout` (Volume/Brightness, mặc định `1500ms`) ưu tiên cao hơn `TransientToast` (`2500ms–6000ms`).
     - Nếu `SystemFlyout` xuất hiện đúng lúc một toast **có hành động hoặc có thể đóng** (actionable/dismissible, ví dụ `"Approval needed"` hoặc `"Update"`) đang chạy, tạm dừng bộ đếm `ToastCountdownTimer` và giữ nguyên toast đó; khi flyout hết hạn, toast tiếp tục hiện lại phần thời gian còn lại. Toast copy thường tự hết hạn hoặc bị thay thế gọn.
     - Khi toàn bộ chen ngang kết thúc, khôi phục chính xác trạng thái nghỉ trước đó (`FullPill`, `UltraThinStrip`, hoặc `AutoHidden` theo `DisplayMode` + `HasMaximizedWindow`) cùng Live Activity nền trước đó.
  5. **Live Activity nền dài hạn & Hành vi khi cửa sổ phóng to (**[User Decision]**):** Phân bổ cho Đảo chính và Pill vệ tinh theo §4.6. `Meeting` và `CameraMic` **không** ép `FullPill` đè lên cửa sổ phóng to:
     - Ở **`AutoSlim` (`UltraThinStrip`, `24px`):** Đảo chính giữ gọn dải mỏng `24px` (không che thanh tab trình duyệt); khi Focus đang `Idle`, `Meeting` hoặc `CameraMic` tự tách sang Pill vệ tinh nổi `24px` ngay bên cạnh. Nếu Focus đang chiếm Pill vệ tinh `24px`, `CameraMic` / `Meeting` thu về chấm màu gọn ở đuôi dải chính `24px`.
     - Ở **`MakeRoom` (`AutoHidden`):** Cả Đảo chính lẫn Pill vệ tinh đều trượt ẩn sạch sẽ.

### 4.2. Che nội dung riêng tư mặc định (`PrivacyMaskFormatter` — **[User Decision: Mức A]**)
- Thêm thuộc tính `public bool MaskSensitivePreviewsByDefault { get; set; } = true;` trong `AppSettings` (mặc định an toàn `true` khi đọc file JSON cũ).
- Tạo `FloatingIsland.Core/Notch/PrivacyMaskFormatter.cs` (pure C#, có unit test):
  - **Toast copy clipboard (`FormatClipboardToast`):**
    - Khi `maskByDefault == true`:
      - Văn bản → `Title: "Copied"`, `Subtitle: "Text"` (không lộ đoạn chữ, không lộ số ký tự).
      - Ảnh → `Title: "Copied"`, `Subtitle: "Image"` (không lộ độ phân giải / nguồn).
      - Tệp → `Title: "Copied"`, `Subtitle: count == 1 ? "1 file" : $"{count} files"` (không lộ tên tệp).
    - Khi `maskByDefault == false`: giữ mô tả chi tiết (`"Text · N chars"`, `"Image · W × H"`, tên tệp hoặc `"{N} files"`).
  - **Xem trước LocalSend đến (`FormatIncomingSummary` + `IncomingPopupViewModel`):**
    - Thêm `IsPreviewRevealed` (reset về `false` ở đầu mỗi lần gọi `PromptAsync`), `IsPreviewMasked` (`_settings.MaskSensitivePreviewsByDefault && !IsPreviewRevealed`), và `ToggleRevealPreviewCommand`.
    - Khi `IsPreviewMasked == true`:
      - Nhận văn bản: `SummaryTitle = "Incoming text"`, `SummarySubtitle = "{SenderAlias} · LAN"`, khung preview hiện chữ mờ `"Preview hidden"` kèm pill nhỏ **`Show`** (đổi thành **`Hide`** khi đang mở xem).
      - Nhận tệp: `SummaryTitle = count == 1 ? "1 file incoming" : $"{count} files incoming"`, `SummarySubtitle = "{SenderAlias} · {Size}"`, kèm nút **`Show`** để xem tên tệp thật trước khi bấm `Accept`.
    - Giữ nguyên bất biến bảo mật: **không bao giờ** tự động mở tệp nhận được.
  - **Toast gửi đi LocalSend (`FormatOutgoingSentToast` — `[Designer Call]`):** Khi `maskByDefault == true`, toast `"Sent"` sau khi gửi file thành công cũng che tên tệp (`"1 file → {peer.Alias}"` hoặc `"{count} files → {peer.Alias}"`) để đồng nhất an toàn khi chia sẻ màn hình.
  - **Nút gạt nhanh trong tab Clipboard (`ClipboardTabViewModel` + `ClipboardTabView.xaml`):**
    - Thêm `[ObservableProperty] private bool _isPrivacyMasked;` (mặc định `false` đúng **Mức A** — mở tab Clipboard ra là đọc được ngay) và `TogglePrivacyMaskCommand`.
    - Thêm nút icon mắt (`IconEye` / `IconEyeOff`) trên thanh công cụ `ClipboardTabView` cạnh nút Pause và Clear (`ToolTip="Mask previews"` / `"Show previews"`, nền nhấn nhẹ khi đang bật).
    - Khi `IsPrivacyMasked == true`: dòng text hiển thị `"••••••••••••"` (giữ nguyên thời gian & app nguồn); thumbnail ảnh phủ thẻ mờ đặc có `IconLock` (`14×14`) chính giữa; các thao tác Copy / Pin / menu chuột phải vẫn hoạt động bình thường.

### 4.3. Đa màn hình, Mixed-DPI & Fullscreen đúng màn hình đích
- **`WindowStateDetector.DetectExclusiveFullscreen(MonitorBounds targetMonitor)`:**
  - Sửa lỗi ẩn nhầm trên máy đa màn hình: khi `SHQueryUserNotificationState` trả về `QUNS_RUNNING_D3D_FULL_SCREEN`, kiểm tra thêm `GetForegroundWindow()` có giao cắt với `targetMonitor.Bounds` hay không (khi foreground hợp lệ và không phải shell/overlay). Nhờ đó game/video fullscreen trên Màn hình 1 sẽ không làm ẩn đảo đặt trên Màn hình 2.
- **Mixed-DPI & `Win+P`:**
  - Trong `NotchWindow.PositionFixedCanvasOnMonitor`: đọc lại màn hình mục tiêu qua `MonitorInfoHelper.GetMonitorOrPrimary(_settings.SelectedMonitorDeviceName)` + `VisualTreeHelper.GetDpi(this)` sau khi di chuyển.
  - Sau `SystemEvents.DisplaySettingsChanged`, chạy 2 nhịp settle (`250ms` và `600ms`) để khi rút/cắm màn hình hoặc đổi tỉ lệ DPI (`100% ↔ 150%`) cả Đảo chính lẫn Pill vệ tinh đều căn giữa chính xác.

### 4.4. Live Activity 2 đầu đảo chuẩn hóa + Camera & Cuộc họp (`Core` & `Platform`)
- **`CameraPrivacyService` (`FloatingIsland.Platform/SystemFlyouts/CameraPrivacyService.cs`):**
  - Quét `HKCU` & `HKLM` `SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam` mỗi `1500ms` (tái sử dụng logic kiểm tra `LastUsedTimeStart` / `LastUsedTimeStop` giống `MicPrivacyService`, cho phép inject `Func<List<string>>` để test).
  - Cung cấp `IsCameraInUse`, `ActiveCameraApps` (`IReadOnlyList<string>`), `ActiveAppsSummary`, `StateChanged`, và `SetPollingActive(bool)` (tạm dừng khi bật Game Mode hoặc `AppSettings.EnableCameraPrivacyIndicator == false`).
- **`MeetingDetector` (`FloatingIsland.Core/SystemFlyouts/MeetingDetector.cs`):**
  - Bộ phân loại thuần nhận `(IReadOnlyList<string> activeMicApps, IReadOnlyList<string> activeCameraApps)` → trả về `MeetingDetectionResult(bool IsInMeeting, string AppDisplayName, bool HasMic, bool HasCamera)`.
  - **Quy tắc kích hoạt (**[User Decision: 1A]**):** `IsInMeeting == true` khi **Mic hoặc Camera** (`HasMic || HasCamera`) hoạt động trong tiến trình gọi/họp thuộc danh sách (bắt được cả cuộc gọi thoại như Discord voice, Zalo audio).
  - **Độc lập công tắc cài đặt (**[User Decision: 1A]**):** `EnableMicPrivacyIndicator` lọc đầu vào micro, `EnableCameraPrivacyIndicator` lọc đầu vào camera; `MeetingDetector` vẫn nhận diện bình thường trên cảm biến còn bật (tắt cả hai mới ngừng nhận diện cuộc họp).
  - Bảng tiến trình cuộc họp (so khớp không phân biệt hoa thường, bỏ đuôi `.exe`): `Zoom` → `"Zoom"`, `ms-teams` / `Teams` → `"Teams"`, `Discord` → `"Discord"`, `Zalo` → `"Zalo"`, `CiscoCollabHost` / `Webex` → `"Webex"`, `Slack` → `"Slack"`, `Skype` → `"Skype"`, `WhatsApp` → `"WhatsApp"`, `Telegram` → `"Telegram"`. Loại trừ rõ công cụ quay màn hình (`obs64`, `FloatingIsland`).
  - Lưu thời điểm bắt đầu cuộc họp (UTC) để hiển thị thời lượng gọi (`MM:ss`) trên pill.
- **Khuôn 2 đầu đảo chuẩn hóa (`FloatingIsland.Core/Notch/LiveActivityModels.cs`):**
  - Mọi Live Activity thu gọn tuân theo 3 slot thống nhất:
    - **Đầu trái (Leading):** Chủ thể (`MediaArt`, `AgentLogo`, `RecordingDot`, **chấm màu quyền riêng tư kiểu iPhone** cho `Meeting` / `CameraMic`, `FocusTimerIcon`, `TransferIcon`).
    - **Giữa (Center):** Nội dung chính 1 dòng ngắn gọn (cắt `…`).
    - **Đầu phải (Trailing):** Trạng thái sống (`SpectrumBars`, `ElapsedTime`, `ReviewBadge`, `ProgressPercent`, `CountdownTime`).
  - **Hiển thị `CameraMic` & `Meeting` bằng chấm màu kiểu iPhone (**[User Decision]**):** **Không** dùng icon mic/camera trên pill thu gọn; chỉ dùng chấm tròn `6×6` sạch mắt:
    - Camera đang bật: xanh lá **`#22C55E`**.
    - Mic đang bật: cam/amber **`#F59E0B`** (chuyển xám mờ **`#6B7280`** khi đang tắt tiếng micro; bấm trực tiếp vào pill/chấm vẫn bật/tắt mute micro mặc định).
    - `CameraMic` trên Đảo chính (`FullPill`): `[●]` (hoặc `[● ●]` khi mở cả 2) + nhãn gọn (tên app / `"Camera"` / `"Microphone"`).
    - `Meeting` trên Đảo chính (`FullPill`): `[●]` (xanh lá nếu có camera, cam nếu chỉ mic, xám nếu mute) + tên app (`"Zoom"`, `"Teams"`, `"Discord"`, …) + thời lượng gọi tabular `MM:ss`.
  - Mở rộng `OuterPillMode`: thêm `Meeting` và `CameraMic` (giữ nguyên toàn bộ giá trị enum cũ và thêm tham số tùy chọn có giá trị mặc định vào `OuterPillModeResolver.Resolve` để không phá test cũ).
  - **Không trùng chấm màu (`[Designer Call]`):** Ẩn chấm mic độc lập ở đuôi `FullPillView` bất cứ khi nào Đảo chính **hoặc** Pill vệ tinh đã đang hiển thị `Meeting` hoặc `CameraMic` (vẫn giữ chấm màu khi cả 2 pill đang bận việc khác như `Media` + `Focus`, hoặc trên `UltraThinStrip` khi Focus đang chiếm vệ tinh).

### 4.5. Focus Timer (`FocusTimerService`) & Tab `Now` 3 mục (`Lyrics | Agent | Focus`)
- **`FocusTimerService` (`FloatingIsland.Core/Focus/FocusTimerService.cs`):**
  - Bộ đếm ngược thuần trong `Core`, cho phép inject `Func<DateTimeOffset>` để unit test xác định.
  - Trạng thái: `FocusTimerStatus { Idle, Running, Paused, Completed }`.
  - Mức chọn nhanh: `15`, `25` (mặc định, lưu ở `AppSettings.FocusDefaultMinutes`), `45` phút; khoảng hợp lệ `1..180` phút.
  - API: `Start(TimeSpan duration)`, `Pause()`, `Resume()`, `Reset()`, `AddMinutes(int delta)` (kẹp `1..180m`), `Tick(DateTimeOffset now)`.
  - Định dạng số thẳng hàng (tabular): `MM:ss` (hoặc `H:MM:ss` khi ≥ 60 phút).
  - Khi về `00:00`: chuyển `Completed` → phát `SessionCompleted` → Đảo chính hiện toast xác nhận yên tĩnh (`"Focus complete"`, `"{N}m session done"`, icon `"Check"`, `4000ms`), rồi tự chuyển `Completed → Idle` sau khi toast kết thúc hoặc được người dùng đóng.
- **`NowTabView.xaml` & `NowTabViewModel.cs`:**
  - Thay `bool ShowAiInRightColumn` bằng `NowRightPaneKind { Lyrics, Agent, Focus }` (có thể giữ property tương thích tính toán nếu XAML/caller cần).
  - Bộ chuyển 3 mục dạng pill gọn ở đầu cột phải: `Lyrics | Agent | Focus`.
    - Mục `Agent` chỉ hiện chấm vàng + `· Review` khi `HasWaitingApprovalAgent == true`.
    - Mục `Focus` chỉ hiện chấm indigo `6×6` (`#6366F1`) khi Focus đang `Running` hoặc `Paused`.
  - **Giao diện Focus** (`[Designer Call]` — tái sử dụng chung `DataTemplate` cho cả khi có và không có nhạc):
    - *Khi `HasMedia == true`:* giữ bố cục 2 cột với bộ chuyển `Lyrics | Agent | Focus` ở đầu cột phải.
    - *Khi `HasMedia == false`:* giữ bố cục **1 cột** hiện tại và đặt bộ chuyển gọn `Agents | Focus` ngay trên tiêu đề thẻ chính (nếu `NowRightPaneKind` đang nhớ `Lyrics` thì vẫn hiển thị `Agents` mà không ghi đè lựa chọn `Lyrics` khi nhạc phát lại).
    - *`Idle`:* 3 chip chọn nhanh (`15m`, `25m`, `45m`), số đếm lớn tabular (`25:00`) kèm nút `−5` / `+5`, và pill trắng Apple chính **`Start Focus`**.
    - *`Running` / `Paused`:* số đếm ngược lớn tabular (`24:59`), dòng trạng thái (`Focusing` / `Paused`), hàng nút gọn **`Pause` / `Resume`**, **`+5m`**, **`Reset`**.

### 4.6. Phân bổ 2 hoạt động & Pill vệ tinh nổi trên cùng canvas (**[User Decision: Hướng 2 + Phương án 1]**)
- **`LiveActivityArbitrator` (`FloatingIsland.Core/Notch/LiveActivityArbitrator.cs`):**
  - Resolver thuần trả về `DualIslandPlan(OuterPillMode MainMode, SatelliteActivityKind SatelliteKind)`.
  - `SatelliteActivityKind`: `{ None, FocusTimer, Recording, AgentWaitingApproval, Media, Meeting, AgentWorking, ActiveTransfer, CameraMic }`.
  - **Quy tắc 1 (Focus luôn ở Pill vệ tinh — `[User Decision]`):** Khi Focus đang `Running` hoặc `Paused`, `SatelliteKind = FocusTimer` (Focus **không bao giờ** nằm trong Đảo chính). Đảo chính chạy độc lập thứ tự ưu tiên đầy đủ (`SystemFlyout > TransientToast > Recording > AgentWaitingApproval > Media > Meeting > AgentWorking > ActiveTransfer > CameraMic > Clock`).
  - **Quy tắc 2 (Tự tách 2 Live Activity khi Focus `Idle` — `[User Decision: Hướng 2]`):** Thu thập các hoạt động nền dài hạn theo thứ tự ưu tiên:
    1. `Recording`
    2. `AgentWaitingApproval`
    3. `Media`
    4. `Meeting`
    5. `AgentWorking`
    6. `ActiveTransfer`
    7. `CameraMic`
    - Ở trạng thái `FullPill`, khi có **≥ 2** hoạt động dài hạn: Đảo chính nhận #1 (trừ lúc đang bị `SystemFlyout` / `TransientToast` tạm phủ), Pill vệ tinh nhận #2 (giữ ổn định không nhấp nháy khi Đảo chính hiện toast/flyout ngắn).
    - Ở trạng thái **`AutoSlim` (`UltraThinStrip`, `24px` — `[User Decision]`):** khi Focus đang `Idle` và có `Meeting` hoặc `CameraMic` hoạt động (kể cả khi đó là tín hiệu nền duy nhất), Đảo chính giữ gọn dải mỏng `24px` và **tự tách `Meeting` / `CameraMic` sang Pill vệ tinh `24px`** bên cạnh (`╭ 13:56 ╮  ╭ ● 12:04 ╮` hoặc `╭ 13:56 ╮  ╭ ● ╮`). Khi Focus đang chiếm Pill vệ tinh `24px`, `CameraMic` / `Meeting` thu về chấm màu ở đuôi dải chính `24px`.
    - Ở các trường hợp còn lại (chỉ có 0–1 hoạt động dài hạn ở `FullPill` và Focus đang `Idle`): `SatelliteKind = None` (ẩn vệ tinh).
- **Hình học & Bảo đảm luôn nổi dạng pill (`NotchWindow.xaml` + `PillLayoutMath.cs`):**
  - `SatelliteContainer` đặt trong `RootGrid` của `NotchWindow` (`700 × 460`), căn `Left`/`Top` qua `TranslateTransform(X = _curSatX, Y = _curSatY)`.
  - Gồm `SatelliteShadowLayer` (`NotchChrome Shape="Pill"`, `Fill="{DynamicResource ShadowLayerFillBrush}"`) + `SatelliteChrome` (`NotchChrome Shape="Pill"`, `Fill="{DynamicResource NotchBgBrush}"`, `BorderBrush="{DynamicResource ShellRimBrush}"`) + `SatelliteContentHost`.
  - **Luôn nổi bo 4 góc (`[User Decision]`):** Khóa cứng `Shape="Pill"`, không bao giờ đổi sang `Notch`.
    - Ở `FullPill`: `Height = 36 DIP`, `CornerRadius = 18 DIP`, `TopOffset = 8.0 DIP`.
    - Ở `UltraThinStrip` (`[Designer Call]`): `Height = 24 DIP`, `CornerRadius = 12 DIP`, `TopOffset = 6.0 DIP` (vẫn nổi có khe hở mép trên).
    - Ở `Hidden`, `AutoHidden`, `Expanded`, `DropToSend`, `IncomingApproval`, `CaptureResult`: vệ tinh mờ dần mượt (`SatOpacity → 0`, `IsHitTestVisible = false`).
  - **Neo ngang & Không đẩy Đảo chính (`PillLayoutMath.ComputeSatelliteRect`):**
    - Đảo chính luôn căn giữa `CanvasWidth / 2.0 = 350.0` (không dịch trái khi vệ tinh xuất hiện).
    - Vị trí đích X của vệ tinh: `MainRight + 10.0` (khe `10.0 DIP`), kẹp phải `SatelliteRight <= FixedCanvasWidth - 16.0` (`684.0 DIP`).
    - **Chống tràn khi toast rộng (`[Designer Call]`):** Khi `MainRight + 10.0 + SatelliteWidth > 684.0 DIP` (ví dụ toast có nút `×` dài `396–440 DIP` ở dáng Notch), tạm ẩn mượt Pill vệ tinh (`SatOpacity → 0`, `IsHitTestVisible = false`) trong lúc toast rộng đang hiện rồi tự bung lại ngay khi toast kết thúc — tuyệt đối không chồng lấp, không đẩy Đảo chính và không cắt chữ toast.
    - Bề rộng vệ tinh dự kiến (`[Designer Call]` / **[User Decision]** cho chấm màu `Meeting` & `CameraMic`):
      - `FocusTimer`: `96–112 DIP` (`[Icon Timer] 24:59`, chuyển màu amber/muted khi tạm dừng).
      - `AgentWorking`: `96–116 DIP` (`[Logo Agent 16×16] 02:15`).
      - `AgentWaitingApproval`: `96–108 DIP` (`[Logo Agent 16×16] ● Review`).
      - `Media`: `76 DIP` (`[AlbumArt 20×20] [Spectrum 20×12]`).
      - `Meeting`: `76–92 DIP` (`[● 12:04]` — không icon, chỉ chấm màu + thời lượng gọi; hỗ trợ cả cao `36px` và `AutoSlim 24px`).
      - `CameraMic`: không icon, chỉ chấm màu — **1 chấm** tròn `36×36` (`CornerRadius="18"`) / `24×24` (`CornerRadius="12"`) khi `AutoSlim`; **2 chấm** (`[● ●]`) rộng `48×36` / `40×24` khi `AutoSlim`.
      - `Recording`: `88–104 DIP` (chấm đỏ nhịp + `MM:ss`).
      - `ActiveTransfer`: `76–88 DIP` (`[Icon Send] 64%`).
    - Kênh lò xo trên `SpringAnimator`: `SatX`, `SatWidth`, `SatHeight`, `SatTop`, `SatOpacity`. Khi xuất hiện từ trạng thái ẩn, đặt khởi đầu `SatX = MainRight - 20.0` rồi bung lò xo ra `MainRight + 10.0` cùng `SatOpacity 0 → 1` (hiệu ứng tách giọt kiểu Dynamic Island).
- **Hit-testing & Tương tác (`IslandPointerTracker` + `NotchWindow.xaml.cs`):**
  - Thêm tham số tùy chọn `LogicalRect? satelliteRect = null` vào `IslandPointerTracker.IsPointInteractive(...)` để `WM_NCHITTEST` nhận click trên vệ tinh trong khi phần canvas trống vẫn xuyên chuột (`HTTRANSPARENT`).
  - Rê chuột vào Pill vệ tinh **không** làm Đảo chính bung `Expanded` (vùng hover của Đảo chính chỉ tính `shellRect`).
  - Hành động click trên Pill vệ tinh (`[Designer Call]`):
    - `FocusTimer`: Click trái bật/tắt `Pause`/`Resume`; click phải mở `Expanded → Now → Focus`.
    - `AgentWorking` / `AgentWaitingApproval`: Click trái mở `Expanded → Now → Agent`.
    - `Media`: Click trái bật/tắt `Play`/`Pause`; click phải mở `Expanded → Now → Lyrics`.
    - `Meeting` / `CameraMic`: Click trái bật/tắt mute micro mặc định.
    - `Recording`: Click trái mở `Expanded → Capture`.
    - `ActiveTransfer`: Click trái mở `Expanded → LocalSend`.

### 4.7. Cài đặt mới (`AppSettings.cs` + `SettingsWindow.xaml`)
- `MaskSensitivePreviewsByDefault` (`bool`, mặc định `true`) — `"Che nội dung nhạy cảm mặc định"`.
- `EnableCameraPrivacyIndicator` (`bool`, mặc định `true`) — đặt cạnh tùy chọn Mic Privacy: `"Chỉ báo Camera"` (hoạt động độc lập với `EnableMicPrivacyIndicator`; `MeetingDetector` chạy theo cảm biến còn bật).
- `FocusDefaultMinutes` (`int`, mặc định `25`, kẹp `1..180`) — tự lưu khi người dùng bắt đầu phiên Focus mới.

---

## 5. Phần để lại cho người lập kế hoạch / triển khai (Left to the Builder)
- Dữ liệu vector Lucide cụ thể cho `IconTimer`, `IconEye`, `IconEyeOff` (tái sử dụng `IconLock` đã có; `Meeting` / `CameraMic` dùng chấm màu `Ellipse`, không dùng icon).
- Cấu trúc class/method unit test trong `FloatingIsland.Tests` bao phủ `IslandOrchestrator`, `PrivacyMaskFormatter`, `FocusTimerService`, `MeetingDetector`, `LiveActivityArbitrator`, `PillLayoutMath.ComputeSatelliteRect`, và hit-testing vệ tinh trong `IslandPointerTracker`.
- Tên style/resource XAML đồng bộ với `DesignTokens.xaml` và `Styles.xaml`.
