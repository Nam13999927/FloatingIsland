# Thiết kế: Chuyển động mượt Zero-Layout & Đồng bộ VSync theo Hz màn hình

- **Ngày:** 2026-12-26
- **Trạng thái:** Đã duyệt (kèm 5 điều kiện bắt buộc)
- **Phạm vi:** Cỡ dự án nhỏ (chạm 3 tầng `FloatingIsland.Core`, `FloatingIsland.Platform`, `FloatingIsland.App` + `FloatingIsland.Tests`)

## 1. Mục tiêu & Bối cảnh (Intent & Why)

Người dùng thấy các chuyển động trong FloatingIsland — đặc biệt là **lúc phóng to đảo (`Expanded`)** — còn hơi khựng, và muốn các chuyển động **đồng bộ theo tần số quét thực tế của màn hình** (ví dụ 144 Hz) để mượt và tránh xé hình (tearing / judder), **mà không làm tốn thêm tài nguyên máy** (lúc đứng yên phải nhẹ như hiện tại, lúc phóng to CPU còn giảm đi).

Phân tích mã nguồn `v2.3.0` chỉ ra 4 nguyên nhân gốc rễ:

1. **Layout thrashing lúc phóng to/thu nhỏ:** Trong `NotchWindow.xaml.cs`, mỗi tick spring đều ghi `Chrome.Width/Height`, `ShadowLayer.Width/Height`, `ContentHost.Width/Height`, đồng thời `UpdateContentClip()` cập nhật `ContentHost.Padding` và cấp phát `StreamGeometry`/`RectangleGeometry` mới. Vì `ExpandedView` co giãn theo `ContentHost`, WPF bị ép chạy lại `Measure`/`Arrange` của cả cây 6 tab ~40–60 lần trong ~0.3s (ngân sách 144 Hz chỉ có **6.94 ms/frame**).
2. **Lệch nhịp 60 FPS trên màn 144 Hz:** Các `DoubleAnimation` chương trình (`NotchWindow.RevealContentHost`, `ExpandingNavTabButton`, `GlassBorder`, `ModernToggleSwitch`) không đặt `Timeline.DesiredFrameRate` (mặc định 60 FPS). `LiquidGlassFrameScheduler` cũng khóa cứng `ActiveFrameInterval = 1/60s` và dùng `DateTimeOffset.UtcNow` (độ phân giải đồng hồ Windows ~15.6 ms), gây rớt frame và giật nhịp.
3. **Vẽ lại bóng mờ & Arrange thanh trượt tab mỗi frame:** Trên theme không phải Liquid Glass (`Obsidian`/`Frosted`), `ShadowLayer` mang `DropShadowEffect(BlurRadius=18)` phải rasterize lại ở từng tick spring khi đổi kích thước. Trong `LiquidGlassSelectionTrack.cs`, mỗi frame đều gọi `InvalidateArrange()` làm xếp lại bố cục trong thanh nav.
4. **Swapchain double-buffered không pacing chuẩn:** `DirectCompositionBackdropWindow` dùng `BufferCount = 2` và gọi `_swapChain.Present(0, PresentFlags.None)` trên UI thread. Ở 120–240 Hz, double buffer dễ gây tranh chấp back-buffer; trong khi đó đổi sang `Present(1)` chặn cứng ngay trên UI thread sẽ khiến WPF bị double-VSync stall (tụt 144 Hz xuống ~72 Hz).

## 1b. Điều kiện bắt buộc từ người dùng (Mandatory Conditions)

