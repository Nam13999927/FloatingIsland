# FloatingIsland — Đặc Tả Thiết Kế Chặng 3: Quay/Chụp Màn Hình & Tiện Ích Hệ Thống

- **Tên tài liệu:** Stage 3 — Capture, Recording, System Flyouts & Startup Design
- **Ngày lập:** 2026-12-22
- **Tài liệu liên quan:**
  - [2026-12-22-floating-island-design.md](2026-12-22-floating-island-design.md)
  - [2026-12-22-dynamic-island-language-design.md](2026-12-22-dynamic-island-language-design.md)
- **Nền tảng:** Windows 10 (2004 / build 19041+) / Windows 11 — **C# + WPF (.NET 8)**
- **Phạm vi:** Triển khai trọn vẹn 3 cụm tính năng của Chặng 3 — **Screenshot + Chú thích nhanh**, **Screen Recording (`.mp4` H.264/AAC)**, **System Flyouts (Volume, Brightness, Mic Privacy, Bluetooth Battery)**, cùng **Khởi động cùng Windows** và **hoàn thiện `SettingsWindow`** — hợp nhất 100% trong ngôn ngữ **Dynamic Island Hợp nhất**.

---

## 1. Mục tiêu & Lý do (Intent & Why)

Ở Chặng 1–2 và đợt nâng cấp ngôn ngữ Dynamic Island Hợp nhất, FloatingIsland đã hoàn thiện khung đảo biến hình duy nhất (`NotchWindow 700×460 DIP`), Media + Lyrics, LocalSend v2 2 chiều, Clipboard, Notes, AI Sessions/Telegram và Game Mode. Hiện hai thư mục `FloatingIsland.Platform/Capture/` và `SystemFlyouts/` vẫn trống, còn hai tab `Screenshot` và `Record` đang dùng `ComingSoonTabView`.

Chặng 3 hoàn tất lộ trình gốc với 3 nguyên tắc xuyên suốt:
1. **Một thực thể đảo duy nhất:** Trạng thái đang quay (`Recording`), thanh âm lượng/độ sáng (`SystemFlyout`), chấm cảnh báo Micro (`Mic Privacy`) và thẻ kết quả quay (`CaptureResult`) đều biến hình trực tiếp trên `NotchWindow` thay vì bật cửa sổ phụ rời rạc.
2. **Nhanh, không làm phiền:** Chụp màn hình xong **mặc định copy thẳng vào Clipboard không hỏi**, đóng lớp phủ ngay; chỉ mở trình chú thích nhanh khi người dùng chủ động bấm vào toast hoặc mở lại tab `Screenshot`.
3. **100% cục bộ & tuân thủ chuẩn Dynamic Island mới:** Không cloud, không FFmpeg rời, không inject `explorer.exe`; giữ đúng 3 mốc pill `24 / 36 / 44 DIP`, bo đồng tâm `28 / 16 / 12`, lò xo `ζ ≈ 0.82` + fade nội dung ở `~60%`, font Inter `400 / 500 / 600` + `tabular-nums`, viền hairline `1px #14FFFFFF`, và mỗi trạng thái tối đa 1 màu nhấn.

---

## 2. Phạm vi: Goals, Non-Goals & Anti-Goals

### Goals (Mục tiêu bắt buộc)
1. **Screenshot (Cách B — đã chốt):**
   - Bấm nút **Camera** trên thanh tab của đảo → mở **tab `Screenshot` (`620 × 232 DIP`)** gồm 3 chế độ (`Vùng chọn` / `Toàn màn hình` / `Cửa sổ`) và thẻ xem lại ảnh chụp gần nhất (`Copy lại`, `Chú thích`, `Lưu PNG`, `Gửi LocalSend`).
     - *(Quyết định của kiến trúc sư)*: Chế độ **`Cửa sổ`** mở overlay chọn cửa sổ tương tác (rê chuột qua cửa sổ nào sáng viền `DWMWA_EXTENDED_FRAME_BOUNDS` cửa sổ đó, click để chụp, `Esc`/chuột phải hủy) thay vì chụp mù cửa sổ foreground cũ — tái dùng chung nền `RegionSelectWindow`.
     - *(Quyết định của kiến trúc sư)*: Chế độ **`Toàn màn hình`** (ở cả `Screenshot` và `Record`) chụp/quay màn hình đang neo đảo (`SelectedMonitorDeviceName`, fallback màn hình chính) để giữ layout `620 × 232 DIP` gọn gàng.
   - Bấm **phím tắt toàn cục** (mặc định `Ctrl+Shift+S`, đổi được trong Settings) → vào thẳng lớp phủ kéo chọn vùng đa màn hình (`RegionSelectWindow`) có nhãn kích thước `W × H px`.
   - **Mặc định chụp xong Copy ngay vào Clipboard không hỏi**, đóng lớp phủ tức thì và bật **Toast `36 DIP` (`2.5s`)**: `Đã copy ảnh · W×H`. Bấm vào toast này sẽ mở thẳng trình **Chú thích nhanh (`AnnotationWindow`)** trên ảnh vừa chụp (khi có toast có hành động click, hover lên pill **không bung `Expanded`** và tạm dừng timer `2.5s` để bấm trúng dễ dàng). Có công tắc tùy chọn *Tự lưu thêm file PNG* (mặc định **Tắt**).
