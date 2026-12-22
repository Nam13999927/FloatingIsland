# FloatingIsland — Bản Thiết Kế Tân Trang UI/UX & Kiến Trúc Animation (Design Document)

- **Tên tài liệu:** UI/UX Overhaul & Fixed-Canvas Spring Architecture
- **Ngày lập:** 2026-12-22
- **Liên quan:** [2026-12-22-floating-island-design.md](2026-12-22-floating-island-design.md)
- **Nền tảng:** Windows 10 (1903+) / Windows 11 — **C# + WPF (.NET 8)**
- **Phạm vi:** Nâng cấp toàn bộ lớp giao diện (`NotchWindow`, các tab bên trong, `IncomingPopupWindow`, `SettingsWindow`), cơ chế theo dõi con trỏ và animation lò xo GPU. Không thay đổi backend cục bộ đã có.

---

## 1. Mục tiêu & Lý do (Intent & Why)

Dựa trên phân tích trực tiếp video trải nghiệm **CiiBoard** do người dùng cung cấp và đối chiếu với mã nguồn hiện tại của `FloatingIsland`, người dùng xác định 2 giá trị cốt lõi cần đạt được:
1. **Animation lò xo mượt mà, không giật, không lặp lỗi:** Khắc phục triệt để lỗi nghiêm trọng hiện tại khi giữ chuột kịch trần ở mép trên (`Y = 0`) khiến khung Island tự nhảy phồng/xẹp liên tục (do vừa đổi `Window.Width` + `SetWindowPos` mỗi khung hình vừa hiển thị sớm `ExpandedView` rộng hơn cửa sổ khiến nền đen lệch khỏi con trỏ và kích hoạt vòng lặp `MouseEnter` ↔ `MouseLeave`).
2. **Bộ khung & bố cục hiện đại, thoáng mắt, đồng nhất:** Đưa thẩm mỹ của cả Island lẫn cửa sổ `SettingsWindow` lên chuẩn gọn gàng, sang trọng, nhiều khoảng thở ngang tầm CiiBoard — trong khi vẫn giữ trọn 100% định hướng **cục bộ** (`LocalSend v2 LAN`, `IncomingPopup`, `AI Agent hooks/watchers` cho Antigravity & Codex, `Clipboard`, `Notes`, `Telegram` 1 chiều).

---

## 2. Phạm vi: Goals, Non-Goals & Anti-Goals

### Goals (Mục tiêu bắt buộc)
- Chuyển `NotchWindow` sang kiến trúc **Fixed-Canvas** (cửa sổ cố định kích thước, tuyệt đối không resize/move HWND trong khi animate) kết hợp xuyên chuột (`WM_NCHITTEST` → `HTTRANSPARENT`).
- Xây dựng bộ theo dõi con trỏ hình học **`IslandPointerTracker`** dùng Win32 `GetCursorPos` + vùng đệm hysteresis + top-edge dwell, loại bỏ hoàn toàn hiện tượng rung/giật ở mép trên `Y = 0`.
- Hỗ trợ **2 hình thái vỏ**: **Notch** (tai thỏ ôm sát `Y = 0`, tai trên uốn lõm mượt) và **Floating Pill** (viên thuốc nổi cách mép trên `8 DIP`, có bóng đổ mềm), kèm tùy chọn tỉ lệ **`IslandScale` (`70%–100%`)** và chế độ **`MakeRoom`** (*Make room for other windows*: tự ẩn gọn khi có cửa sổ phóng to, trồi ra mượt khi giữ chuột ở mép trên hoặc kéo tệp lên giữa đỉnh).
- Engine chuyển động lò xo GPU 60–120fps đồng bộ **clip biên vỏ Island + crossfade/slide nội dung**, tự co giãn kích thước mượt theo từng tab/trạng thái.
- Thống nhất ngôn ngữ bố cục tối giản, thoáng mắt kiểu CiiBoard cho tất cả các view: `Now`, `Clipboard`, `File Tray` (tách tab riêng kiểu Bookmarks), `Notes`, `LocalSend`, `Drop-to-Send`, `Screenshot / Record preview`, và `IncomingPopupWindow`.
- **Chuyển động & hiển thị ngoài vỏ (Outer Island):**
  - Áp dụng **hệ thống ưu tiên 3 tầng** rõ ràng cho vỏ thu gọn (`P1: Nhạc / Video đang phát` > `P2: Thông báo khoảnh khắc ngắn như Đã copy / AI vừa Done / LocalSend vừa xong` > `P3: Trạng thái nền như AI Working / Đang gửi / Đồng hồ`).
  - Hiển thị **ảnh bìa / thumbnail + tên bài hát hoặc tên video (+ nghệ sĩ) + sóng nhạc thích ứng màu ảnh bìa (Album-Art Adaptive Spectrum Visualizer)** ngay ngoài vỏ thu gọn.
  - Hiện toast **`Đã copy`** (kèm loại & kích thước: ký tự / độ phân giải ảnh / số tệp) mỗi khi người dùng copy trên Windows.
- **Synced Lyrics trong Tab `Now`:** Bố cục 2 cột kiểu Apple Music / CiiBoard khi có nhạc (Media player + nút tròn Play/Pause trắng bên trái; **lời bài hát đồng bộ từng dòng** tự cuộn mượt với gradient mờ mép trên/dưới bên phải), lấy từ cache cục bộ + API mã nguồn mở **LRCLIB** (chỉ đọc, không tài khoản, có công tắc bật/tắt trong Settings).
- **Thiết kế lại `SettingsWindow` hiện đại:** sidebar trái, khung **Live Preview** ở đầu mục `Dynamic Island`, bộ điều khiển tự vẽ (`ModernToggleSwitch`, `SegmentedControl`), style tối đồng bộ cho `ComboBox`/`Slider`/`TextBox`, thanh tiêu đề tối DWM.

### Non-Goals (Không làm trong đợt này)
- **Bỏ thanh Top Bar kiểu macOS** (người dùng đã xác nhận không cần làm thanh ngang phủ suốt mép trên đẩy cửa sổ phóng to xuống).
- Chưa làm **Light theme** hoặc **Island Skins** dạng ảnh nền/hiệu ứng nhạc phức tạp (tập trung làm sắc nét tuyệt đối nền **Obsidian Dark**; token màu vẫn tách sẵn trong `DesignTokens.xaml` để mở rộng sau).
- Không thay đổi giao thức mạng LocalSend v2, Named Pipe hooks, Clipboard store, Notes store, Telegram notifier.
- Chưa triển khai engine chụp/quay màn hình Chặng 3 (giữ thẻ xem trước sạch đẹp, đồng bộ thiết kế mới).