1. **Đo baseline trước khi sửa:** Bật `FLOATINGISLAND_PERF_LOG=1`, bung/thu đảo trên màn 144 Hz trước khi sửa bất kỳ tối ưu nào; ghi `avg`/`p50`/`p95`/`max` frame delta và CPU/GPU lúc morph + idle. Sau khi sửa đo lại cùng điều kiện — không có số đo trước/sau thì không kết luận mượt hơn hay nhẹ hơn.
2. **`Timeline.DesiredFrameRate` không phải đòn bẩy chính:** Trong WPF mặc định là `null` (hệ thống điều khiển, full speed) nên đặt theo Hz nhiều khả năng là no-op. Đồng bộ Hz tập trung vào `LiquidGlassFrameScheduler` (đang khóa 60 FPS + `DateTimeOffset.UtcNow`) chuyển sang `Stopwatch` đơn điệu và Hz thật của màn hình chứa đảo.
3. **Bổ sung vệ tinh (Satellite) vào phạm vi zero-layout:** `SyncSatelliteVisualGeometry` hiện ghi ~10 `Width`/`Height` trên mỗi kênh spring (tối đa 4 lần/frame), và `SatelliteShadowLayer` (`BlurRadius="9"`) rasterize lại khi resize. Phải gộp sync geometry tối đa 1 lần/frame qua cờ dirty, điều khiển `SatelliteChrome` bằng `VisualWidth`/`VisualHeight`, và cache + scale GPU bóng vệ tinh như đảo chính.
4. **Ràng buộc an toàn khi nâng scheduler kính lên Hz thật:** Phải kèm render chỉ khi ROI bẩn, dedupe với frame spring đồng bộ, giữ passive video cố định ở 30 FPS, và đo A/B CPU/GPU (144 Hz so với khóa 60 Hz) lúc hover + bung đảo. Idle phải bằng hoặc thấp hơn hiện tại.
5. **Khóa chặt 3 edge case trong kế hoạch & kiểm thử:**
   - Hit-test của `NotchChrome` khớp chính xác `VisualWidth`/`VisualHeight` (vùng trong suốt ngoài vỏ không bao giờ nuốt click).
   - Cleanup `BitmapCache` tạm của `ExpandedView`, `ShadowLayer`, và `SatelliteShadowLayer` ngay cả khi state đổi giữa lúc morph, `snap: true`, hoặc `ReducedMotion`.
   - Khóa kích thước đích của nội dung vẫn chính xác khi `NowTabView` đổi chiều cao lyrics và khi đổi tab giữa lúc morph.

## 2. Mục tiêu, Ngoài phạm vi & Phản mục tiêu

### Goals
- Loại bỏ `Measure`/`Arrange` lặp lại mỗi frame trong khi đảo phóng to/thu nhỏ (`ExpandedView`, `DropToSendView`, `IncomingApprovalView`, `QrShareView`, `CaptureResultView`) — chỉ layout **1 lần** ở kích thước đích khi chuyển trạng thái/tab.
- Tự nhận diện tần số quét thật của màn hình đang hiển thị đảo (30–360 Hz, hỗ trợ chuyển màn hình và thay đổi display settings), đồng bộ `Timeline.DesiredFrameRate` và `LiquidGlassFrameScheduler` theo native Hz.
- Thay thế `DateTimeOffset.UtcNow` trong `LiquidGlassFrameScheduler` bằng timestamp đơn điệu độ phân giải cao (`Stopwatch` / `TimeSpan`) kèm dung sai jitter VSync để không rơi frame cách nhịp.
- Nâng swapchain DirectComposition lên triple buffering (`BufferCount = 3`) để trình chiếu DWM VSync không xé hình và không chặn UI thread.
- Đưa chuyển động trượt ngang của pill trong `LiquidGlassSelectionTrack` sang `RenderTransform` thuần GPU, không gọi `InvalidateArrange()` mỗi frame.
- Loại bỏ rasterize lại `DropShadowEffect` mỗi frame trong lúc morph trên theme `Obsidian` / `Frosted`.
- Cập nhật tọa độ ánh sáng specular Liquid Glass mượt theo native Hz khi đang hover trong đảo qua `PreviewMouseMove` mà không tăng tần số poll của `_pointerTimer`.

### Non-Goals
- Không viết lại `NotchWindow` khỏi WPF `AllowsTransparency="True"` và không hợp nhất DirectComposition + WPF vào một HWND duy nhất.
- Không tăng tần số các timer nền lúc idle (`_pointerTimer` giữ 25 ms, `_clockTimer` giữ 250 ms).
- Không thay đổi tùy chọn FPS quay màn hình (`30` / `60 fps`).

### Anti-Goals
- **Không** gọi `IDXGISwapChain.Present(1, None)` chặn cứng trực tiếp trên WPF UI thread bên trong `CompositionTarget.Rendering` (sẽ gây tụt một nửa FPS từ 144 Hz → ~72 Hz).
- **Không** giữ `CompositionTarget.Rendering` đăng ký khi mọi animation đã settle / idle.
- **Không** làm mờ chữ ClearType khi đứng yên (mọi `BitmapCache` tạm thời dùng lúc morph/reveal phải gỡ về `null` khi hoàn tất).
- **Không** làm hỏng việc co giãn chiều cao tab động (ví dụ `NowTabView` mở lời bài hát), đa màn hình khác Hz, `ReducedMotion`, `Notch` / `Pill`, hay Satellite morphing.

## 3. Ràng buộc (Constraints)

