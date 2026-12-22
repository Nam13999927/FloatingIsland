# FloatingIsland Apple Obsidian UI Polish Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Chuẩn hóa toàn bộ giao diện `FloatingIsland` (Đảo, mọi trạng thái Pill, các tab với `Screenshot`+`Record` gộp thành `Capture`, `SettingsWindow`, và các cửa sổ phụ) theo ngôn ngữ thiết kế Apple Obsidian kèm hover-delay `100ms` cho Pill, có ảnh đối chiếu Trước/Sau ở 100% DPI (96 DPI) theo từng mục, đạt `Release` 0 warning và xanh toàn bộ test.

**Architecture:** Token-First (Hướng A) — dựng runner chụp ảnh WPF offscreen tạm (96 DPI, dữ liệu mẫu cố định, lưu ngoài git trong artifact dir) để chụp Baseline "Trước", sau đó chuẩn hóa `DesignTokens.xaml` + `Styles.xaml` + custom controls dùng chung, tiếp theo triển khai tuần tự theo từng mục 1→6 rồi dọn sạch runner tạm trước bước xác minh cuối.

**Tech Stack:** .NET 8 (`net8.0-windows10.0.19041.0`), WPF, CommunityToolkit.Mvvm, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-22-apple-ui-polish-design.md`

## Global Constraints

- Chỉ đúng **3 cỡ chữ toàn app**: Tiêu đề `15`, Nội dung chính `12`, Phụ `11`. Loại bỏ toàn bộ `9.5, 10, 10.5, 11.5, 12.5, 13, 13.5, 14, 15.5, 20`.
- Bảng màu chữ trắng mờ `100 / 60 / 40%`: `TextPrimaryColor=#FFFFFFFF`, `TextSecondaryColor=#99FFFFFF`, `TextMutedColor=#66FFFFFF`.
- Bảng màu nền Obsidian thống nhất Đảo & Settings: `NotchBgColor`/`SettingsBgColor=#0C0C0F`, `SidebarBgColor`/`SettingsSidebarColor=#131318`, `CardBgColor`/`SettingsCardColor=#1A1A21`. Một màu nhấn cho mỗi trạng thái (`#4F7CFF` Primary/Active, `#22C55E`/`#4ADE80` Success/Done, `#F59E0B` Warning/Mic/Low-Battery/Paused, `#EF4444`/`#F87171` Recording/Danger).
- Lưới khoảng cách `{0, 4, 8, 12, 16, 20}`: đệm ngang panel đảo `16`, khoảng cách giữa thẻ `12`, đệm trong thẻ `12`, đệm trang `SettingsWindow` `20`. Zero margin âm (duy nhất giữ bù quang học `Margin="2,0,0,0"` cho tam giác Play có comment `<!-- Optical centering for play triangle -->`).
- Bo góc thống nhất: Panel ngoài `28` (`Expanded`, `DropToSend`, `IncomingApproval`, `CaptureResult`); thẻ/sidebar/input/combo/menu/tooltip/thumbnail/badge logo `12`; nút pill/tròn/capsule/`SegmentedControl`/`ModernToggleSwitch`/`ProgressBar`/slider track đúng **nửa chiều cao**; ngoại lệ duy nhất: avatar bài hát `24×24` trên Pill (`6`) và chấm tròn (`Ellipse`).
- Icon Lucide một hệ: `StrokeThickness="1.75"`, `StrokeStartLineCap="Round"`, `StrokeEndLineCap="Round"`, `StrokeLineJoin="Round"`, căn giữa quang học, 2 cỡ chuẩn `16×16` và `20×20` (ngoại lệ `12×12` trong Pill `20/24px` có comment lý do).
- Vùng bấm/chạm phân tầng: `32px` cao / `40px` vùng chạm cho nút điều hướng, sidebar, hành động chính/độc lập; giữ gọn `24–32px` cho micro-control inline trong hàng hẹp, tile `FileTray`, popup `96px`, toolbar `AnnotationWindow` và nút inline trên `FullPill`/`UltraThinStrip`.
- Spring giữ nguyên `IslandStiffness = 280.0`, `IslandDamping = 26.0`; `MorphRevealThreshold = 0.60`; hover mở panel trễ `100ms` qua `pillHoverDwell` tùy chọn (mặc định `TimeSpan.Zero` giữ nguyên tương thích **157/157** test cũ).
- `Typography.NumeralAlignment="Tabular"` cho mọi số động toàn app.
- Không đổi logic nghiệp vụ, không thêm tính năng/field mới vào `AppSettings`, build `Release` **0 warning**, **157/157** test cũ + test mới đều qua.
- Không commit ảnh snapshot vào git; lưu ảnh tại `<artifactDir>/snapshots/before/` và `<artifactDir>/snapshots/after/`.

## Review Focus

1. **Bề rộng Pill bị cắt chữ khi nâng cỡ chữ lên `15/12/11`:** nếu `NotchWindow.MeasureFullPillTarget` vẫn truyền cỡ chữ cũ (`13/12/11`) → ghim tại **Task 4** (đồng bộ tham số `PillWidthMeasurer.MeasureTextWidth` + kiểm ảnh Pill snapshot).
2. **Chiều cao panel Expanded bị cắt đáy hoặc xuất hiện scrollbar ngoài ý muốn** sau khi nâng thanh nav lên `40px` và padding `12/16` → ghim tại **Tasks 3, 4, 5** (rà `GetExpandedSizeForTab` trong giới hạn `FixedCanvasHeight = 460` + kiểm ảnh snapshot toàn bộ tab).
3. **Bấm vào đồng hồ đang quay trên Pill (`RecordingTimer_MouseLeftButtonUp`) sau khi gộp tab `Capture`** mở nhầm chế độ `Chụp ảnh` nếu không đặt `ActiveCaptureMode = CaptureSubMode.Record` → ghim tại **Task 4** (unit test `CaptureSubModeTests` + handler).
4. **Bộ đếm dwell `100ms` trong `IslandPointerTracker` bị kẹt hoặc không reset** khi rời vùng, kéo cửa sổ, chuyển state hoặc gọi `SuppressHoverUntilExit` → ghim tại **Task 7** (3 unit test mới trong `IslandPointerTrackerTests`).
5. **Vùng chạm `40px` trên nút gỡ `RemoveBtn` trong tile `FileTray` nuốt sự kiện `PreviewMouseLeftButtonDown`** bắt đầu kéo thả tệp → ghim tại **Task 5** (giữ gọn `24×24` theo ngoại lệ Spec §4.6 + kiểm ảnh FileTray).

## File Structure

