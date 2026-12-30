# Thiết kế: Tối ưu RAM & GPU cho Liquid Glass, Lyrics và Clipboard (Phương án A)

- **Ngày:** 2026-12-30
- **Trạng thái:** Chờ duyệt
- **Phạm vi:** Cỡ dự án vừa (chạm `FloatingIsland.Core`, `FloatingIsland.Platform`, `FloatingIsland.App`, và `FloatingIsland.Tests`; giữ nguyên 100% UI/UX, độ mượt 120–165 Hz và toàn bộ tính năng)

## 1. Mục tiêu & Bối cảnh (Intent & Why)

Sau các đợt nâng cấp `Hold-to-Hide`, sóng nhạc 6 thanh kiểu Apple Music và `am-lyrics` native WPF, người dùng phản ánh ứng dụng lại ăn RAM hơi nhiều và đã chọn **Phương án A** (tối ưu sạch, giữ nguyên 100% mượt 120–165 Hz).

### Số đo Baseline thực tế (`PID 25084`, chạy ~35 phút, màn `1920×1080`, Intel iGPU `Dedicated = 0 MB`)

Cấu hình đang bật trong `settings.json`: `theme: "LiquidGlass"`, `clipboardPersistToDisk: false`, `lyricsSyncEnabled: true`, `enableMusicSpectrum: true`, `showLyricsOnPill: false`.

| Chỉ số | Giá trị đo được | Ghi chú |
|---|---|---|
| Task Manager `Working Set - Private` | **106.9 – 125.5 MB** | Đứng yên khoảng `106.9 MB`, nhích tới `125.5 MB` khi hoạt động |
| `Private Bytes` (Commit thực tế) | **200.4 – 230.8 MB** | — |
| `Total Working Set` | **289.9 – 323.6 MB** | Gồm shared OS/driver DLLs |
| `GPU Process Memory` (Intel iGPU dùng chung RAM) | **46.5 – 62.8 MB Shared resident** / **76.5 MB Committed** | Gần 40% RAM tiến trình (so với baseline `Obsidian` chỉ `18.4 MB`) |
| `Handles` / `GDI` / `USER` | **~990 / 40 GDI (peak 51) / 58 USER (peak 65)** | Không bị rò rỉ handle |
| `Threads` | **48 – 50** | — |

*(Đối chứng code: `HoldToHideKeyboardGuard` và `WaveformArtworkProcessor` `32×32` không tốn RAM đáng kể.)*

### Nguyên nhân gốc đã xác minh trong mã nguồn

1. **Per-word `PushOpacityMask` & cache `FormattedText` cả bài ở `am-lyrics`** (`LyricsCanvas.cs`, `PillLyricStrip.cs`, `LyricWipeBrushHelper.cs`):
   - Mỗi frame (tới 60fps), mỗi từ đang quét gọi `LyricWipeBrushHelper.CreateFrozenWipeMask(...)` tạo mới `LinearGradientBrush` + `dc.PushOpacityMask(mask)` (ở `PillLyricStrip.cs` còn bị **lồng 2 lớp `PushOpacityMask`** khi dòng bị tràn ngang và bật edge fade). Điều này buộc WPF/D3D9 cấp phát offscreen RenderTarget trung gian và tạo rác DUCE brush liên tục.
   - `LyricsCanvas` gọi `RebuildLayout()` ngay trong `OnLinesPropertyChanged` / `OnVisualPropertyChanged` kể cả khi `!IsVisuallyActive`, giữ toàn bộ cây `FormattedText` trong `_blocks` và không bao giờ giải phóng khi thu gọn đảo.
