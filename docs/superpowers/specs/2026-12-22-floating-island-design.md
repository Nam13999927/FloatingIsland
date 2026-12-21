# FloatingIsland — Bản Thiết Kế Hệ Thống (Design Document)

- **Tên ứng dụng:** FloatingIsland
- **Ngày lập:** 2026-12-22
- **Nền tảng:** Windows 10 (1903+) / Windows 11 — **C# + WPF (.NET 8)** (Clean-room, độc lập)
- **Định hướng bảo mật:** 100% cục bộ cho file/clipboard/quay chụp/ghi chú; truyền file & text 2 chiều qua **LocalSend v2 (LAN)**; kết nối internet duy nhất (tùy chọn) là **Telegram Bot cá nhân** (`api.telegram.org`) cho thông báo AI Agent.

---

## 1. Mục tiêu & Lý do xây dựng (Intent & Why)

Người dùng muốn trải nghiệm **Dynamic Island / Notch** trên Windows mượt mà, sắc nét, phản hồi nhanh (60–120fps) và đa năng tương tự Ciiboard, nhưng:
1. **Loại bỏ hoàn toàn máy chủ cloud của nhà phát hành thứ 3** cho việc gửi file/text (không còn rủi ro upload bản rõ lên server bên ngoài).
2. **Thay thế hoàn toàn kênh truyền PC ↔ iPhone bằng giao thức mở LocalSend v2 (2 chiều)** để nói chuyện trực tiếp với app LocalSend có sẵn trên iPhone qua mạng LAN.
3. **Giữ trọn trải nghiệm cốt lõi đang dùng hàng ngày:** theo dõi **Antigravity & App Codex Windows** (`Working` / `Done`) và nhận thông báo tức thì về iPhone qua **Telegram Bot cá nhân**, lịch sử Clipboard cục bộ, quay/chụp màn hình cục bộ, điều khiển nhạc, và các tiện ích hệ thống gọn nhẹ.
4. **Đạt chuẩn thẩm mỹ cao cấp ("không bị dại"):** độ sắc nét chữ & icon ngang tầm app thương mại ở mọi mức DPI (100%–200%), chuyển động lò xo mượt, bố cục tinh giản.

---

## 2. Phạm vi: Goals, Non-Goals & Anti-Goals

### Goals (Mục tiêu bắt buộc)
- Thanh Notch neo mép trên màn hình với **4 chế độ thích ứng thông minh** (Full Pill, Ultra-Thin Strip khi có app phóng to, Expanded Panel, Drop-to-Send Overlay).
- Giao thức **LocalSend v2 2 chiều** hoạt động độc lập (PC → iPhone và iPhone → PC) kèm **popup xác nhận trượt ngay dưới Notch trên máy tính** (`Tải / Không` cho file; `Copy / Không` cho text).
- Đầy đủ 4 nhóm tính năng **A, B, C, D** được mô tả ở Mục 6.
- Thiết kế kiến trúc sạch, phân tách rõ UI / Core / Services ngay từ đầu để triển khai theo từng chặng mà không phải đập đi viết lại.

### Non-Goals (Không làm)
- Không tài khoản đăng nhập, không Cloud sync/share link, không Telemetry/Crash reporting gửi ra ngoài.
- Không tính năng mạng xã hội/giải trí phụ: Friends, Stories, Virtual Pets, Water reminder, Weather, Shazam, Steam game covers.
- Không hỗ trợ macOS/Linux (chỉ tập trung tối ưu sâu cho Windows 10/11).
- Không xây app iOS mới (dùng app **LocalSend** chính chủ trên iPhone cho file/text, và **Telegram** cho thông báo AI).

### Anti-Goals (Những lỗi khiến sản phẩm bị coi là thất bại)
- **Giao diện "dại dại":** chữ mờ/răng cưa do thiếu `PerMonitorV2`, icon PNG mờ hoặc emoji thô không đồng nhất, giật khung hình khi bung/thu, hoặc lộ khung chữ nhật/bóng mờ thừa quanh tai thỏ.
- **Che khuất thanh tab ứng dụng:** khi mở Chrome/VS Code/IDE phóng to (maximized) mà thanh Notch vẫn dày gây cấn nút đóng/tab (nếu đang bật chế độ auto thu mỏng).
- **Rò rỉ dữ liệu ngoài ý muốn:** không bao giờ gửi nội dung clipboard, file, ảnh chụp màn hình, hay toàn bộ source code lên bất kỳ máy chủ nào ngoài mạng LAN.
- **Vi phạm bản quyền / kém ổn định:** không sao chép mã nguồn đóng của Ciiboard, không inject vào `explorer.exe`.

