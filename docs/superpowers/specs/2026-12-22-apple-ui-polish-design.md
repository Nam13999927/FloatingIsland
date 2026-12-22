# Đặc tả Thiết kế: Chuẩn hóa UI FloatingIsland theo Ngôn ngữ Apple Obsidian

> **Ngày:** 2026-12-22
> **Trạng thái:** Chờ duyệt (chưa sửa mã nguồn)
> **Ghi chú baseline:** Kiểm tra nền hiện tại cho thấy solution có **157/157 test qua** (nhiều hơn mốc 121 test cũ vì đã có thêm test ở các đợt trước). Tiêu chí kiểm chứng sẽ đảm bảo toàn bộ test hiện có (157/157) cùng test mới đều qua 100%.

---

## 1. Ý định & Mục tiêu (Intent & Why)

Nâng toàn bộ giao diện `FloatingIsland` — gồm **Đảo (Notch/Pill)**, tất cả **trạng thái Pill**, mọi **tab**, **`SettingsWindow`**, và các **cửa sổ phụ** (`AnnotationWindow`, `RegionSelectWindow`, `RecordingRegionBorderWindow`) — lên một ngôn ngữ thiết kế **Apple Obsidian** nhất quán, dễ đọc, thoáng mắt, và cùng một họ thị giác.

**Ràng buộc cứng:**
- Chỉ chỉnh sửa giao diện và trải nghiệm tương tác nhỏ (kèm 2 thay đổi đã chốt: gộp `Screenshot` + `Record` thành 1 tab `Capture`, và thêm độ trễ hover `100ms` cho Pill).
- Không đổi logic nghiệp vụ (media, lyrics, LocalSend, clipboard, notes, capture, agent hooks).
- Không thêm tính năng mới hay trường mới trong `AppSettings`.
- Build `Release` **0 warning**, toàn bộ test hiện tại (**157/157**) + test mới đều **qua**.

---

## 2. Mục tiêu, Ngoài phạm vi & Anti-goals

### Mục tiêu (Goals)
- Hợp nhất **một hệ design token Obsidian duy nhất** dùng chung cho Đảo, các tab, `SettingsWindow` và cửa sổ phụ.
- Thực hiện tuần tự từng mục **1 → 6** để dễ kiểm tra và đối chiếu.
- Có bộ ảnh chụp **Trước / Sau** ở **100% DPI (1920×1080)** để đối chiếu trực quan từng trạng thái Pill, mọi tab (7 tab trước → 6 tab sau, đủ cả 2 chế độ của `Capture`), `SettingsWindow` (đủ các mục + phần cuộn xuống hết), và các cửa sổ phụ (`AnnotationWindow`, `RegionSelectWindow` nếu cần).

### Ngoài phạm vi (Non-goals)
- Không thay đổi kiến trúc ViewModel/Service hoặc giao thức LocalSend / hook AI Agent.
- Không thêm cấu hình mới vào `AppSettings`.
- Giữ nguyên hằng số spring `IslandStiffness = 280.0`, `IslandDamping = 26.0` *(Đề xuất của agent: giữ nguyên để không làm gãy `SpringScalarTests` đang assert overshoot 3–8px và bảo toàn cảm giác spring hiện tại)*.

### Anti-goals
- Không để lộ control mặc định của Windows (ví dụ: bỏ `ResizeMode="CanResizeWithGrip"` ở `SettingsWindow` → `CanResize`).
- Không phóng to chiều cao `FullPill` (`36px`) hay `UltraThinStrip` (`24px`) chỉ để ép vùng chạm `40px` lên các nút inline bên trong Pill.

---

## 3. Hướng tiếp cận đã chọn (Approaches)

- **Hướng A (Đã chọn):** Chuẩn hóa **Token & Shared Styles nền trước** (`DesignTokens.xaml`, `Styles.xaml`, `ModernToggleSwitch`, `SegmentedControl`, `ExpandingNavTabButton`) kết hợp **runner chụp ảnh tự động tạm** (render WPF offscreen ở 100% DPI với dữ liệu mẫu cố định để chụp trọn bộ Baseline "Trước" và đối chiếu "Sau" từng mục). Runner tạm được dọn sạch khỏi source trước khi kết thúc.
  - *Lý do:* Đảm bảo Đảo và Settings dùng chung chính xác một nguồn token; ảnh Trước/Sau có cùng dữ liệu mẫu nên so sánh chuẩn xác cả những trạng thái động khó canh tay (ActiveTransfer, Recording, SystemFlyout, TransientToast, Bluetooth chip).
