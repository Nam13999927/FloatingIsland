# Thiết kế: Pill Segmented Control, Sửa lỗi văng app, Đồng bộ lời L2, Sóng nhạc FFT S1, Dải mỏng + Toast luôn hiện và Game Mode

Ngày: 2026-12-22
Nhánh: `feat/ui-ux-overhaul`

## 1. Mục tiêu & lý do
Khắc phục triệt để các lỗi trải nghiệm thực tế và lỗi văng app đã xác nhận từ Windows Event Log:
- Thanh tab điều hướng và `SegmentedControl` hiển thị chuẩn **pill capsule** (đỉnh/đáy phẳng, hai đầu bo tròn đều `Height / 2`), không còn méo bầu dục do WPF kéo tỷ lệ `CornerRadius="999"`.
- Chấm dứt 100% lỗi văng khi bấm Cài đặt (`SegmentedControl` + `FrameworkElementFactory`) và khi đổi/dừng bài nhạc (`NowTabViewModel._lyricsCts` bị `Dispose()` chéo luồng gây `ObjectDisposedException`), kèm lớp chặn/ghi log lỗi UI toàn cục.
- Khắc phục tình trạng lời bài hát chậm đều trên mọi bài (phương án **L2**).
- Nâng cấp sóng nhạc thực sự chuyển động theo giai điệu ở mọi mức âm lượng (phương án **S1**).
- Nâng cấp 3 chế độ khi phóng to ứng dụng khác (**Dải mỏng / Luôn hiện / Auto hide**), đảm bảo thông báo nhanh luôn trồi lên kể cả khi đang phóng to app khác.
- Bổ sung **Game Mode** ẩn tuyệt đối và chặn mọi thông báo/popup khi chơi game.

## 2. Phương án đã cân nhắc & lựa chọn
- **Đồng bộ lời bài hát:**
  - *L1:* Pipeline không trễ + offset toàn cục + nút `-`/`+` nhỏ khi hover tiêu đề `Lyrics`.
  - *L2 (Đã chọn):* Pipeline không trễ + đọc `[offset:±ms]` + đón trước mặc định `+0.6s` + thanh trượt chỉnh offset trong Cài đặt, giữ tiêu đề `Lyrics` sạch hoàn toàn.
- **Sóng nhạc:**
  - *S1 (Đã chọn):* 1024-point FFT chia 4 dải nhạc thực (`Bass`, `Vocal/Low-Mid`, `Melody/High-Mid`, `Treble`) + Auto-Gain Control (AGC) + bù độ nhạy dải trung-cao + nội suy mượt 60fps + tự kết nối lại khi đổi thiết bị âm thanh.
  - *S2:* Goertzel mở rộng + AGC (độ nhạy kém hơn với giai điệu và giọng hát).

## 3. Chi tiết thiết kế

### 3.1 Pill-shaped Segmented Control
- `SegmentedControl` kế thừa `ContentControl` (bỏ `FrameworkElementFactory` gây `NotSupportedException`), dựng trực tiếp `Border` capsule `Height = 32`, `CornerRadius = 16`, `Padding = 3`, nền `#18181E`, viền `#14FFFFFF`; mục đang chọn `Height = 24`, `CornerRadius = 12`, nền `#36363F`.
- `NotchWindow.xaml` thanh nav trái: `Height = 36`, `CornerRadius = 18`, `Padding = 4`, nền `#18181E`, viền `#14FFFFFF`.
- `Theme/Styles.xaml`: đổi toàn bộ `CornerRadius="999"` sang bán kính đúng `Height / 2` (`14` cho `ExpandingNavTabButton`, `PillActionButtonStyle`, `IconCircleButtonStyle`, `NavIconButtonStyle`; `15` cho `UtilityCircleButtonStyle`).
- `Theme/DesignTokens.xaml`: `NavTrackBgColor = #18181E`, `NavActiveBgColor = #36363F`.

### 3.2 Sửa triệt để lỗi văng app & lớp bảo vệ toàn cục
- `NowTabViewModel`: thêm `CancelAndDisposeLyricsCts()` chạy duy nhất trên UI thread; `Task.Run` chỉ nhận `CancellationToken`, tuyệt đối không `Dispose()` `CancellationTokenSource` từ luồng nền. Bắt mọi ngoại lệ ngoài ý muốn trong task tải lời.
- `App.xaml.cs`: đăng ký `DispatcherUnhandledException`, `AppDomain.CurrentDomain.UnhandledException`, và `TaskScheduler.UnobservedTaskException`; ghi log vào `%LocalAppData%\FloatingIsland\crash.log` và chặn văng đối với lỗi UI lẻ (< 5 lỗi trong 10 giây).