---

## 3. Ràng buộc kỹ thuật & Quyền riêng tư (Constraints)

1. **Clean-room C# / WPF (.NET 8):** Xây mới hoàn toàn bằng .NET 8 SDK đã có trên máy. Có thể tham khảo ý tưởng/công thức gọi Windows API (WinRT Media, Fullscreen detection, Bluetooth battery, Volume/Brightness, Spring physics) từ dự án mã nguồn mở giấy phép MIT `datpusheen/Dynamic-Island-for-Windows`.
2. **Mạng & Tường lửa:**
   - LocalSend v2 chỉ dùng LAN: UDP Multicast `224.0.0.167:53317` và TCP HTTPS/TLS cổng `53317` (chứng chỉ tự ký P-256/RSA sinh cục bộ, đối chiếu SHA-256 fingerprint).
   - Rule Windows Firewall Inbound (nếu người dùng cấp phép) chỉ áp cho profile **`Private`**.
   - Nếu cổng `53317` đang bị app LocalSend PC chính thức chiếm dụng, app phải phát hiện rõ ràng và báo trong UI/Settings (không crash, và hỗ trợ đổi cổng hoặc tắt chế độ nhận khi cần).
3. **Kết nối Internet duy nhất:** chỉ gọi HTTPS 1 chiều tới `https://api.telegram.org` (`sendMessage`) khi người dùng chủ động nhập **Bot Token** và **Chat ID** cá nhân.
4. **Lưu trữ bí mật cục bộ:** Telegram Bot Token và khóa chứng chỉ TLS cục bộ được bảo vệ bằng Windows DPAPI (`ProtectedData.Protect`, `DataProtectionScope.CurrentUser`) dưới `%LOCALAPPDATA%\FloatingIsland\`.

---

## 4. Các hướng tiếp cận đã cân nhắc (Approaches)

| Hướng | Mô tả | Đánh đổi | Kết luận |
| :--- | :--- | :--- | :--- |
| **Hướng A — Fork Windhawk mod (`datpusheen/Dynamic-Island-for-Windows`) + Helper .NET** | Sửa file C++ Direct2D 1.93 MB chạy trên Windhawk, nối Named Pipe ra helper `.NET 8` cho LocalSend & AI. | Có sẵn nhiều tiện ích hệ thống ngay, nhưng phụ thuộc Windhawk, inject vào `explorer.exe`, sửa bố cục kiểu nút giãn chữ trên file C++ đơn 45.000 dòng rất vướng. | Không chọn |
| **Hướng B — App độc lập C# + WPF (.NET 8) từ đầu, tham khảo logic MIT *(Đã chọn)*** | Viết mới hoàn toàn bằng WPF .NET 8 (cùng nền tảng làm nên độ mượt/sắc nét của Ciiboard), tách module sạch, tích hợp sẵn LocalSend v2 + Telegram Bot + AI + Quay/chụp. | Cần xây theo lộ trình 3 chặng thay vì có 20 module phụ ngay ngày đầu, nhưng **đạt 100% độ sắc nét, không lỗi DPI/trong suốt, không cần Windhawk, dễ mở rộng sạch sẽ**. | **Đã chọn** |
| **Hướng C — WinUI 3 / Tauri / Electron** | Dùng WinUI 3 hoặc Web UI (React/Tailwind). | WinUI 3 vướng nền trong suốt cho hình tai thỏ lõm; Electron quá nặng RAM (150–300 MB); Tauri hay sượng drag-and-drop file và click-through trên Windows. | Không chọn |

---

## 5. Hệ thống thiết kế UI/UX & Trạng thái Notch thông minh

### 5.1. Chuẩn sắc nét ("Chống dại")
- **DPI:** Khai báo `PerMonitorV2` trong `app.manifest`, bật `UseLayoutRounding="True"`, `SnapsToDevicePixels="True"`, `TextOptions.TextFormattingMode="Ideal"`, `TextOptions.TextRenderingMode="ClearType"`.
- **Typography:** Nhúng sẵn bộ font **Inter** (hoặc fallback `Segoe UI Variable`) hỗ trợ dấu tiếng Việt chuẩn xác; phân cấp rõ: Tiêu đề `13px SemiBold #F4F4F7`, Phụ đề `11.5px Regular #9898A6`, Nhãn nhỏ `10.5px Medium #7A7A88`, Đồng hồ `12.5px SemiBold` (tabular numerals để số giây không bị nhảy ngang).
- **Iconography:** 100% vector `StreamGeometry` theo phong cách **Lucide** (nét đều `1.75px`, `StrokeLineCap="Round"`, `StrokeLineJoin="Round"`), không dùng PNG mờ hay emoji hệ thống làm icon nút bấm.
- **Bảng màu & Hình học:**
  - Nền Notch chính: `#0B0B0E` (tiệp màu viền đen webcam laptop).
  - Bề mặt Card nổi: `#17171C` (hover `#202027`).
  - Viền mảnh (Hairline): `1px solid #16FFFFFF` (trắng 8–9%).
  - Màu nhấn trạng thái: Xanh lá `#22C55E` (`Done` / `Sẵn sàng`), Vàng cam `#F59E0B` (`Working` / `Pin yếu`), Đỏ `#EF4444` (`Recording` / `Lỗi`), Xanh dương `#3B82F6` (`Active` / `Download`).
  - Bo góc đồng tâm: Notch mở rộng bo đáy `22px`, 2 vai trên uốn lõm mượt (`PathGeometry` concave ears) ôm sát mép trên màn hình; Card bên trong bo `14px`; nút pill bo tròn tối đa (`999px`).
