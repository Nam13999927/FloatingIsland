# FloatingIsland — Thiết kế Đợt 1: Chuẩn hóa Giao diện Lõi theo Ngôn ngữ Apple

**Ngày:** 2026-12-23  
**Trạng thái:** Chờ duyệt (Pending Review)  
**Phạm vi:** Đợt 1 / 3 (Core Apple UI Overhaul)

---

## 1. Mục tiêu, Lý do & Bối cảnh Lộ trình 3 Đợt

**Định hướng xuyên suốt (User Decision):** Kéo toàn bộ giao diện và tương tác của FloatingIsland về sát nhất với ngôn ngữ thiết kế Apple hiện tại (**Dynamic Island + macOS HIG**):
- Ưu tiên thao tác nhanh trong 2–3 giây.
- **Không xê dịch bố cục ngang** (*zero horizontal layout shift*) khi rê chuột.
- **Yên tĩnh mặc định**, chỉ nổi bật đúng lúc cần người dùng quyết định (ví dụ: Agent `Chờ duyệt`).
- **Progressive disclosure** — ẩn nút phụ vào hover hoặc menu chuột phải để giữ bề mặt thoáng.
- Chất liệu phần cứng tối trung tính; màu sắc chỉ đến từ nội dung sống (ảnh bìa nhạc, sóng âm, chấm ngữ nghĩa).

Lộ trình tổng thể đã chốt chia thành **3 đợt độc lập** (thứ tự `1 → 2 → 3`):
- **Đợt 1 (tài liệu này):** Gỡ chú thích Capture, thanh tab không xê dịch, làm lại 5 tab (`Now`, `LocalSend`, `Clipboard`, `File Tray`, `Notes`), hiển thị Agent yên tĩnh + mở rộng hook bước/chờ duyệt, và hệ thống 3 chất liệu tối Apple.
- **Đợt 2 (ngoài phạm vi):** Bộ não điều phối trạng thái & che nội dung nhạy cảm mặc định khi chia sẻ màn hình, Live Activity 2 đầu đảo chuẩn hóa (mic/camera/hẹn giờ/họp/tác vụ nền), và pill vệ tinh cho Focus / Live Activity thứ 2.
- **Đợt 3 (ngoài phạm vi):** LAN tin cậy (phát hiện mạng Wi-Fi công cộng vs nhà riêng & cảnh báo chặt), kéo thả / QR chia sẻ nhanh sang điện thoại, và thông báo Windows theo từng app (đánh giá MSIX / Sparse Package).

---

## 2. Mục tiêu, Phi mục tiêu, Chống mục tiêu & Ràng buộc

### Mục tiêu (Goals)
- Gỡ bỏ `AnnotationWindow` và nút `Chú thích` trùng lặp với Snipping Tool của Windows (OCR chưa cài).
- Sửa dứt điểm lỗi giật/nhảy thanh tab bằng thiết kế cố định vị trí (**Hướng A**).
- Làm lại giao diện và trải nghiệm 5 tab: `Now`, `LocalSend`, `Clipboard`, `File Tray`, `Notes`.
- Hiển thị Agent yên tĩnh trên đảo thu gọn (logo + tên + thời gian, **không chấm** khi đang chạy; chỉ hiện báo vàng khi `Chờ duyệt`), và mở rộng `FloatingIsland.Hook` để lấy thêm bước gần nhất / sự kiện chờ duyệt.
- Cung cấp 3 theme chất liệu tối đổi trực tiếp không cần khởi động lại (`Obsidian`, `Midnight Glass`, `Adaptive Tint`).

### Phi mục tiêu (Non-Goals)
- Không triển khai các tính năng của Đợt 2 và Đợt 3 trong đợt này.
- Không thêm theme sáng (`Frosted Light`) — người dùng đã chọn **Phương án 1** (chỉ 3 chất liệu tối).
- Không kill cưỡng bức tiến trình IDE/CLI Agent bên ngoài — thay nút `Stop`/`Dừng` bằng cặp hành động an toàn **`Open`** + **`Hide`**.