- **Create (tạm, xóa ở Task 8):** `src/FloatingIsland.App/Services/UiSnapshotHarness.cs` — render offscreen WPF 96 DPI với dữ liệu mẫu cố định cho mọi Pill, tab, popup, `SettingsWindow` (+ cuộn hết trang dài) và `AnnotationWindow`.
- **Create:** `src/FloatingIsland.App/Views/Tabs/CaptureTabView.xaml`, `src/FloatingIsland.App/Views/Tabs/CaptureTabView.xaml.cs` — tab `Capture` hợp nhất `Screenshot` + `Record` bằng `SegmentedControl`.
- **Delete:** `src/FloatingIsland.App/Views/Tabs/ScreenshotTabView.xaml`, `.xaml.cs`, `RecordTabView.xaml`, `.xaml.cs`.
- **Create (tests):** `src/FloatingIsland.Tests/Capture/CaptureSubModeTests.cs` — kiểm tra `CaptureSubMode` mặc định, chuyển chế độ và property binding cho `SegmentedControl`.
- **Modify (tokens/controls):** `src/FloatingIsland.App/Theme/DesignTokens.xaml`, `src/FloatingIsland.App/Theme/Styles.xaml`, `src/FloatingIsland.App/Controls/ModernToggleSwitch.cs`, `src/FloatingIsland.App/Controls/SegmentedControl.cs`, `src/FloatingIsland.App/Controls/ExpandingNavTabButton.cs`.
- **Modify (views/vm):** `src/FloatingIsland.App/ViewModels/CaptureTabViewModel.cs`, `src/FloatingIsland.App/ViewModels/NotchViewModel.cs`, `src/FloatingIsland.App/Views/NotchWindow.xaml`, `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`, `src/FloatingIsland.App/Views/Tabs/NowTabView.xaml`, `ClipboardTabView.xaml`, `FileTrayTabView.xaml`, `NotesTabView.xaml`, `LocalSendTabView.xaml`, `ComingSoonTabView.xaml`, `src/FloatingIsland.App/Views/SettingsWindow.xaml`, `src/FloatingIsland.App/Views/AnnotationWindow.xaml`, `.xaml.cs`, `src/FloatingIsland.App/Views/RegionSelectWindow.xaml`, `src/FloatingIsland.App/Views/RecordingRegionBorderWindow.xaml`, `src/FloatingIsland.App/App.xaml.cs` (hook tạm, revert ở Task 8).
- **Modify (core/tests):** `src/FloatingIsland.Core/Notch/IslandPointerTracker.cs`, `src/FloatingIsland.Tests/Notch/IslandPointerTrackerTests.cs`.

---

### Task 1: Dựng Runner Chụp Ảnh Tạm & Chụp Bộ Baseline ("Trước") ở 100% DPI

**Files:**
- Create: `src/FloatingIsland.App/Services/UiSnapshotHarness.cs`
- Modify: `src/FloatingIsland.App/App.xaml.cs:66-79`

**Interfaces:**
- Produces: `public static class UiSnapshotHarness { public static int Run(string outputDir); }` — đọc tham số `--ui-snapshot=<outputDir>`, khởi tạo resource dictionaries + view với dữ liệu mẫu cố định (không cần dịch vụ nền/mạng), render `RenderTargetBitmap` ở `96×96` DPI (scale 100%), lưu PNG và gọi `Application.Current.Shutdown(exitCode)`.

- [ ] **Step 1: Tạo `src/FloatingIsland.App/Services/UiSnapshotHarness.cs`**
  - Dùng `RenderTargetBitmap` ở 96 DPI (nền trong suốt/Obsidian `#0C0C0F` phù hợp) để xuất trọn bộ ảnh Baseline vào `outputDir`:
    - Pills: `pill-ultrathin-clock.png`, `pill-ultrathin-playing.png`, `pill-ultrathin-mic.png`, `pill-clock.png`, `pill-clock-date.png`, `pill-media.png`, `pill-agent.png`, `pill-toast.png`, `pill-transfer.png`, `pill-flyout.png`, `pill-recording.png`, `pill-recording-paused.png`.
    - 7 tab gốc: `tab-now-media-lyrics.png`, `tab-now-media-ai.png`, `tab-now-idle-ai.png`, `tab-clipboard.png`, `tab-filetray.png`, `tab-notes.png`, `tab-localsend.png`, `tab-screenshot.png`, `tab-record.png`.
    - Popups: `popup-drop-to-send.png`, `popup-incoming-file.png`, `popup-incoming-text.png`, `popup-capture-result.png`.
    - `SettingsWindow` (đủ 8 section trong `SettingsSection`: `DynamicIsland`, `LocalSend`, `Clipboard`, `Capture`, `SystemFlyouts`, `AiAgents`, `Telegram`, `About`, cộng ảnh cuộn xuống cuối trang cho các section dài như `DynamicIsland`, `Telegram` → `-bottom.png`).
    - Cửa sổ phụ: `window-annotation.png` (kèm ảnh nền mẫu).
  - Nạp dữ liệu mẫu cố định (bài hát + lyrics synced + 2 AI session Antigravity/Codex Working & Done + 2 thiết bị Bluetooth có 1 pin yếu + 3 mục Clipboard text/file/image + 3 tile FileTray + 2 ghi chú + 2 LAN peer + active transfer 64% + screenshot preview + recording elapsed `01:24`).

- [ ] **Step 2: Gắn hook `--ui-snapshot=` vào `App.OnStartup` trước single-instance mutex**
  - Trong `src/FloatingIsland.App/App.xaml.cs` đầu `OnStartup`, kiểm tra `e.Args` có phần tử bắt đầu bằng `--ui-snapshot=`; nếu có, gọi `UiSnapshotHarness.Run(path)` rồi `return`.

- [ ] **Step 3: Build Release (0 warning) và chạy chụp Baseline "Trước"**
  - Run: `dotnet build FloatingIsland.sln -c Release --nologo`
  - Expected: `0 Warning(s)`, `0 Error(s)`.
  - Run: `src\FloatingIsland.App\bin\Release\net8.0-windows10.0.19041.0\FloatingIsland.exe --ui-snapshot="<artifactDir>\snapshots\before"`
  - Verify danh sách PNG đầy đủ không file rỗng (`> 1KB`).

- [ ] **Step 4: Commit runner tạm (đánh dấu rõ là tạm thời)**
  - Run: `git add src/FloatingIsland.App/Services/UiSnapshotHarness.cs src/FloatingIsland.App/App.xaml.cs; git commit -m "chore(ui): add temporary 96-DPI UI snapshot harness for baseline"`

---

### Task 2: Chuẩn hóa Nền Token, Shared Styles & Custom Controls (Obsidian Unity)

**Files:**
- Modify: `src/FloatingIsland.App/Theme/DesignTokens.xaml`
- Modify: `src/FloatingIsland.App/Theme/Styles.xaml`
- Modify: `src/FloatingIsland.App/Controls/ModernToggleSwitch.cs`
- Modify: `src/FloatingIsland.App/Controls/SegmentedControl.cs`
- Modify: `src/FloatingIsland.App/Controls/ExpandingNavTabButton.cs`

**Interfaces:**
- Produces: Resource keys giữ nguyên tên (tương thích 100% view hiện có): `SettingsBgColor`/`SettingsBgBrush` (`#0C0C0F`), `SettingsSidebarColor`/`SettingsSidebarBrush` (`#131318`), `SettingsCardColor`/`SettingsCardBrush` (`#1A1A21`), `TextPrimaryColor` (`#FFFFFFFF`), `TextSecondaryColor` (`#99FFFFFF`), `TextMutedColor` (`#66FFFFFF`); `TitleTextStyle` (`15`), `SubtitleTextStyle` (`12`), `CaptionTextStyle` (`11`), `ClockTextStyle` (`15` Tabular); `LucideIconPathStyle` (`16×16`, `StrokeThickness="1.75"`).