- **Hướng B (Không chọn):** Chỉnh từng file thủ công và chụp tay app đang chạy — khó tái hiện đồng nhất mọi trạng thái động và dễ bỏ sót token hard-coded.
- **Hướng C (Không chọn):** Tách thành 2 đợt duyệt độc lập (Đảo xong mới tới Settings) — người dùng đã chọn làm liền mạch theo Hướng A.

---

## 4. Đặc tả thiết kế chi tiết

### 4.1. Nền tảng Token & Controls dùng chung (`DesignTokens.xaml`, `Styles.xaml`, Custom Controls)

- **Bảng màu Obsidian hợp nhất** giữa Đảo và `SettingsWindow`:
  - `SettingsBgColor = #0C0C0F` (đồng nhất `NotchBgColor`)
  - `SettingsSidebarColor = #131318` (đồng nhất `SidebarBgColor`)
  - `SettingsCardColor = #1A1A21` (đồng nhất `CardBgColor`)
  - Loại bỏ các mã màu nền/hover lẻ hard-coded (`#161822`, `#1D1F2A`, `#191A23`, `#222B4A`, `#8CA6FF`, `#18FFFFFF`, `#23232C`, v.v.) và thay bằng resource token.
- **Thang màu chữ trắng mờ 100 / 60 / 40%:**
  - `TextPrimaryColor = #FFFFFFFF` (100%)
  - `TextSecondaryColor = #99FFFFFF` (60%)
  - `TextMutedColor = #66FFFFFF` (40%, thay cho `#6E6E7D`)
- **Một màu nhấn cho mỗi trạng thái:**
  - Primary / Active: `#4F7CFF`
  - Success / Online / Done: `#22C55E` (fg `#4ADE80`)
  - Warning / Mic / Low-Battery / Paused: `#F59E0B`
  - Recording / Danger: `#EF4444` (fg `#F87171`)
- **Custom Controls & Style chung:**
  - `ModernToggleSwitch`: `Width = 40`, `Height = 24`, `CornerRadius = 12`, thumb `16×16`, margin `4`, `targetX = 16` (bỏ `38×21`, `r=10.5`).
  - `SegmentedControl`: `Height = 32`, `CornerRadius = 16`, item bên trong `Height = 24`, `CornerRadius = 12`, `FontSize = 12`, chữ `100% / 60%`.
  - `DarkTextBoxStyle`, `DarkPasswordBoxStyle`, `DarkComboBoxStyle`: `CornerRadius = 12`, `Padding = 12,8`, `FontSize = 12`, `MinHeight = 32`.
  - `ContextMenu`, `ToolTip`: `CornerRadius = 12`, `Padding = 8,4` (hoặc `12,8`), `FontSize = 12` cho menu item và `11` cho tooltip.
  - `ExpandingNavTabButton`: icon `16×16`, `StrokeThickness = 1.75`, nhãn `FontSize = 12`, `Height = 32`, `CornerRadius = 16` *(Đề xuất của agent: nâng từ `28` lên `32` để đạt chuẩn vùng bấm tối thiểu; thanh capsule ngoài nâng từ `36` lên `40`, `CornerRadius = 20`, `Padding = 4` cho khớp lưới 4px)*.
  - `SettingsWindow`: đổi `ResizeMode="CanResizeWithGrip"` → `CanResize`.
  - Loại bỏ mọi control mặc định Windows lộ rõ ở `SettingsWindow` và cửa sổ phụ.

### 4.2. Mục 1 — Typography (Ưu tiên cao nhất Tab Now, áp toàn app)

- **Đúng 3 cỡ chữ toàn app** (kể cả Đảo, `SettingsWindow` và cửa sổ phụ — đã được người dùng duyệt):
  - **Tiêu đề:** `15`
  - **Nội dung chính:** `12`
  - **Chữ phụ:** `11` (màu `60%` trắng mờ; ghi chú cực phụ dùng `40%` trắng mờ)