- **Animation Engine:** Vòng lặp `CompositionTarget.Rendering` chạy theo đúng tần số quét màn hình (60–120Hz+) dùng mô hình **damped spring physics** (giá trị mặc định mượt, không rung lố).
  - **Expanding Hover Pills:** Các nút icon trên thanh top bar mặc định là hình tròn `30×30px`; khi hover chuột vào, pill giãn chiều rộng mượt để hiện nhãn chữ (`Clipboard`, `LocalSend`, `Notes`, `Screenshot`, `Record`, `Settings`) đồng thời đẩy nhẹ các icon kế bên.

### 5.2. Các trạng thái thích ứng của Notch (Adaptive Visibility)
Người dùng có 2 chế độ chọn trong Settings (`Chế độ hiển thị Notch`):

1. **Chế độ `Auto-Slim` (Mặc định):**
   - **Ở màn hình Desktop (hoặc không có cửa sổ nào đang phóng to/maximized trên màn hình chứa Notch):** Hiện **Full Collapsed Pill** (cao ~`34px`, rộng ~`180–260px`):
     - Khi **không phát nhạc/video**: hiển thị **Đồng hồ** (giờ:phút, tùy chọn ngày/giây) + chấm trạng thái AI nếu có phiên đang chạy.
     - Khi **đang phát nhạc/video**: hiển thị ảnh bìa thu nhỏ + tên bài hát + **thanh sóng nhạc động** (+ chấm AI nếu có).
   - **Khi có cửa sổ/tab phóng to (Maximized / Full-size window):** Tự động thu gọn mượt thành **dải tai thỏ mỏng dính (Ultra-Thin Strip)** cao ~`6–8px`, rộng ~`130px` bám sát mép trên cùng — **hoàn toàn không che thanh tab trình duyệt hay titlebar IDE**, vẫn giữ chấm màu siêu nhỏ báo trạng thái (xanh/vàng/đỏ khi AI hoặc Record đang chạy).
   - **Khi rê chuột chạm dải mỏng (hoặc chạm cạnh trên vùng Notch):** Bung mượt trực tiếp sang **Expanded Panel** (kích thước đầy đủ các tab) mà không bị khựng. Rời chuột ra ngoài (sau trễ ~`350ms` để tránh đóng nhầm) thì thu lại đúng trạng thái trước đó.