### Anti-Goals (Các lỗi không được phép xuất hiện)
- Tuyệt đối không thay đổi `Window.Width` / `Window.Height` hoặc gọi `SetWindowPos` trong callback animation.
- Tuyệt đối không dựa đơn thuần vào `Window.MouseEnter` / `Window.MouseLeave` của WPF để quyết định mở/đóng Island.
- Không giữ nút giãn đẩy ngang (`ExpandingPillButton`) gây xô lệch thanh điều hướng bên trong Island khi hover.
- Không gắn `DropShadowEffect` lên container chứa văn bản (gây mờ/vỡ ClearType) — bóng đổ chỉ được gắn trên lớp nền riêng phía sau nội dung.
- Không giữ bất kỳ control trắng mặc định nào của WPF (`CheckBox`, dropdown `ComboBox`, scrollbar sáng) lọt vào `SettingsWindow` hoặc Island.

---

## 3. Ràng buộc kỹ thuật (Constraints)

1. **Giữ nguyên stack sạch:** C# / WPF (.NET 8), `PerMonitorV2`, `UseLayoutRounding="True"`, `SnapsToDevicePixels="True"`, `ClearType`, font **Inter** (fallback `Segoe UI Variable`), icon vector Lucide.
2. **Tương thích ngược dữ liệu người dùng:** Mọi cài đặt mới trong `AppSettings` đều có giá trị mặc định an toàn để đọc được file `settings.json` cũ mà không mất cấu hình.
3. **Không phá vỡ hợp đồng `NotchStateMachine` cũ:** Giữ nguyên các giá trị enum `NotchDisplayMode.AutoSlim`, `NotchDisplayMode.AlwaysFullPill` và toàn bộ hành vi hiện tại trong `NotchStateMachineTests` khi bổ sung chế độ `MakeRoom` và trạng thái `AutoHidden`. *(Với `SettingsStoreTests`: xem quyết định cập nhật mặc định `MakeRoom` ở Mục 7.)*
4. **Đa màn hình & DPI (100%–200%):** Mọi phép quy đổi tọa độ chuột (`GetCursorPos` — physical px) ↔ canvas logic (`DIP`) phải sử dụng đúng `DpiScale` của màn hình đang neo Island và cập nhật khi `DisplaySettingsChanged`.
5. **Quyền riêng tư cho Synced Lyrics:** Windows SMTC không cung cấp sẵn lời bài hát từ Apple Music / Spotify / YouTube. Do đó tính năng lời bài hát đồng bộ sử dụng **cache cục bộ** kết hợp truy vấn HTTPS chỉ-đọc tới **LRCLIB** (`https://lrclib.net/api/get`, mã nguồn mở, không cần đăng nhập/API key, chỉ gửi `track_name`, `artist_name`, `duration`). Có công tắc `Đồng bộ lời bài hát (LRCLIB)` trong Settings để người dùng tắt hoàn toàn nếu muốn chế độ offline tuyệt đối.

---

## 4. Các hướng tiếp cận đã cân nhắc (Approaches)

| Hướng | Mô tả | Đánh đổi | Kết luận |
| :--- | :--- | :--- | :--- |
| **Hướng 1 — Fixed-Canvas WPF + Tân trang đồng bộ Island & Settings *(Đã chọn)*** | Dùng cửa sổ canvas cố định + `WM_NCHITTEST` + `IslandPointerTracker`, morph vỏ bằng lò xo GPU, thiết kế lại toàn bộ các tab (tách `File Tray`), `IncomingPopupWindow`, và `SettingsWindow` (sidebar + Live Preview + custom toggles). | Chạm sâu toàn bộ lớp UI trong một đợt nhưng giữ nguyên mức RAM nhẹ (~40–60MB), không đổi backend, sửa dứt điểm lỗi giật và nâng thẩm mỹ toàn diện. | **Đã chọn (bỏ Top Bar)** |
| **Hướng 2 — Chỉ sửa Fixed-Canvas & Island (giữ nguyên Settings & 1 kiểu Notch)** | Chỉ áp dụng Fixed-Canvas, sửa lỗi mép trên và bố cục tab; không thêm `Floating Pill` và giữ nguyên `SettingsWindow` kiểu cũ. | Nhanh hơn, ít file sửa hơn nhưng thiếu tính đồng bộ thẩm mỹ (mở Cài đặt vẫn thô, thiếu kiểu Pill). | Không chọn |
| **Hướng 3 — Chuyển lớp UI sang WebView2 (React / Tailwind / Framer Motion)** | Giữ backend C# .NET 8, vẽ lại Island & Settings bằng Web UI nhúng WebView2. | Dễ tạo hiệu ứng web nhưng tốn thêm ~120–200MB RAM chạy nền, dễ lỗi click-through vùng trong suốt và kéo-thả tệp ra app khác trên Windows. | Không chọn |

**Quyết định:** Triển khai **Hướng 1**, **không bao gồm thanh Top Bar kiểu macOS**.

---

## 5. Kiến trúc kỹ thuật chi tiết

### 5.1. Fixed-Canvas `NotchWindow` & Cơ chế xuyên chuột (`WM_NCHITTEST`)

- **Kích thước canvas cố định:** `700 × 460 DIP` (đủ chứa trạng thái lớn nhất `560 × 316` ở `100%` + `TopOffset` + lề bóng đổ `24 DIP` mỗi phía).
- **Vị trí HWND:** Canh giữa theo chiều ngang của màn hình được chọn (`MonitorBounds`), `Top = MonitorBounds.Top`.
- **Nguyên tắc vàng:** `SetWindowPos` **chỉ** chạy khi khởi tạo cửa sổ, khi hệ thống phát `SystemEvents.DisplaySettingsChanged`, hoặc khi người dùng đổi màn hình hiển thị trong Settings. **Tuyệt đối không gọi trong vòng lặp animation.**
- **Xuyên chuột & Drag-Drop khi ẩn:**
  - Cửa sổ giữ `AllowsTransparency="True"`, `Background="Transparent"`.
  - Gắn `HwndSource.AddHook` xử lý `WM_NCHITTEST (0x0084)`: chuyển tọa độ điểm màn hình sang DIP tương đối trên canvas; nếu điểm nằm **ngoài** hình chữ nhật vỏ Island hiện tại (có trừ vùng lề bóng đổ) **và** không nằm trong dải nhận kéo-thả đỉnh → trả `HTTRANSPARENT (-1)` để click/scroll rơi thẳng xuống cửa sổ bên dưới (như tab trình duyệt).
  - *Ghi chú kỹ thuật (builder decision):* Đặt một dải `Rectangle` siêu mảnh **`220 × 3 DIP`** màu `#01000000` (alpha = 1/255, vô hình với mắt nhưng hợp lệ cho OLE DragDrop) canh giữa đỉnh `Y = 0..3 DIP` để Windows vẫn gửi `DragEnter` khi người dùng kéo file lên mép trên ở trạng thái `AutoHidden` (`MakeRoom`). Khi `IsWindowMovingOrResizing == true` thì tạm tắt `IsHitTestVisible` của dải này (hoặc bỏ qua trong handler) để không cản Windows Aero Snap.