- [ ] **Step 1: Cập nhật `DesignTokens.xaml`**
  - Hợp nhất `SettingsBgColor=#0C0C0F`, `SettingsSidebarColor=#131318`, `SettingsCardColor=#1A1A21`.
  - Chuẩn hóa thang chữ trắng mờ: `TextPrimaryColor=#FFFFFFFF`, `TextSecondaryColor=#99FFFFFF`, `TextMutedColor=#66FFFFFF`.
  - Rà `WorkingBgColor`/`WorkingFgColor`, `DoneBgColor`/`DoneFgColor`, `DangerBgColor`/`DangerFgColor` bám sát 4 màu nhấn (`#4F7CFF`, `#22C55E`/`#4ADE80`, `#F59E0B`, `#EF4444`/`#F87171`).
  - Xóa/chuẩn hóa radius token: `CardCornerRadius=12`, `PillCornerRadius=16` (cho control `32px`).

- [ ] **Step 2: Cập nhật `Styles.xaml`**
  - Typography: `TitleTextStyle` (`FontSize="15"`, `SemiBold`), `SubtitleTextStyle` (`FontSize="12"`, `Regular`), `CaptionTextStyle` (`FontSize="11"`, `Regular`), `ClockTextStyle` (`FontSize="15"`, `Medium`, `Tabular`).
  - `LucideIconPathStyle`: `Width="16"`, `Height="16"`, `StrokeThickness="1.75"`, line cap/join `Round`.
  - `PillActionButtonStyle`: `FontSize="12"`, `MinHeight="32"`, `Padding="12,4"`, `CornerRadius="16"`.
  - `SpaciousActionPillBaseStyle`: `MinHeight="40"`, `Border#Bd` `Height="32"`, `CornerRadius="16"`, `Padding="16,0"`.
  - `SubtleActionPillStyle`: `FontSize="11"`, `MinHeight="24"`, `Padding="8,4"`, `CornerRadius="12"`.
  - `IconCircleButtonStyle` & `NavIconButtonStyle`: `Width="32"`, `Height="32"`, `CornerRadius="16"`.
  - `UtilityCircleButtonStyle`: `Width="32"`, `Height="32"`, `CornerRadius="16"`.
  - `DarkTextBoxStyle`, `DarkPasswordBoxStyle`, `DarkComboBoxStyle`: `FontSize="12"`, `MinHeight="32"`, `CornerRadius="12"`, `Padding="12,8"` (ComboBox `ContentPresenter` margin `12,8,32,8`; popup border `CornerRadius="12"`, `Padding="0,4"`).
  - `DarkComboBoxItemStyle`: `FontSize="12"`, `Padding="12,8"`, `CornerRadius="12"`.
  - `ContextMenu`: `CornerRadius="12"`, `Padding="4"`; `MenuItem`: `FontSize="12"`, `Padding="12,8"`, `CornerRadius="12"`, checkmark `16×16`.
  - `ToolTip`: `FontSize="11"`, `CornerRadius="12"`, `Padding="12,8"`.
  - `ScrollBar` thumb: `CornerRadius="3"` → giữ `Width="6"`, thumb `CornerRadius="3"` *(nửa chiều rộng 6px = 3px, đúng quy tắc pill)* hoặc `Width="4"` / `CornerRadius="2"` (ưu tiên `Width="4"`, `CornerRadius="2"` để bám lưới 4px tuyệt đối).
  - `ExpandingNavTabButton` template: `PART_Pill` `Height="32"`, `CornerRadius="16"`, `Padding="8,0"`, `PART_Icon` `Width="16"`, `Height="16"`, `PART_Label` `FontSize="12"`.

- [ ] **Step 3: Cập nhật 3 custom controls C#**
  - `ModernToggleSwitch.cs`: `Width = 40`, `Height = 24`, `_track` `CornerRadius = 12`, `thumb` `16×16` `Margin = (4,0,0,0)`, `targetX = 16.0` (dùng màu `#4F7CFF` / `#2A2C36` / `#F4F4F7`).
  - `SegmentedControl.cs`: `Height = 32`, `CornerRadius = 16`, `Padding = 4`, item `Height = 24`, `CornerRadius = 12`, `Padding = (12,0,12,0)`, `FontSize = 12`, chữ `ActiveFg=#FFFFFFFF`, `IdleFg=#99FFFFFF`.
  - `ExpandingNavTabButton.cs`: `_labelText.Margin = showIcon ? new Thickness(8, 0, 4, 0) : new Thickness(4, 0, 4, 0)`.

- [ ] **Step 4: Build Release (0 warning) & chạy test**
  - Run: `dotnet build FloatingIsland.sln -c Release --nologo; dotnet test FloatingIsland.sln -c Release --no-build -v minimal --nologo`
  - Expected: `0 Warning(s)`, `Passed: 157, Failed: 0`.

- [ ] **Step 5: Commit**
  - Run: `git add src/FloatingIsland.App/Theme/DesignTokens.xaml src/FloatingIsland.App/Theme/Styles.xaml src/FloatingIsland.App/Controls/ModernToggleSwitch.cs src/FloatingIsland.App/Controls/SegmentedControl.cs src/FloatingIsland.App/Controls/ExpandingNavTabButton.cs; git commit -m "style(theme): unify Apple Obsidian tokens, 15/12/11 type scale, 12/pill radii, and custom controls"`

---

### Task 3: Mục 1 & 4 (Ưu tiên Tab Now) — Typography, Lưới 4px, Bo góc & Giảm mật độ `NowTabView`

**Files:**
- Modify: `src/FloatingIsland.App/Views/Tabs/NowTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs:1058-1074` (cập nhật chiều cao `NotchTabKind.Now` nếu cần sau khi lên font/padding/nav 40px)

**Interfaces:**
- Consumes: Shared styles/tokens từ Task 2 (`TitleTextStyle=15`, `SubtitleTextStyle=12`, `CaptionTextStyle=11`, `ClockTextStyle=15`, `LucideIconPathStyle=16×16`).
- Keeps: Mọi binding hiện có của `NowTabViewModel` (`HasMedia`, `MediaTitle`, `MediaSubtitle`, `ElapsedTimeText`, `DurationTimeText`, `LyricLines`, `ShowAiInRightColumn`, `AgentSessions`, `ClockTime`, `ClockDate`, `LocalSendStatusText`, `BluetoothDevices`, `FocusAgentSessionCommand`, `ClearCompletedSessionsCommand`).