- Loại bỏ toàn bộ cỡ chữ lẻ trên toàn app: `9.5, 10, 10.5, 11.5, 12.5, 13, 13.5, 14, 15.5, 20`.
- **Áp dụng cụ thể trên Tab `Now`:**
  - Tiêu đề bài hát & đồng hồ: `15`
  - Tên nghệ sĩ, tên workspace AI, tiêu đề section (`Lyrics`, `AI sessions`): `12`
  - Thời gian phát/tổng, phụ đề phiên AI, badge trạng thái, chip Bluetooth: `11`
- **`Typography.NumeralAlignment="Tabular"`** bắt buộc cho mọi số động toàn app:
  - Đồng hồ, thời gian phát/tổng nhạc, elapsed phiên AI, % pin Bluetooth, % flyout (âm lượng/độ sáng), % truyền file LocalSend/Incoming, thời gian quay phim, kích thước ở `RegionSelectWindow`, FPS/thông số trong `SettingsWindow`, và số đếm ở `Notes` / `FileTray`.
- Khi đổi `FontSize` trong `NotchWindow.xaml`, đồng bộ lại các giá trị cỡ chữ truyền vào `PillWidthMeasurer.MeasureTextWidth(...)` trong `NotchWindow.xaml.cs` để bề rộng Pill được đo chính xác.

### 4.3. Mục 2 — Lưới khoảng cách toàn app (`4 / 8 / 12 / 16 / 20`)

- Mọi `Margin`, `Padding`, khoảng cách cột/hàng đưa về bội số 4 trong thang `{0, 4, 8, 12, 16, 20}`:
  - Đệm ngang panel Đảo: `16`
  - Khoảng cách giữa các thẻ: `12`
  - Đệm trong thẻ: `12`
  - Đệm trang `SettingsWindow`: `20`
- Loại bỏ các giá trị lẻ (`1, 2, 3, 5, 6, 7, 9, 10, 11, 14, 18, 24, 26, 30`).
- **Loại bỏ 4 margin âm hiện có:**
  - `ScreenshotTabView.xaml` và `RecordTabView.xaml` (`UniformGrid Margin="-4,0"`) → chuyển sang `Grid` với cột spacer `12`.
  - 2 nút Mic trong `NotchWindow.xaml` (`Margin="4,0,-6,0"`, `Margin="6,0,-4,0"`) → `Margin="8,0,0,0"`.
- **Ngoại lệ quang học duy nhất:** giữ `Margin="2,0,0,0"` cho icon tam giác Play để căn giữa quang học và ghi chú rõ trong XAML: `<!-- Optical centering for play triangle -->`.

### 4.4. Mục 3 — Bo góc thống nhất

- **Panel ngoài:** `28` — gồm `Expanded` và *(Đề xuất của agent)* nâng cả `DropToSend`, `IncomingApproval`, `CaptureResult` từ `24` → `28` (chiều cao tối thiểu `96px`) để đồng bộ hình khối toàn app.
- **Thẻ trong panel, Sidebar, Input, ComboBox, ContextMenu, ToolTip, thumbnail, badge logo Agent:** `12`.
- **Nút pill, nút tròn, thanh nav capsule, `SegmentedControl`, `ModernToggleSwitch`, `ProgressBar`/`Slider` track:** đúng **nửa chiều cao** (`40→20`, `36→18`, `32→16`, `24→12`, `4→2`).
- **Nút Play/Pause** trong `NowTabView`: đổi `42×42` (`r=21`) → `40×40` (`r=20`).
- **Ngoại lệ duy nhất:** avatar bài hát `24×24` trên Pill (`CornerRadius="6"`) và chấm tròn (`Ellipse`).
- Xóa bỏ toàn bộ bán kính lẻ: `3, 4, 6` (trừ avatar trên Pill), `7, 8, 9, 10, 11, 14, 21`.

### 4.5. Mục 4 — Giảm mật độ & Gộp tab `Capture` (6 mục chính)