2. **Chú thích nhanh (`AnnotationWindow`):**
   - Cửa sổ nổi đồng bộ nền Obsidian Dark (`#0C0C0F`) với 4 công cụ: **Bút vẽ**, **Khung chữ nhật**, **Mũi tên**, **Làm mờ / Mosaic** che thông tin nhạy cảm.
   - 5 màu nhấn, 3 độ dày nét, Undo/Redo (`Ctrl+Z` / `Ctrl+Y`), xuất kết quả trực tiếp ra **`Copy`**, **`Lưu PNG`**, hoặc **`Gửi LocalSend`**.
3. **Screen Recording (`.mp4` H.264/AAC):**
   - Bấm nút **Video** trên đảo → mở **tab `Record` (`620 × 232 DIP`)** gồm chọn nguồn (`Toàn màn hình` / `Vùng chọn`), 2 công tắc thu **`Âm thanh hệ thống`** và **`Microphone`**, chọn FPS (`30` / `60`) & chất lượng, nút đỏ **`Bắt đầu quay`**, kèm phím tắt toàn cục (mặc định `Ctrl+Shift+R`).
   - Trong lúc đang quay: đảo chuyển sang **Pill `36 DIP` (`Recording`)** gồm chấm đỏ nhấp nháy `#EF4444` (đổi cam tĩnh `#F59E0B` khi tạm dừng) + đồng hồ `mm:ss` (`tabular-nums`) + 2 nút tròn inline **`Pause/Resume`** và **`Stop`**.
   - **Không tự ẩn** khi đang quay kể cả ở chế độ `AutoSlim` hay `MakeRoom` (chỉ ẩn khi vào Game Mode / Exclusive Fullscreen để tránh làm giật game, vẫn dừng được bằng `Ctrl+Shift+R`).
   - Khi đang hiển thị pill `Recording`, **hover lên pill không bung panel `620px`** để người dùng bấm `Pause`/`Stop` chính xác mà không bị nhảy chuột.
   - Dừng quay → tự lưu `.mp4` vào thư mục đã chọn và biến hình sang **Card kết quả `CaptureResult` (`380 × 96 DIP`)** dùng chung ngôn ngữ `IncomingApproval` với 3 nút **`Gửi LocalSend`** / **`Mở thư mục`** / **`Mở file`** (tự thu sau `8s`, tạm dừng timer khi hover).
4. **Tùy chọn ẩn đảo khi quay/chụp (`HideIslandFromCapture`):**
   - Công tắc trong Settings (`Quay & Chụp`, mặc định **Bật**) gọi `SetWindowDisplayAffinity` với `WDA_EXCLUDEFROMCAPTURE` (`0x11`) trên `NotchWindow` để thanh đảo tự tàng hình trong ảnh chụp và video quay. Khi **Tắt** (`WDA_NONE`), thanh đảo hiện rõ trong ảnh/video (hữu ích khi quay demo).
5. **System Flyouts:**
   - **Volume & Brightness (`OuterPillMode.SystemFlyout`):** Pill `220 × 36 DIP` (icon trái + thanh tiến trình mảnh `4px` trắng trên nền `#26FFFFFF` + `% tabular-nums` phải), tự thu sau `1.5s`, ưu tiên vượt `AutoSlim` và `MakeRoom`, tắt sạch khi Game Mode / Exclusive Fullscreen.
   - **Mic Privacy Indicator (Kiểu 1 — đã chốt):** Chấm cam `6px #F59E0B` ở mép phải `FullPill` và `UltraThinStrip` khi có ứng dụng đang sử dụng micro (ngoại lệ duy nhất cho pill rảnh vì mục đích báo riêng tư). Tooltip hiện tên ứng dụng đang dùng mic. **Click trực tiếp vào chấm cam** (không bung panel `620px`) để **Mute / Unmute** nhanh micro mặc định; khi đã tắt tiếng đổi thành icon `IconMicOff` mờ để phân biệt rõ.
   - **Bluetooth Battery:** Đọc `%` pin thiết bị Bluetooth qua `DEVPKEY_Bluetooth_Battery`. Hiện hàng chip pin gọn trong **tab `Now`** (chỉ xuất hiện khi có ít nhất 1 thiết bị báo được pin). Bật **Toast `36 DIP` (`2.5s`)** khi thiết bị vừa kết nối hoặc khi pin xuống dưới **`20%`** (màu nhấn cam `#F59E0B`, chống nhắc lặp và chỉ reset cờ cảnh báo khi pin lên `>= 25%`).
6. **Khởi động cùng Windows & Hoàn thiện `SettingsWindow`:**
   - Công tắc **Khởi động cùng Windows** (`HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Run`, không yêu cầu quyền Admin).
   - Bổ sung 2 mục sidebar mới: **`Quay & Chụp`** (`Capture`) và **`Tiện ích hệ thống`** (`SystemFlyouts`).

### Non-Goals (Không làm trong đợt này)
- Không inject `explorer.exe` hoặc hook hệ thống sâu để chặn/ẩn OSD âm lượng & độ sáng mặc định của Windows 10/11 (hai thanh có thể hiện song song khi bấm phím cứng).
- Không đóng gói hoặc tải `ffmpeg.exe` rời.
- Không làm quay webcam PiP, chỉnh sửa cắt ghép video, GIF export, hay upload cloud.
- Không phá tương thích ngược `settings.json` hoặc các unit test Chặng 1–2.