- Giữ nguyên kiến trúc **fixed-canvas** của `NotchWindow`: tuyệt đối không đổi `Window.Width`/`Height` hoặc gọi `SetWindowPos` trong từng frame spring.
- Giữ nguyên toàn bộ trạng thái hiển thị (`AutoHidden`, `UltraThinStrip`, `FullPill`, `Expanded`, `DropToSend`, `IncomingApproval`, `QrShare`, `CaptureResult`), theme (`Obsidian`, `Frosted`, `LiquidGlass`), hình dáng (`Notch`, `Pill`), DPI scaling và `ReducedMotion`.
- Mức CPU/GPU lúc idle phải **bằng hoặc thấp hơn `v2.3.0`** (WPF 0 FPS khi idle; Liquid Glass tối đa 30 FPS chỉ khi có vùng nền bẩn giao cắt ROI).

## 4. Các hướng tiếp cận đã cân nhắc (Approaches)

| Hướng | Mô tả | Đánh đổi | Quyết định |
|---|---|---|---|
| **Hướng 1: Zero-Layout Expand + Dynamic Native-Hz Sync + Triple-Buffered DirectComposition** | Tách kích thước render của vỏ đảo khỏi layout WPF, khóa view nội dung ở kích thước đích khi morph, đồng bộ frame rate theo Hz màn hình với `Stopwatch`, đổi `LiquidGlassSelectionTrack` sang `RenderTransform`, nâng swapchain lên 3 buffer. | Giảm CPU lúc bung đảo, giữ nguyên 0% tăng tải lúc idle, rủi ro hồi quy thấp. Vẫn dùng 2 HWND (kính + WPF) nên lý thuyết có thể lệch tối đa ~1 frame khi di chuyển cực nhanh. | **Đã chọn** |
| **Hướng 2: Chỉ nâng FPS & sửa swapchain** | Mở khóa 60 FPS → native Hz và sửa swapchain, giữ nguyên cách `ContentHost` resize `ExpandedView` mỗi frame. | Ít code hơn nhưng không hết khựng lúc bung đảo (vẫn tràn ngân sách 6.94 ms) và còn tốn CPU hơn ở 144 Hz. | Loại |
| **Hướng 3: Hợp nhất 1 cửa sổ duy nhất** | Bỏ `AllowsTransparency="True"`, vẽ chung 1 cây DirectComposition để commit kính + chữ nguyên tử trong 1 VSync. | Khóa đồng bộ tuyệt đối nhưng phải viết lại toàn bộ tầng cửa sổ/input/drag-drop/accessibility — phạm vi quá lớn, rủi ro rất cao. | Loại |

## 5. Thiết kế chi tiết (Detailed Design)

### A. Nhận diện tần số quét động & đồng bộ VSync

1. **`MonitorInfoHelper.cs` (`FloatingIsland.Platform`):**
   - Thêm trường `int RefreshRateHz` vào `MonitorBounds`.
   - Đọc tần số quét của từng monitor bằng `EnumDisplaySettingsW(deviceName, ENUM_CURRENT_SETTINGS, ref devMode)`.
   - Nếu giá trị trả về không hợp lệ (<= 0 hoặc 1), fallback sang `DwmGetCompositionTimingInfo` (tính từ `rateRefresh`), cuối cùng fallback an toàn về `60`.
   - Giá trị được chuẩn hóa qua `DisplayRefreshMath.NormalizeDisplayHz`.

2. **`DisplayRefreshMath` (`FloatingIsland.Core`):**
   - `NormalizeDisplayHz(int rawHz)`: snap các báo cáo tần số lẻ kiểu Windows (`59→60`, `119→120`, `143→144`, `164→165`, `239→240`) và clamp vào `[30, 360]`.
   - `ComputeActiveFrameInterval(int refreshRateHz)`: trả về `TimeSpan` với dung sai jitter ~18%:
     `ticks = (long)(TimeSpan.TicksPerSecond * 0.82 / normalizedHz)`
     để dao động ±1 ms của `CompositionTarget.Rendering` không làm rơi mỗi frame thứ hai.