### 5.2. Bộ theo dõi con trỏ không giật (`IslandPointerTracker`)

Tách logic thuần (không phụ thuộc WPF, dễ unit-test) vào **`FloatingIsland.Core/Notch/IslandPointerTracker.cs`**, lấy tọa độ chuột thật qua helper Win32 `GetCursorPos` trong **`FloatingIsland.Platform`**. Chu kỳ kiểm tra khoảng **`25ms`** (chỉ khi không ngủ đông; có thể giảm tần suất khi `Hidden` ở Exclusive Fullscreen).

Quy đổi tọa độ:
```
cursorDipX = (cursorPx.X - monitorBounds.Left) / dpiScale - canvasLeftInMonitorDip
cursorDipY = (cursorPx.Y - monitorBounds.Top) / dpiScale
```
Trong đó `canvasLeftInMonitorDip = (monitorWidthDip - canvasWidthDip) / 2.0`.

Quy tắc đánh giá trạng thái con trỏ (`EvaluatePointer`):

| Trạng thái Island hiện tại | Vùng kích hoạt (tính bằng DIP trên canvas) | Điều kiện vào |
| :--- | :--- | :--- |
| **`AutoHidden`** (`MakeRoom`) | Dải giữa đỉnh: `[CenterX - 110, CenterX + 110] × [0, 4]` | Giữ chuột liên tục **`120ms` (dwell)**. Tắt hoàn toàn khi `IsWindowMovingOrResizing == true`. |
| **`FullPill` / `UltraThinStrip`** | Khung vỏ hiện tại đệm ngang `±4 DIP`, **khóa cạnh trên về `Y = 0`** (dù ở chế độ `Pill` có `TopOffset = 8 DIP`, đẩy chuột kịch trần phía trên viên thuốc vẫn mở ngay) | Vào ngay lập tức (không cần dwell) khi `IsWindowMovingOrResizing == false`. |
| **`Expanded` / `DropToSend`** | **Hợp (Union)** của khung vỏ hiện tại **và** khung vỏ đích, đệm thêm **`14 DIP`** trái / phải / dưới, **khóa cạnh trên về `Y = 0`** | Giữ mở ổn định xuyên suốt quá trình morph kích thước và khi giữ chuột kịch trần `Y = 0`. |

Quy tắc giữ mở & thu gọn:
- **Độ trễ thu gọn (`collapseDelay`):** `300ms` sau khi con trỏ rời hẳn khỏi vùng giữ mở.
- **Khóa giữ mở (không tự thu):** khi `IsKeyboardFocusWithin == true` (đang gõ ô tìm kiếm, ghi chú, hoặc text LocalSend), khi đang mở `ContextMenu` / `Popup` con, hoặc khi `IsInternalDragActive == true` (đang kéo tệp từ Clipboard / File Tray ra app khác).
- **Thu gọn chủ động:** nhấn phím `Esc` (khi focus nằm trong Island) hoặc `Window_Deactivated` khi con trỏ cũng đang nằm ngoài vùng giữ mở.
- **Tránh xung đột `DragLeave`:** Khi đang ở `DropToSend`, kiểm tra vị trí con trỏ tương đối theo vùng giữ mở rộng hơn để không nhấp nháy lúc di chuyển giữa các ô thả.

### 5.3. Hệ thống Spring Morph, Geometry Clipping & Crossfade

Sử dụng lại nền tảng `SpringScalar` / `SpringAnimator` (`CompositionTarget.Rendering`), mở rộng các kênh chuyển động đồng bộ:

- **Kênh vỏ (Shell channels)** — `stiffness = 380, damping = 30` (nhanh, dứt khoát, không nảy lố):
  - `Width`, `Height`, `TopOffset`, `CornerRadius`, `EarRadius`, `ShellOpacity`.
- **Kênh nội dung (Content channels)** — `stiffness = 460, damping = 36`:
  - `ContentOpacity`: fade `0 → 1` khi mở/đổi tab; fade nhanh về `0` khi bắt đầu thu gọn để chữ không bị nén/cắt xấu.
  - `ContentTranslateY`: trượt nhẹ `-6 DIP → 0` khi mở.
- **Tách lớp bóng đổ (tránh mờ chữ):**
  - `ShadowLayer` (chứa `NotchChrome` bản nền có `DropShadowEffect` dịu khi ở chế độ `Pill` hoặc khi `Expanded`) nằm **sau** `ContentHost`.
  - `NotchChrome` (bản hiển thị màu nền `#0C0C0F` + viền mảnh `1px` `#1AFFFFFF`) nằm giữa.
  - `ContentHost` nằm trên cùng, nhận `Clip = chrome.CreateClipGeometry()` (cập nhật đồng bộ mỗi frame theo `Width`, `Height`, `CornerRadius`, `EarRadius`, `Shape`), **không** có `DropShadowEffect`.
- **Hình thái `IslandShape` trong `NotchChrome`:**
  - **`Notch`:** `TopOffset = 0`, hai vai trên uốn lõm mượt (`EarRadius = 8` khi gọn, `12` khi mở), bo đáy `16` khi gọn / `22` khi mở, viền mảnh chỉ vẽ hai cạnh bên và đáy (mở hở ở mép trên `Y = 0`).
  - **`Pill`:** `TopOffset = 8 DIP`, `EarRadius = 0`, bo đều 4 góc (`Height / 2` khi gọn, `22` khi mở), viền mảnh khép kín 4 cạnh, bóng đổ mềm (`BlurRadius = 22, ShadowDepth = 6, Opacity = 0.42`).