- [ ] **Step 1: Chuẩn hóa Typography, Tabular Numbers, Bo góc & Lưới 4px trong `NowTabView.xaml`**
  - Media card trái: `CornerRadius="12"`, `Padding="12"`, album art `48×48` (`CornerRadius="12"`), `MediaTitle` `FontSize="15"` (`SemiBold`), `MediaSubtitle` `FontSize="11"` (`TextSecondaryBrush`, `Margin="0,4,0,0"`).
  - Timeline: `Margin="0,16,0,12"`, `ProgressBar Height="4"`, `ElapsedTimeText`/`DurationTimeText` `FontSize="11"`, `Typography.NumeralAlignment="Tabular"`, `Margin="0,8,0,0"`.
  - Transport controls: nút Prev/Next `Width="40" Height="40"` (`NavIconButtonStyle` override template `CornerRadius="20"`), icon `16×16` `StrokeThickness="1.75"`; nút Play/Pause `Width="40" Height="40"` (`Margin="12,0"`, `CornerRadius="20"`), icon Play `16×16` giữ `Margin="2,0,0,0"` kèm comment `<!-- Optical centering for play triangle -->`, icon Pause `16×16`.
  - Lyrics pane phải: header `Margin="0,0,0,8"`, icon `16×16`, text `FontSize="12"` (`SemiBold`); dòng active `FontSize="12"` (`SemiBold`, `#FFFFFFFF`), dòng thường `FontSize="11"` (`TextMutedBrush`); plain lyrics `FontSize="11"`, `Margin="0,0,4,0"`; `LyricsItemsControl Margin="0,40,4,40"`.
  - AI sessions pane (khi có nhạc & khi idle): header `Margin="0,0,0,8"`, text `FontSize="12"` (`SemiBold`); bỏ dòng chữ hướng dẫn thừa `"Nhấn vào phiên để chuyển sang cửa sổ."` / `"Nhấn vào phiên để chuyển tới cửa sổ."` và thêm `ToolTip="Nhấn để chuyển tới cửa sổ phiên"` lên `Button` của từng hàng AI session (cả `CompactSessionTemplate` và idle template).
  - Agent row: `CornerRadius="12"`, `Padding="8"`, badge logo `Width="28" Height="28"` `CornerRadius="12"` (`Margin="0,0,8,0"`), `WorkspaceName` `FontSize="12"`, `SubtitleText` `FontSize="11"`, status pill `CornerRadius="12"` `Padding="8,4"` `FontSize="11"` (dùng `WorkingBgBrush`/`WorkingFgBrush` thay `#222B4A`/`#8CA6FF`), `ElapsedText` `FontSize="11"` `Tabular`.
  - Idle header: `ClockTime` `FontSize="15"` `Tabular`, `ClockDate` `FontSize="11"`, `LocalSendStatusText` `FontSize="11"`, `Margin="0,0,0,8"`.
  - Chip Bluetooth ở đáy: `Margin="0,12,0,0"`, chip `Height="24"` `CornerRadius="12"` `Padding="8,0"` `Margin="0,0,8,0"`, icon `12×12` *(comment ngoại lệ chip gọn `24px`)*, tên & % `FontSize="11"` `Tabular`.
  - Bỏ các mã màu hard-coded (`#23232C`, `#222B4A`, `#8CA6FF`, `#18FFFFFF`, `#1AFFFFFF`) về token (`CardHoverBgBrush`, `WorkingBgBrush`, `WorkingFgBrush`, `HairlineBrush`).
  - Rà lại toàn bộ `Margin`/`Padding` thuộc `{0, 4, 8, 12, 16, 20}` (ngoại trừ `Margin="2,0,0,0"` có comment cho tam giác Play).

- [ ] **Step 2: Rà chiều cao `NotchTabKind.Now` trong `NotchWindow.xaml.cs`**
  - Kiểm tra `GetExpandedSizeForTab(NotchTabKind.Now)` bảo đảm đủ chỗ cho nav `40px` + `NowTabView` + hàng chip Bluetooth (mức `HasMedia`: `280` / idle: `252` + `btExtra=36`).

- [ ] **Step 3: Build, test, chụp ảnh `after-task3-now` và đối chiếu**
  - Run: `dotnet build FloatingIsland.sln -c Release --nologo; dotnet test FloatingIsland.sln -c Release --no-build -v minimal --nologo`
  - Run snapshot: `src\FloatingIsland.App\bin\Release\net8.0-windows10.0.19041.0\FloatingIsland.exe --ui-snapshot="<artifactDir>\snapshots\after-task3-now"`
  - Mở `tab-now-media-lyrics.png`, `tab-now-media-ai.png`, `tab-now-idle-ai.png` (Trước vs Sau) bằng `read_file` xác nhận không cắt chữ/không scrollbar thừa/đúng 3 cỡ chữ.

- [ ] **Step 4: Commit**
  - Run: `git add src/FloatingIsland.App/Views/Tabs/NowTabView.xaml src/FloatingIsland.App/Views/NotchWindow.xaml.cs; git commit -m "style(now): apply 15/12/11 type scale, tabular numerals, 4px grid, and lower density"`

---

### Task 4: Mục 4 (Gộp tab `Capture` — 6 mục chính) & Chuẩn hóa `NotchWindow` (Shell, Top Nav, Pills, Popups)