2. **Chế độ `Luôn luôn hiện đầy đủ (Always Show Full Pill)`:**
   - Giữ nguyên **Full Collapsed Pill** kể cả khi mở ứng dụng phóng to (vẫn hỗ trợ tự ẩn khi vào game/video **Exclusive Fullscreen** nếu bật tùy chọn *Ẩn khi toàn màn hình*).
3. **Trạng thái `Drop-to-Send` (vùng kích hoạt giữa mép trên):**
   - Chỉ kích hoạt khi người dùng kéo file/thư mục/text vào **vùng giữa mép trên màn hình** (rộng ~`200px` nằm ngay dưới webcam/vị trí tai thỏ), không chiếm dọc toàn bộ mép trên để tránh xung đột với tab trình duyệt hai bên và tránh kích hoạt nhầm khi kéo cửa sổ lên mép trên phóng to (*Windows Aero Snap*).
   - *(Đề xuất kỹ thuật đã chốt bởi kiến trúc sư)*: kết hợp thêm `SetWinEventHook` (`EVENT_SYSTEM_MOVESIZESTART` / `EVENT_SYSTEM_MOVESIZEEND`) để bỏ qua hoàn toàn mọi thao tác kéo-di chuyển cửa sổ Windows; ở trạng thái `Auto-Slim` (dải mỏng `6–8px`), vùng tai thỏ giữa luôn sẵn sàng nhận hover + `AllowDrop` mà không chặn khu vực tab trái/phải của ứng dụng phóng to.

---

## 6. Đặc tả chi tiết toàn bộ tính năng (Mục A, B, C, D)

### Nhóm A — Các Tab chính trên Notch

#### A1. Tab `Now` (Mặc định)
- **Media Player Card:**
  - Dùng WinRT `GlobalSystemMediaTransportControlsSessionManager` để lấy bài hát, nghệ sĩ, ứng dụng nguồn (Edge, Chrome, Spotify...), ảnh bìa, trạng thái phát/tạm dừng, thanh tiến trình (nếu nguồn hỗ trợ).
  - Nút điều khiển: `Prev`, `Play/Pause`, `Next`; click vào ảnh/tên bài hát đưa cửa sổ phát nhạc lên trước.
  - **Sóng nhạc động (Audio Spectrum):** Lấy biên độ âm thanh hệ thống qua WASAPI Loopback (`NAudio`) với bộ lọc làm mượt; tự dừng lấy mẫu khi không có media đang phát để tiết kiệm CPU (~0% khi idle).