### 5.4. Bảng kích thước thích ứng & Quy tắc `IslandScale`

> **Quyết định của kiến trúc sư (bạn xem qua nếu muốn đổi):** `IslandScale` (`0.70–1.00`) **chỉ áp dụng cho các trạng thái thu gọn** (`FullPill`, `UltraThinStrip`, `AutoHidden`). Các trạng thái mở (`Expanded` và `DropToSend`) **luôn giữ nguyên 100%** kích thước cơ sở bên dưới để chữ, nút bấm và sidebar `132 DIP` không bao giờ bị co nhỏ khó đọc hoặc tràn bố cục ở mức `70%`.

| Trạng thái / Tab | Kích thước cơ sở (`W × H DIP`) | Nhân `IslandScale`? | `TopOffset` (`Notch` / `Pill`) | Bo góc (`Notch` đáy / `Pill`) |
| :--- | :--- | :---: | :--- | :--- |
| `AutoHidden` (`MakeRoom`) | `140 × 0` | Có | `-10` / `-12` | `6` / `6` |
| `UltraThinStrip` (kế thừa `AutoSlim`) | `130 × 6` | Có | `0` / `0` | `3` / `3` |
| `FullPill` — Idle (Đồng hồ) | `204 × 32` (`Notch`) / `196 × 32` (`Pill`) | Có | `0` / `8` | `16` / `16` |
| `FullPill` — P2 Toast (`Đã copy`, v.v.) | `248 × 32` (tự co gọn theo chữ, tối đa `290`) | Có | `0` / `8` | `16` / `16` |
| `FullPill` — P1 Media / Video đang phát | `296 × 34` (tự co giãn `250–320`) | Có | `0` / `8` | `17` / `17` |
| `FullPill` — P3 AI `Working` / LocalSend | `240 × 32` | Có | `0` / `8` | `16` / `16` |
| `Expanded` — `Now` (có phiên media `HasMedia`) | `560 × 278` *(+64px nếu đang có AI sessions)* | Không (100%) | `0` / `8` | `22` / `22` |
| `Expanded` — `Now` (không có media) | `540 × 236` | Không (100%) | `0` / `8` | `22` / `22` |
| `Expanded` — `Clipboard` | `560 × 304` | Không (100%) | `0` / `8` | `22` / `22` |
| `Expanded` — `File Tray` | `560 × 292` | Không (100%) | `0` / `8` | `22` / `22` |
| `Expanded` — `Notes` | `560 × 304` | Không (100%) | `0` / `8` | `22` / `22` |
| `Expanded` — `LocalSend` | `560 × 316` | Không (100%) | `0` / `8` | `22` / `22` |
| `Expanded` — `Screenshot` / `Record` | `460 × 220` | Không (100%) | `0` / `8` | `22` / `22` |
| `DropToSend` | `484 × 212` | Không (100%) | `0` / `8` | `22` / `22` |

### 5.5. Thứ tự ưu tiên hiển thị ngoài Dynamic Island (3 tầng)

Cơ chế chọn nội dung hiển thị trên vỏ thu gọn (`OuterPillModeResolver` trong `FloatingIsland.Core/Notch/`, pure logic dễ unit-test) tuân theo đúng **thứ tự ưu tiên 3 tầng** người dùng yêu cầu:

| Tầng | Loại nội dung | Điều kiện kích hoạt | Nội dung hiển thị ngoài vỏ |
| :--- | :--- | :--- | :--- |
| **Ưu tiên 1 (Cao nhất)** | **Nhạc / Video đang phát** | `Media.IsPlaying == true` (Apple Music, Spotify, YouTube, Edge/Chrome, VLC...) | `[Thumbnail 20×20 bo 5px]` + **Tên bài / Tên video** (Bold `#F4F4F7`) + *Nghệ sĩ* (Muted `#9A9AA8`, ẩn nếu video không có artist) + **4 thanh sóng nhạc thích ứng màu ảnh bìa** (`Album-Art Adaptive Spectrum`). |
| **Ưu tiên 2 (Khoảnh khắc ngắn ~`1.8–2.0s`)** | **Sự kiện tức thời (Transient Toast)** | Không có P1 đang phát **và** vừa có sự kiện ngắn: **(a) Copy Clipboard** (`Đã copy`), **(b) AI vừa xong** (`Done`), hoặc **(c) LocalSend vừa gửi/nhận xong** | Ví dụ Copy: `[Vòng tròn #22222A + icon Copy]` + **`Đã copy`** (Bold) + `Văn bản · 13 ký tự` / `Ảnh · 1920 × 1080` / `2 tệp` (Muted). Tự biến mất mượt sau `1.8s`. |
| **Ưu tiên 3 (Nền / Liên tục)** | **Trạng thái kéo dài & Rảnh** | Không có P1 và không có P2 đang chạy | Theo thứ tự: **(1)** AI đang `Working` (`[Icon agent] [Workspace] [chấm/nhãn Working]`) → **(2)** LocalSend đang gửi (`[Icon Send] [% tiến trình]`) → **(3)** Rảnh (`[chấm trạng thái] [Đồng hồ tabular]`). |

- **Hành vi Peek khi bật `MakeRoom` (có cửa sổ phóng to):**
  - Khi ở trạng thái `AutoHidden` và phát sinh sự kiện **P2** (như bấm `Ctrl+C` → `Đã copy`), Island tự **trồi mượt xuống trong `1.8s`** (`TopOffset` từ `-10` → `0`/`8`) rồi thu gọn lại để người dùng luôn có phản hồi thị giác ngay cả khi trình duyệt/IDE đang phóng to.
  - Khi đang phát nhạc (**P1**) ở chế độ `MakeRoom`: nếu không có cửa sổ phóng to thì luôn hiện Media; nếu có cửa sổ phóng to thì tuân theo cài đặt `MakeRoom` (ẩn nhường chỗ tab, trồi ra ngay khi rê đỉnh hoặc khi tắt `MakeRoom`).
- *Trong tab **`Now`** (khi mở rộng):* vùng Media + Lyrics vẫn hiển thị theo **`HasMedia`** *(quyết định đã chốt)* để khi bấm Pause (`❚❚`), nút Play không biến mất dưới con trỏ.

### 5.6. Sóng nhạc thích ứng ảnh bìa (Album-Art Adaptive Spectrum Visualizer)