**Files:**
- Modify: `src/FloatingIsland.App/ViewModels/CaptureTabViewModel.cs`
- Modify: `src/FloatingIsland.App/ViewModels/NotchViewModel.cs:8-17`
- Create: `src/FloatingIsland.App/Views/Tabs/CaptureTabView.xaml`
- Create: `src/FloatingIsland.App/Views/Tabs/CaptureTabView.xaml.cs`
- Delete: `src/FloatingIsland.App/Views/Tabs/ScreenshotTabView.xaml`, `ScreenshotTabView.xaml.cs`, `RecordTabView.xaml`, `RecordTabView.xaml.cs`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`
- Modify: `src/FloatingIsland.App/Services/UiSnapshotHarness.cs`
- Create: `src/FloatingIsland.Tests/Capture/CaptureSubModeTests.cs`

**Interfaces:**
- Produces in `CaptureTabViewModel`:
  - `public enum CaptureSubMode { Screenshot, Record }`
  - `public IReadOnlyList<SegmentOption> CaptureModeOptions { get; }` (`"Chụp ảnh"` → `CaptureSubMode.Screenshot`, `"Quay màn hình"` → `CaptureSubMode.Record`)
  - `[ObservableProperty] private CaptureSubMode _activeCaptureMode = CaptureSubMode.Screenshot;`
  - `public object SelectedCaptureModeValue { get; set; }` (binding 2 chiều cho `SegmentedControl`, chuyển tiếp sang `ActiveCaptureMode`)
  - `public bool IsScreenshotMode => ActiveCaptureMode == CaptureSubMode.Screenshot;`
  - `public bool IsRecordMode => ActiveCaptureMode == CaptureSubMode.Record;`
- Produces in `NotchViewModel`:
  - `public enum NotchTabKind { Now, Clipboard, FileTray, Notes, LocalSend, Capture }` (bỏ `Screenshot`, `Record`).

- [ ] **Step 1: Viết unit test `src/FloatingIsland.Tests/Capture/CaptureSubModeTests.cs` trước (TDD)**
  - Kiểm tra:
    1. `ActiveCaptureMode` mặc định là `CaptureSubMode.Screenshot`, `IsScreenshotMode == true`, `IsRecordMode == false`.
    2. Đặt `SelectedCaptureModeValue = CaptureSubMode.Record` → `ActiveCaptureMode == CaptureSubMode.Record`, `IsRecordMode == true`, `IsScreenshotMode == false`, phát `PropertyChanged` cho `IsScreenshotMode` và `IsRecordMode`.
    3. `CaptureModeOptions` chứa đúng 2 mục (`Chụp ảnh`, `Quay màn hình`).
  - Run: `dotnet test FloatingIsland.sln -c Release --filter CaptureSubModeTests -v minimal --nologo`
  - Expected: FAIL vì `CaptureSubMode` chưa tồn tại.

- [ ] **Step 2: Triển khai `CaptureSubMode` trong `CaptureTabViewModel.cs` & cập nhật `NotchTabKind`**
  - Thêm `CaptureSubMode`, `CaptureModeOptions`, `ActiveCaptureMode`, `SelectedCaptureModeValue`, `IsScreenshotMode`, `IsRecordMode` (dùng `[NotifyPropertyChangedFor(nameof(IsScreenshotMode), nameof(IsRecordMode), nameof(SelectedCaptureModeValue))]`) vào `CaptureTabViewModel.cs`.
  - Cập nhật `NotchViewModel.cs` thay `Screenshot` + `Record` bằng `Capture`.
  - Run: `dotnet test FloatingIsland.sln -c Release --filter CaptureSubModeTests -v minimal --nologo` (khi `NotchWindow` còn đang sửa có thể test riêng sau Step 4).

- [ ] **Step 3: Tạo `CaptureTabView.xaml` + `.xaml.cs` và xóa `ScreenshotTabView`/`RecordTabView`**
  - `CaptureTabView.xaml`:
    - Hàng 0: `SegmentedControl` căn trái (`Options="{Binding CaptureModeOptions}"`, `SelectedValue="{Binding SelectedCaptureModeValue, Mode=TwoWay}"`, `Width="240"`) + spacer `12`.
    - Hàng 1 — chế độ `Chụp ảnh` (`IsScreenshotMode`): 3 cột `Grid` với spacer `12` (bỏ hẳn `UniformGrid Margin="-4,0"`), icon `20×20`, badge hotkey `CornerRadius="12"` `Padding="8,4"` `FontSize="11"`, tiêu đề `FontSize="12"`, phụ đề `FontSize="11"`; thẻ preview ảnh chụp gần nhất `CornerRadius="12"` `Padding="12"`, thumbnail `CornerRadius="12"`, các nút hành động `MinHeight="32"` (`CornerRadius="16"`).
    - Hàng 1 — chế độ `Quay màn hình` (`IsRecordMode`): 2 thẻ nguồn `Grid` với spacer `12` (bỏ hẳn `UniformGrid Margin="-4,0"`), icon `20×20`, card audio toggles bên phải `CornerRadius="12"` `Padding="12"` icon `16×16` với `ModernToggleSwitch`, footer bar `CornerRadius="12"` `Padding="12"` FPS/Quality/Elapsed `Tabular`, hotkey badge `CornerRadius="12"` `Padding="8,4"` `FontSize="11"`, nút Start/Pause/Stop `Height="32"` `CornerRadius="16"` (`FontSize="12"`).
  - Xóa `ScreenshotTabView.xaml`, `ScreenshotTabView.xaml.cs`, `RecordTabView.xaml`, `RecordTabView.xaml.cs`.

- [ ] **Step 4: Cập nhật `NotchWindow.xaml` & `NotchWindow.xaml.cs`**
  - Top nav bar: `RowDefinition Height="40"`; capsule trái `Height="40"`, `CornerRadius="20"`, `Padding="4"` với 4 tab (`Now`, `Clipboard`, `FileTray`, `Notes`); cụm nút tròn phải: `LocalSend`, `Capture` (gộp từ `BtnScreenshot` + `BtnRecord`, dùng `IconCamera`) → vạch ngăn cách `Margin="8,0"` → `Settings`. Tổng **6 mục tab**.
  - `NotchWindow.xaml.cs`: thay `_screenshotTabView`/`_recordTabView` bằng `_captureTabView`; `RecordingTimer_MouseLeftButtonUp` đặt `_viewModel.CaptureTab.ActiveCaptureMode = CaptureSubMode.Record` trước khi `SelectTabCommand.Execute(NotchTabKind.Capture)`; cập nhật `GetExpandedSizeForTab(NotchTabKind.Capture)` trả `(620.0, 280.0)` cho `Screenshot` và `(620.0, 272.0)` cho `Record` (để không cắt `SegmentedControl` + 2 hàng thẻ); lắng nghe thay đổi `ActiveCaptureMode` trên `CaptureTab` để morph chiều cao mượt.
  - Chuẩn hóa mọi view **Pill** (`UltraThinView`, `FullPillView`):
    - Cỡ chữ `15/12/11`, `Tabular` cho đồng hồ, % flyout, % truyền file, thời gian quay.
    - Đồng bộ `MeasureFullPillTarget` trong `NotchWindow.xaml.cs` với cỡ chữ mới (`ClockTime=15`, `MediaTitle=12`, `MediaArtist=11`, `ToastTitle=12`, `ToastSubtitle=11`, `Agent=12/11`, `Transfer=12/11`, `Recording=12`).
    - Xóa 2 margin âm của nút Mic (`Margin="4,0,-6,0"` / `Margin="6,0,-4,0"` → `Margin="8,0,0,0"`).
    - Ngoại lệ: avatar bài hát `24×24` giữ `CornerRadius="6"`; icon badge `20px` / nút inline `24px` trong Pill giữ `12×12` có comment lý do; mọi margin/padding khác về thang `4/8/12/16/20`.
    - Badge `AI Working` trên Pill: `CornerRadius="12"`, `Padding="8,4"`, `Margin="8,0,0,0"`, `FontSize="11"`.
  - Chuẩn hóa 3 view **Popup**:
    - `DropToSend`, `IncomingApproval`, `CaptureResult`: nâng `corner` từ `24.0` → `28.0` trong `ApplyVisualState`.
    - `DropToSendView`: `Margin="12"`, khoảng cách giữa 2 tile `12` (bỏ `5`), `BuildDropTile` icon `20×20`, text `FontSize="12"`, `Margin="4"`.
    - `IncomingApprovalView` & `CaptureResultView`: `Margin="16,12"`, icon badge `32×32` `CornerRadius="12"`, icon `16×16`, tiêu đề `FontSize="15"`, phụ đề `FontSize="11"`, text preview `CornerRadius="12"` `Padding="12,8"` `FontSize="12"`, nút `X` đóng `32×32` (`CornerRadius="16"`), footer buttons `SecondaryDarkActionPillStyle`/`PrimaryLightActionPillStyle`.

- [ ] **Step 5: Cập nhật `UiSnapshotHarness.cs` cho 6 tab (chụp đủ 2 chế độ Capture)**
  - Thay `tab-screenshot.png` / `tab-record.png` bằng `tab-capture-screenshot.png` và `tab-capture-record.png`.

- [ ] **Step 6: Build Release (0 warning), chạy toàn bộ test & chụp ảnh `after-task4-capture-pills`**
  - Run: `dotnet build FloatingIsland.sln -c Release --nologo; dotnet test FloatingIsland.sln -c Release --no-build -v minimal --nologo`
  - Expected: `0 Warning(s)`, `Passed: 160, Failed: 0` (157 cũ + 3 `CaptureSubModeTests`).
  - Run snapshot: `src\FloatingIsland.App\bin\Release\net8.0-windows10.0.19041.0\FloatingIsland.exe --ui-snapshot="<artifactDir>\snapshots\after-task4-capture-pills"`
  - Kiểm ảnh các Pill (`pill-media.png`, `pill-agent.png`, `pill-toast.png`, `pill-transfer.png`, `pill-flyout.png`, `pill-recording.png`), 2 chế độ Capture và 3 popup bằng `read_file`.

- [ ] **Step 7: Commit**
  - Run: `git add -A; git commit -m "feat(capture): merge Screenshot and Record into Capture tab and unify NotchWindow UI"`

---

### Task 5: Mục 1, 2, 3, 5 cho các Tab còn lại (`Clipboard`, `FileTray`, `Notes`, `LocalSend`, `ComingSoon`)

**Files:**
- Modify: `src/FloatingIsland.App/Views/Tabs/ClipboardTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/Tabs/FileTrayTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/Tabs/NotesTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/Tabs/LocalSendTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/Tabs/ComingSoonTabView.xaml`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs:1058-1074` (nếu cần tinh chỉnh chiều cao tab)