- **Trạng thái Pill:** mỗi mode chỉ hiển thị **1 thông tin chính + 1 phụ** (Clock, Media, AgentWorking, TransientToast, ActiveTransfer, SystemFlyout, Recording).
- **Tab `Now`:**
  - Ưu tiên nhạc và trạng thái AI agent làm tâm điểm.
  - Bỏ dòng chữ hướng dẫn thừa `"Nhấn vào phiên để chuyển sang cửa sổ."` / `"Nhấn vào phiên để chuyển tới cửa sổ."` và đưa vào `ToolTip` khi hover từng hàng phiên AI.
  - Hàng chip Bluetooth đặt gọn ở đáy; khi không có nhạc giữ thanh Clock + LAN cực gọn 1 dòng phía trên thẻ AI Sessions.
- **Gộp `Screenshot` + `Record` thành 1 tab `Capture` (tổng 6 mục chính):**
  - Capsule trái (4 tab): `Now`, `Clipboard`, `File Tray`, `Notes`.
  - Cụm nút tròn phải (2 nút tab): `LocalSend`, `Capture` → vạch ngăn cách → `Settings`.
  - *(Đề xuất của agent)* Cập nhật enum `NotchTabKind`: thay `Screenshot` và `Record` bằng `Capture`.
  - Tạo `CaptureTabView.xaml` (`.xaml.cs`) dùng `SegmentedControl` để chuyển đổi giữa 2 chế độ: **Chụp ảnh** (`CaptureSubMode.Screenshot`) | **Quay màn hình** (`CaptureSubMode.Record`), giữ nguyên `CaptureTabViewModel` dùng chung.
  - Thêm thuộc tính `ActiveCaptureMode` (`CaptureSubMode`) vào `CaptureTabViewModel` để khi click vào đồng hồ đang quay trên Pill (`RecordingTimer_MouseLeftButtonUp`), ứng dụng mở tab `Capture` và tự chọn chế độ `Quay màn hình`.

### 4.6. Mục 5 — Nhất quán thị giác

- **Một hệ icon Lucide duy nhất:** `StrokeThickness="1.75"`, `StrokeStartLineCap="Round"`, `StrokeEndLineCap="Round"`, `StrokeLineJoin="Round"`, căn giữa quang học.
- **Hai cỡ icon chuẩn:**
  - `16×16`: chuẩn cho Expanded, thanh nav, `SettingsWindow`, `AnnotationWindow`.
  - `20×20`: cho Drop-to-Send tiles, empty state, và các thẻ chế độ trong `Capture`.
  - *Ngoại lệ lớp Pill / UltraThin:* giữ `16×16` ở nơi đủ chỗ, và `12×12` cho badge tròn nhỏ `20px` / nút inline `24px` (ghi rõ comment lý do trong XAML).
- **Vùng bấm / vùng chạm:**
  - *(Đề xuất của agent — phân tầng theo bối cảnh để không phá vỡ bố cục dày đặc hoặc cản trở thao tác kéo thả):*
    - **Nút điều hướng, nút sidebar, nút hành động chính / độc lập** trong `Expanded`, `SettingsWindow`, `AnnotationWindow` (thanh nav, footer action, nút chính/phụ trong thẻ, mục sidebar Settings, toolbar export): tối thiểu cao `32px`, vùng chạm `40px` (dùng wrapper `MinHeight="40"` trong suốt hoặc `Height="40"` ở nơi không phá bố cục hàng).
    - **Ngoại lệ 1 — Pill / UltraThin:** các nút inline bên trong `FullPill` (`36px`) và `UltraThinStrip` (`24px`) giữ kích thước gọn theo chiều cao Pill.
    - **Ngoại lệ 2 — Nút phụ inline / micro-control trong hàng hẹp, ô kéo thả & thanh công cụ gọn:** giữ kích thước gọn `24–32px` (không ép wrapper `40px` làm phình hàng hoặc nuốt vùng bắt đầu kéo thả `PreviewMouseLeftButtonDown`) gồm: nút gỡ `RemoveBtn` trong tile `FileTray`, nút `+` tiêu đề sidebar và nút hover-action trong hàng `Clipboard`/`Notes`, `SubtleActionPillStyle` trong header/hàng hẹp (`Now`/`LocalSend`/`Clipboard`), nút `X` đóng trong popup `96px` (`IncomingApproval`/`CaptureResult`), và ô màu/độ dày nét/Undo-Redo trong thanh công cụ `AnnotationWindow`. *(Vẫn nâng các nút quá nhỏ `18–22px` lên tối thiểu `24px` khi còn chỗ an toàn và đảm bảo có hover/pressed rõ ràng).*