2. **Cache texture & capture GPU của `LiquidGlass` luôn giữ kích thước tối đa** (`LiquidGlassRenderer.cs`, `DxgiDuplicationBackdropSource.cs`, `LiquidGlassHostController.cs`):
   - `LiquidGlassRenderer.RenderFrame` luôn tính `maxCacheRegionLocalPx` theo toàn bộ canvas mở rộng `720×490 × DPI` ngay cả khi đảo đã đứng yên ở `FullPill` / `UltraThinStrip`.
   - `EnsureBlurTargets` chỉ tăng theo high-water-mark (`Math.Max(req, _alloc)`), không bao giờ thu nhỏ lại `_blurHalfA/B/Quarter` và `_cachedFrameTex`.
   - `LiquidGlassHostController.Pause()` chỉ ẩn cửa sổ và dừng timer, nhưng vẫn giữ nguyên `IDXGIOutputDuplication` (vòng đệm DWM ~16–24 MB) và các texture blur khi ứng dụng đang ẩn (`Visibility != Visibility.Visible` / `GameMode` / exclusive fullscreen); đồng thời chưa hook `PowerModes.Suspend` và `SessionSwitchReason.SessionLock` dù đã lắng nghe `Resume` / `SessionUnlock`.
3. **Clipboard RAM-only dùng chung trần ổ đĩa `50 MB`** (`ClipboardHistoryStore.cs`):
   - Trong `EnforceRetentionLocked()`, khi `ClipboardPersistToDisk == false`, ứng dụng vẫn áp trần `ClipboardMaxDiskSizeMb` (`50 MB`), cho phép ảnh PNG chụp màn hình/copy nằm nguyên trong LOH tới 50 MB.
4. **Idle GC sau các phiên nghe nhạc/lyrics dài** (`NotchWindow.xaml.cs`):
   - `CreateIdleGcTimer()` chỉ chạy 1 lần `GC.Collect(2, GCCollectionMode.Optimized, blocking: false)` sau `30s` thu gọn; không có cơ chế compacting Gen2/LOH có điều kiện khi nghỉ dài (hiện chỉ chạy compacting sau khi đóng `SettingsWindow`).

## 2. Mục tiêu, Ngoài phạm vi, Phản mục tiêu & Ràng buộc

### Goals
- Đưa Task Manager `Working Set - Private` của `LiquidGlass` khi chạy bình thường / nghe nhạc có lyrics về khoảng **`~75 – 95 MB`** (loại bỏ đỉnh +16 MB GPU khi quét chữ).
- Đưa `LiquidGlass` khi `Pause` (`Visibility != Visible` / `GameMode` / exclusive fullscreen / sleep-lock) về khoảng **`~55 – 70 MB`**.
- Giữ vững mốc **`~35 – 55 MB`** cho theme `Obsidian`.
- Giữ nguyên **100%** chất lượng hình ảnh của hiệu ứng quét chữ ngang mềm `am-lyrics`, dấu tiếng Việt, ClearType, sóng nhạc 6 thanh kiểu Apple Music, và độ mượt spring morphing **120–165 Hz** của `LiquidGlass`.
- Xác minh bằng cả unit tests (`dotnet test`) lẫn đo kiểm trước/sau tái lập được với `scripts/measure-footprint.ps1`.

### Non-Goals
- Không resize DirectComposition swapchain (`SwapChainBufferCount = 3`) khi đứng yên (đó là Phương án B, đã loại để tránh khựng 1–2 frame lúc bung đảo đầu tiên).
- Không thêm nút bật/tắt mới trong Settings và không thay đổi schema `settings.json`.
- Không ghi ảnh clipboard ra đĩa khi `ClipboardPersistToDisk == false`.
- Không đổi bề rộng đảo hoặc kiến trúc fixed-canvas `720×490`.

### Anti-Goals
- **Không** gọi `EmptyWorkingSet` cưỡng bức (gây page-fault khựng khi bung đảo lại).
- **Không** cấp phát lại texture GPU trong từng frame của animation spring (chỉ dùng 2 mức cache rời rạc + hysteresis).
- **Không** chạy blocking compacting GC khi đang mở rộng, animation, hover, kéo-thả, quay màn hình, hoặc đang thoát app.