**Interfaces:**
- Consumes: Shared styles/tokens từ Task 2; giữ nguyên mọi command/binding hiện có của `ClipboardTabViewModel`, `LocalSendTabViewModel`, `NotesTabViewModel`.

- [ ] **Step 1: Chuẩn hóa `ClipboardTabView.xaml`**
  - Cột spacer `12` (thay `10`). Mọi `Margin`/`Padding` về `{0,4,8,12,16,20}`.
  - Sidebar folders: item `CornerRadius="12"`, `Padding="8"`, `FontSize="11"`, nút `+` `24×24` (`NavIconButtonStyle`, icon `16×16` hoặc `12×12` comment ngoại lệ header gọn), footer text `FontSize="11"`.
  - Toolbar search: `Border CornerRadius="12"`, `Padding="12,8"`, `MinHeight="32"`, icon search `16×16`, `TextBox FontSize="12"`, nút pause `32×32` (`CornerRadius="16"`), nút `"Xóa"` `SubtleActionPillStyle` (`FontSize="11"`).
  - Row cards: `CornerRadius="12"`, `Padding="8"`, `Margin="0,0,0,8"`, icon box/thumbnail `CornerRadius="12"`, text chính `FontSize="12"`, meta `RelativeTimeText`/`SourceAppLabel` `FontSize="11"` `Tabular`, badge folder `CornerRadius="12"` `Padding="8,0"` `FontSize="11"`. Row hover actions (pin/send/delete) giữ gọn `24×24` (ngoại lệ micro-control trong hàng hẹp).
  - Empty state icon `20×20`, text `12`/`11`.

- [ ] **Step 2: Chuẩn hóa `FileTrayTabView.xaml`**
  - Cột spacer `12` (thay `10`).
  - Sidebar: `TraySummaryText` `FontSize="15"` `Tabular`, nút `"Gửi tất cả"` `PillActionButtonStyle` (`MinHeight="32"`, `CornerRadius="16"`), `"Xóa khay"` `SubtleActionPillStyle` (`FontSize="11"`), footer `FontSize="11"`.
  - File tiles: `CornerRadius="12"`, `Padding="12"`, `Margin="0,0,8,8"`, icon box `CornerRadius="12"` `Width="32" Height="32"`, icon `16×16`, nút gỡ `RemoveBtn` giữ gọn `24×24` *(comment ngoại lệ tránh nuốt drag-start `PreviewMouseLeftButtonDown`)*, `DisplayName` `FontSize="11"`.
  - Dashed Add tile: icon `20×20`, text `12`/`11`, `RadiusX="12" RadiusY="12"`.

- [ ] **Step 3: Chuẩn hóa `NotesTabView.xaml`**
  - Cột spacer `12` (thay `10`).
  - Sidebar: item `CornerRadius="12"`, `Padding="8"`, `Title` `FontSize="12"`, `Content` `FontSize="11"`, count footer `FontSize="11"` `Tabular`, nút `+` `24×24`.
  - Editor card: `CornerRadius="12"`, `Padding="12"`, `EditorTitle` `FontSize="15"`, `EditorContent` `FontSize="12"`, `SaveStatusText` `FontSize="11"`. 4 nút action footer giữ gọn `24×24` (`NavIconButtonStyle` override `CornerRadius="12"`).
  - Empty dashed card: `RadiusX="12" RadiusY="12"`, icon `20×20`, text `FontSize="12"`.

- [ ] **Step 4: Chuẩn hóa `LocalSendTabView.xaml` & `ComingSoonTabView.xaml`**
  - `LocalSendTabView`: status row `Margin="0,0,0,8"`, `FontSize="11"`, nút `"Quét lại"` `SubtleActionPillStyle`; quick bar `Margin="0,0,0,12"`, `TextBox` `DarkTextBoxStyle` (`FontSize="12"`), 2 nút `"Gửi chữ"`/`"Chọn tệp"` `PillActionButtonStyle` (`MinHeight="32"`, `CornerRadius="16"`, `Margin="8,0,0,0"`).
  - Peer list card: `CornerRadius="12"`, `Padding="12"`, peer row `CornerRadius="12"`, `Padding="8"`, `Margin="0,0,0,4"`, icon badge `32×32` `CornerRadius="12"` icon `16×16`, `Alias` `FontSize="12"`, IP `FontSize="11"` `Tabular`, action buttons (`Khay`/`Thư mục`/`Gửi tệp`) `FontSize="11"`/`12`.
  - Active transfer footer: `CornerRadius="12"`, `Padding="12"`, `ProgressBar Height="4"` `CornerRadius="2"` (dùng `RoundedProgressBarStyle`).
  - `ComingSoonTabView`: đảm bảo `FontSize="15"`/`12`/`11`, `CornerRadius="12"`, `Padding="12"`.

- [ ] **Step 5: Build, test, chụp `after-task5-tabs` & kiểm ảnh**
  - Run: `dotnet build FloatingIsland.sln -c Release --nologo; dotnet test FloatingIsland.sln -c Release --no-build -v minimal --nologo`
  - Run snapshot: `src\FloatingIsland.App\bin\Release\net8.0-windows10.0.19041.0\FloatingIsland.exe --ui-snapshot="<artifactDir>\snapshots\after-task5-tabs"`
  - Kiểm tra `tab-clipboard.png`, `tab-filetray.png`, `tab-notes.png`, `tab-localsend.png` bằng `read_file` xác nhận không cắt chữ/không tràn chiều cao; chỉnh `GetExpandedSizeForTab` nếu cần.