- **AI Sessions Card (Antigravity & App Codex Windows — chế độ báo trạng thái `Working` / `Done`):**
  - Theo dõi hoàn toàn bằng **cơ chế Hook chính thức (non-blocking, fire-and-forget)** — không dò cổng nội bộ không chính thức, không chặn luồng chạy của agent:
    1. **Antigravity (`hooks.json` chính thức):** Cấu hình các sự kiện `SessionStart`, `PreInvocation`, `PostToolUse`, `Stop` gọi `FloatingIsland.Hook.exe --agent antigravity`. File hook đọc JSON từ `stdin`, bắn nhanh vào **Windows Named Pipe nội bộ** (`\\.\pipe\FloatingIsland.Hooks`, xác thực SID người dùng hiện tại), rồi in `{}` ra `stdout` và thoát ngay mã `0` trong `<50ms`.
    2. **App Codex Windows (`~/.codex/hooks.json` + fallback đọc metadata phiên cục bộ):** Cấu hình hook `SessionStart`, `PreToolUse`, `Stop` gọi `FloatingIsland.Hook.exe --agent codex` (thoát ngay mã `0`, không chặn lệnh); kết hợp `FileSystemWatcher` chỉ đọc trên `%USERPROFILE%\.codex\sessions\` để bắt trạng thái `Working` / `Done` ngay cả khi một phiên của App Codex Windows không kích hoạt CLI hook.
  - Hiển thị danh sách phiên kèm biểu tượng agent, tên workspace/thư mục, nhãn trạng thái màu (`Working` / `Done`), thời gian; **click vào phiên** để đưa cửa sổ Antigravity / Codex lên trước (không có cơ chế chặn duyệt `Allow`/`Deny` để giữ luồng làm việc nhẹ và ổn định).

#### A2. Tab `Clipboard` (Lịch sử cục bộ)
- Lắng nghe sự kiện hệ thống bằng Win32 `AddClipboardFormatListener`.
- Hỗ trợ 3 loại dữ liệu: **Text / Code**, **Hình ảnh** (tự tạo thumbnail kích thước nhỏ để cuộn mượt), và **Danh sách đường dẫn File**.
- Ghi nhận tên app nguồn (qua `GetForegroundWindow` → tên process) và thời gian tương đối (`2 phút trước`).
- Tính năng:
  - Phân chia **Thư mục / Pin** (ví dụ: `All`, `Pinned`, thư mục tự tạo).
  - Click để copy lại vào clipboard; **kéo mục ra khỏi Notch để dán/thả** vào app khác (`DragDrop.DoDragDrop`).
  - Nút **1-click gửi sang iPhone qua LocalSend** ngay trên từng mục.
  - Nút tạm dừng ghi (`Pause`) và xóa nhanh (`Clear`).
  - Chế độ lưu trữ (cấu hình trong Settings): **Chỉ lưu RAM (xóa khi thoát)** làm mặc định, hoặc **Lưu cục bộ trên ổ đĩa** (tối đa N mục, giới hạn dung lượng).

#### A3. Tab `LocalSend` (2 chiều LAN + Popup nhận trên PC + File Tray)
- **Giao thức LocalSend v2 chuẩn:**
  - **Discovery:** Phát & lắng nghe UDP Multicast `224.0.0.167:53317` + hỗ trợ HTTP/HTTPS `POST /api/localsend/v2/register` để phát hiện thiết bị 2 chiều cực nhanh (kể cả khi multicast bị trễ).
  - **Bảo mật vận chuyển:** Tự sinh cặp khóa + chứng chỉ tự ký X.509 cục bộ (SHA-256 fingerprint) lưu trong DPAPI; chạy HTTPS server nhúng trên cổng `53317` (dùng Kestrel tích hợp sẵn trong `Microsoft.AspNetCore.App` hoặc `SslStream` nhẹ) hỗ trợ cả `https` (mặc định chuẩn LocalSend v2) và fallback `http` nếu thiết bị đối tác tắt mã hóa.
  - **Chiều PC → iPhone:**
    - Kéo file/thư mục/text lên mép trên (Drop-to-Send) thả vào thẻ iPhone, **hoặc** chọn từ tab `LocalSend`, **hoặc** bấm nút gửi nhanh từ `Clipboard` / `Screenshot`.
    - Nếu gửi thư mục: liệt kê toàn bộ file kèm đường dẫn tương đối đúng chuẩn LocalSend v2 (không cần nén zip trừ khi cần).
    - Gọi `prepare-upload` → nhận token → stream upload từng file tới `/api/localsend/v2/upload` với thanh tiến trình `%` trực tiếp trên Notch và nút Hủy (`/cancel`).
  - **Chiều iPhone → PC — Popup trượt ngay dưới Notch trên máy tính:**
    - Khi iPhone gửi yêu cầu `POST /api/localsend/v2/prepare-upload` tới PC, **ngay bên dưới Notch trên màn hình máy tính** sẽ trượt xuống một **Popup xác nhận nổi** (hiệu ứng spring mượt, không cướp focus bàn phím khi đang gõ):
      - **Nếu là File (1 hoặc nhiều file):** Hiện icon thiết bị gửi (`iPhone`), tên file (hoặc `N files`), tổng dung lượng và **2 nút bấm rõ ràng:**
        - **`Tải`** (màu nhấn xanh): Trả `200 OK` + session token để iPhone bắt đầu bắn dữ liệu, popup chuyển sang thanh tiến trình `%`, lưu vào thư mục Downloads đã cấu hình (tự đổi tên tránh ghi đè), xong hiện nút **`Mở file`** / **`Mở thư mục`**.
        - **`Không`**: Trả `403 Rejected` để hủy ngay bên iPhone và đóng popup mượt.
      - **Nếu là Chữ / Text (`text/plain`):** Hiện tên thiết bị gửi + đoạn xem trước nội dung (tối đa 3 dòng) và **2 nút bấm:**
        - **`Copy`**: Chấp nhận nhận nội dung, sao chép ngay vào Clipboard máy tính (đồng thời lưu vào lịch sử tab Clipboard), hiện huy hiệu `Đã copy` rồi tự thu gọn sau 1.5 giây.
        - **`Không`**: Từ chối/bỏ qua và đóng popup.
    - *(Tùy chọn bổ sung trong Settings: "Tự động lưu/copy từ thiết bị tin cậy đã ghim fingerprint" — mặc định **TẮT** để luôn hiện popup hỏi 2 nút như yêu cầu.)*
  - **File Tray (Khay giữ tạm):**
    - Kéo file vào ô **File Tray** để ghim tạm đường dẫn (không copy nhân bản file), có thể kéo từ File Tray thả vào bất kỳ app nào (Zalo, Chrome, VS Code...) hoặc bấm nút gửi cả khay sang iPhone qua LocalSend.

#### A4. Tab `Notes` (Ghi chú nhanh cục bộ)
- Khung ghi chú dạng danh sách note ngắn / scratchpad gõ trực tiếp trên Notch.
- Tự động lưu cục bộ dạng JSON dưới `%LOCALAPPDATA%\FloatingIsland\notes.json`, có nút copy nhanh hoặc gửi nội dung note sang iPhone qua LocalSend.

---

### Nhóm B — Thanh công cụ nhanh bên phải Notch

#### B1. `Screenshot` (Chụp màn hình cục bộ)
- Bấm nút (hoặc phím tắt toàn cục) → mở lớp phủ toàn màn hình (đa màn hình) kéo chọn vùng có khung kích thước `W × H px`.
- Sau khi thả chuột, hiện thanh công cụ mini ngay cạnh vùng chọn (hoặc trên Notch):
  - **Lưu file PNG** (vào thư mục ảnh đã chọn),
  - **Copy vào Clipboard**,
  - **Gửi thẳng LocalSend sang iPhone** (1 click),
  - **Chú thích nhanh cơ bản** (bút vẽ / khung chữ nhật / mũi tên / làm mờ che thông tin nhạy cảm).

#### B2. `Record` (Quay màn hình cục bộ)
- Chọn quay **Toàn màn hình** hoặc **Vùng chọn**, kèm nút gạt chọn thu **Âm thanh hệ thống** và/hoặc **Microphone**.
- Sử dụng API gốc Windows (`Windows.Graphics.Capture` + `MediaFoundation` mã hóa H.264/AAC ra `.mp4` tăng tốc phần cứng GPU, không bắt buộc cài FFmpeg rời; nếu máy không có encoder phần cứng thì fallback phần mềm MediaFoundation).
- Trong lúc đang quay: Notch tự chuyển sang trạng thái gọn hiện **chấm đỏ nhấp nháy + bộ đếm thời gian `00:12` + nút Tạm dừng / Dừng**.
- Dừng quay → lưu `.mp4` cục bộ + hiện toast nhỏ dưới Notch với nút **Mở file** / **Mở thư mục** / **Gửi LocalSend**.

#### B3. `Settings` (Cửa sổ Cài đặt)
- Giao diện tối đồng bộ thẩm mỹ với Notch, chia các mục rõ ràng:
  1. **General:** Khởi động cùng Windows, ngôn ngữ (`Tiếng Việt` / `English`), chọn màn hình hiển thị Notch.
  2. **Notch & Appearance:** Chế độ `Auto-Slim` ↔ `Luôn hiện đầy đủ`, tự ẩn khi game/video fullscreen, tốc độ animation, kiểu đồng hồ (12h/24h, hiện giây), chỉnh nhẹ độ cao/lề.
  3. **LocalSend:** Tên thiết bị hiển thị (Alias), cổng mặc định (`53317`), trạng thái cổng & Firewall, thư mục lưu file tải về, danh sách thiết bị LAN đang thấy.
  4. **AI Agents & Telegram Bot:** Bật/tắt cài/gỡ hook chính thức cho Antigravity & App Codex Windows, nhập **Bot Token** + **Chat ID** (lưu DPAPI), nút **Gửi tin nhắn test**, tùy chọn bật/tắt thông báo khi bắt đầu (`Working`) / hoàn tất (`Done`).
  5. **Clipboard & Storage:** RAM-only vs Lưu cục bộ, số lượng mục tối đa, nút xóa toàn bộ dữ liệu.
  6. **Capture & Recording:** Thư mục lưu ảnh/video, FPS quay (`30` / `60`), chất lượng, phím tắt.
  7. **System Flyouts:** Công tắc bật/tắt riêng từng mục: Volume, Brightness, Mic dot, Bluetooth battery.

---

### Nhóm C — Thông báo AI Agent về iPhone qua Telegram Bot (1 chiều — siêu nhẹ)

- **Cơ chế hoạt động:**
  - Người dùng tự tạo 1 Bot miễn phí qua `@BotFather` và điền `Bot Token` + `Chat ID` cá nhân trong Settings.
  - Vì chỉ cần báo trạng thái (`Working` / `Done`), `FloatingIsland` chỉ gửi HTTPS **1 chiều (`POST /sendMessage`)** tới `https://api.telegram.org` khi có sự kiện — **không cần mở cổng, không cần chạy long-polling nền liên tục**, tiết kiệm pin/mạng tối đa.
