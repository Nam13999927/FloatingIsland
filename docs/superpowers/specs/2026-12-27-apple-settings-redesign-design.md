# Tái thiết kế Cài đặt FloatingIsland theo chuẩn Apple (macOS Tahoe 26 / Liquid Glass)

- **Ngày:** 2026-12-27
- **Trạng thái:** Approved
- **Repo:** `G:\FloatingIsland` (`WPF`, `.NET 8`, `net8.0-windows10.0.19041.0`, `x64`)
- **Tài liệu tham chiếu Apple (người dùng cung cấp):**
  - [Human Interface Guidelines](https://developer.apple.com/design/human-interface-guidelines) (`Settings`, `Sidebars`, `Materials`, `Disclosure Controls`, `Lists and Tables`, `Searching`)
  - [What's new - Design](https://developer.apple.com/design/whats-new/) (WWDC25 Liquid Glass / macOS Tahoe 26: kiến trúc 2 lớp — lớp điều hướng nổi vs. lớp nội dung yên tĩnh, không xếp kính chồng kính)
  - [Apple Design Resources](https://developer.apple.com/design/resources/) (nhịp khoảng cách, nhóm thẻ inset, icon ô vuông màu dịu kiểu macOS System Settings dark mode)
- **Phác thảo sidebar đã duyệt (Option A):** [floatingisland_sidebar_icon_comparison_1798369922815.jpg](file:///C:/Users/banam/.gemini/antigravity/brain/64ec856e-79ad-4f75-9bc4-51e1154a77a6/floatingisland_sidebar_icon_comparison_1798369922815.jpg)

*(Chú thích xuyên suốt: **[User Decision]** = quyết định đã chốt trực tiếp với người dùng; **[Designer Call]** = lựa chọn thiết kế/kỹ thuật đề xuất để hoàn thiện nhất quán chuẩn Apple HIG.)*

---

## 1. Ý định & Lý do (Intent & Why)

Sắp xếp lại toàn bộ cửa sổ Cài đặt (`SettingsWindow`) theo đúng tư duy kiến trúc thông tin và thị giác của kỹ sư Apple trên **macOS Tahoe 26 System Settings** để cửa sổ gọn gàng, sạch sẽ, dễ quét bằng mắt và dễ tìm bất kỳ tùy chọn nào trong vài giây.

Các vấn đề cụ thể của `SettingsWindow.xaml` hiện tại (2.478 dòng, 9 mục sidebar phẳng):
1. **Mất cân đối nặng giữa các trang:** Trang `Dynamic Island` đang ôm hơn 20 thiết lập (hình thái, chất liệu, màn hình, khởi động Windows, Game Mode, sóng nhạc, 6 mục lời bài hát, 3 mục đồng hồ, toast "Đã sao chép"), trong khi `Clipboard` chỉ có 3 mục và `Telegram` bị tách riêng dù chỉ phục vụ thông báo cho `AI Agents`.
2. **Nhiều tùy chọn đặt lệch mô hình tư duy người dùng:** *Khởi động cùng Windows* nằm trong `Dynamic Island`; *Hiện thông báo "Đã sao chép"* nằm ngoài `Clipboard`; *Che nội dung nhạy cảm mặc định* nằm cuối `Tiện ích hệ thống`.
3. **Thiếu phân nhóm, mở dần (Progressive Disclosure) và tìm kiếm:** Sidebar 9 mục xếp phẳng 1 cột không có nhóm/vạch ngăn; thẻ nội dung không có tiêu đề nhóm; các phần nâng cao (*3 độ lệch lời bài hát*, *Danh sách thiết bị LocalSend*, *Driver pin tùy chỉnh & Chẩn đoán*, *Telegram Bot*) bày hết ngang hàng với công tắc hằng ngày.
4. **Còn sót control mặc định Windows:** Trang `Pin thiết bị` còn 2 `Slider` (`BatteryDefaultLowThresholdPercent`, `BatteryDefaultCriticalThresholdPercent`) và 2 `ComboBox` (`SelectedLowOption`, `SelectedCriticalOption`) chưa gắn `DarkSliderStyle` / `DarkComboBoxStyle`.

---

## 2. Mục tiêu, Phi mục tiêu & Chống mục tiêu

### Mục tiêu (Goals)
- **Kiến trúc 2 lớp kiểu macOS Tahoe 26 (0% GPU capture):** Sidebar nổi bo góc tách khỏi nền cửa sổ (`Functional Layer`), vùng nội dung bên phải phẳng và tĩnh (`Content Layer`) với độ tương phản cao.
- **Bản đồ 9 mục đối xứng (3 cụm × 3 mục)** kèm **icon ô vuông bo góc màu dịu kiểu macOS System Settings** (**[User Decision: Option A]**).
- **Inset Grouped Cards** (`MaxWidth="620"`, căn giữa) có tiêu đề nhóm ở trên và ghi chú ngắn ở dưới thẻ khi cần giải thích.
- **5 trang con drill-down (`>`)** có nút `‹ Quay lại` và phím `Esc` để giấu gọn các phần nâng cao/danh sách dài.
- **Tìm kiếm tức thì tiếng Việt (có dấu & không dấu)** ngay đầu sidebar (`Ctrl+F`).
- **Nhớ mục cài đặt mở gần nhất (State Restoration) bật/tắt được** (**[User Decision]**) — công tắc ngay trong `Cài đặt chung`, mặc định `true`.
- **Bảo toàn 100% thiết lập, binding, command và hành vi lưu hiện có** (không mất bất kỳ control hay handler nào; giữ nguyên `App.xaml.cs` deep-links tới `About` và `Battery`).
- **Đồng bộ nốt các control Windows mặc định còn sót** ở trang `Pin thiết bị` sang `DarkSliderStyle` / `DarkComboBoxStyle`.
- **Có unit test đầy đủ** trong `FloatingIsland.Tests` cho logic điều hướng, chuyển đổi tên mục cũ (legacy migration), State Restoration và bộ tìm kiếm tiếng Việt không dấu.

### Phi mục tiêu (Non-Goals)
- Không bật GPU screen-capture / DirectComposition backdrop cho `SettingsWindow` (theo đúng spec Liquid Glass hiện hành: `SettingsWindow` giữ 0 MB VRAM / 0% GPU).
- Không thay đổi giao diện hay hành vi của `NotchWindow` (Đảo chính / Satellite / các tab).
- Không đổi cơ chế lưu thủ công (`Lưu & Áp dụng`) của `LocalSend`, `Clipboard`, `AI Agents`, `Telegram`, `Quay & Chụp` sang tự lưu tức thì.
- Không thêm tính năng/cài đặt nghiệp vụ mới nào ngoài `RememberLastSettingsSection` và `LastSettingsSection`.

### Chống mục tiêu (Anti-Goals)
- Không xếp kính chồng kính (*glass-on-glass*) giữa sidebar, thẻ nội dung và control bên trong.
- Không để mất hoặc gãy bất kỳ binding, command, `AutomationProperties.Name`, hay event handler đặc biệt (`TelegramTokenBox_PasswordChanged`, `ClearTokenBoxRequested`, `HotkeyBox_PreviewKeyDown`, `BatteryRuleIcon_Loaded`, `ImportCustomBatteryDriver_Click`).
- Không làm hỏng Windows High Contrast (phải tắt gradient màu của squircle badge và viền sáng khi High Contrast bật) hoặc Reduce Transparency.
- Không để lộ `Slider` / `ComboBox` / `CheckBox` mặc định của Windows.
- Không lưu hay làm lộ `TelegramBotToken` trong kết quả tìm kiếm hoặc State Restoration.

---

## 3. Ràng buộc kỹ thuật (Constraints)

- **Nền tảng:** WPF `.NET 8` (`net8.0-windows10.0.19041.0`, `x64`), `SettingsWindow` dùng `WindowChrome` với custom title bar `40px` (`SettingsWindow.xaml.cs` giữ nguyên `WndProc` hit-test nút Maximize và DPI padding).
- **Cấu trúc test:** `FloatingIsland.Tests` tham chiếu `FloatingIsland.Core` và `FloatingIsland.Platform`, **không** tham chiếu `FloatingIsland.App`. Do đó toàn bộ logic thuần của router điều hướng, legacy migration, state restoration và bộ tìm kiếm không dấu phải đặt trong `FloatingIsland.Core/UI/`.
- **Tương thích JSON (`SettingsStore`):** CamelCase JSON, các trường mới phải có giá trị mặc định an toàn khi đọc file `settings.json` cũ; tên mục lưu cũ (nếu có) phải ánh xạ an toàn.
- **Tương thích điểm gọi ngoài (`src/FloatingIsland.App/App.xaml.cs`):**
  - `OpenSettingsAt(null)` (dòng 467) — mở Settings bình thường (áp dụng State Restoration nếu bật).
  - `OpenSettingsAt(SettingsSection.About)` (dòng 569, 697) — từ toast cập nhật và khay hệ thống `"Giới thiệu"` → phải mở thẳng `(General, AboutUpdate)`.
  - `OpenSettingsAt(SettingsSection.Battery)` (dòng 593) — từ nút bánh răng/pin trên popover Pin → phải mở thẳng `(Battery, None)`.
- **Theme hệ thống:** Mọi màu nền, thẻ, chữ, đường kẻ vẫn dùng `DynamicResource` (`SettingsBgBrush`, `SettingsSidebarBrush`, `SettingsCardBrush`, `HairlineBrush`, `TextPrimaryBrush`, `TextSecondaryBrush`, `TextMutedBrush`, `AccentPrimaryBrush`, …) để đồng bộ khi người dùng đổi giữa `Obsidian`, `MidnightGlass`, `AdaptiveTint`, `LiquidGlass` và `HighContrast`.
- **Ngôn ngữ:** Toàn bộ nhãn, tiêu đề, placeholder, `AutomationProperties` trong `SettingsWindow` dùng tiếng Việt rõ ràng; giữ nguyên tên riêng tiếng Anh (`FloatingIsland`, `LocalSend`, `Clipboard`, `AI Agents`, `Telegram`, `Obsidian`, `Midnight Glass`, `Adaptive Tint`, `Liquid Glass`, `Crystal`, `Smoky`, `Notch`, `Pill`).
- **Tài nguyên icon sẵn có:** `IconSearch`, `IconChevronRight`, `IconSettings`, `IconSliders`, `IconMusic`, `IconShield`, `IconCamera`, `IconClipboard`, `IconTransfer`, `IconSparkles`, `IconInfo`, `IconLogOut` đã có trong `src/FloatingIsland.App/Theme/LucideIcons.xaml`; cần bổ sung thêm `IconChevronLeft` (cho nút `‹ Quay lại`).

---

## 4. Các hướng tiếp cận đã cân nhắc (Approaches)

| Hướng | Mô tả | Đánh đổi | Quyết định |
|---|---|---|---|
| **A. macOS Tahoe 26 System Settings** | Sidebar nổi có ô tìm kiếm + 3 cụm × 3 mục với icon ô vuông màu dịu + thẻ Inset Grouped có tiêu đề/ghi chú + 5 trang con drill-down (`>` / `‹ Quay lại`) | Chỉnh `SettingsWindow.xaml` nhiều nhất và thêm lớp điều hướng trang con + tìm kiếm nhẹ, nhưng sạch, thoáng, đúng chuẩn Apple nhất và mở rộng không vỡ bố cục. | **Đã chọn [User Decision]** |
| **B. Sidebar phân nhóm + mở rộng tại chỗ (Disclosure)** | Giữ bản đồ 3×3 và thẻ Inset Grouped như A, nhưng 4 phần nâng cao xổ xuống ngay trong trang thay vì mở trang con. | Không phải bấm tiến/lùi trang, ít sửa ViewModel hơn; nhưng các danh sách dài (*Driver pin tùy chỉnh*, *Thiết bị LocalSend*) vẫn làm trang kéo dài và kém gọn hơn A. | Không chọn |
| **C. Thanh tab ngang cổ điển (Utility Preferences)** | Bỏ sidebar, dùng 5–6 tab ngang trên thanh công cụ như Safari/Finder Preferences. | Rất gọn cho app ít cài đặt, nhưng FloatingIsland có ~47 cài đặt ở 9 mảng — ép vào tab ngang sẽ phải nhồi lại hoặc tạo sub-tab 2 tầng, đi ngược Apple HIG. | Đã loại |

---

## 5. Đặc tả thiết kế chi tiết

### 5.1 Khung cửa sổ & Lớp điều hướng nổi (Two-Layer Tahoe 26 Shell)

- **Kích thước cửa sổ** **[Designer Call]**: nâng mặc định từ `840×620` lên `Width="880"`, `Height="640"`, và nâng `MinWidth` từ `760` lên `820` (giữ `MinHeight="540"`) để khi cộng sidebar nổi `244px` + lề nội dung `2×24px` vẫn còn tối thiểu ~`528px` (trừ scrollbar ~`511px`), đủ rộng cho mọi thẻ Inset Grouped và control ở kích thước nhỏ nhất mà không bị tràn ngang.
- **Title Bar liền mạch kiểu macOS Tahoe 26 (Unified Titlebar — giữ `WindowChrome` hiện tại):**
  - Bỏ dải Title Bar ngang `40px` + đường kẻ đáy cắt ngang trên đầu sidebar.
  - `WindowRootGrid` chia trực tiếp thành **2 cột** từ mép trên xuống đáy cửa sổ:
    - **Cột 0 (`Width="244"`):** Sidebar nổi (`Margin="8,8,8,8"`, `CornerRadius="16"`, `Padding="8"`) kéo liền từ mép trên xuống mép dưới cửa sổ.
    - **Cột 1 (`*`):** Dải top tích hợp `40px` trong cùng cột nội dung — chứa nút quay lại `‹ <Tên mục cha>` ở mép trái (khi đang ở trang con) và cụm nút thu nhỏ / phóng to / đóng (`BtnMinimize`, `BtnMaximize`, `BtnClose`) ở mép phải; phần trống còn lại làm vùng kéo thả cửa sổ (`CaptionHeight="40"`).
  - **Lưu ý WPF `WindowChrome`:** Mọi phần tử tương tác nằm chồng trong vùng `40px` trên cùng (`SearchTextBox`, nút `×` xóa tìm kiếm, nút `‹ Quay lại`, và 3 nút cửa sổ) **bắt buộc** gắn `WindowChrome.IsHitTestVisibleInChrome="True"` để không bị nuốt click bởi vùng kéo cửa sổ (`HTCAPTION`).
  - `Window.Title` bind động tới `WindowTitle` trên `SettingsViewModel`:
    - Ở trang gốc: `"Cài đặt FloatingIsland — <Tên mục>"` (ví dụ `"Cài đặt FloatingIsland — Giao diện & Đảo"`).
    - Ở trang con: `"Cài đặt FloatingIsland — <Tên trang con>"` (ví dụ `"Cài đặt FloatingIsland — Giới thiệu & Cập nhật"`).
  - Giữ nguyên `WndProc` hit-test nút Maximize và DPI padding trong `SettingsWindow.xaml.cs`.
- **Sidebar nổi (`Functional Layer`):**
  - Sidebar thực tế `Width="228"`, `Margin="8,8,8,8"`, `CornerRadius="16"`, `Padding="8"`, **bỏ đường kẻ dọc cứng ngăn đôi cửa sổ**.
  - Nền tĩnh: `{DynamicResource SettingsSidebarBrush}` (không GPU capture, không blur DWM).
  - Viền sáng `1px` tinh tế hướng trên-trái: `LinearGradientBrush` từ `#22FFFFFF` (`0,0`) → `#0DFFFFFF` (`0.5,0.5`) → `#08FFFFFF` (`1,1`) khi không ở High Contrast; trong High Contrast đổi về `{DynamicResource HairlineBrush}` (vốn map sang màu hệ thống).
  - Bố cục 3 hàng trong sidebar:
    1. **Đỉnh (`Auto`):** Thanh tìm kiếm **pill tròn hoàn toàn** (`CornerRadius="16"`, `Height="32"`, `Margin="2,4,2,8"`, nền `InputBgBrush`, viền `HairlineBrush`, `WindowChrome.IsHitTestVisibleInChrome="True"`), icon `IconSearch` `14×14`, placeholder `"Tìm cài đặt…"`, nút `×` xóa nhanh khi có chữ (khớp đúng ảnh mockup Option A đã duyệt). **[Designer Call]** Bỏ cụm logo thương hiệu lớn ở đỉnh sidebar để dành không gian dọc cho ô tìm kiếm + đủ 9 mục mà không phải cuộn ở `Height="640"` (logo FloatingIsland hiển thị trang trọng trong `Cài đặt chung → Giới thiệu & Cập nhật`).
    2. **Giữa (`*`, `ScrollViewer` `VerticalScrollBarVisibility="Auto"`):**
       - Khi `SearchQuery` rỗng: danh sách **3 cụm × 3 mục** cách nhau bằng đường `Separator` mảnh (`HairlineBrush`, `Margin="8,6"`).
       - Khi `SearchQuery` có nội dung: thay thế tạm bằng danh sách kết quả tìm kiếm ngay trong sidebar (mỗi hàng gồm tên cài đặt + dòng breadcrumb nhỏ `"Mục cha"` hoặc `"Mục cha › Trang con"`); khi 0 kết quả hiện trạng thái trống `"Không tìm thấy cài đặt phù hợp."`. Bấm vào kết quả sẽ nhảy thẳng đến đúng `(SectionId, SubPageId)` và xóa `SearchQuery` **[Designer Call]**.
    3. **Đáy (`Auto`):** Nút pill `Thoát FloatingIsland` (`CornerRadius="16"`) + ghi chú `"Đóng cửa sổ vẫn chạy dưới khay hệ thống."` (`Margin="2,8,2,2"`).

### 5.2 Icon ô vuông bo góc màu dịu (**[User Decision: Option A]**)

Mỗi mục sidebar hiển thị ô badge **`22×22`**, **`CornerRadius="6"`**, bên trong là `1px` viền sáng mép trên (`#24FFFFFF` khi không ở High Contrast) và glyph vector trắng **`13×13`** (`#FFFFFFFF`, `StrokeThickness="1.75"`, căn giữa). Riêng `Pin thiết bị` dùng `BatteryStatusGlyph` với `Foreground="#FFFFFFFF"`.

| Cụm | `SettingsSectionId` | Nhãn sidebar | Gradient badge (trên → dưới) | Glyph | Ghi chú |
|---|---|---|---|---|---|
| **Cụm 1 — Cốt lõi** | `General` | Cài đặt chung | `#636978` → `#484D59` | `IconSettings` | Hiện chấm xanh `#4F7CFF` (`6×6`) bên phải khi `HasUpdateBadge == true` |
| | `Appearance` | Giao diện & Đảo | `#5470F2` → `#3D55C4` | `IconSliders` | |
| | `MediaClock` | Nhạc & Đồng hồ | `#DF4F6E` → `#B53653` | `IconMusic` | |
| **Cụm 2 — Hệ thống** | `IndicatorsPrivacy` | Chỉ báo & Riêng tư | `#3A8BF0` → `#2568C2` | `IconShield` | |
| | `Battery` | Pin thiết bị | `#30B35A` → `#218842` | `BatteryStatusGlyph` | Trắng đặc `#FFFFFFFF` |
| | `Capture` | Quay & Chụp | `#E2822E` → `#BA611A` | `IconCamera` | |
| **Cụm 3 — Dữ liệu & Kết nối** | `Clipboard` | Clipboard | `#28A5A5` → `#1B7D80` | `IconClipboard` | |
| | `LocalSend` | LocalSend (LAN) | `#3E7EF5` → `#295EC7` | `IconTransfer` | |
| | `AiAgents` | AI Agents | `#8A5CF0` → `#6A3FD1` | `IconSparkles` | |

- **Trạng thái mục đang chọn (Selected Row — Bo góc đồng tâm WWDC25):** Sidebar ngoài `CornerRadius="16"`, `Padding="8"` → bo góc đồng tâm `R_trong = 16 − 8 = 8`: hàng chọn dùng **`CornerRadius="8"`**, `MinHeight="34"` (vùng bấm `36px` gồm margin dọc `1px` trên/dưới), nền `{DynamicResource CardSelectedBgBrush}`, chữ `13px SemiBold`, `{DynamicResource SelectionFgBrush}` (các hàng không chọn dùng `13px Regular`). Khi đang ở một trang con (ví dụ `AboutUpdate` hoặc `TelegramBot`), mục cha tương ứng trên sidebar (`Cài đặt chung`, `AI Agents`) **vẫn giữ trạng thái active**.
- **Trạng thái rê chuột:** Nền `{DynamicResource CardHoverBgBrush}`.
- **High Contrast:** Ẩn gradient màu và viền sáng của squircle badge; badge nền trong suốt với viền/glyph theo `{DynamicResource TextPrimaryBrush}` / `{DynamicResource SelectionFgBrush}` để bảo đảm tương phản hệ thống.

### 5.3 Vùng nội dung, Thang chữ macOS, Inset Grouped Cards & Drill-Down

- **Thang chữ chuẩn macOS HIG riêng cho `SettingsWindow`** *(không ảnh hưởng thang `15/12/11` trên viên Đảo nhỏ `NotchWindow`)*:
  - **Tiêu đề trang:** **`18px Bold`** (`TextPrimaryBrush`)
  - **Tiêu đề nhóm:** **`12px SemiBold`**, **chữ thường viết hoa đầu câu** (*Sentence case* chuẩn macOS System Settings — dễ đọc hơn hẳn chữ IN HOA với dấu tiếng Việt)
  - **Nhãn từng dòng cài đặt & hàng sidebar:** **`13px Regular`** (`TextPrimaryBrush` — đúng baseline `13pt` của macOS; chỉ tiêu đề trang, tiêu đề nhóm và mục sidebar đang chọn mới in đậm `SemiBold`/`Bold`)
  - **Mô tả phụ, ghi chú chân nhóm & breadcrumb:** **`11px Regular`** (`TextSecondaryBrush` / `TextMutedBrush`)
- **Nền vùng nội dung:** phẳng, tĩnh `{DynamicResource SettingsBgBrush}` (không kính, không đổ bóng).
- **Cột nội dung căn giữa:** `ScrollViewer` (`VerticalScrollBarVisibility="Auto"`) chứa khung `MaxWidth="620"`, `Margin="24,8,24,24"`, `HorizontalAlignment="Stretch"`. Tự cuộn lên đầu (`ScrollToTop()`) mỗi khi đổi `ActiveSection` hoặc `ActiveSubPage`.
- **Header trang:**
  - *Trang gốc (`ActiveSubPage == None`):* Tiêu đề `18px Bold` (`TextPrimaryBrush`) + mô tả 1 dòng `11px` (`TextSecondaryBrush`, `Margin="0,4,0,16"`).
  - *Trang con (`ActiveSubPage != None`):* Nút quay lại gọn kiểu macOS `‹ <Tên mục cha>` (`IconChevronLeft` + chữ `12px`, `NavigateBackCommand`, đặt ngay trong dải top `40px` của cột phải với `WindowChrome.IsHitTestVisibleInChrome="True"`), còn tiêu đề trang con `18px Bold` + mô tả ngắn nếu có (`Margin="0,4,0,16"`) nằm đầu cột nội dung.
- **Cấu trúc Inset Grouped Card:**
  - *Tiêu đề nhóm (tùy chọn):* chữ thường viết hoa đầu câu `12px SemiBold`, `Foreground="{DynamicResource TextSecondaryBrush}"`, `Margin="12,0,0,6"`.
  - *Thẻ:* `Border` nền `{DynamicResource SettingsCardBrush}`, `CornerRadius="12"`, `BorderBrush="{DynamicResource HairlineBrush}"`, `BorderThickness="1"`, `Padding="16,4"`. Các hàng bên trong cách nhau bằng `Separator` mảnh (`HairlineBrush`).
  - *Ghi chú chân nhóm (tùy chọn):* `11px`, `TextMutedBrush`, `TextWrapping="Wrap"`, `Margin="12,6,12,0"`. Khoảng cách giữa các nhóm là `16px`.
- **Hàng mở trang con (Drill-Down Row `>`):**
  - Toàn bộ hàng là một `Button` (hover chuyển nhẹ `CardHoverBgBrush`, bo góc `8px` lọt trong card), gồm:
    - Trái: nhãn chính (`13px Regular`, `TextPrimaryBrush`) + mô tả phụ ngắn nếu cần (`11px`, `TextSecondaryBrush`).
    - Phải: tóm tắt trạng thái (`11px`, `TextMutedBrush`, ví dụ `v2.4.0`, `Đang bật`/`Tắt`, số thiết bị) + chấm xanh `#4F7CFF` (riêng `Giới thiệu & Cập nhật` khi `HasUpdateBadge == true`) + `IconChevronRight` `14×14`.

### 5.4 Bản đồ đầy đủ 9 trang gốc & 5 trang con (Không sót tùy chọn)

*(Ký hiệu lưu: **`Auto`** = áp dụng & lưu ngay; **`Save`** = bấm nút `Lưu & Áp dụng` như hiện tại.)*

#### 1. `Cài đặt chung` (`General`)
- **Nhóm `Hệ thống` (`Auto`):**
  - `Khởi động cùng Windows` → `StartWithWindows` *(chuyển từ Dynamic Island)*
  - `Chế độ chơi game (ẩn hoàn toàn)` → `GameModeManualEnabled` *(chuyển từ Dynamic Island)*
  - `Tự ẩn khi toàn màn hình` → `HideOnExclusiveFullscreen` *(chuyển từ Dynamic Island)*
- **Nhóm `Cửa sổ cài đặt` (`Auto`):**
  - `Nhớ mục cài đặt mở gần nhất` → `RememberLastSettingsSection` *(mới — **[User Decision]**)*
  - *Ghi chú chân:* `"Tự mở lại mục bạn vừa xem khi quay lại Cài đặt (các liên kết trực tiếp tới Pin hoặc Cập nhật vẫn được ưu tiên)."`
- **Nhóm `Phần mềm`:**
  - Drill-down **`Giới thiệu & Cập nhật`** (hiển thị `CurrentVersionDisplay` + chấm `#4F7CFF` khi `HasUpdateBadge == true`) → **Trang con 1 (`AboutUpdate`)**

> **Trang con 1 — `Giới thiệu & Cập nhật` (`AboutUpdate`):**
> - Thẻ Cập nhật: Logo `40×40` (bỏ logo `48×48` bị lặp kép so với bản cũ), `"FloatingIsland"` + `CurrentVersionDisplay` + trạng thái `"→ Có bản mới"` `AvailableVersionDisplay`, `LastUpdateCheckDisplay`, nút `Kiểm tra cập nhật` (`CheckForUpdatesCommand`, `CanCheckForUpdates`), công tắc `Tự kiểm tra cập nhật` (`AutoCheckUpdates`, `Auto`), release notes (`UpdateReleaseNotes`), cảnh báo UAC (`RequiresUacWarning`), thanh tiến trình tải (`IsDownloadingUpdate`, `UpdateDownloadProgress`, `UpdateDownloadPercentText`, `CancelUpdateDownloadCommand`), nút `Cập nhật ngay` / `Bỏ qua bản này` / `Xem trên GitHub`, và `UpdateStatusMessage` / `UpdateErrorMessage` / `OpenUpdateDownloadedFolderCommand`.
> - Nhóm `Cam kết cục bộ`: 4 dòng cam kết quyền riêng tư & ghi công GPL-3.0 hiện tại.

#### 2. `Giao diện & Đảo` (`Appearance`) — *toàn bộ `Auto`*
- **Live Preview Card** (giữ nguyên preview `NotchChrome`, `SelectedIslandShape`, `IsPreviewPill`, `EnableMusicSpectrum`).
- **Nhóm `Hình thái & Chất liệu`:**
  - `Hình thái vỏ` → `SelectedIslandShape` (`ShapeOptions`)
  - `Chất liệu đảo` → `SelectedTheme` (`ThemeOptions` — **[Designer Call]** đổi `SegmentedControl` từ `Width="440"` cố định sang `HorizontalAlignment="Stretch"`, `MaxWidth="460"` để co giãn mượt khi cửa sổ ở `MinWidth`) + panel tinh chỉnh Liquid Glass có điều kiện (`IsLiquidGlassSelected`): `SelectedLiquidGlassStyle`, `LiquidGlassRefraction`, `LiquidGlassBlur`, `LiquidGlassMorphingEnabled`, `LiquidGlassStatusNotice` (`HasLiquidGlassStatusNotice`), `ResetLiquidGlassDefaultsCommand`
  - `Nút bấm kính lỏng` → `LiquidGlassButtonsEnabled`
- **Nhóm `Hiển thị & Chuyển động`:**
  - `Chế độ khi phóng to ứng dụng` → `SelectedDisplayMode` (`DisplayModeOptions`)
  - `Kích thước đảo` → `SelectedScaleMode` (`ScaleModeOptions`, `ScaleStatusCaption`) + thanh trượt có điều kiện `IslandScale` (`IsManualScaleSelected`)
  - `Màn hình hiển thị` → `SelectedMonitorDeviceName` (`Monitors`)
  - `Tốc độ lò xo` → `AnimationSpeed`

#### 3. `Nhạc & Đồng hồ` (`MediaClock`) — *toàn bộ `Auto`*
- **Nhóm `Âm nhạc & Lời bài hát`:**
  - `Hiển thị sóng nhạc` → `EnableMusicSpectrum`
  - `Đồng bộ lời bài hát (lrc.red / LRCLIB)` → `LyricsSyncEnabled`
  - `Hiện lời bài hát trên mặt đảo` → `ShowLyricsOnPill` (mờ/vô hiệu khi `LyricsSyncEnabled == false`)
  - `Quét mềm từng chữ cho lời theo dòng` → `EnableEstimatedWordSweep`
  - Drill-down **`Tinh chỉnh độ lệch lời bài hát`** → **Trang con 2 (`LyricsOffsets`)**
- **Nhóm `Đồng hồ`:**
  - `Đồng hồ 24 giờ` → `Use24HourClock`
  - `Hiển thị giây trên đồng hồ` → `ShowClockSeconds`
  - `Hiển thị ngày cạnh giờ` → `ShowClockDateOnPill`

> **Trang con 2 — `Tinh chỉnh độ lệch lời bài hát` (`LyricsOffsets`):**
> - Thẻ chứa 3 hàng stepper `− 0.0s +`:
>   - `Độ lệch theo thiết bị đầu ra` (`CurrentOutputDeviceName`, `Decrease/Reset/IncreaseDeviceLyricsOffsetCommand`, `DeviceLyricsOffsetLabel`)
>   - `Độ lệch theo ứng dụng đang phát` (`HasActiveAppForLyrics`, `CurrentAppLyricsLabel`, `Decrease/Reset/IncreaseAppLyricsOffsetCommand`, `AppLyricsOffsetLabel`)
>   - `Độ lệch bài đang phát` (`HasActiveTrackForLyrics`, `CurrentTrackLyricsLabel`, `Decrease/Reset/IncreaseTrackLyricsOffsetCommand`, `TrackLyricsOffsetLabel`, `ToggleCurrentTrackLyricsDisabledCommand`, `ToggleTrackLyricsLabel`)
> - *Ghi chú chân:* `"Tăng (+) để lời hiện sớm hơn, giảm (−) để lời hiện muộn hơn. Bấm vào số để đặt lại 0.0s."`

#### 4. `Chỉ báo & Riêng tư` (`IndicatorsPrivacy`) — *toàn bộ `Auto`*
- **Nhóm `Chỉ báo hệ thống`:**
  - `Thanh âm lượng` → `EnableVolumeFlyout`
  - `Thanh độ sáng` → `EnableBrightnessFlyout`
- **Nhóm `Quyền riêng tư`:**
  - `Chỉ báo Micro` → `EnableMicPrivacyIndicator`
  - `Chỉ báo Camera` → `EnableCameraPrivacyIndicator`
  - `Che nội dung nhạy cảm mặc định` → `MaskSensitivePreviewsByDefault`

#### 5. `Pin thiết bị` (`Battery`) — *toàn bộ `Auto`*
- **Nhóm `Theo dõi`:**
  - `Theo dõi pin thiết bị` → `EnableBatteryMonitor`
  - `Hiện pin laptop` → `BatteryShowLaptop`
  - `Cảnh báo pin yếu` → `EnableLowBatteryAlerts`
- **Nhóm `Ngưỡng cảnh báo`:**
  - `Cảnh báo (Warning)` → `BatteryDefaultLowThresholdPercent` *(áp `DarkSliderStyle`)*
  - `Nguy cấp (Critical)` → `BatteryDefaultCriticalThresholdPercent` *(áp `DarkSliderStyle`)*
  - `Cảnh báo theo từng thiết bị` → `BatteryDeviceRules` (giữ `BatteryRuleIcon_Loaded`, `RemoveOfflineCommand`; **[Designer Call]** xếp lại mỗi thẻ thiết bị thành **2 hàng gọn** để không chật chữ ở `MinWidth`: Hàng 1 = icon `28×28` + tên/trạng thái + công tắc `AlertsEnabled` + nút xóa `×`; Hàng 2 = nhãn `Cảnh báo` + `ComboBox` `SelectedLowOption` (`DarkComboBoxStyle`, `MinWidth="148"`) + nhãn `Nguy cấp` + `ComboBox` `SelectedCriticalOption` (`DarkComboBoxStyle`, `MinWidth="168"`) để đủ chỗ cho `"Mặc định (20%)"`, `"Tự động / Mặc định"`, `"Tắt (Warning = 5%)"` sau phần padding mũi tên của `DarkComboBoxStyle`; giữ thông báo trống `HasNoBatteryDeviceRules`).
- **Nhóm `Nâng cao`:**
  - Drill-down **`Thiết bị tùy chỉnh & Chẩn đoán`** (tóm tắt số lượng driver tùy chỉnh khi `> 0`) → **Trang con 3 (`BatteryAdvanced`)**

> **Trang con 3 — `Thiết bị tùy chỉnh & Chẩn đoán` (`BatteryAdvanced`):**
> - Nhóm `Cổng đẩy dữ liệu & Driver JSON`: `EnableExternalBatteryGateway`, thẻ `ExternalPipeDisplayPath` + `CopyExternalPipeNameCommand`, cụm nút `Nhập file .json…` (`ImportCustomBatteryDriver_Click`), `CreateSampleCustomDriverCommand`, `OpenCustomDriversFolderCommand`, `OpenExternalBatteryFolderCommand`, danh sách `CustomBatteryDrivers` (`TestCommand`, `Enabled`, `DeleteCommand`, `BatteryRuleIcon_Loaded`), `HasNoCustomBatteryDrivers`, `CustomDriverStatusText`.
> - Nhóm `Chẩn đoán`: `BatteryHelperStatus`, `RefreshBatteryNowCommand`, `CopyHidDiagnosticsCommand`, `BatteryDiagStatus`.

#### 6. `Quay & Chụp` (`Capture`) — *giữ nguyên từng chế độ lưu hiện tại trong `SettingsViewModel`*
- **Nhóm `Lưu trữ & Hiển thị`:**
  - `Thư mục lưu` → `CaptureSaveDir` (**`Save`** khi sửa text) + `BrowseCaptureDirCommand` (**`Auto`**) + `OpenCaptureDirCommand`
  - `Ẩn đảo khỏi ảnh chụp & video quay` → `HideIslandFromCapture` (**`Auto`** qua `ApplyStage3Live()`)
  - `Tự lưu thêm file PNG khi chụp` → `AutoSaveScreenshotPng` (**`Auto`** qua `ApplyStage3Live()`)
- **Nhóm `Video MP4`:**
  - `Tốc độ khung hình (FPS)` → `SelectedRecordingFps` (`FpsOptions`, **`Auto`** qua `ApplyStage3Live()`)
  - `Chất lượng video MP4` → `SelectedRecordingQuality` (`RecordingQualityOptions`, **`Auto`** qua `ApplyStage3Live()`)
- **Nhóm `Phím tắt` (`Save`):**
  - `Phím tắt chụp vùng` → `ScreenshotHotkey` (giữ `PreviewKeyDown="HotkeyBox_PreviewKeyDown"` `Tag="Screenshot"`, `ScreenshotHotkeyStatus`)
  - `Phím tắt quay / dừng` → `RecordHotkey` (giữ `PreviewKeyDown="HotkeyBox_PreviewKeyDown"` `Tag="Record"`, `RecordHotkeyStatus`)
- Hàng hành động: nút `Lưu & Áp dụng` (`SaveAndApplyCommand`) + ghi chú phím tắt.

#### 7. `Clipboard` (`Clipboard`)
- **Nhóm `Thông báo` (`Auto`):**
  - `Hiện thông báo "Đã sao chép" trên thanh đảo` → `ShowCopyToastOnIsland` *(chuyển từ Dynamic Island về đúng chỗ; vẫn áp dụng ngay khi gạt công tắc)*
- **Nhóm `Lưu trữ cục bộ` (`Save`):**
  - `Lưu lịch sử Clipboard lên ổ đĩa` → `ClipboardPersistToDisk`
  - `Số mục tối đa` → `ClipboardMaxItems`
  - `Giới hạn dung lượng (MB)` → `ClipboardMaxDiskSizeMb`
- Hàng hành động: `Lưu & Áp dụng` (`SaveAndApplyCommand`), `Xóa toàn bộ lịch sử` (`ClearClipboardHistoryCommand`), `ClipboardStatusText`.

#### 8. `LocalSend (LAN)` (`LocalSend`) — *`Save`*
- Banner trạng thái máy chủ (`ServerStatusText`).
- **Nhóm `Mạng & Danh tính`:**
  - `Bật máy chủ nhận LocalSend v2` → `LocalSendEnabled`
  - `Tên thiết bị (Alias)` → `DeviceAlias`
  - `Cổng LAN (mặc định 53317)` → `LocalSendPort`
  - `Thư mục lưu tệp` → `LocalSendDownloadDir` + `BrowseDownloadFolderCommand`
- **Nhóm `Quyền riêng tư & Thiết bị`:**
  - `Tự động nhận từ Thiết bị của tôi` → `AutoAcceptMyDevices`
  - `Chỉ nhận từ thiết bị tin cậy` → `OnlyAcceptTrustedDevices`
  - `Ẩn nội dung gửi tới từ điện thoại` → `HideIncomingTransferPreview`
  - Drill-down **`Thiết bị của tôi & Thiết bị tin cậy`** (tóm tắt `"<N> thiết bị"`, ví dụ `"2 thiết bị"` hoặc `"Chưa có"`) → **Trang con 4 (`LocalSendDevices`)**
- Hàng hành động: `Lưu & Áp dụng` (`SaveAndApplyCommand`), `Quét lại thiết bị LAN` (`RefreshPeersCommand`), `Sao chép lệnh mở tường lửa` (`CopyFirewallCommand`).

> **Trang con 4 — `Thiết bị của tôi & Thiết bị tin cậy` (`LocalSendDevices`):**
> - **[Designer Call]** Hiển thị lại banner/dòng phản hồi `ServerStatusText` (để người dùng thấy ngay thông báo `"Đã thêm \"<alias>\" vào Thiết bị của tôi."` từ `ConfirmAddMyDevice()`) kèm nút gọn `Quét lại thiết bị LAN` (`RefreshPeersCommand`) ngay trong trang con này.
> - Nhóm `Thiết bị của tôi`: danh sách `MyDevices` (`RemoveTrustedDeviceCommand`), `HasMyDevices`, khối thêm từ thiết bị đã thấy (`CandidateDevices`, `SelectedCandidateForMyDevice`, `ConfirmAddMyDeviceCommand`, `HasCandidateDevices`, `SelectedCandidateFingerprintFull`).
> - Nhóm `Thiết bị tin cậy`: danh sách `TrustedDevices` (`RemoveTrustedDeviceCommand`), `HasTrustedDevices`.

#### 9. `AI Agents` (`AiAgents`) — *`Save`*
- Banner trạng thái Hook (`HookStatusText`, `LastHookEventText`).
- **Nhóm `Hook chính thức`:**
  - `Hook chính thức Antigravity` → `AntigravityHookEnabled`
  - `Hook chính thức Codex` → `CodexHookEnabled`
  - `Theo dõi dự phòng App Codex Windows` → `CodexSessionWatcherEnabled`
  - `Hook chính thức Claude Code` → `ClaudeCodeHookEnabled`
- Nút `Lưu & Áp dụng` (`SaveAndApplyCommand`).
- **Nhóm `Thông báo từ xa`:**
  - Drill-down **`Telegram Bot (1 chiều)`** (tóm tắt `"Đang bật"` / `"Tắt"` theo `TelegramEnabled`) → **Trang con 5 (`TelegramBot`)**

> **Trang con 5 — `Telegram Bot (1 chiều)` (`TelegramBot`):**
> - Thẻ cấu hình: `TelegramEnabled`, `TelegramTokenBox` (`PasswordBox` giữ nguyên `x:Name="TelegramTokenBox"` và `TelegramTokenBox_PasswordChanged` + `ClearTelegramTokenCommand` + `HasSavedTelegramToken`), `TelegramChatId`, `TelegramDebounceSeconds`, `TelegramNotifyOnDone`, `TelegramNotifyOnWorking`.
> - Hàng hành động: `Lưu & Áp dụng` (`SaveAndApplyCommand`), `Gửi tin nhắn thử` (`SendTelegramTestCommand`), `TelegramStatusText`.

### 5.5 Cơ chế Nhớ mục mở gần nhất (State Restoration — **[User Decision]**)

- **Cấu hình mới trong `src/FloatingIsland.Core/Config/AppSettings.cs`:**
  ```csharp
  public bool RememberLastSettingsSection { get; set; } = true;
  public string? LastSettingsSection { get; set; }
  ```
- **Quy tắc khôi phục khi mở cửa sổ (`OpenSettingsAt(targetSection)`):**
  1. Nếu `targetSection` được chỉ định tường minh (deep-link từ app/tray): luôn mở đúng `(SectionId, SubPageId)` của deep-link đó:
     - `SettingsSection.About` → `(General, AboutUpdate)`
     - `SettingsSection.Battery` → `(Battery, None)`
     - Các giá trị tương thích ngược khác ánh xạ theo bảng legacy migration bên dưới.
  2. Nếu `targetSection == null` (người dùng mở Cài đặt bình thường):
     - Nếu `RememberLastSettingsSection == true` và `LastSettingsSection` hợp lệ (sau khi áp bảng legacy migration): mở đúng `(SectionId, None)` (luôn mở ở **trang gốc** của mục đó, không tự nhảy vào trang con sâu).
     - Ngược lại (`false`, `null`, hoặc giá trị hỏng): mở `(General, None)`.
- **Quy tắc lưu `LastSettingsSection`:**
  - **[Designer Call]** Chỉ ghi `LastSettingsSection` khi `RememberLastSettingsSection == true` và người dùng chủ động chọn/chuyển mục gốc trên sidebar (hoặc nhảy từ ô tìm kiếm). Mở bằng deep-link (`About`, `Battery`) không ghi đè mục người dùng vừa xem lần trước.
  - Khi gạt tắt `RememberLastSettingsSection`: lưu ngay `RememberLastSettingsSection = false` (giữ nguyên trang hiện tại trên màn hình, không nhảy trang; lần mở sau sẽ về `Cài đặt chung`).
  - Lựa chọn kỹ thuật **[Designer Call]**: Chỉ lưu `SectionId` (chuỗi enum 9 mục gốc), không lưu `SubPageId` — vừa đơn giản, tránh tình huống người dùng mở lại bị lạc vào trang con `TelegramBot` hay `BatteryAdvanced`, vừa đúng chuẩn trải nghiệm của macOS System Settings.

### 5.6 Kiến trúc `FloatingIsland.Core/UI/` & Tìm kiếm không dấu

Tạo 2 file thuần C# trong `FloatingIsland.Core/UI/` (unit-testable trực tiếp bởi `FloatingIsland.Tests`):

1. **`SettingsNavigation.cs`:**
   - `public enum SettingsSectionId { General, Appearance, MediaClock, IndicatorsPrivacy, Battery, Capture, Clipboard, LocalSend, AiAgents }`
   - `public enum SettingsSubPageId { None, AboutUpdate, LyricsOffsets, BatteryAdvanced, LocalSendDevices, TelegramBot }`
   - `public static class SettingsNavigationRouter`:
     - `ResolveInitialDestination(bool rememberLast, string? lastSectionRaw, string? deepLinkLegacyName)` → trả `(SettingsSectionId Section, SettingsSubPageId SubPage)`.
     - `TryParseSectionId(string? raw, out SettingsSectionId id)` với **legacy migration**:
       - `"DynamicIsland"` → `Appearance`
       - `"SystemFlyouts"` → `IndicatorsPrivacy`
       - `"Telegram"` → `AiAgents`
       - `"About"` → `General`
       - `"General"`, `"Appearance"`, `"MediaClock"`, `"IndicatorsPrivacy"`, `"Battery"`, `"Capture"`, `"Clipboard"`, `"LocalSend"`, `"AiAgents"` → khớp trực tiếp (không phân biệt hoa/thường).
     - `GetParentSection(SettingsSubPageId subPage)` → trả mục cha bắt buộc (`AboutUpdate → General`, `LyricsOffsets → MediaClock`, `BatteryAdvanced → Battery`, `LocalSendDevices → LocalSend`, `TelegramBot → AiAgents`).
     - `GetDisplayTitle(SettingsSectionId section, SettingsSubPageId subPage)` → tiêu đề tiếng Việt dùng chung cho Header trang và Title Bar cửa sổ.
2. **`SettingsSearchIndex.cs`:**
   - Danh mục tĩnh ~48 mục cài đặt (gồm cả 9 mục gốc, 5 trang con và từng dòng cài đặt quan trọng bên trong), mỗi mục có `(SectionId, SubPageId, Title, Breadcrumb, Keywords)`.
   - Hàm `NormalizeVietnamese(string input)`: chuẩn hóa `NormalizationForm.FormD`, loại dấu thanh (`NonSpacingMark`), ánh xạ `đ/Đ → d`, chuyển chữ thường, gộp khoảng trắng thừa.
   - Hàm `Search(string? query)`: tách query thành các token, giữ lại các mục chứa **tất cả** token trên `(Title + Breadcrumb + Keywords)` đã chuẩn hóa, xếp hạng ưu tiên: khớp đầu `Title` > khớp trong `Title` > khớp `Breadcrumb` > khớp `Keywords`.
   - Ví dụ kiểm chứng bắt buộc: `"phim tat"` → `Quay & Chụp`; `"kinh long"` → `Giao diện & Đảo`; `"telegram"` → `AI Agents › Telegram Bot (1 chiều)`; `"loi bai hat"` → `Nhạc & Đồng hồ` + `Tinh chỉnh độ lệch lời bài hát`; `"da sao chep"` → `Clipboard`; `"nho muc"` → `Cài đặt chung`.
3. **Tương thích ngược `SettingsSection` trong `SettingsViewModel.cs`:**
   - Giữ enum `SettingsSection` (hoặc chuyển `App.xaml.cs` sang route qua `SettingsSectionId` / giữ helper mapping) sao cho mọi điểm gọi hiện tại `SettingsSection.About`, `SettingsSection.Battery` tiếp tục hoạt động đúng và biên dịch sạch mà không phải đụng nhiều vào `App.xaml.cs`.
   - Bổ sung trên `SettingsViewModel`: `ActiveSection` (`SettingsSectionId`), `ActiveSubPage` (`SettingsSubPageId`), `IsAtRootPage`, `WindowTitle`, `ActivePageTitle`, `ActiveParentTitle`, `SearchQuery`, `SearchResults`, `HasSearchQuery`, `HasNoSearchResults`, `RememberLastSettingsSection`, `LocalSendDevicesSummaryText`, `TelegramStatusSummaryText`, `CustomDriversSummaryText`, `SelectSectionCommand`, `OpenSubPageCommand`, `NavigateBackCommand`, `SelectSearchResultCommand`, `ClearSearchCommand`.
   - Bảo đảm `SelectSection` luôn đặt `ActiveSubPage = SettingsSubPageId.None` và lưu `LastSettingsSection` khi `RememberLastSettingsSection == true`.

### 5.7 Phím tắt, Truy cập (Accessibility) & An toàn tương tác

- **`Ctrl+F`:** focus ô tìm kiếm ở đỉnh sidebar và chọn toàn bộ text (nếu có).
- **`Esc` (ưu tiên theo thứ tự):**
  1. Nếu một `ComboBox` đang mở dropdown hoặc đang nhấn phím trong `HotkeyBox_PreviewKeyDown` → nhường cho control đó xử lý trước.
  2. Nếu `SearchQuery` không rỗng → xóa `SearchQuery`.
  3. Else nếu `ActiveSubPage != SettingsSubPageId.None` → gọi `NavigateBackCommand` về trang cha.
  4. Không đóng cửa sổ bằng `Esc` để tránh đóng nhầm khi đang thao tác form cấu hình.
- **`AutomationProperties`:** Mọi nút sidebar, nút `‹ Quay lại`, hàng drill-down `>`, ô tìm kiếm, nút xóa tìm kiếm, và công tắc mới `RememberLastSettingsSection` đều có `AutomationProperties.Name` tiếng Việt đầy đủ và `FocusVisualStyle`.
- **An toàn `TelegramTokenBox`:** Do `TelegramTokenBox` nằm trong trang con `TelegramBot` (vốn luôn tồn tại trong cây XAML và chỉ ẩn/hiện bằng `Visibility`), `ClearTokenBoxRequested` và `TelegramTokenBox_PasswordChanged` tiếp tục hoạt động nguyên vẹn mà không sợ null hay mất event.
- **Dọn style `Pin thiết bị`:** Áp `DarkSliderStyle` cho 2 thanh trượt ngưỡng mặc định (`Warning`, `Critical`) và `DarkComboBoxStyle` cho 2 ô chọn trong `BatteryDeviceRules`.

---

## 6. Những phần để lại cho người triển khai (What's Left to the Builder)

- Cách tổ chức các `Style` / `Resource` dùng chung bên trong `SettingsWindow.xaml` (hoặc `Styles.xaml`): `SidebarNavButtonStyle`, `DrillDownRowButtonStyle`, `SettingsGroupHeaderStyle`, `SettingsGroupFootnoteStyle`, và converter/helper ánh xạ `SettingsSectionId` → màu gradient squircle badge (kèm trigger High Contrast).
- Bổ sung danh sách từ khóa đồng nghĩa đầy đủ trong `SettingsSearchIndex.cs` (ví dụ tiếng Anh lẫn tiếng Việt: `startup`, `game mode`, `fullscreen`, `lyrics`, `hotkey`, `mic`, `camera`, `battery`, `pipe`, `update`, `lan`, `qr`, `trust`, `claude`, `codex`, `antigravity`).
- Chi tiết ma trận unit test trong `FloatingIsland.Tests/UI/SettingsNavigationAndSearchTests.cs` (legacy migration, State Restoration bật/tắt, deep-link precedence, Vietnamese diacritic-folding search, ranking, empty query) và test migration/default trong `FloatingIsland.Tests/Config/`.
- Kiểm tra trực quan cửa sổ ở cả kích thước mặc định `880×640`, tối thiểu `820×540`, phóng to toàn màn hình (xác nhận `MaxWidth="620"` căn giữa đẹp), cả 4 theme (`Obsidian`, `MidnightGlass`, `AdaptiveTint`, `LiquidGlass`), và Windows High Contrast.