### Anti-Goals (Lỗi tuyệt đối tránh)
- Đảo lọt vào ảnh chụp hoặc video quay khi `HideIslandFromCapture = true`.
- Bật hộp thoại chặn hỏi sau mỗi lần chụp màn hình khi người dùng đã chọn Copy mặc định.
- Mất dấu trạng thái/nút Stop khi đang quay ở chế độ `MakeRoom` hoặc `AutoSlim`.
- Crash hoặc treo UI trên máy desktop không có WMI Brightness, không có Bluetooth adapter, máy không có micro, hoặc Windows N thiếu Media Feature Pack.
- Click vào chấm Mic Privacy hoặc nút `Pause/Resume` / `Stop` trên pill `Recording` lại làm bung nhầm panel `620px`.

---

## 3. Ràng buộc kỹ thuật (Constraints)

1. **Nền tảng & đóng gói:** `net8.0-windows10.0.19041.0`, bản phát hành `win-x64` self-contained hiện tại. Khi dùng `ScreenRecorderLib` v7.x:
   - Nếu publish single-file cần bật `<IncludeNativeLibrariesForSelfExtract>true</IncludeNativeLibrariesForSelfExtract>`; với bản publish thư mục `win-x64` hiện tại các thư viện native đi kèm trực tiếp.
   - Máy người dùng cần có **Visual C++ Redistributable (x64)** (thường đã cài sẵn trên Windows 10/11) và Media Foundation (máy Windows N cần Media Feature Pack).
2. **Tương thích ngược `AppSettings` & unit tests:**
   - Mọi property mới trên `AppSettings` đều có giá trị mặc định an toàn để đọc được file `settings.json` cũ mà không lỗi.
   - Mọi tham số mới trên `NotchEnvironmentSnapshot` và `OuterPillModeResolver.Resolve` đặt ở cuối và có giá trị mặc định để toàn bộ test cũ (`NotchStateMachineTests`, `OuterPillModeResolverTests`) tiếp tục pass nguyên vẹn.
3. **Fixed-Canvas `NotchWindow 700 × 460 DIP` bất biến:** Không thay đổi `Window.Width` / `Window.Height` hay gọi `SetWindowPos` trong callback animation. Mọi trạng thái mới (`Recording` `196–224×36`, `SystemFlyout` `220×36`, `CaptureResult` `380×96`, `Screenshot`/`Record` tab `620×232`) đều nằm gọn thoải mái trong canvas `700×460 DIP`.
4. **Quy tắc H.264 & đa màn hình DPI `100%–200%`:**
   - Bộ mã hóa H.264 yêu cầu chiều rộng và chiều cao vùng quay (`SourceRect`) là **số chẵn** (`width % 2 == 0`, `height % 2 == 0`).
   - Toàn bộ phép chọn vùng và chụp ảnh phải làm việc với **virtual screen pixel thực** (hỗ trợ tọa độ âm khi màn hình phụ đặt bên trái hoặc bên trên màn hình chính, `SM_XVIRTUALSCREEN < 0` / `SM_YVIRTUALSCREEN < 0`) và chuyển đổi chính xác theo DPI từng màn hình (`PerMonitorV2`).
5. **Tương thích `SetWindowDisplayAffinity`:** `WDA_EXCLUDEFROMCAPTURE` (`0x11`) yêu cầu Windows 10 build `19041+` (2004+). Phải kiểm tra kết quả trả về (và phiên bản OS nếu cần) để fallback êm về không áp affinity thay vì crash.

---

## 4. Các hướng tiếp cận đã cân nhắc (Approaches)

| Hướng | Mô tả | Đánh đổi | Kết luận |
| :--- | :--- | :--- | :--- |
| **Hướng 1 — `ScreenRecorderLib` v7.x (MIT, bọc sẵn WGC + MediaFoundation) sau `IScreenRecorderService` + C#/WPF thuần *(Đã chọn)*** | Dùng gói NuGet `ScreenRecorderLib` bên trong `FloatingIsland.Platform/Capture/` (bên dưới vẫn chạy WGC + MediaFoundation gốc, hỗ trợ crop `SourceRect`, trộn System Audio + Mic, Pause/Resume đồng bộ A/V). Toàn bộ Screenshot, Annotation, System Flyouts (`NAudio`/WMI/PnP), Hotkey và Startup tự viết C#/WPF sạch. | Nhanh đạt độ ổn định cao với Pause/Resume & đa GPU/DPI, zip chỉ tăng ~2–3 MB, dễ thay engine sau này nhờ `IScreenRecorderService`. Đánh đổi: thêm 1 phụ thuộc native C++/CLI (khớp `win-x64`, cần VC++ Redist x64). | **Đã chọn** |
| **Hướng 2 — Tự viết 100% WinRT `Windows.Graphics.Capture` + `MediaStreamSource`/`MediaTranscoder` + `NAudio` Mixer** | Tự viết COM/D3D11 interop, crop texture GPU và trộn WASAPI loopback + Mic để đẩy vào `MediaTranscoder`. | Chủ động 100% mã nguồn, không thêm phụ thuộc C++/CLI. Nhưng khối lượng code nặng và rủi ro cao ở đồng bộ tiếng–hình khi Pause/Resume, kẹt WASAPI loopback lúc im lặng, khác biệt driver GPU/HDR. | Không chọn |
| **Hướng 3 — Đóng gói kèm `ffmpeg.exe`** | Gọi process FFmpeg ngoài qua pipe/gdigrab/ddagrab. | Phình bản `.zip` thêm ~80–100 MB, quản lý process rời phức tạp, trái ràng buộc không phụ thuộc FFmpeg rời của bản thiết kế gốc. | Loại từ đầu |