### Constraints
- Tuân thủ toàn bộ ràng buộc của `2026-12-26-smooth-vsync-animations-design.md` (không gọi `SetWindowPos` theo từng frame, giữ triple-buffered DirectComposition swapchain).
- Không tự ý kill tiến trình `FloatingIsland.exe` đang chạy của người dùng nếu chưa hỏi.
- Khi hoàn thành triển khai, bắt buộc chạy `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version <version>` theo `AGENTS.md`.

## 3. Các hướng tiếp cận đã cân nhắc (Approaches)

| Hướng | Mô tả | Đánh đổi | Quyết định |
|---|---|---|---|
| **Phương án A — Tối ưu sạch, giữ nguyên 100% mượt 120–165 Hz** | Chuyển quét chữ `am-lyrics` sang `GlyphRun` + gradient foreground trực tiếp (bỏ per-word `PushOpacityMask`); lazy & tự giải phóng cache `LyricsCanvas` sau 15s; 2 mức cache GPU + giải phóng capture khi `Pause()` ở `LiquidGlass`; trần RAM-only `16 MB` cho Clipboard; idle compacting GC có điều kiện. | Giữ nguyên 100% độ mượt và hình ảnh; khi bật `LiquidGlass` trên Intel iGPU vẫn có sàn vật lý ~75–85 MB do chạy song song WPF D3D9 + D3D11/DXGI. | **Đã chọn** |
| **Phương án B — Ép sâu GPU `LiquidGlass` (A + thu nhỏ swapchain khi nghỉ)** | Sau 10s đứng yên thì resize luôn DirectComposition swapchain từ `720×490 × 3` xuống cỡ pill nhỏ. | Lúc đứng yên xuống thêm ~15–20 MB (`~55–75 MB`), nhưng lần bung đảo đầu tiên có thể khựng nhẹ 1–2 frame (~10–25ms). | Loại |
| **Phương án C — Chỉ dọn lyrics + clipboard + GC** | Không đụng tới `LiquidGlassRenderer`. | Rủi ro cực thấp nhưng bỏ qua phần tốn GPU lớn nhất (`~46–63 MB` Shared GPU trên Intel iGPU), chỉ giảm nhẹ về `~85–100 MB`. | Loại |

## 4. Thiết kế chi tiết (4 trụ cột)

### Trụ cột 1 — Quét chữ không dùng `PushOpacityMask` & Quản lý vòng đời cache Lyrics

**Các file liên quan:**
- Mới: `src/FloatingIsland.App/Controls/LyricGlyphRunHelper.cs`
- Sửa: `src/FloatingIsland.App/Controls/LyricWipeBrushHelper.cs`
- Sửa: `src/FloatingIsland.App/Controls/LyricsCanvas.cs`
- Sửa: `src/FloatingIsland.App/Controls/PillLyricStrip.cs`

**Thiết kế render `GlyphRun`:**
1. Tại thời điểm layout từng từ, render tạm `FormattedText` ở gốc `(0, 0)` vào một `DrawingGroup` (qua `group.Open()`) và duyệt cây `DrawingGroup.Children`:
   - Nếu **tất cả** nút lá là `GlyphRunDrawing` có `ForegroundBrush` khớp brush mặc định (chữ thuần, không emoji màu / vector glyph đặc biệt), trích xuất mảng bất biến `GlyphRun[]` và **vứt bỏ `FormattedText` ngay lập tức** để không giữ cây text nặng trong `_blocks` / `_cachedLines`.
   - Nếu gặp bất kỳ nút nào khác `GlyphRunDrawing` thuần (ví dụ emoji màu, geometry fallback), giữ lại `FormattedText` cho riêng token đó và vẽ qua đường dự phòng (fallback).