- **Luồng thông báo:**
  - Khi **Antigravity** hoặc **App Codex Windows** chuyển sang **`Done`** (và tùy chọn khi bắt đầu **`Working`**): PC bắn tin nhắn tức thì tới Telegram gồm tên Agent, tên thư mục project, trạng thái và thời gian thực thi (tuyệt đối không gửi nội dung file mã nguồn hay bí mật).
  - Có cơ chế **debounce** (chống spam khi nhiều sự kiện liên tiếp trong vài giây) và nút **Gửi tin nhắn test** trong Settings.

---

### Nhóm D — Tiện ích hệ thống (Tùy chọn bật/tắt, tham khảo repo MIT)

1. **Volume & Brightness Flyout:** Khi bấm phím tăng/giảm âm lượng hoặc độ sáng laptop, Notch tạm trượt hiện thanh phần trăm mượt rồi tự thu về sau ~`1.5s`.
2. **Mic Privacy Indicator:** Hiện chấm cam/xanh nhỏ khi có app đang mở Microphone (đọc từ Windows CapabilityAccessManager / CoreAudio session); **click vào chấm Mic** để tắt/bật nhanh thiết bị thu âm mặc định.
3. **Bluetooth Battery:** Theo dõi mức pin thiết bị Bluetooth kết nối (tai nghe, chuột, bàn phím) qua Windows PnP/WinRT device properties; hiện cảnh báo nhẹ khi pin xuống dưới 20% và cho xem nhanh khi mở Notch.
4. **Exclusive Fullscreen Auto-Hide:** Tự động ẩn hoàn toàn Notch khi có game hoặc video bật toàn màn hình thực sự (`SHQueryUserNotificationState` + kiểm tra kích thước cửa sổ foreground so với `MonitorInfo`).