---

## 5. Đặc tả kiến trúc & thiết kế chi tiết

### 5.1. State Machine & Thứ tự ưu tiên (`NotchModels.cs`, `NotchStateMachine.cs`, `OuterPillModeResolver.cs`)

- **`NotchVisualState`** thêm 1 giá trị:
  - `CaptureResult`
- **`OuterPillMode`** thêm 2 giá trị:
  - `SystemFlyout`
  - `Recording`
- **`NotchEnvironmentSnapshot`** thêm tham số cuối (tương thích ngược):
  ```csharp
  bool HasSystemFlyout = false,
  bool IsRecording = false,
  bool HasCaptureResult = false
  ```
- **`OuterPillModeResolver.Resolve`** thêm tham số cuối (tương thích ngược):
  ```csharp
  public static OuterPillMode Resolve(
      bool isMediaPlaying,
      bool hasActiveToast,
      bool hasWorkingAgent,
      bool hasActiveTransfer,
      bool isInterruptiveToast = false,
      bool hasSystemFlyout = false,
      bool isRecording = false)
  ```
  Thứ tự ưu tiên mới:
  ```text
  SystemFlyout > TransientToast > Recording > Media > AgentWorking > ActiveTransfer > Clock
  ```
  - Khi đang quay mà người dùng chỉnh âm lượng/độ sáng hoặc nhận toast chụp ảnh/AI: pill tạm hiển thị `SystemFlyout` (`1.5s`) hoặc `TransientToast` (`2.5s`), hết hạn tự trả mượt về pill `Recording`.
- **Thứ tự đánh giá mới trong `NotchStateMachine.Evaluate`:**
  1. `Hidden`: `IsGameModeManual || (IsExclusiveFullscreen && HideOnExclusiveFullscreen)` — ẩn window và tắt `TopDragCatchStrip`.
     - *(Quyết định của kiến trúc sư)*: Khi `IsGameModeActive == true`, **chặn** `Ctrl+Shift+S` và `Ctrl+Shift+R` nếu chưa quay (không mở overlay đè game exclusive fullscreen); nhưng nếu **đang quay sẵn**, vẫn cho phép `Ctrl+Shift+R` **dừng & lưu `.mp4`** êm ở nền (không cướp focus game). Khi thoát Game Mode, nếu có video vừa lưu chưa xem thì hiển thị thẻ `CaptureResult`.
  2. `DropToSend`: `IsDragOverDropZone && !IsWindowMovingOrResizing`.
  3. `IncomingApproval`: `HasIncomingApproval` — không bị huỷ khi kéo cửa sổ khác, không bung `Expanded` khi hover; `Esc` đóng/từ chối; đặt `_suppressHoverUntilExit = true` khi đóng.
  4. `CaptureResult`: `HasCaptureResult` — hành xử giống hệt `IncomingApproval`: không bị huỷ khi kéo cửa sổ khác, không bung `Expanded` khi hover; `Esc` đóng; đặt `_suppressHoverUntilExit = true` khi đóng.
  5. `IsWindowMovingOrResizing` → trả về `snapshot.IsRecording ? NotchVisualState.FullPill : restingState`.
  6. `Expanded`: `IsPinnedOpen || IsPointerInsideNotch || (trong collapseDelay 300ms)`.
     - **Ngoại lệ giữ pill khi `IsRecording` hoặc `HasActionableToast`:** Trong `NotchWindow` / `NotchViewModel`, khi `FullPill` đang hiện `Recording` **hoặc** `TransientToast` có hành động click (`HasActionableToast == true`, ví dụ toast `Đã copy ảnh · W×H`), con trỏ đi vào vùng pill **không tự động set `IsPointerInsideNotch = true`** để người dùng bấm chính xác nút `Pause/Resume`/`Stop` hoặc bấm mở `AnnotationWindow` mà không bị bung nhảy sang panel `620px`. Riêng với `HasActionableToast`, tạm dừng đếm ngược `2.5s` trong lúc hover và đặt `_suppressHoverUntilExit = true` sau khi click. Click vào vùng chấm/đồng hồ của pill `Recording` (không phải nút `Pause`/`Stop`) mới mở `Expanded` (tab `Record`).
     - **Ngoại lệ chấm Mic Privacy:** Click vào chấm cam Mic Privacy gọi Mute/Unmute trực tiếp và đặt `_suppressHoverUntilExit = true` để không bung panel `620px`.
  7. `FullPill`: `HasSystemFlyout || HasInterruptiveToast || HasTransientToast || IsRecording`.
  8. `restingState`: `AutoHidden` (`MakeRoom`), `UltraThinStrip` (`AutoSlim`), hoặc `FullPill` (`AlwaysFullPill` / không có cửa sổ maximize).

### 5.2. Bảng kích thước, màu nhấn & bố cục chuẩn Dynamic Island