2. Thêm bảng tra **256 phần tử `SolidColorBrush[]` đã `Freeze()`** cho màu trắng `Color.FromArgb(a, 255, 255, 255)` (độ phân giải 1/255 alpha) trong `LyricGlyphRunHelper`.
3. Khi vẽ token `GlyphRun[]` tại `(drawX, drawY)`:
   - Dùng một cặp `dc.PushTransform(translate)` / `dc.Pop()` (hoặc tạo `TranslateTransform` nhẹ / không lồng `PushOpacity` — dùng `dc.DrawGlyphRun(brush, run)` trực tiếp).
   - **Trạng thái `Sung` / `Unsung`:** lấy brush từ bảng 256-entry LUT theo `(byte)Math.Clamp(Math.Round(finalAlpha * 255.0), 0, 255)` và gọi `dc.DrawGlyphRun(alphaBrush, run)` — **0 `PushOpacity` và 0 `PushOpacityMask`**.
   - **Trạng thái `Wiping`** (thường chỉ 1–2 từ/frame): gọi `LyricWipeBrushHelper.CreateFrozenWipeBrush(litEdgeDip, dimEdgeDip, sungOpacity, unsungOpacity)` trả về `LinearGradientBrush` đã `Freeze()` trong **tọa độ cục bộ của token** (`MappingMode = Absolute`, `StartPoint = (litEdgeDip, 0)`, `EndPoint = (dimEdgeDip, 0)`), với `outerAlpha` đã nhân sẵn vào alpha của cả 2 stop (`sungByte`, `unsungByte`). Vẽ bằng `dc.DrawGlyphRun(wipeBrush, run)` — **0 `PushOpacityMask` và 0 `PushOpacity`**.
   - Giữ lại **duy nhất 1** `PushOpacityMask` ngoài cùng của `PillLyricStrip` khi dòng chữ thực sự tràn ngang (cần fade trái/phải); loại bỏ hoàn toàn `PushOpacityMask` lồng bên trong của từng từ.
   - **Đường dự phòng (`FormattedText` không thuần):** giữ an toàn không vỡ render; với `Wiping`, đặt foreground hoặc fallback sang opacity tổng thể của token (chấp nhận không tạo offscreen RT).

**Lazy layout & tự giải phóng cache `LyricsCanvas`:**
- Trong `OnLinesPropertyChanged` và `OnVisualPropertyChanged`: nếu `!IsVisuallyActive`, **không** gọi `RebuildLayout()`; chỉ đánh dấu `_layoutDirty = true` và xóa cache cũ nếu có. Khi `IsVisuallyActive` chuyển sang `true` mà `_layoutDirty` đang bật (hoặc `_blocks.Count == 0 && Lines is { Count: > 0 }`), mới gọi `RebuildLayout()`.
- Khi `IsVisuallyActive` chuyển `true → false`: khởi chạy một timer one-shot **`15 giây`** (`DispatcherPriority.Background`).
  - Nếu người dùng mở lại đảo trong vòng 15 giây → hủy timer ngay, tái sử dụng cache tức thì (0 ms).
  - Nếu hết 15 giây mà vẫn `!IsVisuallyActive` → giải phóng `_blocks`, `_interludes`, `_blockOpacities`, `_lineSprings`, `_liftExitScales`, đặt `_layoutDirty = true`, `_cachedWidth = -1`, và phát event `CacheReleased` để `NotchWindow` có thể hẹn lại idle compacting GC nếu phù hợp.
- Hủy/dừng timer trong `Unloaded` và `ResetForNewTrack()`.

---

### Trụ cột 2 — Cache GPU 2 mức & Tạm ngừng Capture khi Pause cho `LiquidGlass`