3. **`LiquidGlassFrameScheduler` (`src/FloatingIsland.Core/Theme/LiquidGlassMath.cs`):**
   - Hỗ trợ cấu hình `refreshRateHz` (mặc định `60`, có method `SetRefreshRate(int refreshRateHz)`), tính `ActiveFrameInterval` động từ `DisplayRefreshMath.ComputeActiveFrameInterval`.
   - Giữ nguyên `PassiveVideoFrameInterval = 1/30s` khi đảo đứng yên và chỉ có video nền phía sau thay đổi.
   - Chuyển sang overload nhận timestamp đơn điệu `TimeSpan elapsedTimestamp` (từ `Stopwatch.GetTimestamp()` ở caller) thay vì `DateTimeOffset.UtcNow` (~15.6 ms granularity). Cập nhật toàn bộ caller (`LiquidGlassHostController`) và unit test (`LiquidGlassMathTests`).

4. **`AnimationFrameRateCoordinator` (Phụ/tùy chọn — không phải đòn bẩy chính):**
   - Trong WPF, `Timeline.DesiredFrameRate` mặc định là `null` (hệ thống tự điều khiển theo refresh rate), nên gán `DesiredFrameRate = Hz` nhiều khả năng là no-op hoặc không cải thiện thêm so với mặc định. **Không** dựa vào nó làm đòn bẩy đồng bộ Hz chính — đòn bẩy chính là `LiquidGlassFrameScheduler` ở mục 5.A.3.
   - Chỉ giữ helper mỏng nếu cần đồng bộ kiểm soát tường minh cho một số animation phụ, tuyệt đối không làm giảm FPS mặc định của WPF.

### B. Zero-Layout Expand / Collapse

1. **Tách kích thước hiển thị của vỏ đảo khỏi WPF layout (`NotchChrome.cs`, `NotchWindow.xaml`, `NotchWindow.xaml.cs`):**
   - Giữ `IslandContainer` có footprint layout ổn định (`Width="700"`, chiều cao cố định) căn giữa trên cùng trong `MainIslandLayer` (bảo toàn hoàn toàn `MainIslandScaleTransform` và tọa độ `SatelliteLayer`).
   - Bổ sung thuộc tính render-only `VisualWidth` và `VisualHeight` (chỉ có cờ `FrameworkPropertyMetadataOptions.AffectsRender`, **không** `AffectsMeasure`/`AffectsArrange`) cho `NotchChrome`, vẽ hình `Notch`/`Pill` căn giữa theo chiều ngang ở `(ActualWidth - VisualWidth) / 2, 0`. Khi không đặt (`double.IsNaN`), fallback về `ActualWidth`/`ActualHeight` để giữ tương thích hoàn toàn với `SatelliteChrome` hoặc mọi nơi dùng khác.
   - Trong callback `Width`/`Height` của `SpringAnimator`: **chỉ cập nhật `_curW`, `_curH`, `Chrome.VisualWidth/VisualHeight`, đánh dấu `_contentClipDirty = true` và cập nhật GPU scale cho `ShadowLayer`** — không ghi `FrameworkElement.Width`/`Height` trên `Chrome`, `ShadowLayer`, hoặc `ContentHost` mỗi frame.
   - *Lưu ý hit-testing:* Đảm bảo `Chrome.HitTestCore` (hoặc `IsHitTestVisible` theo đúng vùng `(VisualWidth, VisualHeight)`) không nuốt click ở vùng trong suốt ngoài hình vỏ đảo trên canvas rộng 700 px.

2. **Khóa kích thước nội dung ở đích (`NotchWindow.xaml.cs`):**
   - Với các view nặng (`ExpandedView`, `DropToSendView`, `IncomingApprovalView`, `QrShareView`, `CaptureResultView`): chỉ đặt `Width` và `Height` **đúng kích thước đích** (trừ `ear * 2` ở hai bên đối với `Notch`) **1 lần duy nhất** bên trong `ApplyVisualStateCore` khi đổi trạng thái, đổi tab hoặc nhận `LayoutHeightHintChanged` (ví dụ `NowTabView` mở rộng lyrics).
   - Căn `HorizontalAlignment="Center"`, `VerticalAlignment="Top"` bên trong `ContentHost` (đã có kích thước canvas cố định). Trong suốt morph spring, WPF không phải chạy `Measure`/`Arrange` lại cho nội dung.
   - Chỉ cập nhật `ContentHost.Padding` 1 lần khi đổi state/shape thay vì mỗi tick spring. (Nếu `ContentHost` cố định 700 px thì inset `ear` được tính trực tiếp vào kích thước đích của các view con hoặc margin, để nội dung bên trong không bị reflow giữa chừng.)