Mọi trạng thái giữ nguyên `ShellRimBrush` (`1px #14FFFFFF`), `NotchBgBrush` (`#0C0C0F`), font `Inter` (`400/500/600`), `tabular-nums` và morph lò xo `ζ ≈ 0.82` + fade nội dung ở `~60%`.

| Trạng thái / Mode | Kích thước (`W × H` DIP) | Bo góc / Ear | Màu nhấn duy nhất & bố cục |
| :--- | :--- | :--- | :--- |
| **`FullPill — Recording`** | `196–224 × 36` | `r = 18`, `ear = 8` | Chấm tròn `8×8` `#EF4444` nhấp nháy (hoặc `#F59E0B` tĩnh khi tạm dừng) + thời gian `mm:ss` `13px SemiBold tabular-nums` + đường kẻ dọc mảnh + 2 nút tròn `24×24` (`Pause/Resume`, `Stop`). Hover không bung `Expanded`. |
| **`FullPill — SystemFlyout`** | `220 × 36` | `r = 18`, `ear = 8` | Đơn sắc trắng/xám: icon `15×15` trái (`Volume` / `VolumeMute` / `Sun`) + thanh tiến trình mảnh `4px` bo `2` (nền `#26FFFFFF`, fill `#F2FFFFFF`) + phần trăm `12px SemiBold tabular-nums` phải. Tự thu sau `1.5s`. |
| **Overlay `Mic Privacy`** | Cộng `+22 DIP` ngang ở `FullPill` / `UltraThinStrip` khi hiện | — | Chấm cam `6px #F59E0B` đặt trong vùng bấm `20×20` mép phải (chỉ hiện khi có app dùng mic). Đã tắt tiếng mic → đổi thành icon `IconMicOff` `12×12` màu xám `#99FFFFFF`. Click để Mute/Unmute nhanh. |
| **`CaptureResult`** | `380 × 96` | `r = 24`, padding `14` | Header icon `IconVideo` + tên file `.mp4` `14px Semibold` cắt `…` + dòng phụ `mm:ss · dung lượng` + nút `×` nhỏ góc phải. Hàng nút dưới cao `32` bo `16` cách `8px`: `Gửi LocalSend` (phụ), `Mở thư mục` (phụ), `Mở file` (chính sáng `#F4F4F7`). Tự thu sau `8s` (tạm dừng timer khi hover). |
| **Tab `Screenshot`** | `620 × 232` | `r = 28`, padding `16`, thẻ bo `12` | Hàng trên: 3 thẻ hành động (`Vùng chọn`, `Toàn màn hình`, `Cửa sổ`) kèm gợi ý phím tắt `Ctrl+Shift+S`. Hàng dưới: thẻ ảnh chụp gần nhất (thumbnail bo `8`, kích thước `W×H`, giờ chụp, 4 nút `Copy`, `Chú thích`, `Lưu PNG`, `Gửi LocalSend`; khi chưa chụp hiện trạng thái trống gọn). |
| **Tab `Record`** | `620 × 232` | `r = 28`, padding `16`, thẻ bo `12` | 2 thẻ nguồn (`Toàn màn hình` / `Vùng chọn`), hàng công tắc (`Âm thanh hệ thống`, `Microphone`), thông tin nhanh `FPS · Chất lượng`, nút chính đỏ `Bắt đầu quay` (hoặc `Tạm dừng` / `Dừng` khi đang quay) + gợi ý phím tắt `Ctrl+Shift+R`. |
| **Chip pin Bluetooth (trong tab `Now`)** | Cao `24`, bo `12` | — | Chỉ hiển thị hàng chip khi có thiết bị Bluetooth báo pin. Icon loại thiết bị + tên ngắn cắt `…` + `% tabular-nums`; đổi màu chữ/icon sang cam `#F59E0B` khi `< 20%`. |

- **Sơ đồ bố cục các pill mới:**

```text
Recording (36 DIP):
╭───────────────────────────────────────────────╮
│  ●  00:14   │  [ ⏸ ]  [ ■ ]                  │
╰───────────────────────────────────────────────╯

SystemFlyout (220 × 36 DIP):
╭───────────────────────────────────────────────╮
│  🔊  ━━━━━━━━━━━━░░░░░░░   64%                │
╰───────────────────────────────────────────────╯

UltraThinStrip / FullPill + Mic Privacy (chấm cam 6px mép phải):
╭──────────────────────────╮   ╭────────────────────────────────╮
│          19:45       ●   │   │  Cover  Song name     ılıl  ●  │
╰──────────────────────────╯   ╰────────────────────────────────╯
```

### 5.3. Thiết kế chi tiết các phân hệ nền tảng

#### A. Phân hệ `Capture/` (`FloatingIsland.Platform/Capture/` & `FloatingIsland.App/Views/`)
1. **`WindowAffinityHelper`:**
   - Gọi `SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE)` (`0x11`) khi `HideIslandFromCapture = true`, ngược lại `WDA_NONE` (`0x00`).
   - Áp dụng khi `NotchWindow.OnSourceInitialized` và cập nhật ngay mỗi khi người dùng gạt công tắc trong Settings.
   - Bỏ qua êm nếu OS < build `19041` hoặc API trả `false` (không throw).