- [ ] **Step 6: Commit**
  - Run: `git add src/FloatingIsland.App/Views/Tabs/ClipboardTabView.xaml src/FloatingIsland.App/Views/Tabs/FileTrayTabView.xaml src/FloatingIsland.App/Views/Tabs/NotesTabView.xaml src/FloatingIsland.App/Views/Tabs/LocalSendTabView.xaml src/FloatingIsland.App/Views/Tabs/ComingSoonTabView.xaml src/FloatingIsland.App/Views/NotchWindow.xaml.cs; git commit -m "style(tabs): apply 15/12/11 typography, 4px grid, and unified radii across Clipboard/FileTray/Notes/LocalSend"`

---

### Task 6: Mục 1, 2, 3, 5 cho `SettingsWindow` & Cửa sổ phụ (`AnnotationWindow`, `RegionSelectWindow`, `RecordingRegionBorderWindow`)

**Files:**
- Modify: `src/FloatingIsland.App/Views/SettingsWindow.xaml`
- Modify: `src/FloatingIsland.App/Views/AnnotationWindow.xaml`
- Modify: `src/FloatingIsland.App/Views/AnnotationWindow.xaml.cs:84-170`
- Modify: `src/FloatingIsland.App/Views/RegionSelectWindow.xaml`
- Modify: `src/FloatingIsland.App/Views/RecordingRegionBorderWindow.xaml`

**Interfaces:**
- Consumes: Shared Obsidian tokens & control styles từ Task 2.

- [ ] **Step 1: Chuẩn hóa `SettingsWindow.xaml`**
  - Đổi `ResizeMode="CanResizeWithGrip"` → `ResizeMode="CanResize"`.
  - Sidebar trái: `Padding="12,16"`, Brand header `FloatingIsland` `FontSize="15"`, phụ đề `FontSize="11"`, section label `"CÀI ĐẶT"` `FontSize="11"`, mọi nút sidebar `MinHeight="40"` wrapper (inner `Bd` `MinHeight="32"`, `CornerRadius="12"`, `Padding="12,8"`, `Margin="0,0,0,4"`), icon `16×16` `StrokeThickness="1.75"`, chữ `FontSize="12"`, thay mã màu hard-coded `#161822`/`#1D1F2A`/`#191A23` bằng `CardHoverBgBrush`/`CardSelectedBgBrush`/`CardBgBrush`.
  - Footer nút `"Thoát FloatingIsland"`: `PillActionButtonStyle` (`MinHeight="32"` / wrapper `40px`), icon `16×16`, text `FontSize="12"`, hint `FontSize="11"`.
  - Nội dung phải: `Grid Margin="20"`. Mọi tiêu đề trang `FontSize="15"` (`Bold`), mô tả trang `FontSize="11"` (`TextSecondaryBrush`), tiêu đề thẻ/section `FontSize="12"` (`SemiBold`), nhãn dòng `FontSize="12"`, mô tả dòng `FontSize="11"`, badge/tag `FontSize="11"`. Loại bỏ toàn bộ `FontSize` lẻ (`9.5, 10, 10.5, 11.5, 12.5, 13, 13.5, 14, 15.5, 20`).
  - Mọi `Typography.NumeralAlignment="Tabular"` cho số FPS, offset giây, animation speed, port, retention count/days, dung lượng.
  - Mọi thẻ, input, preview card `CornerRadius="12"` (giữ riêng mini-island `NotchChrome` live preview mô phỏng hình dáng Đảo thật và avatar mini `24×24` `CornerRadius="6"` có comment), mọi nút pill `CornerRadius` = nửa chiều cao.
  - Mọi `Margin`/`Padding` về thang `{0, 4, 8, 12, 16, 20}` (xóa `30, 26, 24, 18, 14, 11, 10, 9, 7, 6, 5, 3, 2, 1`).
  - Mọi icon `16×16` `StrokeThickness="1.75"`.

- [ ] **Step 2: Chuẩn hóa `AnnotationWindow.xaml` & `.xaml.cs`**
  - Toolbar `RowDefinition Height="56"`, `Padding="16,8"`.
  - 4 nút công cụ: `Width="32" Height="32"`, `CornerRadius="12"`, `Margin="0,0,4,0"`, icon `16×16`.
  - Undo/Redo: `Width="32" Height="32"`, `CornerRadius="16"`, icon `16×16`.
  - Separator `Height="20"`, `Margin="8,0"`.
  - Export buttons bên phải: `SecondaryDarkActionPillStyle` / `PrimaryLightActionPillStyle` (`MinHeight="40"`, visual `32px`, `CornerRadius="16"`, `Margin="0,0,8,0"`).
  - `AnnotationWindow.xaml.cs`: color swatch buttons `Width="24" Height="24"`, `Margin="(0,0,4,0)"`, inner circle `20×20` `r=10`; thickness buttons `Width="28" Height="28"`, `CornerRadius="14"`.

- [ ] **Step 3: Chuẩn hóa `RegionSelectWindow.xaml` & `RecordingRegionBorderWindow.xaml`**
  - `RegionSelectWindow.xaml`: `SizeBadge` `CornerRadius="12"`, `Padding="12,4"`, `SizeText` `FontSize="12"` `Tabular`, `HintText` `FontSize="11"`, `Margin="8,0,0,0"`.
  - `RecordingRegionBorderWindow.xaml`: kiểm tra giữ sạch màu nhấn `AccentRedBrush`, không có margin/font/radius lẻ.

- [ ] **Step 4: Build, test, chụp `after-task6-settings` & kiểm ảnh**
  - Run: `dotnet build FloatingIsland.sln -c Release --nologo; dotnet test FloatingIsland.sln -c Release --no-build -v minimal --nologo`
  - Run snapshot: `src\FloatingIsland.App\bin\Release\net8.0-windows10.0.19041.0\FloatingIsland.exe --ui-snapshot="<artifactDir>\snapshots\after-task6-settings"`
  - Mở kiểm tra tất cả ảnh `settings-*.png` (gồm `-bottom.png`) và `window-annotation.png` bằng `read_file`.

- [ ] **Step 5: Commit**
  - Run: `git add src/FloatingIsland.App/Views/SettingsWindow.xaml src/FloatingIsland.App/Views/AnnotationWindow.xaml src/FloatingIsland.App/Views/AnnotationWindow.xaml.cs src/FloatingIsland.App/Views/RegionSelectWindow.xaml src/FloatingIsland.App/Views/RecordingRegionBorderWindow.xaml; git commit -m "style(settings): align SettingsWindow and secondary windows to Apple Obsidian system"`

---

### Task 7: Mục 6 — Hover Delay `100ms` cho Pill & Kiểm chứng Chuyển động (TDD)