3. **Tối ưu `ContentHost.Clip` không cấp phát rác mỗi frame:**
   - Chế độ `Pill`: giữ 1 đối tượng `RectangleGeometry` tái sử dụng (không `Freeze()`), mỗi frame chỉ gán `Rect`, `RadiusX`, `RadiusY` tại chỗ (căn giữa tại `(canvasW - _curW) / 2, 0`).
   - Chế độ `Notch`: chỉ tạo lại `StreamGeometry` khi `(_curW, _curH, CornerRadius, EarRadius)` thay đổi > `0.25 px`.

4. **`BitmapCache` tạm thời cho `ExpandedView` khi fade/slide reveal:**
   - Khi bắt đầu reveal `ExpandedView` (khoảng 140–160 ms), tạm bật `BitmapCache` (`RenderAtScale = dpi`, `EnableClearType = true`).
   - Khi `DoubleAnimation` hoàn tất (sự kiện `Completed`) hoặc khi `snap: true` / `ReducedMotion`, đặt lại `ExpandedView.CacheMode = null` để chữ lúc đứng yên giữ độ sắc nét ClearType gốc và không tốn VRAM thường trực.

5. **Tối ưu `ShadowLayer` trên theme `Obsidian` / `Frosted`:**
   - Khi không ở chế độ Liquid Glass live: đặt `ShadowLayer.Width/Height` theo **kích thước đích** (căn giữa trên cùng với `ScaleTransform` tâm `(targetW/2, 0)`), bật `BitmapCache` để WPF chỉ rasterize `DropShadowEffect(BlurRadius=18)` **1 lần** ở kích thước đích.
   - Trong lúc spring chạy: cập nhật `ShadowScaleTransform.ScaleX = _curW / _shadowTargetW` và `ScaleY = _curH / _shadowTargetH` thuần GPU.
   - Khi spring settle, đổi state giữa chừng, `snap: true`, hoặc `ReducedMotion`: reset scale về `(1, 1)`, gỡ `CacheMode = null` và đồng bộ lại kích thước nghỉ để giữ độ sắc nét tối đa. (Với Liquid Glass live, `ShadowLayer` vẫn `Collapsed` như cũ.)

6. **Zero-Layout & GPU Shadow cho Vệ tinh (Satellite):**
   - Thay 4 lời gọi `SyncSatelliteVisualGeometry()` trực tiếp trong các callback `SatX`, `SatTop`, `SatWidth`, `SatHeight` của `SpringAnimator` bằng cờ `_satelliteGeometryDirty = true`, chỉ flush **tối đa 1 lần/frame** trong `OnAnimatorFrameStepped()`.
   - Điều khiển kích thước hiển thị của `SatelliteChrome` bằng `VisualWidth`/`VisualHeight` render-only (giống đảo chính), giữ hit-test khớp chính xác vùng hiển thị.
   - Cache + scale GPU `SatelliteShadowLayer` (`BlurRadius="9"`) bằng `BitmapCache` + `SatelliteShadowScaleTransform` trong lúc satellite morph, và gỡ `CacheMode = null` cùng lúc trong `ClearTemporaryMorphCaches()` khi settle, exit, `snap: true`, hoặc `ReducedMotion`.

### C. `LiquidGlassSelectionTrack` thuần GPU

- Trong `src/FloatingIsland.App/Controls/LiquidGlassSelectionTrack.cs`:
  - Gắn `TranslateTransform` (`_pillTranslate`) vào `_indicatorPill.RenderTransform` (phối hợp sạch nếu `GlassBorder` có `ScaleTransform` — dùng `TransformGroup` hoặc áp `TranslateTransform` ở wrapper/chính `GlassBorder`).
  - Trong `OnRendering`: cập nhật `_pillTranslate.X = _spring.X` trực tiếp trên GPU mà **không** gọi `InvalidateArrange()` trên `LiquidGlassSelectionTrack` (ngăn bố cục cha và các nút tab anh em bị sắp lại ở 144 Hz).
  - Chỉ gọi `_indicatorPill.Arrange(new Rect(0, _targetY, _spring.Width, _targetHeight))` khi `Math.Abs(_spring.Width - _lastArrangedWidth) > 0.25` hoặc `(_targetY, _targetHeight)` đổi > `0.25` (không gọi `InvalidateArrange()` lên toàn bộ `Child`).

### D. DirectComposition Triple-Buffering & Specular Hover