---

## 7. Kiến trúc mã nguồn & Cấu trúc dự án (`G:\FloatingIsland`)

```text
G:\FloatingIsland\
├── docs\
│   └── superpowers\
│       └── specs\
│           └── 2026-12-22-floating-island-design.md
├── FloatingIsland.sln
└── src\
    ├── FloatingIsland.Core\           # Logic thuần không phụ thuộc WPF UI
    │   ├── LocalSend\                 # Discovery UDP 53317, HTTPS Server/Client v2, TLS cert
    │   ├── Agents\                    # NamedPipeHookServer, CodexSessionWatcher, SessionStore
    │   ├── Telegram\                  # TelegramNotifier (1-way sendMessage, debounce)
    │   ├── Clipboard\                 # Models, local store, retention
    │   ├── Notes\                     # Local JSON notes store
    │   ├── Security\                  # DPAPI wrapper, cert generator
    │   └── Config\                    # Settings model & persistence
    ├── FloatingIsland.Platform\       # Giao tiếp Windows API (Win32, WinRT, Audio, Capture)
    │   ├── Windowing\                 # Maximized/Desktop/Fullscreen detector, Win32 helpers
    │   ├── Media\                     # GSMTC WinRT media session + WASAPI spectrum
    │   ├── SystemFlyouts\             # Volume, Brightness, Mic mute, Bluetooth battery
    │   └── Capture\                   # Region screenshot & Windows.Graphics.Capture recorder
    ├── FloatingIsland.App\            # Ứng dụng WPF (.NET 8) — UI/UX & Animation Engine
    │   ├── Assets\Fonts\              # Inter .ttf nhúng sẵn
    │   ├── Theme\                     # DesignTokens.xaml, LucideIcons.xaml, Styles.xaml
    │   ├── Animation\                 # SpringPhysicsEngine (CompositionTarget.Rendering)
    │   ├── Controls\                  # ExpandingPillButton, NotchGeometry, SpectrumBars
    │   ├── Views\                     # NotchWindow, IncomingPopupWindow, DropOverlay,
    │   │                              # RegionSelectWindow, SettingsWindow, Tabs/*
    │   └── ViewModels\                # MVVM ViewModels sạch
    ├── FloatingIsland.Hook\           # Exe siêu nhẹ chuyển stdin JSON từ Codex/Claude vào Named Pipe
    └── FloatingIsland.Tests\          # Unit tests (LocalSend protocol, Telegram auth, Spring, Config)
```