**Files:**
- Modify: `src/FloatingIsland.Tests/Notch/IslandPointerTrackerTests.cs`
- Modify: `src/FloatingIsland.Core/Notch/IslandPointerTracker.cs`
- Modify: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs:34`

**Interfaces:**
- Consumes: `IslandPointerTracker` hiện có.
- Produces: `public IslandPointerTracker(TimeSpan? autoHiddenDwell = null, TimeSpan? pillHoverDwell = null)` — `pillHoverDwell` mặc định `TimeSpan.Zero` (không phá 157 test cũ).

- [ ] **Step 1: Viết 3 test thất bại trong `IslandPointerTrackerTests.cs`**
  - `Evaluate_FullPillWith100MsDwell_WaitsBeforeExpandingAndResetsOnExit`: `t0` → `false`, `t0+80ms` → `false`, `t0+100ms` → `true`; rời vùng ở `t0+120ms` → `false`; quay lại ở `t0+140ms` → `false`, `t0+240ms` → `true`.
  - `Evaluate_UltraThinStripWith100MsDwell_WaitsAndResetsDuringWindowDrag`: `t0` → `false`, `t0+60ms` → `false`, kéo cửa sổ `t0+80ms` → `false`, dừng kéo `t0+100ms` → `false`, giữ tới `t0+200ms` → `true`.
  - `Evaluate_FullPillWith100MsDwell_RespectsSuppressHoverUntilExit`: sau `SuppressHoverUntilExit()`, giữ `200ms` vẫn `false`; rời vùng rồi vào lại cần đủ `100ms` mới `true`.
  - Run: `dotnet test FloatingIsland.sln -c Release --filter IslandPointerTrackerTests -v minimal --nologo`
  - Expected: FAIL do constructor chưa có tham số `pillHoverDwell`.

- [ ] **Step 2: Triển khai `pillHoverDwell` trong `IslandPointerTracker.cs` & truyền `100ms` từ `NotchWindow.xaml.cs`**
  - Thêm `private readonly TimeSpan _pillHoverDwell;` (`pillHoverDwell ?? TimeSpan.Zero`) và `private DateTimeOffset? _pillHoverEnterUtc;`.
  - Reset `_pillHoverEnterUtc = null` khi `IsWindowMovingOrResizing`, `IsKeepOpenLocked`, `SuppressHoverUntilExit()`, hoặc rời khỏi nhánh `FullPill`/`UltraThinStrip` hoặc con trỏ nằm ngoài `triggerRect`.
  - Khi `inside == true` ở `FullPill`/`UltraThinStrip`: nếu `_suppressHoverUntilExit` trả `false`; nếu `_pillHoverDwell <= TimeSpan.Zero` trả `true`; ngược lại gán `_pillHoverEnterUtc ??= now` và trả `(now - _pillHoverEnterUtc.Value) >= _pillHoverDwell`.
  - Trong `NotchWindow.xaml.cs:34`: đổi sang `new IslandPointerTracker(TimeSpan.FromMilliseconds(120), TimeSpan.FromMilliseconds(100))`.
  - Xác nhận không chạm `SpringScalar.IslandStiffness` (`280.0`), `SpringScalar.IslandDamping` (`26.0`), `PillLayoutMath.MorphRevealThreshold` (`0.60`).

- [ ] **Step 3: Chạy test xác nhận xanh**
  - Run: `dotnet test FloatingIsland.sln -c Release -v minimal --nologo`
  - Expected: **163/163** test qua (157 cũ + 3 `CaptureSubModeTests` + 3 `IslandPointerTrackerTests`).

- [ ] **Step 4: Commit**
  - Run: `git add src/FloatingIsland.Core/Notch/IslandPointerTracker.cs src/FloatingIsland.App/Views/NotchWindow.xaml.cs src/FloatingIsland.Tests/Notch/IslandPointerTrackerTests.cs; git commit -m "feat(notch): add 100ms hover dwell delay for FullPill and UltraThinStrip"`

---

### Task 8: Bộ ảnh "Sau" tổng thể, Quét XAML tự động, Dọn Harness & Xác minh Release

**Files:**
- Delete: `src/FloatingIsland.App/Services/UiSnapshotHarness.cs`
- Modify: `src/FloatingIsland.App/App.xaml.cs` (gỡ hook `--ui-snapshot=`)

- [ ] **Step 1: Chụp bộ ảnh "Sau" đầy đủ ở 100% DPI**
  - Run: `src\FloatingIsland.App\bin\Release\net8.0-windows10.0.19041.0\FloatingIsland.exe --ui-snapshot="<artifactDir>\snapshots\after"`
  - Xác nhận đủ bộ ảnh Pill, 6 tab (gồm `tab-capture-screenshot.png` & `tab-capture-record.png`), 3 popup, 8 mục `SettingsWindow` (+ `-bottom.png`), và `window-annotation.png`.

- [ ] **Step 2: Chạy audit XAML tự động kiểm tra tuân thủ**
  - Quét toàn bộ `src/FloatingIsland.App/**/*.xaml` (loại trừ `obj`/`bin`) xác nhận:
    - `FontSize`: chỉ còn `{11, 12, 15}` (0 chỗ `9.5, 10, 10.5, 11.5, 12.5, 13, 13.5, 14, 15.5, 20`).
    - `CornerRadius`: 0 chỗ `3, 4, 7, 8, 9, 10, 11, 14, 21`, và `6` chỉ còn đúng trên avatar bài hát `24×24` ở Pill / preview mini.
    - Margin âm: chỉ còn đúng `Margin="2,0,0,0"` (dương — không còn dấu `-` nào).
    - `CanResizeWithGrip`: 0 kết quả.
  - Sửa ngay nếu còn sót bất kỳ vi phạm nào rồi chụp lại ảnh mục đó.

- [ ] **Step 3: Đối chiếu Trước / Sau bằng mắt (`read_file`)**
  - Mở các cặp ảnh Trước/Sau quan trọng nhất (`tab-now-media-lyrics`, `tab-now-media-ai`, `tab-now-idle-ai`, `pill-media`, `pill-agent`, `tab-capture-screenshot`/`record`, `tab-clipboard`, `tab-filetray`, `tab-notes`, `tab-localsend`, `settings-dynamicisland`, `settings-dynamicisland-bottom`, `settings-telegram`, `window-annotation`). Sửa ngay nếu phát hiện lỗi thị giác.

- [ ] **Step 4: Dọn sạch runner chụp ảnh tạm**
  - Xóa `src/FloatingIsland.App/Services/UiSnapshotHarness.cs` và gỡ đoạn hook `--ui-snapshot=` khỏi `src/FloatingIsland.App/App.xaml.cs`.

- [ ] **Step 5: Build Release sạch (0 warning) & Test toàn bộ**
  - Run: `dotnet build FloatingIsland.sln -c Release --no-incremental --nologo; dotnet test FloatingIsland.sln -c Release --no-build -v minimal --nologo`
  - Expected: `0 Warning(s)`, `0 Error(s)`, **100% test qua** (`163/163`).

- [ ] **Step 6: Commit dọn harness & gửi báo cáo theo từng mục 1→6**
  - Run: `git add -A; git commit -m "chore(ui): remove temporary snapshot harness after final verification"`
  - Gửi báo cáo ngắn gọn theo từng mục 1 → 6: đã sửa gì, sửa file nào, link ảnh Trước/Sau trong `<artifactDir>/snapshots/` (không commit ảnh).