2. **`IScreenshotService` / `ScreenCaptureService`:**
   - `CaptureVirtualScreenRect(PixelRect rect)`: chụp bằng GDI `BitBlt` từ DC màn hình ảo (hỗ trợ đa màn hình có tọa độ âm), trả về `CapturedImage` chứa pixel BGRA/PNG bytes & `BitmapSource` frozen.
   - `CaptureMonitor(string? deviceName)`: chụp đúng màn hình chứa đảo hoặc màn hình được chọn.
   - `CaptureWindowUnderCursor()` / chọn cửa sổ foreground: dùng `DWMWA_EXTENDED_FRAME_BOUNDS` để loại bỏ phần viền bóng vô hình của Windows 10/11.
   - Đưa ảnh vào Clipboard an toàn trên luồng STA; nếu `AutoSaveScreenshotPng = true` thì lưu qua `UniqueFilePathResolver` (`Screenshot_YYYYMMDD_HHmmss.png`) vào `CaptureSaveDir`.
3. **`RegionSelectWindow`:**
   - Phủ toàn bộ virtual screen (`SM_XVIRTUALSCREEN`, `SM_YVIRTUALSCREEN`, `SM_CXVIRTUALSCREEN`, `SM_CYVIRTUALSCREEN`), lớp phủ tối mờ, hiển thị khung sáng vùng kéo kèm badge `W × H px` (`tabular-nums`).
   - Dùng chung cho 3 tác vụ:
     1. **Chọn vùng chụp (`Screenshot` → `Vùng chọn`):** hỗ trợ kéo tự do xuyên đa màn hình, thả chuột → chụp ngay, Copy ngay, đóng lớp phủ.
     2. **Chọn cửa sổ (`Screenshot` → `Cửa sổ`):** *(Quyết định của kiến trúc sư)* duyệt Z-order các cửa sổ hiển thị (loại trừ `FloatingIsland` và cửa sổ hệ thống ẩn), rê chuột highlight đúng viền `DWMWA_EXTENDED_FRAME_BOUNDS`, click để chụp & Copy ngay.
     3. **Chọn vùng quay (`Record` → `Vùng chọn`):** *(Quyết định của kiến trúc sư)* vì `ScreenRecorderLib` quay theo từng `DisplayRecordingSource` đơn lẻ, khi bắt đầu kéo trên màn hình nào thì kẹp khung chọn trong biên màn hình đó (hiển thị gợi ý nhẹ nếu con trỏ đi qua mép màn hình). Thả chuột → chuẩn hóa qua `CaptureRectNormalizer`, hiện viền đứt mỏng `RecordingRegionBorderWindow` có `WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW` bao ngoài vùng quay để người dùng biết khung đang ghi mà vẫn bấm xuyên chuột vào app bên trong; viền này cũng tôn trọng `WindowAffinityHelper` để không lọt vào video.
   - `Esc` hoặc chuột phải để hủy ngay.
   - Khi mở `RegionSelectWindow` từ tab `Screenshot` / `Record`, đảo tự thu trước `~60ms` để không chắn vùng cần chọn.