- **`AlbumPaletteExtractor` (`FloatingIsland.Core/Media/` — pure C# có unit test):**
  - Nhận mảng pixel RGBA của thumbnail `AlbumArt` (thu nhỏ nội bộ về tối đa `24×24` để xử lý `< 1ms` trên background thread).
  - Rút trích các tông màu đại diện theo nhóm hue/luma (bỏ qua pixel quá tối/gần đen `#0C0C0F` và gần trắng gắt), cân chỉnh HSL (`L ∈ [0.48, 0.72]`, `S ≥ 0.35`) để màu luôn tươi, sắc nét trên nền đen Obsidian.
  - Nội suy ra **4 màu gradient ngang** cho 4 thanh sóng (tương tự sóng xanh-xám-nâu và nâu-vàng-lục trong ảnh tham chiếu); fallback bảng màu mềm (`#60A5FA → #818CF8 → #A78BFA → #34D399`) khi video/bài hát không có ảnh bìa.
- **Nâng cấp `SpectrumBars.cs` & `WasapiSpectrumService.cs`:**
  - `WasapiSpectrumService` xuất 4 band tần số cân đối (bass → low-mid → high-mid → treble) phản ứng mượt với cả nhạc lẫn âm thanh video đang phát.
  - `SpectrumBars` nhận `BarColors` (`Color[]` cho từng thanh, bo tròn `barW / 2`), tự làm mượt chuyển màu (color lerp ~`250ms`) mỗi khi đổi bài/video mới.

### 5.7. Đồng bộ lời bài hát (Synced Lyrics Engine)

- **`MediaSessionService` & Nội suy thời gian phát:**
  - Mở rộng `MediaTrackInfo` bổ sung `AlbumTitle` và `TimelineLastUpdatedUtc` (từ `GlobalSystemMediaTransportControlsSessionTimelineProperties.LastUpdatedTime`).
  - Khi `IsPlaying == true`, `NowTabViewModel` nội suy `CurrentPosition = Position + (UtcNow - TimelineLastUpdatedUtc)` theo chu kỳ `100ms` (kẹp trong `[0, EndTime]`), giúp cả thanh tiến trình (`1:04 / 3:28`) lẫn dòng lyric cuộn khớp sát thời gian thực.
- **`LrcParser` & `SyncedLyricsService` (`FloatingIsland.Core/Media/`):**
  - `LrcParser` (pure C#, có unit test): phân tích định dạng `[mm:ss.xx]` / `[mm:ss.xxx]` (kể cả nhiều timestamp trên 1 dòng), sắp xếp tăng dần và tìm nhanh `ActiveLineIndex` theo `CurrentPosition`.
  - `SyncedLyricsService`:
    1. Tra cứu cache cục bộ tại `%LOCALAPPDATA%\FloatingIsland\lyrics-cache\` trước (0 độ trễ khi nghe lại).
    2. Nếu chưa có và `Settings.LyricsSyncEnabled == true`: gọi HTTPS chỉ-đọc `GET https://lrclib.net/api/get?track_name=...&artist_name=...&duration=...` (timeout `4s`, hủy tự động qua `CancellationToken` khi đổi bài). Nếu trả `404`, thử fallback 1 lần với `/api/search` sau khi làm sạch hậu tố như `(Official Video)` / `[MV]`.
    3. Ưu tiên `syncedLyrics`; nếu bài chỉ có `plainLyrics` vẫn hiển thị dạng cuộn tĩnh. Lưu kết quả (kể cả trạng thái "không tìm thấy" trong 24h) vào cache cục bộ để không lặp request thừa.

---

## 6. Hệ thống thẩm mỹ & Bố cục chi tiết

### 6.1. Bảng màu Obsidian & Elevation (`DesignTokens.xaml`)

| Vai trò | Token | Mã màu |
| :--- | :--- | :--- |
| Nền vỏ Island / Settings | `NotchBgColor` | `#0C0C0F` |
| Viền vỏ nổi (rim) | `ShellRimColor` | `#1AFFFFFF` |
| Nền Sidebar (tab & Settings) | `SidebarBgColor` | `#131318` |
| Nền Card chuẩn | `CardBgColor` | `#1A1A21` |
| Nền Card hover | `CardHoverBgColor` | `#22222B` |
| Nền Item đang chọn | `CardSelectedBgColor` | `#262836` |
| Viền mảnh nội bộ | `HairlineColor` | `#12FFFFFF` |
| Viền nét đứt (drop / empty slot) | `DashedBorderColor` | `#2AFFFFFF` |
| Viền nét đứt khi hover/drag | `DashedHoverColor` | `#60A5FA` |
| Chữ chính / phụ / mờ | `TextPrimary` / `Secondary` / `Muted` | `#F4F4F7` / `#9A9AA8` / `#6E6E7D` |
| Primary Accent | `AccentPrimaryColor` | `#4F7CFF` |
| Status `Working` (nền / chữ) | `WorkingBg` / `WorkingFg` | `#252A4A` / `#93A3FF` |
| Status `Done` (nền / chữ) | `DoneBg` / `DoneFg` | `#132E20` / `#4ADE80` |
| Status `Error / Rec` (nền / chữ) | `DangerBg` / `DangerFg` | `#3A171C` / `#F87171` |
| Status `Warning` | `AccentAmberColor` | `#F59E0B` |

### 6.2. Thanh điều hướng trên cùng trong Island (cao `44 DIP`, bố cục tĩnh)

Loại bỏ hoàn toàn hiệu ứng đẩy ngang của `ExpandingPillButton`. Thay bằng thanh điều hướng tĩnh, căn chuẩn:

```text
╭───────────────────────────────────────────────────────────────────╮
│  ( [♪ Now]  [📋]  [🔖]  [📝] )                   (⇄•) (📷) (⏺) (⚙) │
├───────────────────────────────────────────────────────────────────┤
│                       Nội dung Tab hiện tại                       │
╰───────────────────────────────────────────────────────────────────╯
```

- **Cụm trái (Capsule `#15151B`, bo `999`, viền `#12FFFFFF`):** chứa 4 tab chính: `Now`, `Clipboard`, `File Tray`, `Notes`. **Chỉ tab đang mở** hiển thị `[Icon 13px + Nhãn chữ]` trên nền `#252530` bo `999`; các tab còn lại là icon tĩnh `30×30` (có Tooltip + hover sáng nền nhẹ, không đổi chiều rộng làm xô lệch hàng).
- **Cụm phải:** 4 nút tròn tĩnh `28×28` gồm `LocalSend` (chấm xanh `#4ADE80` nhỏ góc trên khi có ≥1 thiết bị LAN; sáng nền `#252530` khi đang mở tab `LocalSend`), `Chụp`, `Quay`, `Cài đặt`.

### 6.3. Bố cục từng Tab bên trong Island

#### Tab `Now` (Media + Synced Lyrics 2 cột khi có nhạc; AI Sessions thoáng rộng)

**Trường hợp 1 — Khi đang có phiên Media (`HasMedia == true`, bám sát ảnh mẫu Apple Music):**
```text
┌───────────────────────────┬───────────────────────────────────────┐
│  [Art 44]  rêu xanh trên… │  ≡ Lyrics                             │
│            marzuz — ả     │    Nước bao quanh rung rinh mà sao…   │
│            Apple Music    │    Nếu đi qua xin hãy thôi dừng lại   │
│                           │    Vì bàn tay em chỉ biết khiến…      │
│  1:04 ━━━━━░░░░░░░░ 3:28  │  ▶ Điều tốt nhất là đừng để nhuốm màu │  ← Trắng Bold, tự cuộn
│                           │    Giọng hát của em màu xanh lục      │    vào giữa, OpacityMask
│       [⏮]  ( ❚❚ )  [⏭]    │    Trở trôi trên mặt nước             │    mờ dần mép trên/dưới
├───────────────────────────┴───────────────────────────────────────┤
│  AI sessions (chỉ hiện dải gọn khi có phiên AI)   [Working] 0:42  │
└───────────────────────────────────────────────────────────────────┘
```
- Nút tròn **`Play/Pause`** (`34×34`, nền trắng `#F4F4F7`, icon tối `#0C0C0F`) nổi bật ở giữa hai nút `Prev`/`Next`, tạo điểm nhấn thị giác chuẩn CiiBoard/Apple Music.
- Nếu là video YouTube/nội dung không có lời bài hát: cột phải hiển thị gọn `"Chưa có lời bài hát cho nội dung này"` (hoặc tự động nhường cột phải cho danh sách **AI Sessions** nếu đang có phiên AI hoạt động!).

**Trường hợp 2 — Khi không có phiên Media (`HasMedia == false`):**
```text
┌───────────────────────────────────────────────────────────────────┐
│  02:42 · Thứ Ba, 22/12                      ● LocalSend LAN bật   │  ← 36px gọn
├───────────────────────────────────────────────────────────────────┤
│  AI sessions                                         2 · Xóa xong │
│  ┌──────────────────────────────────────────────────────────────┐ │
│  │ (A)  FloatingIsland                      [ Working ]   0:42  │ │
│  │      Antigravity · IDE                                       │ │
│  ├──────────────────────────────────────────────────────────────┤ │
│  │ (C)  api-worker                          [   Done  ]   3:15  │ │
│  │      Codex · Windows                                         │ │
│  └──────────────────────────────────────────────────────────────┘ │
│  Nhấn vào phiên để chuyển tới cửa sổ.                             │
└───────────────────────────────────────────────────────────────────┘
```

#### Tab `Clipboard` (2 cột chuẩn CiiBoard)
```text
┌──────────────┬────────────────────────────────────────────────────┐
│ Thư mục    + │  [🔍 Tìm kiếm...]                      [❚❚]  [🗑]  │
│              │  ┌──────────────────────────────────────────────┐  │
│ [▦ All    12]│  │ [Ảnh 44×32]  Image 1920 × 1080      (📌⇄✕)  │  │
│  📌 Pinned  3│  │              2 phút trước · Chrome           │  │
│  📁 Code    5│  └──────────────────────────────────────────────┘  │
│  📁 Links   4│  ┌──────────────────────────────────────────────┐  │
│              │  │ [T]  const token = ...              (📌⇄✕)  │  │
│              │  │      5 phút trước · VS Code                  │  │
│ Chế độ: RAM  │  └──────────────────────────────────────────────┘  │
└──────────────┴────────────────────────────────────────────────────┘
```
- Cột trái rộng `132 DIP`, nền `SidebarBg`.
- Các nút hành động dòng (`Pin`, `Gửi LocalSend`, `Xóa`) **ẩn mờ (`Opacity = 0`) và hiện rõ khi hover dòng** (riêng mục đang `IsPinned` vẫn giữ chấm/icon ghim mờ để dễ nhận biết).

#### Tab `File Tray` (Tách riêng từ `LocalSend`, bố cục kiểu Bookmarks)
```text
┌──────────────┬────────────────────────────────────────────────────┐
│ File Tray    │  Tổng cộng 2 tệp (4.2 MB)            Kéo ra để thả │
│              │  ┌──────────────┐ ┌──────────────┐ ┌ ─ ─ ─ ─ ─ ─ ┐ │
│  3 / 50 tệp  │  │  [📄]        │ │  [🖼]        │ │      +      │ │
│              │  │  report.pdf  │ │  banner.png  │ │  Thêm tệp   │ │
│ [Gửi tất cả] │  │  1.8 MB   ✕  │ │  2.4 MB   ✕  │ │  hoặc thả   │ │
│ [  Xóa khay] │  └──────────────┘ └──────────────┘ └ ─ ─ ─ ─ ─ ─ ┘ │
│              │                                                    │
│ Không nhân   │                                                    │
│ bản tệp gốc  │                                                    │
└──────────────┴────────────────────────────────────────────────────┘
```

#### Tab `Notes` (2 cột chuẩn CiiBoard)
```text
┌──────────────┬────────────────────────────────────────────────────┐
│ Ghi chú    + │  Tiêu đề ghi chú                                   │
│              │  ────────────────────────────────────────────────  │
│ [Ghi chú #1] │  Nội dung ghi chú nhanh, tự động lưu cục bộ...     │
│  Ghi chú #2  │                                                    │
│              │                                                    │
│              │  ────────────────────────────────────────────────  │
│ 2 ghi chú    │  Đã lưu tự động                  [📋] [⇄] [📌] [🗑] │
└──────────────┴────────────────────────────────────────────────────┘
```
- Khi chưa có ghi chú nào: vùng phải hiển thị một ô viền nét đứt gọn gàng **`+ Ghi chú mới`**.

#### Tab `LocalSend` (Gửi/nhận LAN tập trung)
```text
┌───────────────────────────────────────────────────────────────────┐
│  ● Sẵn sàng nhận HTTPS · Cổng 53317                    [↻ Quét]   │
│  ┌─────────────────────────────────────┐ ┌────────┐ ┌──────────┐  │
│  │ Nhập hoặc dán chữ để gửi...         │ │ Gửi chữ│ │ Chọn tệp │  │
│  └─────────────────────────────────────┘ └────────┘ └──────────┘  │
│  Thiết bị cùng mạng LAN                                           │
│  ┌──────────────────────────────────────────────────────────────┐ │
│  │ (📱)  iPhone của Nam              [Khay] [Thư mục] [Gửi tệp] │ │
│  │       192.168.1.24 · Online                                  │ │
│  └──────────────────────────────────────────────────────────────┘ │
│  Đang gửi report.pdf... 64%  [██████████████░░░░░░]       [Hủy]   │
└───────────────────────────────────────────────────────────────────┘
```

- **Chọn thiết bị nhận khi có ≥2 thiết bị LAN** *(quyết định của kiến trúc sư)*: Bổ sung `SelectedPeer` dùng chung trong `LocalSendTabViewModel` (tự chọn nếu chỉ có đúng 1 thiết bị online; click vào dòng thiết bị để chọn làm đích mặc định). Khi bấm `[Gửi chữ]` / `[Chọn tệp]` ở `LocalSend` hoặc `[Gửi tất cả]` ở `File Tray` mà chưa chọn đích (và có ≥2 thiết bị), mở menu `ContextMenu` nền tối để chọn thiết bị ngay — đồng thời khóa không cho Island tự thu gọn khi menu đang mở.

#### Trạng thái `Drop-to-Send` (khi kéo tệp/chữ lên giữa đỉnh)
```text
╭───────────────────────────────────────────────────────────────────╮
│  Thả để gửi hoặc ghim tạm                                   Esc   │
│  ┌ ─ ─ ─ ─ ─ ─ ─ ┐  ┌ ─ ─ ─ ─ ─ ─ ─ ┐  ┌ ─ ─ ─ ─ ─ ─ ─ ┐        │
│  │      [📁]     │  │      [📱]     │  │      [📱]     │        │
│  │   File Tray   │  │ iPhone của Nam│  │   MacBook     │        │
│  │ Ghim giữ tạm  │  │  Thả để gửi   │  │  Thả để gửi   │        │
│  └ ─ ─ ─ ─ ─ ─ ─ ┘  └ ─ ─ ─ ─ ─ ─ ─ ┘  └ ─ ─ ─ ─ ─ ─ ─ ┘        │
╰───────────────────────────────────────────────────────────────────╯
```

### 6.4. `IncomingPopupWindow`
- Neo tự động ngay dưới đáy Island hiện tại dựa trên `GetNotchAnchorPixels()` (đã tính sẵn `TopOffset + Chrome.Height * scale + 10px` để đúng vị trí với cả `Notch` và `Pill`, và cả khi Island đang ở `AutoHidden` thì trượt ra ngay sát đỉnh `Y = 12 DIP`).
- Áp dụng đồng bộ bảng màu Obsidian, bo góc `18 DIP`, bóng mềm trên lớp nền tách biệt với chữ, nút `Tải`/`Copy` dùng `AccentPrimary` (`#4F7CFF`) hoặc `DoneFg` (`#22C55E`) rõ ràng.

### 6.5. Cửa sổ `SettingsWindow` (`840 × 620`, DWM Dark Titlebar)
```text
┌───────────────────┬───────────────────────────────────────────────┐
│  FloatingIsland   │  Dynamic Island                               │
│  Cục bộ · v1      │  Tùy chỉnh hình thái và hành vi ở mép trên.   │
│                   │  ┌─────────────────────────────────────────┐  │
│  [Dynamic Island] │  │      ╭───────────────────────╮          │  │  ← Live Preview
│   LocalSend (LAN) │  │      │  ● 02:42   Floating   │          │  │    trên nền sáng
│   Clipboard       │  │      ╰───────────────────────╯          │  │    dịu (minh họa
│   AI Agents       │  └─────────────────────────────────────────┘  │    Notch vs Pill)
│   Telegram        │  ┌─────────────────────────────────────────┐  │
│   Giới thiệu      │  │ Hình thái          [  Pill  |  Notch  ] │  │
│                   │  │ Kích thước         ───●──── 100%        │  │
│                   │  │ Make room          (nhường chỗ app)  ●  │  │
│  [Thoát ứng dụng] │  │ Ẩn khi Fullscreen                    ●  │  │
│                   │  └─────────────────────────────────────────┘  │
└───────────────────┴───────────────────────────────────────────────┘
```
- **Tiêu đề cửa sổ tối (DWM):** gọi `DwmSetWindowAttribute` với `DWMWA_USE_IMMERSIVE_DARK_MODE = 20` để thanh tiêu đề Windows đồng nhất màu tối.
- **Custom Controls mới trong `FloatingIsland.App/Controls/`:**
  - `ModernToggleSwitch`: nút gạt iOS/CiiBoard mượt (trượt núm tròn bằng `DoubleAnimation`), thay toàn bộ `CheckBox`.
  - `SegmentedControl`: thanh chọn phân đoạn (`Pill | Notch`, `Make room | Auto-Slim | Luôn hiện`), có nền trượt nhẹ cho mục đang chọn.
  - Style tối đồng bộ cho `ComboBox` (cả popup dropdown), `Slider`, `TextBox`, `PasswordBox`, `ScrollBar`.
- **Cơ chế áp dụng:**
  - Nhóm cài đặt giao diện (`IslandShape`, `IslandScale`, `DisplayMode`, `HideOnExclusiveFullscreen`, `ShowCopyToastOnIsland`, `LyricsSyncEnabled`, `AdaptiveSpectrumColors`, `Use24HourClock`, `ShowClockSeconds`, `AnimationSpeed`, `SelectedMonitorDeviceName`): **áp dụng Live ngay lập tức** vào `NotchWindow` và khung Live Preview, đồng thời lưu tự động vào `settings.json`.
  - Nhóm hệ thống/mạng/hook/Telegram (`LocalSendPort`, `DeviceAlias`, `Clipboard`, `AI Hooks`, `Telegram`): có nút **`Lưu & Áp dụng`** rõ ràng kèm banner trạng thái ngay dưới trang tương ứng.
- **Nút `Thoát FloatingIsland`:** đặt ở đáy sidebar trái (chỉ rõ rằng đóng cửa sổ Cài đặt vẫn giữ app chạy dưới system tray).

---

## 7. Thay đổi mô hình cấu hình & trạng thái (`FloatingIsland.Core`)

1. **`AppSettings.cs`:**
   - Thêm `public enum IslandShape { Notch, Pill }`.
   - Mở rộng `NotchDisplayMode`: `{ AutoSlim, AlwaysFullPill, MakeRoom }`.
   - **Mặc định mới** *(quyết định của kiến trúc sư)*: đổi giá trị khởi tạo `AppSettings.DisplayMode` sang `NotchDisplayMode.MakeRoom` (đồng thời cập nhật assertion mặc định trong `SettingsStoreTests.Load_WhenFileDoesNotExist_ReturnsSpecDefaults`). Các file `settings.json` cũ đã ghi rõ `AutoSlim` hoặc `AlwaysFullPill` vẫn giữ nguyên lựa chọn đó khi đọc lại.
   - Thêm:
     - `public IslandShape IslandShape { get; set; } = IslandShape.Notch;`
     - `public double IslandScale { get; set; } = 1.0;` *(giới hạn `0.70`–`1.00`, áp dụng cho trạng thái thu gọn)*
     - `public bool ShowCopyToastOnIsland { get; set; } = true;` *(bật/tắt toast `Đã copy` P2 ngoài vỏ)*
     - `public bool LyricsSyncEnabled { get; set; } = true;` *(bật/tắt đồng bộ lời bài hát qua LRCLIB + cache cục bộ)*
     - `public bool AdaptiveSpectrumColors { get; set; } = true;` *(bật/tắt sóng nhạc thích ứng màu ảnh bìa)*
2. **`NotchModels.cs` & `NotchStateMachine.cs`:**
   - Thêm `NotchVisualState.AutoHidden` và hỗ trợ `HasTransientToast` trong `NotchEnvironmentSnapshot` (cho phép peek ngắn khi `MakeRoom` đang ẩn).
   - Thêm `OuterPillModeResolver.cs` trong `FloatingIsland.Core/Notch/` hiện thực đúng thứ tự `P1 (Media playing) > P2 (Transient toast ~1.8s) > P3 (AI Working / Sending / Clock)`.
   - Khi `DisplayMode == NotchDisplayMode.MakeRoom` và `HasMaximizedWindow == true`: `restingState = NotchVisualState.AutoHidden` (nhưng vẫn tự peek sang `FullPill` trong thời gian P2 toast chạy).
   - Khi `DisplayMode == NotchDisplayMode.AutoSlim` và `HasMaximizedWindow == true`: giữ nguyên `restingState = NotchVisualState.UltraThinStrip` (đảm bảo test cũ pass 100%).
   - Đổi `collapseDelay` mặc định từ `350ms` → `300ms` (hoặc giữ constructor tham số tùy chọn để test truyền `350ms` vẫn pass nguyên vẹn).
3. **`IslandPointerTracker.cs`, `AlbumPaletteExtractor.cs`, `LrcParser.cs` (mới trong `FloatingIsland.Core/`):**
   - Tách toàn bộ logic thuần (dwell/hysteresis, rút màu 4 thanh spectrum, parse & tìm dòng LRC, bộ chọn ưu tiên 3 tầng) để viết unit test đầy đủ trong `FloatingIsland.Tests/`.

---

## 8. Những chi tiết giao cho Builder quyết định

Các điểm sau builder có thể tự chọn hợp lý trong phạm vi kiến trúc đã chốt mà không cần hỏi lại người dùng:
- Chi tiết thông số easing phụ cho `ModernToggleSwitch`, `SegmentedControl`, và chuyển tab nội bộ.
- Tên lớp/method nội bộ cho `CursorPosHelper` (Win32 `GetCursorPos`), `DwmHelper` (Dark Titlebar), và `LivePreview` trong Settings.
- Path `StreamGeometry` cụ thể bổ sung vào `LucideIcons.xaml` (giữ nét `1.75px` bo tròn đồng nhất).
- Cơ chế ẩn/hiện nút hành động dòng khi hover trong `Clipboard` / `File Tray` (Trigger WPF `Opacity` + `Storyboard`).
- Cách cập nhật `settings.json` khi đổi live settings (debounced ~`250ms` để kéo slider `IslandScale` không ghi đĩa liên tục).
- Khắc phục chi tiết `IncomingPopupWindow` khi Island đang ở `AutoHidden` (neo cố định tại `Top = monitorBounds.Top + 12px` thay vì `Y = -10`).

---

## 9. Tiêu chí nghiệm thu (Verification Criteria)

1. **Hết triệt để lỗi giật mép trên:** Giữ chuột kịch trần tại `Y = 0` giữa đỉnh trong 10 giây ở cả 2 chế độ `Notch` và `Pill`, cũng như cả `MakeRoom`, `AutoSlim`, `AlwaysFullPill` → Island mở mượt đúng 1 lần và **đứng yên tuyệt đối**, không nhảy phồng/xẹp.
2. **Xuyên chuột chuẩn:** Khi Island thu gọn hoặc ẩn (`MakeRoom`), click/cuộn vào thanh tab trình duyệt hai bên hoặc ngay dưới vùng trong suốt của canvas đều ăn thẳng vào app phía sau.
3. **Animation mượt:** Không có lệnh resize `Window` hoặc `SetWindowPos` nào chạy trong callback spring; chữ sắc nét không mờ bóng đổ.
4. **Live Preview & Settings đồng bộ:** Đổi `Notch ↔ Pill`, kéo `IslandScale` (`70%–100%`), bật/tắt `Make room` đều thấy phản hồi tức thì trên cả khung Preview lẫn Island thật.
5. **Tất cả unit test pass:** `dotnet test` xanh toàn bộ (gồm cả test cũ lẫn test mới cho `IslandPointerTracker`, `OuterPillModeResolver`, `AlbumPaletteExtractor`, `LrcParser`, và `NotchStateMachine` chế độ `MakeRoom` + P2 peek).
6. **Hiển thị ngoài vỏ & Synced Lyrics:** Phát nhạc trên Apple Music/Spotify hoặc video YouTube → ngoài vỏ hiện đúng ảnh bìa + tên bài/video + 4 thanh sóng thích ứng màu ảnh bìa; bấm `Ctrl+C` khi không phát nhạc → hiện toast `Đã copy` (~1.8s); mở tab `Now` khi nghe nhạc → hiển thị bố cục 2 cột kèm lời bài hát chạy khớp thời gian phát.