---

## 8. Lộ trình triển khai theo 3 Chặng

Mặc dù toàn bộ khung kiến trúc được chốt ngay từ đầu để không bị rối về sau, quá trình code sẽ chia thành **3 chặng kiểm chứng rõ ràng**:

- **Chặng 1 — Nền tảng Notch siêu nét + Nhạc/Đồng hồ + LocalSend 2 chiều:**
  - Khung giải pháp `.sln` + Design System (font Inter, Lucide vector, PerMonitorV2, Spring animation, Expanding Hover Pills).
  - 4 trạng thái thích ứng: Desktop (Full Pill: Đồng hồ / Nhạc + sóng nhạc) ↔ Maximized (Dải tai thỏ mỏng dính) ↔ Hover bung to ↔ Drop-to-Send + Exclusive Fullscreen auto-hide.
  - **LocalSend v2 2 chiều** hoàn chỉnh + **Popup nhận ngay dưới Notch trên PC** (`Tải / Không`, `Copy / Không`) + **File Tray**.
  - Settings cơ bản (Chế độ Auto-Slim / Luôn hiện, LocalSend alias & thư mục tải).
- **Chặng 2 — Clipboard + Notes + AI Sessions + Telegram Bot:**
  - Tab **Clipboard** đầy đủ (text/ảnh/file, thư mục, kéo ra dán, 1-click LocalSend) + Tab **Notes**.
  - **AI Sessions** (`FloatingIsland.Hook.exe` gắn hook chính thức cho Antigravity + App Codex Windows & `CodexSessionWatcher`) + **Telegram Bot** báo `Working` / `Done` về iPhone.
- **Chặng 3 — Quay/Chụp màn hình + Tiện ích hệ thống:**
  - **Screenshot** chọn vùng (Lưu / Copy / LocalSend / Chú thích cơ bản) + **Screen Recording** `.mp4` kèm trạng thái đỏ trên Notch.
  - **System Flyouts** (Volume, Brightness, Mic dot bấm tắt tiếng, Bluetooth battery) + hoàn thiện Settings & khởi động cùng Windows.

---

## 9. Phần để lại cho Builder quyết định (Left to the Builder)

- Lựa chọn thư viện NuGet cụ thể cho các phần chuẩn (ví dụ: `NAudio` cho WASAPI/Mic, `CommunityToolkit.Mvvm` cho MVVM, `Microsoft.AspNetCore.App` framework reference cho Kestrel HTTPS LocalSend v2, `System.Text.Json` cho JSON).
- Các thông số tinh chỉnh chi tiết của spring physics (`stiffness`, `damping`), thời gian trễ hover/auto-collapse (mục tiêu mượt tự nhiên ~`250–350ms`), và cấu trúc chi tiết các file XAML nhỏ.
- Cách xử lý tên file trùng khi tải từ LocalSend (`file (1).ext`) và kích thước bộ đệm stream upload/download.
- Chi tiết quy trình đóng gói bản chạy độc lập (framework-dependent `.NET 8` hoặc self-contained single folder).