1. **`DirectCompositionBackdropWindow.cs`:**
   - Đổi `BufferCount = 2` → `BufferCount = 3` ở cả `Initialize` (`SwapChainDescription1`) và `Resize` (`_swapChain.ResizeBuffers(3, ...)`), giữ nguyên `SwapEffect.FlipDiscard`, `AlphaMode.Premultiplied`, `SwapChainFlags.None`.
   - Ước lượng bộ nhớ tăng thêm cho canvas ~720×490 px ở BGRA8: `720 × 490 × 4 ≈ 1.4 MB` VRAM.
   - **Giữ nguyên** `_swapChain.Present(0, PresentFlags.None)` không chặn UI thread, kết hợp nhịp DirectComposition/DWM VSync và `LiquidGlassFrameScheduler` đơn điệu đồng bộ theo `RefreshRateHz`.

2. **`LiquidGlassHostController.cs`:**
   - Truyền `Stopwatch` monotonic timestamp vào `LiquidGlassFrameScheduler.ShouldRenderFrame(...)`.
   - Nhận `UpdateRefreshRate(int refreshRateHz)` mỗi khi `NotchWindow.RefreshMonitorAndScaleProfile()` chạy (truyền xuống `_scheduler.SetRefreshRate`).
   - Giữ nguyên cơ chế deduplicate (< 2 ms) khi `SpringAnimator.FrameStepped` đã vẽ đồng bộ trong cùng frame, và giữ nguyên fallback sang `_idleTimer` 33 ms khi đứng yên.

3. **Cập nhật hover specular mượt trong `NotchWindow.xaml.cs`:**
   - Thêm handler `PreviewMouseMove` trên `NotchWindow`: khi con trỏ đang nằm trong đảo và Liquid Glass đang hoạt động, cập nhật `_lastCursorCanvasDipX`, `_lastCursorCanvasDipY`, `_lastCursorMoveUtc` trực tiếp (dùng chung logic quy đổi tọa độ) và gọi `_liquidGlassHost?.Invalidate()` nếu cần khi đang active hover.
   - Giữ nguyên `_pointerTimer` ở 25 ms để phát hiện di chuột từ ngoài vào/ra khỏi cửa sổ (0% tăng tải lúc idle).

### E. Kiểm thử & Đo lường (Verification & Telemetry)

1. **Unit tests (`FloatingIsland.Tests`):**
   - `DisplayRefreshMath`: snap `59→60`, `119→120`, `143→144`, `164→165`, `239→240`, clamp biên `[30, 360]`, và kiểm tra dung sai 18% của `ComputeActiveFrameInterval`.
   - `LiquidGlassFrameScheduler`: test timestamp đơn điệu `TimeSpan`, thay đổi `refreshRateHz` động (60 Hz vs 144 Hz vs 240 Hz), giữ nguyên cap 30 FPS cho video nền lúc passive, và xử lý an toàn khi `elapsed < 0`.
   - `NotchChrome`: xác nhận khi `VisualWidth`/`VisualHeight` được đặt thì geometry sinh ra đúng kích thước visual và không yêu cầu đổi `Width`/`Height`.
   - `LiquidGlassSelectionTrack`: xác nhận khi pill trượt ngang đổi `X` (cùng chiều rộng) thì `RenderTickCount` tăng nhưng không phát sinh layout pass lại lên `Child`.
2. **Mở rộng telemetry `FLOATINGISLAND_PERF_LOG=1` trong `SpringAnimator.cs`:**
   - Ngoài `avg`, `p95`, `max` hiện có, ghi thêm `p50`, `fps` thực tế, `targetHz`, và số frame vượt `1.25 × targetFrameBudgetMs` vào `%LocalAppData%\FloatingIsland\morph-perf.log` để đối chứng thực nghiệm trước/sau trên màn 144 Hz.

## 6. Quyết định để lại cho người lập kế hoạch / triển khai

- Vị trí file & namespace cụ thể cho `DisplayRefreshMath` (trong `FloatingIsland.Core`) và `AnimationFrameRateCoordinator` (trong `FloatingIsland.App/Animation/`).
- Khai báo chi tiết struct P/Invoke `DEVMODEW`, `EnumDisplaySettingsW`, và `DWM_TIMING_INFO` / `DwmGetCompositionTimingInfo` trong `NativeMethods.cs`.
- Cách phối hợp `TranslateTransform` của `LiquidGlassSelectionTrack` với `ScaleTransform` sẵn có của `GlassBorder` (sử dụng wrapper hay `TransformGroup`).
- Ngưỡng epsilon cụ thể & hook cleanup khi gỡ `BitmapCache` tạm thời trên `ExpandedView` và `ShadowLayer` lúc morph kết thúc hoặc bị gián đoạn giữa chừng (re-entrant state change).