**Các file liên quan:**
- Mới (Core): `src/FloatingIsland.Core/Theme/LiquidGlassCacheTierPolicy.cs` (logic thuần, test độc lập không cần GPU)
- Sửa: `src/FloatingIsland.Platform/LiquidGlass/LiquidGlassFrameParams.cs` (thêm `bool UseTightCollapsedCache`)
- Sửa: `src/FloatingIsland.Platform/LiquidGlass/LiquidGlassRenderer.cs`
- Sửa: `src/FloatingIsland.Platform/LiquidGlass/DxgiDuplicationBackdropSource.cs` (nếu cần đảm bảo texture cache co gọn theo yêu cầu `Tight`)
- Sửa: `src/FloatingIsland.App/Services/LiquidGlassHostController.cs`
- Sửa: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`

**Cache 2 mức (Expanded / Tight Collapsed):**
1. `NotchWindow.BuildLiquidGlassFrameInput()` đặt `UseTightCollapsedCache = true` **chỉ khi**:
   - Đảo đang ở trạng thái thu gọn (`FullPill`, `UltraThinStrip`, hoặc `AutoHidden`), **và**
   - `!_animator.IsRunning && !_satExiting && !_pendingSatelliteReveal && !_isPointerInsideForGlass`.
2. `LiquidGlassCacheTierPolicy` (trong `FloatingIsland.Core.Theme`) quản lý trạng thái chuyển mức:
   - Mức hiện tại: `Expanded` (mặc định) hoặc `Tight`.
   - **Thăng cấp `Tight → Expanded`:** xảy ra **ngay lập tức** ở frame đầu tiên có `UseTightCollapsedCache == false` để spring morphing 120–165 Hz không phải cấp phát lại giữa chừng.
   - **Hạ cấp `Expanded → Tight`:** chỉ xảy ra sau khi liên tục nhận `UseTightCollapsedCache == true` trong **`>= 5 giây`** (hysteresis tránh thrashing khi hover ra/vào nhanh).
3. Trong `LiquidGlassRenderer.RenderFrame`:
   - Khi ở mức **`Expanded`**: `maxCacheRegionLocalPx = ComputeCropRoiPx(monitorBounds, canvasScreenPx, ...)` (giữ hành vi hiện tại).
   - Khi ở mức **`Tight`**: `maxCacheRegionLocalPx = roiLocalPx` (chỉ vùng bao quanh pill/satellite thực tế + `DefaultRoiMarginDip`, diện tích nhỏ hơn ~10–20× so với `720×490`).
   - Khi **vừa chuyển `Expanded → Tight`**: gọi `EnsureBlurTargets(halfW, halfH, qW, qH, allowShrink: true)` để giải phóng và tạo lại `_blurHalfA/B/Quarter` vừa khít cỡ `Tight`, đồng thời `DxgiDuplicationBackdropSource.EnsureCachedTexture` tự tái tạo `_cachedFrameTex` đúng cỡ nhỏ (đã sẵn có kiểm tra `cur.Width == w && cur.Height == h`!), vô hiệu hóa `_blurCacheValid`, và gọi `TrimGraphicsMemory()` sau khi vẽ frame xong.
   - Ở các frame thường (không phải thời điểm chuyển `Expanded → Tight`), `EnsureBlurTargets` vẫn giữ high-water-mark như cũ để **không** bao giờ realloc liên tục theo từng px dịch chuyển.

**Giải phóng capture khi `Pause()` (giữ nguyên SwapChain & D3D11 device):**
1. Thêm `SuspendCaptureForPause()` trên `LiquidGlassRenderer`:
   - Giải phóng `_capture` (`IDXGIOutputDuplication` / WGC — trả lại ~16–24 MB vòng đệm DWM), giải phóng `_sharpSourceSrv`, `_blurHalfA/B/Quarter`, reset `_blurCacheValid = false`, `_lastCacheRegionOnTex = RectPx.Empty`, `_hasRenderedOnce = false`.
   - Đặt `_isCaptureSuspended = true`.
   - Gọi `TrimGraphicsMemory()`.
   - **Không** dispose `_device`, `_context`, shaders, buffers, hay `_backdropWindow` (swapchain 3 buffer); **không** đặt `IsActive = false`.
2. Khi `Resume()` hoặc frame đầu tiên gọi `RenderFrame` trong lúc `_isCaptureSuspended == true`:
   - Xóa cờ `_isCaptureSuspended`, tạo lại `_capture` qua `BackdropCaptureFactory.Create(...)`.
   - Đây là hành vi khôi phục bình thường sau Pause nên **không** tăng bộ đếm lỗi `_recovery` (nếu tạo lại thất bại thật sự mới tính lỗi/fallback như hiện tại).
3. Trong `LiquidGlassHostController`:
   - Ở `Pause()`: gọi `_renderer?.SuspendCaptureForPause()` khi `!_disposed && _renderer?.IsActive == true` (không gọi `TrimGraphicsMemory()` lặp lần 2 trong `_trimState.OnPause` vì `SuspendCaptureForPause` đã trim).
   - Ở 2 handler sẵn có `OnPowerModeChanged` và `OnSessionSwitch`: gọi `Pause()` trên `Dispatcher` khi nhận `PowerModes.Suspend` hoặc `SessionSwitchReason.SessionLock` (giữ nguyên `PowerResumed` → `SyncLiquidGlassHost(rebuildIfRunning: true)` trên `PowerModes.Resume` và `SessionSwitchReason.SessionUnlock` để bảo đảm khôi phục D3D11/DXGI an toàn). Không thêm `RegisterPowerSettingNotification` cho `GUID_CONSOLE_DISPLAY_STATE` (nằm ngoài phạm vi bản tối ưu này).
4. **Hành vi với `Hold-to-Hide` (giữ phím `Z`) và `AutoHidden`:**
   - `Hold-to-Hide` chỉ hạ opacity của cửa sổ chứ không gọi `Pause()`, do đó giữ phím `Z` vẫn phản hồi tức thì với 0 độ trễ tái tạo capture.
   - `AutoHidden` vẫn giữ `Visibility == Visibility.Visible`, nên chuyển về cache mức **`Tight`** sau 5s đứng yên thay vì gọi `Pause()`.
   - Các trạng thái ẩn thực sự (`Visibility != Visibility.Visible`, `GameMode`, exclusive fullscreen, sleep `PowerModes.Suspend`, khóa máy `SessionSwitchReason.SessionLock`) gọi `Pause()` và giải phóng trọn bộ nhớ capture.

---

### Trụ cột 3 — Trần RAM riêng cho Clipboard ở chế độ RAM-only

**File liên quan:** `src/FloatingIsland.Core/Clipboard/ClipboardHistoryStore.cs`

- Thêm hằng số `public const long DefaultRamOnlyMaxBytes = 16L * 1024L * 1024L;` (`16 MB`).
- Trong `EnforceRetentionLocked()`:
  ```csharp
  long maxConfiguredBytes = Math.Max(1, _settings.ClipboardMaxDiskSizeMb) * 1024L * 1024L;
  long effectiveMaxBytes = _settings.ClipboardPersistToDisk
      ? maxConfiguredBytes
      : Math.Min(maxConfiguredBytes, DefaultRamOnlyMaxBytes);
  ```
- Giữ nguyên:
  - Quy tắc evict item không pin trước (`!_entries[i].IsPinned`).
  - Tôn trọng nếu người dùng đặt `ClipboardMaxDiskSizeMb` nhỏ hơn `16 MB`.
  - Tuyệt đối không ghi ảnh ra đĩa khi `ClipboardPersistToDisk == false`.

---

### Trụ cột 4 — Idle Compacting GC có điều kiện & cooldown

**Các file liên quan:**
- Mới (Core): `src/FloatingIsland.Core/Notch/IdleCompactingGcPolicy.cs` (logic thuần, test độc lập)
- Sửa: `src/FloatingIsland.App/Views/NotchWindow.xaml.cs`

**Điều kiện chạy `IdleCompactingGcPolicy.ShouldRunCompactingGc(...)`:**
- `!isShuttingDown`
- `!isBusy` (`!IsBusyForBackgroundGc`: không mở rộng, không animation, không hover, không drag/flyout/approval/qr/capture result)
- `!isRecording` (`_viewModel.CaptureTab?.IsRecordingActive != true`)
- Đã thu gọn / đứng yên liên tục **`>= 45 giây`** (`IdleQuietThreshold = TimeSpan.FromSeconds(45)`)
- `GC.GetTotalMemory(forceFullCollection: false) > 25 MB` (`HeapThresholdBytes = 25L * 1024L * 1024L`)
- Cách lần compacting GC trước đó ít nhất **`5 phút`** (`MinCompactingCooldown = TimeSpan.FromMinutes(5)`)

**Cơ chế kích hoạt:**
- Thay khoảng thời gian cố định `30s` của `_idleGcTimer` trong `NotchWindow` bằng `45s` (vẫn dùng `DispatcherPriority.Background`).
- Cũng gọi hẹn lại `_idleGcTimer` (nếu đang thu gọn & không bận) khi:
  - Chuyển về trạng thái thu gọn (hành vi hiện tại).
  - `LyricsCanvas` phát `CacheReleased` sau 15s ẩn.
  - Ngừng phát nhạc (khi đảo đang thu gọn).
- Khi `Tick` nổ:
  - Nếu đạt điều kiện `ShouldRunCompactingGc` → cập nhật mốc `_lastCompactingGcElapsed`, đặt `GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;`, rồi gọi `GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);` (khớp mẫu `App.SchedulePostSettingsGc`).
  - Nếu heap > 25 MB nhưng chưa hết cooldown 5 phút → chỉ gọi `GC.Collect(2, GCCollectionMode.Optimized, blocking: false);` nhẹ nhàng (không block, không compact).
  - Không chạy vòng lặp retry nếu đang bận; sẽ được hẹn lại ở lần thu gọn / release cache tiếp theo.

## 5. Kiểm thử & Tiêu chuẩn nghiệm thu (Verification)

### Unit tests (`dotnet test -c Release`)
1. `LyricWipeBrushHelper`: kiểm tra `outerAlpha` nhân đúng vào cả 2 stop (`sungByte`, `unsungByte`), `StartPoint`/`EndPoint` dùng tọa độ cục bộ token, trả `null` khi `dimEdgeDip - litEdgeDip < 0.5` hoặc có `NaN`/`Infinity`, brush trả về đã `IsFrozen`.
2. `LyricGlyphRunHelper`: kiểm tra bảng 256-entry alpha brush LUT (đủ 256 mức, đã `Freeze()`, trả đúng alpha), trích xuất `GlyphRun[]` từ `FormattedText` tiếng Việt có dấu, và fallback an toàn khi không có/không phải glyph run thuần.
3. `LyricsCanvas`: kiểm tra không layout khi `!IsVisuallyActive` (`_layoutDirty = true`), build khi chuyển sang `IsVisuallyActive = true`, hủy timer nếu mở lại trước `15s`, và giải phóng cache + phát `CacheReleased` sau `15s` ẩn.
4. `LiquidGlassCacheTierPolicy`: kiểm tra giữ nguyên `Expanded` trước mốc `5s`, chuyển `Expanded → Tight` đúng tại `>= 5s`, thăng cấp `Tight → Expanded` ngay lập tức ở frame đầu tiên `UseTightCollapsedCache == false`, và reset bộ đếm khi xen kẽ `false`.
5. `LiquidGlassRenderer` / `LiquidGlassHostController`: kiểm tra contract `SuspendCaptureForPause()` / resume không làm mất `IsActive` và không kích hoạt degraded/recovery counter giả; kiểm tra `TrimGraphicsMemory()` không gọi lặp thừa khi vừa suspend.
6. `ClipboardHistoryStore`: kiểm tra khi `ClipboardPersistToDisk == false` tổng ảnh trong RAM bị giới hạn ở `16 MB` (kể cả khi `ClipboardMaxDiskSizeMb = 50`), tôn trọng giá trị nhỏ hơn `16 MB` (vd `8 MB`), vẫn giữ item pin, và không ghi file xuống đĩa; khi `ClipboardPersistToDisk == true` vẫn dùng trần `50 MB`.
7. `IdleCompactingGcPolicy`: kiểm tra đầy đủ các guard (`isBusy`, `isRecording`, `isShuttingDown`, `< 45s`, `<= 25 MB`, cooldown `< 5 phút` → fallback Optimized non-compacting, `>= 5 phút` → Compacting).

### Đo kiểm thực tế trước/sau (`scripts/measure-footprint.ps1`)
Đo lại cùng kịch bản trên bản build mới (không kill process cũ khi chưa được phép):
1. `LiquidGlass` đứng yên (sau 45s thu gọn, không nhạc).
2. `LiquidGlass` phát nhạc + mở lyrics (xác nhận hết đỉnh +16 MB Shared GPU do `PushOpacityMask`).
3. `LiquidGlass` ẩn / `GameMode` (xác nhận capture đã nhả RAM).
4. `Obsidian` đứng yên (xác nhận không hồi quy khỏi `~35–55 MB`).

## 6. Quyết định đã chốt & Phần để lại cho Builder

### Quyết định người dùng đã chốt
- Chọn **Phương án A** (giữ nguyên 100% độ mượt 120–165 Hz, không resize swapchain khi idle).

### Quyết định mình tự chốt (để bạn kiểm tra khi đọc)
- Dùng `GlyphRun` extraction từ `DrawingGroup` + bảng 256-entry alpha brush LUT để loại bỏ cả `PushOpacityMask` lẫn `PushOpacity` cho từng từ.
- Thời gian chờ giải phóng cache `LyricsCanvas` khi thu gọn là **`15 giây`**.
- Hysteresis hạ mức cache `LiquidGlass` (`Expanded → Tight`) là **`5 giây`**; thăng cấp `Tight → Expanded` là **tức thì**.
- Trần bộ nhớ riêng cho `ClipboardHistoryStore` khi tắt lưu đĩa (`ClipboardPersistToDisk == false`) là **`16 MB`**.
- Ngưỡng idle compacting GC là **`45 giây`** đứng yên, heap **`> 25 MB`**, cooldown **`5 phút`** giữa 2 lần compacting.
- `Hold-to-Hide` (giữ phím `Z`) giữ nguyên cơ chế chỉ hạ opacity, **không** gọi `SuspendCaptureForPause()` để không có độ trễ khi nhả phím; `AutoHidden` dùng cache mức `Tight`.
- Hook thêm `Pause()` cho `PowerModes.Suspend` và `SessionSwitchReason.SessionLock` trong 2 handler sẵn có của `LiquidGlassHostController` (giữ nguyên rebuild đầy đủ ở `Resume`/`SessionUnlock`, không thêm `RegisterPowerSettingNotification` cho `GUID_CONSOLE_DISPLAY_STATE`).

### Phần để lại cho Builder
- Thiết kế nội bộ helper duyệt đệ quy `DrawingGroup` (hỗ trợ `DrawingGroup` lồng nhau có `Transform`/`Opacity` nhẹ nếu WPF sinh ra) và cấu trúc cache token bất biến trong `LyricsCanvas` / `PillLyricStrip`.
- Cách truyền `Action<bool>` hoặc hook nội bộ từ `LyricsCanvas.CacheReleased` lên `NotchWindow` và từ sự kiện dừng phát nhạc để hẹn lại `_idleGcTimer`.
- Cấu trúc hàm `ResumeCaptureIfNeeded()` trong `LiquidGlassRenderer` sao cho không đụng chạm tới luồng `ACCESS_LOST` hiện có.