4. **`AnnotationWindow`:**
   - Cửa sổ Obsidian Dark hiển thị ảnh đã chụp ở vùng canvas giữa, thanh công cụ gọn phía trên (`Bút vẽ`, `Khung chữ nhật`, `Mũi tên`, `Làm mờ/Mosaic`, 5 màu, 3 độ dày, `Undo`, `Redo`) và nút hành động phía phải (`Copy`, `Lưu PNG`, `Gửi LocalSend`, `Đóng`).
   - Công cụ `Làm mờ/Mosaic` render pixel hóa (block `10–14px`) trực tiếp trên bitmap gốc để đảm bảo thông tin nhạy cảm bị che vĩnh viễn khi xuất PNG/Copy.
   - Khi bấm `Gửi LocalSend`: lưu PNG tạm dưới `%LOCALAPPDATA%\FloatingIsland\Temp\` (dọn file cũ khi khởi động app) rồi đẩy vào luồng gửi LocalSend sẵn có.
5. **`IScreenRecorderService` / `ScreenRecorderLibService`:**
   - Bọc `ScreenRecorderLib` (`v7.0.1` hoặc bản mới nhất tương thích `net8.0-windows10.0.19041.0`) sau interface thuần `IScreenRecorderService` (`StartAsync`, `Pause`, `Resume`, `StopAsync`, `StateChanged`, `RecordingCompleted`, `RecordingFailed`).
   - `CaptureRectNormalizer` (đặt trong `FloatingIsland.Core/Capture/` để viết unit test): đảm bảo `Width` & `Height` là số chẵn `>= 2`, kẹp vào trong biên màn hình đích (`monitorBounds`).
   - Cấu hình mã hóa: H.264 + AAC ra `.mp4`, tôn trọng `RecordingFps` (`30` / `60`) và `RecordingQuality` (`Standard` ~4 Mbps, `High` ~8 Mbps, `Compact` ~2.5 Mbps).
   - Tùy chọn `RecordSystemAudio` và `RecordMicrophone` ánh xạ sang cấu hình `AudioOptions` của `ScreenRecorderLib`; nếu máy không có mic khi user bật Mic thì tự hạ xuống không thu mic và báo toast nhẹ thay vì hủy phiên quay.
   - Nếu khởi tạo thất bại (thiếu Visual C++ Redistributable, Windows N thiếu Media Feature Pack, hoặc driver encoder lỗi), bắt exception gọn, trả về `RecordingFailed` với thông báo tiếng Việt dễ hiểu (hiện Toast lỗi trên đảo, không crash app).

#### B. Phân hệ `SystemFlyouts/` (`FloatingIsland.Platform/SystemFlyouts/`)
1. **`VolumeMonitorService`:**
   - Dùng `NAudio.CoreAudioApi.MMDeviceEnumerator` + `IMMNotificationClient` để tự gắn lại sự kiện `OnVolumeNotification` khi người dùng đổi thiết bị đầu ra mặc định (vd: rút tai nghe chuyển sang loa).
   - Bỏ qua lần đọc giá trị khởi tạo khi vừa mở app để không bật flyout giả.
   - Throttle/debounce sự kiện liên tục (`~20ms`) khi kéo thanh âm lượng hoặc giữ phím tăng/giảm.
2. **`BrightnessMonitorService`:**
   - Theo dõi `WmiMonitorBrightnessEvent` trong namespace `root\WMI` (đọc nhanh mức hiện tại từ `WmiMonitorBrightness`).
   - Trên màn hình rời / desktop không hỗ trợ WMI brightness: bắt `ManagementException` một lần lúc khởi tạo, đặt `IsSupported = false` và dừng êm (không log lỗi lặp, không retry liên tục).
3. **`MicPrivacyService`:**
   - Quét chu kỳ nhẹ (`~1.5s`, chỉ chạy khi `EnableMicPrivacyIndicator = true` và không ở Game Mode) kết hợp:
     - `HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone` (cả app Packaged & `NonPackaged`, kiểm tra `LastUsedTimeStop == 0` để lấy chính xác tên ứng dụng đang giữ micro).
     - `NAudio` kiểm tra trạng thái `Mute` của thiết bị thu âm mặc định (`DataFlow.Capture`, `Role.Communications` / `Role.Console`) và cung cấp hàm `ToggleDefaultMicMute()`.
4. **`BluetoothBatteryService`:**
   - Đọc danh sách thiết bị Bluetooth kết nối qua Windows PnP / `SetupAPI` (`DEVPKEY_Bluetooth_Battery` — `{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2`, kiểu byte `0–100`).
   - Quét nền chu kỳ hợp lý (`60s` + làm mới khi có thay đổi thiết bị `WM_DEVICECHANGE` hoặc khi mở tab `Now`).
   - Đưa logic chống spam cảnh báo vào class thuần `BluetoothBatteryAlertTracker` trong `FloatingIsland.Core/SystemFlyouts/`: cảnh báo `< 20%` đúng 1 lần cho mỗi thiết bị; chỉ reset cho phép nhắc lại khi pin sạc lên `>= 25%` (hysteresis) hoặc thiết bị ngắt rồi kết nối lại.

#### C. Phân hệ `Windowing/` (`FloatingIsland.Platform/Windowing/`)
1. **`GlobalHotkeyService`:**
   - Đăng ký phím tắt toàn cục bằng Win32 `RegisterHotKey` / `UnregisterHotKey` gắn vào `HwndSource` ẩn hoặc handle `NotchWindow`.
   - Đưa logic parse chuỗi phím (`"Ctrl+Shift+S"`, `"Ctrl+Shift+R"`, `"Alt+F9"`, ...) vào `HotkeyParser` trong `FloatingIsland.Core/Config/` để test độc lập.
   - Khi một tổ hợp phím bị app khác chiếm dụng (`RegisterHotKey` trả `false`), không crash — trả trạng thái cảnh báo hiển thị ngay cạnh ô phím tắt trong `SettingsWindow`.
2. **`WindowsStartupService`:**
   - Đọc/ghi khóa `HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Run` với tên giá trị `FloatingIsland` và đường dẫn exe hiện tại được bọc ngoặc kép (`"...\FloatingIsland.exe"`). Không cần quyền Admin.

### 5.4. Cấu hình `AppSettings` mới & `SettingsWindow`

Thêm các property sau vào `FloatingIsland.Core/Config/AppSettings.cs` (giữ nguyên toàn bộ property cũ):

```csharp
// Stage 3: Capture & Recording
public string CaptureSaveDir { get; set; } = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
    "FloatingIsland");
public bool AutoSaveScreenshotPng { get; set; } = false;
public bool HideIslandFromCapture { get; set; } = true;
public string ScreenshotHotkey { get; set; } = "Ctrl+Shift+S";
public string RecordHotkey { get; set; } = "Ctrl+Shift+R";
public bool RecordSystemAudio { get; set; } = true;
public bool RecordMicrophone { get; set; } = false;
public int RecordingFps { get; set; } = 30; // 30 hoặc 60
public string RecordingQuality { get; set; } = "Standard"; // Compact | Standard | High