- **Trạng thái tương tác:** hover và nhấn rõ ràng trên mọi nút, thẻ bấm được, mục sidebar Settings và công cụ `AnnotationWindow`.

### 4.7. Mục 6 — Chuyển động & Hover Delay

- Giữ spring `IslandStiffness = 280.0`, `IslandDamping = 26.0` (bảo toàn test và cảm giác hiện tại).
- Giữ cơ chế khung morph trước và nội dung hiện ở mốc **60%** (`PillLayoutMath.MorphRevealThreshold = 0.60`).
- Chuyển tab trong panel morph chiều cao mượt bằng spring (gồm cả chuyển sub-mode trong `Capture` nếu chiều cao khác nhau).
- **Hover mở panel trễ `100ms`** (nằm giữa khoảng `80–120ms`):
  - Thêm tham số tùy chọn `TimeSpan? pillHoverDwell = null` (mặc định `TimeSpan.Zero` để không làm gãy các test cũ) vào constructor của `IslandPointerTracker`.
  - `NotchWindow` truyền `pillHoverDwell: TimeSpan.FromMilliseconds(100)`.
  - Con trỏ phải giữ liên tục trên `FullPill` / `UltraThinStrip` tối thiểu `100ms` mới trả về `true` để mở `Expanded`; khi rời vùng hoặc đang kéo/đổi cỡ cửa sổ thì reset bộ đếm dwell.
  - Bổ sung unit test mới kiểm chứng `pillHoverDwell = 100ms` trong `IslandPointerTrackerTests.cs`.

---

## 5. Kiểm chứng & Ảnh đối chiếu

- **Thư mục lưu ảnh:** trong artifact directory của cuộc hội thoại (`before/` và `after/`), **không commit ảnh vào git**.
- **Độ phân giải & DPI:** 100% DPI (96 DPI / Full HD 1920×1080).
- **Danh sách ảnh bắt buộc:**
  - Tất cả trạng thái Pill (`UltraThinStrip` clock/playing/mic, `FullPill` clock/clock+date/media/agent/toast/transfer/flyout/recording/paused).
  - Tất cả tab: **7 tab gốc** ở ảnh Trước → **6 tab mới** ở ảnh Sau (chụp đủ cả 2 sub-mode `Chụp ảnh` và `Quay màn hình` của `Capture`).
  - Các view popup: `DropToSend`, `IncomingApproval` (file & text preview), `CaptureResult`.
  - `SettingsWindow`: chụp tất cả các mục (và cuộn xuống hết các trang dài để không sót phần bên dưới).
  - Cửa sổ phụ: `AnnotationWindow` (và `RegionSelectWindow` nếu cần kiểm badge).
- **Kiểm tra kỹ thuật:**
  - `dotnet build FloatingIsland.sln -c Release --no-incremental` → **0 warning, 0 error**.
  - `dotnet test FloatingIsland.sln -c Release` → **157/157 test cũ + test mới đều qua**.
- **Báo cáo:** tổng hợp theo từng mục 1 → 6: đã sửa gì, sửa file nào, và đường dẫn ảnh Trước/Sau đối chiếu.

---

## 6. Phần để lại cho giai đoạn lập kế hoạch (Left to Builder)

- Danh sách file cụ thể và thứ tự commit/chỉnh sửa theo từng mục 1 → 6.
- Thiết kế kỹ thuật chi tiết của runner chụp ảnh tạm (STA thread, `RenderTargetBitmap` ở 96 DPI, dữ liệu mẫu cố định cho media/lyrics/AI sessions/Bluetooth/Clipboard/Notes/FileTray/LocalSend/Capture/Settings) và bước xóa sạch runner tạm sau khi hoàn tất.
- Rà soát từng chiều cao expanded tab (`GetExpandedSizeForTab`) sau khi đổi font/padding/nav bar lên `40px` để không bị cắt nội dung hoặc xuất hiện scrollbar ngoài ý muốn.