### Chống mục tiêu (Anti-Goals)
- Bất kỳ chuyển động xê dịch ngang nào trên thanh tab khi rê chuột qua tab hoặc khe trống.
- Thanh tiến độ giả/ảo (*indeterminate/fake progress bar*) cho phiên AI Agent.
- Vùng đen trống ở cột phải tab `Now` khi không có lời bài hát và không mở Agent.
- Skin nhiều màu sặc sỡ làm mất cảm giác phần cứng Dynamic Island.
- Dùng DWM Acrylic/Mica của Windows gây lộ khung mờ chữ nhật hoặc làm đục ClearType trên canvas `AllowsTransparency="True"`.
- Làm hỏng 206 unit test hiện có, luồng OLE drag-drop, hoặc giao thức LocalSend v2.

### Ràng buộc kỹ thuật (Constraints)
- Nền tảng: WPF `.NET 8` (`net8.0-windows10.0.19041.0`).
- `NotchWindow` sử dụng canvas trong suốt cố định `700 × 460` (chiều rộng `Expanded` là `620px`).
- `FloatingIsland.Tests` tham chiếu `Core` và `Platform`, **không** tham chiếu trực tiếp `FloatingIsland.App` — logic thuần cần test đặt trong `Core`.
- `MenuItem.Tag` đang giữ object nghiệp vụ ở các tab (`ClipboardTabView`, `FileTrayTabView`, `LocalSendTabView`) — tuyệt đối không ghi đè; dùng `MenuItemAssist` cho metadata UI.
- `FloatingIsland.Hook` là CLI 1 chiều fail-open gửi JSON qua Named Pipe (`FloatingIsland.Hooks`) với timeout ngắn để không bao giờ chặn AI agent.

---

## 3. Các hướng tiếp cận đã cân nhắc (Approaches)

### Hướng 1 — Nâng cấp tại chỗ trên MVVM hiện có + `IslandThemeService` thuần WPF *(Đã chọn)*
- **Mô tả:** Chỉnh trực tiếp các View/ViewModel hiện có, chuyển các surface brush từ `StaticResource` sang `DynamicResource`, tạo `IslandThemeService` (WPF) kết hợp `ThemePaletteBuilder` (Core, unit-testable). `Midnight Glass` dùng màu tối bán trong suốt + viền sáng tinh tế; `Adaptive Tint` pha mượt 7% màu ảnh bìa (`AlbumPaletteExtractor`) hoặc màu accent Windows.
- **Ưu điểm:** Rủi ro hồi quy thấp, giữ nguyên 206 unit test và toàn bộ logic kéo thả / LocalSend / Clipboard / Notes; giữ sắc nét ClearType; đổi theme mượt không reload cửa sổ.
- **Đánh đổi:** `Midnight Glass` là hiệu ứng trong mờ thẩm mỹ thuần WPF (không làm mờ hậu cảnh desktop kiểu backdrop blur).

### Hướng 2 — DWM Acrylic/Blur thật của Windows + bộ View V2 song song *(Đã loại)*
- **Mô tả:** Gọi Win32 DWM Acrylic làm mờ desktop sau đảo và tạo bộ View mới song song.
- **Lý do loại:** DWM Acrylic phủ theo khung chữ nhật cửa sổ `700 × 460`, không cắt theo hình `NotchChrome` đang biến hình lò xo, dễ lộ viền mờ vuông và suy giảm chất lượng chữ; nhân đôi code-behind kéo thả phức tạp.

---

## 4. Đặc tả thiết kế chi tiết

*(Chú thích: **[User Decision]** là quyết định đã chốt trực tiếp với người dùng; **[Designer Call]** là lựa chọn kỹ thuật/thẩm mỹ do người thiết kế quyết định để giữ nhất quán Apple HIG.)*