// Stage 3: System Flyouts & Startup
public bool EnableVolumeFlyout { get; set; } = true;
public bool EnableBrightnessFlyout { get; set; } = true;
public bool EnableMicPrivacyIndicator { get; set; } = true;
public bool EnableBluetoothBattery { get; set; } = true;
public bool StartWithWindows { get; set; } = false;
```

- **Mở rộng `SettingsSection`** trong `SettingsViewModel.cs`: thêm `Capture` (**`Quay & Chụp`**) và `SystemFlyouts` (**`Tiện ích hệ thống`**).
- **`SettingsWindow.xaml`:**
  - Mục **`Dynamic Island`**: bổ sung công tắc **`Khởi động cùng Windows`**.
  - Mục **`Quay & Chụp`**: thư mục lưu ảnh/video (có nút `Chọn thư mục` & `Mở`), công tắc *Tự lưu file PNG khi chụp*, công tắc *Ẩn đảo khỏi ảnh chụp & video quay*, FPS (`30`/`60`), chất lượng (`Compact`/`Standard`/`High`), ô gán phím tắt Screenshot & Record (có báo trùng phím).
  - Mục **`Tiện ích hệ thống`**: 4 công tắc bật/tắt riêng (Volume Flyout, Brightness Flyout, Mic Privacy Indicator, Bluetooth Battery).

### 5.5. Danh sách file dự kiến tạo / chỉnh sửa

- **`FloatingIsland.Core`:**
  - *Sửa:* `Config/AppSettings.cs`, `Notch/NotchModels.cs`, `Notch/NotchStateMachine.cs`, `Notch/OuterPillModeResolver.cs`, `Notch/PillLayoutMath.cs` (hỗ trợ cộng `+22 DIP` cho chấm Mic Privacy và tính kích thước pill `Recording`/`SystemFlyout`).
  - *Mới:* `Capture/CaptureModels.cs`, `Capture/CaptureRectNormalizer.cs`, `Config/HotkeyParser.cs`, `SystemFlyouts/BluetoothBatteryModels.cs`, `SystemFlyouts/BluetoothBatteryAlertTracker.cs`.
- **`FloatingIsland.Platform`:**
  - *Sửa:* `FloatingIsland.Platform.csproj` (thêm `ScreenRecorderLib`, `System.Management` nếu dùng WMI).
  - *Mới:*
    - `Capture/WindowAffinityHelper.cs`
    - `Capture/IScreenshotService.cs`, `Capture/ScreenCaptureService.cs`
    - `Capture/IScreenRecorderService.cs`, `Capture/ScreenRecorderLibService.cs`
    - `SystemFlyouts/VolumeMonitorService.cs`
    - `SystemFlyouts/BrightnessMonitorService.cs`
    - `SystemFlyouts/MicPrivacyService.cs`
    - `SystemFlyouts/BluetoothBatteryService.cs`
    - `Windowing/GlobalHotkeyService.cs`
    - `Windowing/WindowsStartupService.cs`
- **`FloatingIsland.App`:**
  - *Sửa:* `Theme/LucideIcons.xaml` (thêm icon Volume, VolumeMute, Sun, Mic, MicOff, Square, Pencil, ArrowUpRight, Blur, Undo, Redo, Bluetooth, Battery), `ViewModels/NotchViewModel.cs`, `ViewModels/NowTabViewModel.cs`, `ViewModels/SettingsViewModel.cs`, `Views/NotchWindow.xaml(.cs)`, `Views/Tabs/NowTabView.xaml`, `Views/SettingsWindow.xaml(.cs)`, `App.xaml.cs`.
  - *Mới:*
    - `ViewModels/CaptureTabViewModel.cs`
    - `Views/Tabs/ScreenshotTabView.xaml(.cs)`
    - `Views/Tabs/RecordTabView.xaml(.cs)`
    - `Views/RegionSelectWindow.xaml(.cs)`
    - `Views/RecordingRegionBorderWindow.xaml(.cs)`
    - `Views/AnnotationWindow.xaml(.cs)`
- **`FloatingIsland.Tests`:**
  - *Mới:*
    - `Capture/CaptureRectNormalizerTests.cs`
    - `Config/HotkeyParserTests.cs`
    - `SystemFlyouts/BluetoothBatteryAlertTrackerTests.cs`
  - *Sửa:* bổ sung test cases mới cho `NotchStateMachineTests.cs`, `OuterPillModeResolverTests.cs`, `PillLayoutMathTests.cs` (giữ nguyên toàn bộ test cũ).

---

## 6. Phần để lại cho Builder quyết định (Left to the Builder)

- Đường dẫn SVG `StreamGeometry` chi tiết cho các icon Lucide mới (`IconVolume`, `IconVolumeMute`, `IconSun`, `IconMic`, `IconMicOff`, `IconSquare`, `IconPencil`, `IconSquareDashed`, `IconArrowUpRight`, `IconGridBlur`, `IconUndo`, `IconRedo`, `IconBluetooth`).
- Kích thước ô mosaic cụ thể cho công cụ làm mờ (gợi ý `10–14px`), bảng 5 màu nhấn chú thích (gợi ý đỏ, vàng cam, xanh lá, xanh dương, trắng) và 3 độ dày nét (`2 / 4 / 7px`).
- Giá trị debounce cụ thể cho sự kiện thay đổi Volume/Brightness liên tục (~`16–30ms`) và chu kỳ timer cập nhật đồng hồ quay (`250ms` hoặc `500ms`).
- Cơ chế quản lý bộ nhớ & kích thước thumbnail của ảnh chụp gần nhất trong tab `Screenshot` (giữ 1 ảnh full-res gần nhất trong RAM để mở `AnnotationWindow` nhanh, giải phóng ngay khi có ảnh mới).
- Cách phát hiện phiên bản `ScreenRecorderLib` ổn định mới nhất tương thích `.NET 8 win-x64` tại thời điểm `dotnet add package`.