### 3.3 Đồng bộ lời bài hát (L2)
- `AppSettings`: thêm `LyricsOffsetSeconds = 0.6` (phạm vi `-3.0s` → `+3.0s`).
- `LrcParser`: đọc thẻ `[offset:±ms]` theo chuẩn LRC (`+` đẩy lời sớm hơn, `-` đẩy lời trễ hơn, kẹp về `>= 0`).
- `MediaSessionService`: cache metadata theo session; tách `MediaPropertiesChanged` / `CurrentSessionChanged` (`refreshMetadata: true`) khỏi `PlaybackInfoChanged` / `TimelinePropertiesChanged` (`refreshMetadata: false`) để tránh tải lại ảnh bìa mỗi tick timeline. Kiểm tra hợp lệ `LastUpdatedTime`.
- `NowTabViewModel`: nhịp `_positionTimer` `33ms` (~30Hz), nội suy vị trí ngay trong `OnTrackChanged`, cộng `LyricsOffsetSeconds` trước khi gọi `FindActiveIndex`.
- `NowTabView.xaml.cs`: cuộn lời bằng `DispatcherPriority.Render` và hằng số mượt `0.045`.

### 3.4 Sóng nhạc theo giai điệu (S1)
- `WasapiSpectrumService`: bộ đệm vòng `1024` mẫu, hỗ trợ cả 32-bit IEEE float và 16-bit PCM, FFT Cooley-Tukey radix-2 không cấp phát mỗi gói.
- Khi `bandCount == 4`: chia dải `50–180Hz`, `180–650Hz`, `650–2600Hz`, `2600–10000Hz` với gain bù độ nhạy `[1.0, 1.85, 2.9, 4.4]`. Với số dải khác (ví dụ 5 trong unit test): chia log trong `[0.003*fs .. 0.25*fs]`.
- AGC thích ứng âm lượng loa (từ âm lượng nhỏ đến lớn), ngưỡng lọc nhiễu im lặng, đường cong nén `pow(..., 0.62)`, tự kết nối lại sau `500ms` nếu đổi thiết bị đầu ra âm thanh.
- `SpectrumBars`: nội suy 60fps mượt cho cả chiều cao thanh và màu sắc trên cùng một đăng ký `CompositionTarget.Rendering`, tự dừng khi ổn định.

### 3.5 Ba chế độ khi phóng to app khác & thông báo nhanh luôn hiện
- `AppSettings.DisplayMode` mặc định là `NotchDisplayMode.AutoSlim` (**Dải mỏng**).
- 3 lựa chọn trong Cài đặt:
  1. **Dải mỏng (`AutoSlim`)**: dải gọn ~`20px` sát mép trên; hiện sóng nhạc khi đang phát nhạc, hiện đồng hồ gọn (kèm chấm trạng thái AI/LocalSend nếu hoạt động) khi không phát nhạc.
  2. **Luôn hiện (`AlwaysFullPill`)**: giữ nguyên viên thuốc đầy đủ.
  3. **Auto hide (`MakeRoom`)**: ẩn hoàn toàn nhường thanh tab, di chuột mép trên để trồi ra.
- **Thông báo nhanh** (Copy / AI đã xong / LocalSend): `NotchStateMachine` và `OuterPillModeResolver` luôn ưu tiên cho toast trồi ra dạng `FullPill` trong ~`1.8–2.0s` kể cả khi đang phóng to app khác hoặc đang phát nhạc (trừ khi Game Mode bật hoặc đang kéo cửa sổ).

### 3.6 Chế độ Game Mode (ẩn tuyệt đối, 0 thông báo)
- `AppSettings`: thêm `GameModeManualEnabled = false`.
- `WindowStateDetector`: thêm `QUNS_BUSY` (`2`), và phát hiện game Borderless Fullscreen phủ kín màn hình (kể cả Taskbar).
- `NotchViewModel` & `NotchStateMachine`: `IsGameModeActive` ẩn hoàn toàn đảo, tắt hit-test và `TopDragCatchStrip`, chặn drag-drop, chặn toàn bộ toast và popup nhận file LocalSend.
- Công tắc bật/tắt thủ công có ở cả **Cài đặt** và **menu chuột phải khay hệ thống (Tray)**, đồng bộ 2 chiều tức thì.

## 4. Không nằm trong phạm vi (Anti-goals)
- Không thêm nút `-` / `+` lên tiêu đề `Lyrics` (đã chọn L2).
- Không dùng `SetWindowPos` để co giãn `NotchWindow` khi animation.
- Không chạm vào các file Stage 2 chưa commit sẵn có hoặc thư mục `graphify-out/`.

## 5. Tiêu chí kiểm chứng
- `dotnet build FloatingIsland.sln -c Debug -v minimal` đạt `0 Warning(s), 0 Error(s)`.
- `dotnet test FloatingIsland.sln -c Debug --no-build -v minimal` toàn bộ unit test PASS (bao gồm test mới cho `[offset]`, FFT/AGC ở âm lượng thấp, Always-On Toast, và Game Mode).