### 4.1. Gỡ bỏ Chú thích ở Capture
- Xóa `src/FloatingIsland.App/Views/AnnotationWindow.xaml` và `AnnotationWindow.xaml.cs`.
- Gỡ nút `Chú thích` khỏi `Views/Tabs/CaptureTabView.xaml`.
- Gỡ `AnnotateLastScreenshotCommand`, `OpenAnnotationWindow()`, và click action mở `AnnotationWindow` khỏi `ViewModels/CaptureTabViewModel.cs`.
- **[Designer Call]** Toast sau khi chụp vùng/màn hình chuyển thành toast xác nhận gọn không bấm mở cửa sổ chú thích (`"Copied"`).
- Giữ nguyên: chụp `Vùng chọn` / `Toàn màn hình` / `Cửa sổ`, quay màn hình MP4 (`Toàn màn hình` / `Vùng chọn`, âm thanh hệ thống, mic), và `CaptureResultView`.

### 4.2. Thanh tab không xê dịch (**[User Decision: Hướng A]**)
- Phạm vi: `Controls/ExpandingNavTabButton.cs`, `Theme/Styles.xaml`, `Views/NotchWindow.xaml(.cs)`.
- Hành vi:
  - Gỡ cơ chế bung nhãn khi hover (`OnMouseEnter`/`OnMouseLeave` không đổi `Width`).
  - Gỡ `SuppressActiveLabel`, `HoverStateChanged`, và `UpdateNavTabLabelSuppression()` trong `NotchWindow.xaml.cs`.
  - Tab **đang mở** (`IsActive == true`) luôn hiển thị `[Icon + Nhãn]` trong nền pill `NavActiveBgBrush`.
  - Các tab **không mở** (`IsActive == false`) luôn giữ cố định kích thước gọn `32 × 32` (`CornerRadius="16"`), chỉ có icon; khi rê chuột vào chỉ đổi nền sang `NavHoverBgBrush` + hiển thị native `ToolTip` tên tab.
  - Chiều rộng chỉ animation mượt khi **người dùng click chuyển tab**, không thay đổi khi lướt chuột qua tab hoặc khe trống.
  - `BtnSettings` tiếp tục nằm ngoài khung capsule bên trái, cách bởi vạch mảnh dọc `1px`.
  - Giữ chấm xanh lá trên `BtnLocalSend` khi `Peers.Count > 0`.
  - **[Designer Call]** Thêm chấm vàng amber trên `BtnNow` **chỉ khi** có ít nhất 1 phiên Agent ở trạng thái `WaitingApproval` (đồng bộ nguyên tắc yên tĩnh mặc định).

### 4.3. Hệ thống 3 chất liệu tối Apple (**[User Decision: Phương án 1]**)
- Thêm `IslandTheme` trong `FloatingIsland.Core/Config/AppSettings.cs`:
  ```csharp
  public enum IslandTheme
  {
      Obsidian,
      MidnightGlass,
      AdaptiveTint
  }
  ```
  và thuộc tính `public IslandTheme Theme { get; set; } = IslandTheme.Obsidian;` trên `AppSettings` (mặc định an toàn khi đọc file JSON cũ).
- Chuyển khoảng 66 tham chiếu surface brush (`NotchBgBrush`, `ShellRimBrush`, `SidebarBgBrush`, `CardBgBrush`, `MediaCardBgBrush`, `CardHoverBgBrush`, `CardSelectedBgBrush`, `NavTrackBgBrush`, `NavHoverBgBrush`, `NavActiveBgBrush`, `UtilityCircleBgBrush`, `UtilityCircleHoverBgBrush`, `InputBgBrush`, `SettingsBgBrush`, `SettingsSidebarBrush`, `SettingsCardBrush`, `HairlineBrush`) trong `NotchWindow.xaml`, `SettingsWindow.xaml`, `Styles.xaml` và các Tab View từ `StaticResource` sang `DynamicResource`.
- Tạo:
  - `FloatingIsland.Core/Theme/ThemePaletteBuilder.cs` (pure C#, có unit test) tính bộ màu ARGB cho cả 3 chất liệu:
    - **`Obsidian` (Mặc định):** vỏ `#FF0C0C0F`, viền `#14FFFFFF`, sidebar `#FF131318`, card `#FF1A1A21`, hover `#FF22222B`, selected `#FF262836`, hairline `#12FFFFFF`.
    - **`MidnightGlass`** **[Designer Call]**: vỏ đảo `#E012121A` (~88% alpha), viền sáng `#29FFFFFF`, sidebar đảo `#B8181822`, card đảo `#C41E1E28`, hover `#CC262634`, selected `#D42A2D3E`, hairline `#1CFFFFFF`. Riêng `SettingsBgBrush`, `SettingsSidebarBrush`, `SettingsCardBrush` **giữ đặc (opaque)** (`#FF12121A`, `#FF181822`, `#FF1E1E28`) vì `SettingsWindow` dùng `WindowChrome` với DWM caption cố định `#0C0C0F`, tránh lộ nền kính Win32 lệch màu.
    - **`AdaptiveTint`** **[Designer Call]**: lấy gốc `Obsidian`, pha **7%** màu nhấn vào `NotchBgBrush`, `SidebarBgBrush`, `CardBgBrush`, `MediaCardBgBrush`, `SettingsBgBrush`, `SettingsSidebarBrush`, `SettingsCardBrush`, và pha **18%** vào `ShellRimBrush`.
  - `FloatingIsland.App/Services/IslandThemeService.cs`: áp dụng bộ brush đóng băng (`Freeze()`) mới vào `Application.Current.Resources` trên UI Dispatcher. Nguồn màu cho `AdaptiveTint`:
    1. `NowTab.AdaptiveSpectrumColors[0]` khi `NowTab.IsPlaying == true`.
    2. Màu accent hệ thống Windows (`SystemParameters.WindowGlassColor`, fallback `#4F7CFF`) khi không phát nhạc.
    Tự động cập nhật live khi đổi bài hát, đổi trạng thái phát, hoặc đổi lựa chọn theme trong Settings.
- Trong `SettingsWindow.xaml` (mục Giao diện), thêm `SegmentedControl` 3 lựa chọn: `Obsidian | Midnight Glass | Adaptive Tint`, cập nhật live preview và `NotchWindow` ngay lập tức.

### 4.4. Hiển thị Agent yên tĩnh & Mở rộng Hook (**[User Decision]**)
- **Đảo thu gọn (`PillAgentHost` trong `NotchWindow.xaml`):**
  - *Đang chạy bình thường:* `[Logo Agent 18×18]` bên trái + tên workspace/tác vụ ở giữa (1 dòng, cắt `…`) + thời gian đã chạy dạng số thẳng hàng (`MM:ss`) bên phải. **Không hiện chấm trạng thái.** Nếu có nhiều phiên cùng chạy, ưu tiên phiên `WaitingApproval` trước rồi mới đến phiên hoạt động gần nhất, kèm badge nhỏ `+N` khi có >1 phiên đang hoạt động.
  - *Chờ người dùng duyệt (`WaitingApproval`):* **Chỉ khi ở trạng thái này** mới hiện chấm vàng amber + nhãn **`Review`** ở đầu phải pill thu gọn, đồng thời kích hoạt toast chen ngang ngắn **`"Approval needed"`** để báo. **[User Decision: 1A]** Trong `OuterPillModeResolver`, `WaitingApproval` **ưu tiên cao hơn `Media`** (thứ tự: `SystemFlyout > TransientToast > Recording > AgentWaitingApproval (hoặc AgentWorking khi WaitingApproval) > Media > AgentWorking (thường) > ActiveTransfer > Clock`) để pill vàng `Review` luôn hiển thị kể cả khi đang phát nhạc cho tới khi được xử lý; bấm vào pill hoặc toast báo sẽ mở thẳng `Now → Agent`.
- **Mở rộng dữ liệu & Hook (`AgentModels.cs`, `AgentSessionStore.cs`, `HookConfigManager.cs`, `FloatingIsland.Hook/Program.cs`):**
  - **[User Decision: 3A]** Mở rộng `HookConfigManager.InstallClaudeCodeHook()` và `IsClaudeCodeHookCurrent()` (kèm test tương ứng trong `AgentSessionAndHooksTests.cs`) để tự đăng ký thêm hook chính thức `PermissionRequest` và `Notification` cho **Claude Code** trong `~/.claude/settings.json`. Giữ nguyên danh sách sự kiện đăng ký của **Antigravity** và **Codex** trong `HookConfigManager` để không tự ghi sự kiện chưa kiểm chứng vào file config người dùng, trong khi `FloatingIsland.Hook` và `AgentSessionStore` vẫn nhận metadata duyệt/tool từ tất cả agent.
  - Thêm giá trị `AgentSessionStatus.WaitingApproval`.
  - Thêm `public sealed record AgentStepEntry(string Label, bool IsCompleted, DateTimeOffset TimestampUtc);`.
  - Trên `AgentSessionInfo`, thêm `List<AgentStepEntry> RecentSteps` (giới hạn lưu 5 bước mới nhất; UI hiển thị tối đa 3 bước) và `string? CurrentActionLabel`.
  - Mở rộng `FloatingIsland.Hook/Program.cs` (tương thích ngược, fail-open) để đọc thêm các trường tùy chọn từ JSON stdin: `tool_name` / `toolName`, `notification_type`, `message`, rồi đẩy kèm vào JSON qua Named Pipe.
  - Quy tắc `AgentSessionStore.MapEventToStatus(eventName, notificationType)`:
    - `permission_request`, `permissionrequest`, `approval_required`, `waiting_approval`, `elicitation`, hoặc `notification` có `notification_type` chứa `permission`/`approval` → `WaitingApproval`.
    - `pre_tool_use`, `pretooluse`, `post_tool_use`, `posttooluse`, `user_prompt_submit`, `working`, v.v. → `Working` (cập nhật `RecentSteps`: `pre_tool_use` thêm bước đang chạy `"Running <toolName>"`, `post_tool_use` đánh dấu hoàn thành bước khớp).
    - `stop`, `session_end`, `sessionend`, `done`, `task_complete`, `turn_complete`, `turn_aborted`, `idle` → `Done`.
  - Thêm `DismissSession(AgentKind agent, string sessionId)` trên `AgentSessionStore` để phục vụ nút **`Hide`**. **[Designer Call]** Khi ẩn một phiên đang chạy, lưu key vào tập `_dismissedKeys` để ẩn ngay lập tức (không bật lại ở tool call kế tiếp); tự động bỏ ẩn khi phiên kết thúc rồi bắt đầu lượt mới (`Done → Working`) hoặc khi phát sinh yêu cầu **`WaitingApproval`** mới.
  - Thêm `WaitingApprovalCount` và `HasWaitingApprovalAgent` trên store / `NowTabViewModel`; giữ `WorkingCount` tính cả `Working` và `WaitingApproval` để pill thu gọn không bị ẩn mất phiên đang chờ duyệt.
  - **[Designer Call]** `TelegramNotifier`: không tự động gửi tin nhắn gán nhãn nhầm `Working` khi gặp `WaitingApproval` (tạm bỏ qua `WaitingApproval` trên Telegram ở Đợt 1 để tránh spam ngoài ý muốn). `ExpireStaleWorkingSessions` (15 phút) áp dụng timeout cho cả `Working` và `WaitingApproval`; chuyển trạng thái `WaitingApproval → Done` cũng kích hoạt toast **`"Agent done"`** như `Working → Done`.

### 4.5. Làm lại Tab `Now` (`NowTabView.xaml`, `NowTabViewModel.cs`)
- **Khi có nhạc (`HasMedia == true`):** giữ bố cục chia đôi (`228px` cột trái, `12px` khoảng hở, `*` cột phải):
  - **Cột trái (Trình phát):**
    - Ảnh bìa `48 × 48` bo góc `10px`.
    - Bên phải ảnh bìa: tiêu đề bài hát tối đa **2 dòng** (`TextWrapping="Wrap"`, `TextTrimming="CharacterEllipsis"`).
    - Dòng dưới: tên nghệ sĩ kèm **chip nguồn phát** gọn (`Edge`, `Spotify`, `Chrome`…; ẩn chip nếu rỗng).
    - Thanh tiến độ bo tròn + thời gian đã phát / tổng thời gian (tabular). Khi tổng thời gian không xác định hoặc `<= 0` → hiển thị **`--:--`** thay vì `0:00`.
    - Hàng nút điều khiển căn giữa: Lùi / Phát-Tạm dừng (nút tròn trắng) / Tiến.
  - **Cột phải (Chuyển `Lyrics | Agent`):**
    - Thanh chuyển gọn ở trên đầu gồm **`Lyrics | Agent`**. Nút `Agent` chỉ hiện **chấm vàng amber + nhãn `Review`** khi `HasWaitingApprovalAgent == true` *(đề xuất mặc định khi đang có nhạc: ở `Lyrics`; tự động nhảy sang `Agent` khi phát sinh phiên `WaitingApproval`, còn lại tôn trọng lựa chọn thủ công của người dùng)*.
    - **Mục `Lyrics`:** lời đồng bộ làm nổi dòng đang hát (`TextPrimaryBrush`, `SemiBold`), dòng trước/sau mờ (`TextMutedBrush`) kèm gradient opacity mask trên/dưới. Hỗ trợ fallback lời thường (*plain text*). **Khi không có lời:** hiển thị `SpectrumBars` cỡ lớn hơn màu theo `AdaptiveSpectrumColors` ở giữa kèm dòng thông báo ngắn (`"Searching lyrics…"` / `"No lyrics"`), tuyệt đối không để vùng đen trống.
    - **Mục `Agent`:** hiển thị thẻ gọn cho phiên ưu tiên (logo Agent, tên workspace/tác vụ, thời gian chạy tabular, trạng thái **`Running`** / vàng **`Review`** / xanh **`Done`**, tối đa 3 dòng bước `✓` đã xong / `●` đang chờ). **Không hiện thanh tiến độ agent.** Hàng hành động: **`Open`** (đổi thành **`Review`** nhấn vàng khi `WaitingApproval`) và **`Hide`**. Nút xóa phiên xong dùng nhãn **`Clear done`**. Nếu có >1 phiên, hiện bộ chuyển nhỏ để xem phiên khác. Trống: **`"No active agents"`**.
- **Khi không có nhạc (`HasMedia == false`):** giữ header đồng hồ + trạng thái LAN gọn ở trên, danh sách phiên Agent rộng rãi ở dưới dùng chung thẻ bước/trạng thái/hành động mới.

### 4.6. Làm lại Tab `LocalSend` (`LocalSendTabView.xaml`, `LocalSendTabViewModel.cs`)
- **Dòng trạng thái trên cùng:**
  - Chấm xanh lá (chuyển vàng amber khi lỗi/trùng cổng, ví dụ `"Port {LocalSendPort} in use"`) + chữ chính **`Ready to receive`** + chữ phụ mờ bên cạnh **`Same Wi-Fi · :{LocalSendPort}`** (thay chuỗi kỹ thuật `"LocalSend v2 đang hoạt động"`).
  - Góc phải: nút pill rõ ràng **`Scan`** kèm icon refresh.
- **Thẻ gửi hợp nhất (`CardBgBrush`, `CornerRadius="12"`, `Padding="10"`):**
  - Hàng trên: ô nhập có watermark **`Message to send…`** + nút xanh dương **`Send`**.
  - Hàng dưới **[Designer Call: cao gọn ~44px để nhường không gian cho danh sách thiết bị]**: vùng kéo thả viền đứt nét (`AllowDrop="True"`, sáng viền `AccentPrimaryBrush` khi kéo file vào) ghi **`Drop files here`** kèm nút **`Browse`** bên phải.
- **Phần thiết bị:**
  - Tiêu đề **`Nearby devices`** bên trái + trạng thái phụ bên phải (`"No devices"` khi trống, `"{n} online"` khi có máy).
  - **Khi trống:** thẻ gọn căn giữa có icon radar vòng sóng (`IconRadar`), tiêu đề **`Scanning nearby`**, hướng dẫn **`"Open LocalSend on your phone on the same Wi-Fi."`**.
  - **Khi tìm thấy (**[User Decision: gọn kiểu AirDrop]**):** mỗi thiết bị là một thẻ gồm icon thiết bị, tên thiết bị, dòng phụ **`LocalSend · Same Wi-Fi`**, và **1 nút `Send`**. Hai thao tác phụ (**`Send File Tray`**, **`Send Folder`**) chuyển vào menu chuột phải của thẻ thiết bị.
- Giữ nguyên thanh footer tiến độ truyền file ở đáy khi đang gửi/nhận.

### 4.7. Làm lại Tab `Clipboard` (`ClipboardTabView.xaml`, `ClipboardTabViewModel.cs`)
- **Sidebar thư mục (`140px`):**
  - Header **`Folders`** + nút `+`.
  - Danh sách lọc: **`All`**, **`Pinned`**, và các thư mục tùy biến — mỗi mục kèm **số lượng căn phải** (tabular; thêm `Count` vào `ClipboardFilterPillViewModel`).
  - Đáy sidebar: icon khóa (`IconLock`) + **`Local only`**.
- **Toolbar phần chính:**
  - Ô tìm kiếm có icon kính lúp + watermark **`Search clipboard…`**.
  - Hai nút icon `32 × 32` tách riêng bên phải: **`Pause`** / **`Resume`** (`IconPause`/`IconPlay`, tô nền vàng nhẹ khi tạm dừng) và **`Clear unpinned`** (`IconTrash`, xóa các mục chưa ghim).
- **Danh sách mục (~56px mỗi hàng):**
  - Ảnh thu nhỏ vuông `40 × 40` bo góc `8px` (cho ảnh) hoặc ô icon `40 × 40` bo góc (cho chữ/tệp).
  - Nội dung xem trước tối đa **2 dòng** (`TextWrapping="Wrap"`, `TextTrimming="CharacterEllipsis"`).
  - Dòng phụ: thời gian tương đối + app nguồn (kèm pill thư mục nếu có).
  - **[User Decision: rút gọn chuẩn macOS + giữ LocalSend]** Bấm trực tiếp vào hàng để copy. Mục **đã ghim** luôn hiển thị icon ghim màu vàng amber; khi rê chuột vào hàng, hiện gọn cặp nút icon **`Copy`** và **`Pin`** ngay trên hàng. Menu chuột phải giữ đủ **`Copy`**, **`Pin`** / **`Unpin`**, **`Move to Folder`**, **`Send via LocalSend`** (giữ nguyên luồng gửi trực tiếp khi có 1 peer và submenu chọn peer khi có nhiều peer kèm gắn kết `PopupMenuStateChanged`), và **`Delete`** (màu đỏ).
  - Trạng thái trống: **`"Clipboard is empty"`** / **`"Copy text, images, or files to keep them here."`**.

### 4.8. Làm lại Tab `File Tray` (`FileTrayTabView.xaml`, `LocalSendTabViewModel.cs`)
- **Cột trái (`144px`):**
  - Tiêu đề **`File Tray`**.
  - Dòng tóm tắt số tệp và dung lượng (`"0 files · 0 B"`, `"1 file · 2.4 MB"`, `"3 files · 14.2 MB"`, tính tổng `SizeBytes` từ `FileTrayStore.Items`).
  - Nút **`Send All`** (`IsEnabled="{Binding HasTrayItems}"`, mờ rõ rệt và không bấm được khi trống).
  - Nút **`Clear`** (khóa khi trống).
  - **[User Decision]** Đáy cột trái giữ 1 dòng ghi chú ngắn **`No duplicates`** (hướng dẫn kéo tệp ra ngoài nằm ở vùng phải cho thoáng).
- **Vùng phải:**
  - **Khi khay trống:** vùng thả file viền đứt nét chiếm gần hết diện tích vùng phải; ở giữa có icon khay, chữ **`Drop files here`**, dòng phụ **`Hold temporarily to send or drag into any app`**, và nút **`Browse`**.
  - **Khi có tệp:** dòng gợi ý gọn **`"Drag files out to any app"`** + lưới thẻ tệp kéo được + ô **`+ Add files`** viền đứt nét gọn.

### 4.9. Làm lại Tab `Notes` (`NotesTabView.xaml`, `NotesTabViewModel.cs`)
- **Sidebar danh sách ghi chú (`152px`):**
  - Header **`Notes`** + nút `+`.
  - Mỗi mục hiển thị: **tiêu đề**, **1 dòng xem trước nội dung**, **ngày giờ sửa** (`HH:mm` nếu hôm nay, `dd/MM HH:mm` nếu khác ngày, từ `NoteItem.UpdatedAt.ToLocalTime()`), và icon ghim vàng nếu đã ghim.
  - Đáy sidebar: tổng số ghi chú (`"{n} notes"`, hoặc `"1 note"`).
- **Phần soạn thảo:**
  - Tiêu đề ghi chú lớn ở trên (`FontSize="16"`, `SemiBold`, watermark **`"Title…"`**).
  - Nội dung bên dưới (watermark **`"Write a note…"`**).
  - Chân editor: trái hiện **`Saved · HH:mm`** (hoặc **`"Saving…"`** khi đang debounce lưu tự động); phải gồm **3 nút icon** (`Copy`, `Pin` — đổi vàng khi ghim, `Delete`) và nút **`Send`** dạng **pill có chữ** (`IconSend` + `"Send"`).

### 4.10. Ngôn ngữ & Microcopy (**[User Decision: Cách B]**)
- Toàn bộ nhãn nút, badge, trạng thái trống, menu chuột phải của 5 tab, đảo thu gọn (`Pill`), và thông báo ngắn (`Toast`) sử dụng **tiếng Anh siêu gọn chuẩn Apple** để đảm bảo không tràn dòng, đồng bộ với tên 6 tab (`Now`, `Clipboard`, `LocalSend`, `File Tray`, `Notes`, `Capture`).
- Cửa sổ `SettingsWindow` giữ **tiếng Việt** để dễ đọc khi cấu hình sâu (riêng tên 3 chất liệu theme giữ tiếng Anh: `Obsidian | Midnight Glass | Adaptive Tint`).
- Các chuỗi toast cốt lõi: `"Copied"`, `"Sent"`, `"Approval needed"`, `"Saved"`, `"Agent done"`.

---

## 5. Phần để lại cho người triển khai (Left to the Builder)
- Vẽ/thêm chính xác path `StreamGeometry` chuẩn Lucide trong `Theme/LucideIcons.xaml` cho các icon mới còn thiếu (`IconLock`, `IconRadar`, `IconInbox` hoặc `IconUpload`).
- Tạo attached property tái sử dụng cho watermark/placeholder của `TextBox` trong `Styles.xaml` (áp dụng cho ô tìm Clipboard, ô nhập chữ LocalSend, tiêu đề/nội dung Notes).
- Tinh chỉnh khoảng cách pixel trong khung `Expanded` `620px` để đảm bảo không cắt chữ, không tràn ngang ở cả DPI 100% / 125% / 150%.
- Bổ sung unit test trong `FloatingIsland.Tests` cho:
  - `ThemePaletteBuilder` (3 preset, blend 7%/18%, alpha hợp lệ).
  - `AgentSessionStore` (`WaitingApproval`, `notification_type`, `RecentSteps` cap, `DismissSession`).
  - Formatter dung lượng `FileTray`, formatter `--:--` của `NowTab`, và formatter ngày giờ của `NotesTab`.
- Theo `AGENTS.md`: sau khi hoàn tất code & test, chạy `scripts/build-release.ps1` để xuất đầy đủ `Setup.exe`, bản portable và `SHA256SUMS.txt`.
