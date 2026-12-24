# FloatingIsland — Multi-Monitor Follow-Primary, DPI Centering Fix & Dual Auto-Scale

**Date:** 2026-12-24
**Status:** Approved

## 1. Intent & Why
- **Vấn đề 1 (Đa màn hình & lệch trục):** Khi chuyển `Win+P` từ *PC screen only* (màn lap) sang *Extend* (màn rời là Primary), hoặc tắt mở lại app, đảo vẫn bị kẹt trên màn lap và lệch trục sang phải.
  - Nguyên nhân gốc đã xác minh trong code: (a) `SettingsViewModel.RefreshMonitorsAndPeers()` tự gán cứng `SelectedMonitorDeviceName = Primary.DeviceName` (thường là `\\.\DISPLAY1` trên màn lap) thay vì giữ chế độ tự theo màn hình chính; (b) `PositionFixedCanvasOnMonitor()` tính tọa độ theo DPI cũ (`VisualTreeHelper.GetDpi(this)`) rồi gọi `SetWindowPos`, làm `WM_DPICHANGED` bắn đồng bộ ngay khi cờ `_isUpdatingWindowBounds` đang bật nên đợt căn giữa theo DPI mới bị bỏ qua.
- **Vấn đề 2 (Tỉ lệ trên màn laptop DPI cao / nhiều kích thước màn):** Trên màn rời `100%` kích thước hiện tại đã ổn, nhưng trên màn lap `14" WQXGA 2560×1600 @ 175%` (vùng logic `1463 × 914` DIP) và nhiều cấu hình laptop khác, đảo bị to và thô ở cả trạng thái thu gọn lẫn mở rộng.

**Goals:**
- Mặc định tự bám theo màn hình chính (Primary) của Windows khi đổi cấu hình `Win+P` hoặc khởi động lại; vẫn cho phép ghim cứng màn phụ trong Settings.
- Căn giữa chính xác (`±1 px`) trên mọi cấu hình hỗn hợp DPI (VD: 100% ↔ 175%).
- Tách riêng 2 hệ số Auto-scale: `CollapsedScale` (theo tỉ lệ chiều cao logic cho đảo thu gọn & thẻ gọn) và `PanelScale` (giới hạn tỉ lệ chiều cao và bề ngang cho panel lớn), nội suy mượt khi morph, hit-test khớp 1:1.

**Non-goals / Anti-goals:**
- Không đổi bố cục hay hằng số thiết kế gốc của 6 tab bên trong panel.
- Không thu nhỏ đảo trên màn rời FHD/QHD/4K chuẩn desktop (vẫn giữ 100%).
- Không áp chồng nhiều lớp scale khi người dùng chỉnh tay.
- Không gọi tỉ lệ 100% trên QHD/4K (2,50% H) hay tỉ lệ panel là "tỉ lệ tai thỏ Mac".

---

## 2. Approaches Considered & Chosen
- **Đa màn hình & lệch trục (1 hướng duy nhất):** Thêm chế độ mặc định `"Tự động theo màn hình chính"` (`SelectedMonitorDeviceName = null`), tính tọa độ theo DPI của màn hình đích (`_cachedMonitor.DpiScale`), lắng nghe trực tiếp `WM_DISPLAYCHANGE` trong `WndProc`, và không bỏ qua đợt căn lại khi `WM_DPICHANGED` kích hoạt đồng bộ trong lúc đang `SetWindowPos`.
- **Tỉ lệ đảo:**
  1. *Auto 1 hệ số chung (~80% trên máy 1463×914)* — Bị loại vì kéo đảo thu gọn xuống 28,8 DIP (3,15% H), thấp hơn cả chuẩn MacBook Air (3,35%) và MacBook Pro 14" (3,77%).
  2. *Sửa hằng số kích thước gốc riêng cho thanh thu gọn* — Bị loại vì ảnh hưởng màn rời 100% đang ổn và phá nhiều phép đo/test hiện hữu.
  3. **Tách `CollapsedScale` & `PanelScale` bằng `RenderTransform` neo tại tâm trên (Đã chọn):** Giữ nguyên hệ tọa độ gốc, tránh layout pass 6 tab mỗi frame khi morph, đáp ứng đúng tỉ lệ cho cả 2 nhóm trạng thái.
     - *Dự phòng có điều kiện:* Nếu kiểm chứng thực tế trên màn `2560×1600 @ 175%` (Mục 4) cho thấy `RenderTransform` trên cửa sổ `AllowsTransparency="True"` bị mờ chữ hoặc rớt frame không khắc phục được, báo lại kèm bằng chứng và fallback sang phương án thỏa hiệp dùng chung 1 hệ số Auto ~85% (ghi rõ là thỏa hiệp cho panel, không gọi là tỉ lệ Mac).

---

## 3. Approved Design

### Part A — Multi-Monitor Follow-Primary & Mixed-DPI Centering
1. **Chế độ chọn màn hình:**
   - Mục đứng đầu ComboBox trong Settings: **"Tự động theo màn hình chính"** (`DeviceName = ""`, lưu `SelectedMonitorDeviceName = null` trong `AppSettings`).
   - Bỏ đoạn tự điền `SelectedMonitorDeviceName = Primary.DeviceName` trong `SettingsViewModel.RefreshMonitorsAndPeers()`.
   - **Migration cho settings cũ:** Thêm `MonitorSelectionVersion` (mặc định `2` cho bản mới). Khi load `settings.json` cũ thiếu `"monitorSelectionVersion"` hoặc `< 2`, reset `SelectedMonitorDeviceName = null` và đặt `MonitorSelectionVersion = 2` để người dùng cũ không bị kẹt ở `\\.\DISPLAY1`; chỉ lưu tên thiết bị cố định khi người dùng chủ động chọn màn cụ thể ở phiên bản v2.
2. **Định vị & DPI:**
   - `PositionFixedCanvasOnMonitor()` luôn dùng DPI của màn hình đích (`_cachedMonitor.DpiScale`) để tính `(xPx, yPx, widthPx, heightPx)` trước khi gọi `SetWindowBoundsPixels`.
   - Nếu `WM_DPICHANGED` bắn đồng bộ trong lúc `_isUpdatingWindowBounds == true`, đặt cờ `_pendingRepositionAfterDpi = true` và chạy lại ngay sau khối `finally` (giới hạn retry tối đa 2 vòng) để hội tụ 100% đúng tâm màn đích.
   - Bắt trực tiếp `WM_DISPLAYCHANGE` (`0x007E`) trong `WndProc` song song với `SystemEvents.DisplaySettingsChanged` + timer settle 2 nhịp (250ms / 600ms), đồng thời bắn sự kiện `MonitorConfigurationChanged` để `App.xaml.cs` cập nhật `_windowStateDetector.UpdateTargetMonitor(...)` và `_settingsVm?.RefreshMonitorsAndPeers()`.

### Part B — Dual Auto-Scale & 5 Locked Clauses

#### Công thức Auto-Scale (mặc định `AutoIslandScale = true`)
Với `LogicalWidth = MonitorWidthPx / DpiScale`, `LogicalHeight = MonitorHeightPx / DpiScale`:
- `CollapsedScale = clamp(LogicalHeight / 1014.0, 0.75, 1.00)`
- `PanelScale = clamp(min(LogicalHeight / 1080.0, 0.36 * LogicalWidth / 620.0), 0.75, 1.00)`

| Màn hình & Windows Scale | Vùng logic (DIP) | `CollapsedScale` | Cao thu gọn (% H · px thật) | `PanelScale` | Rộng panel (% W · px thật) |
|---|---|---:|---|---:|---|
| Màn rời 27" QHD `2560×1440` @ 100% | `2560 × 1440` | **100%** | 36,0 DIP *(2,50% · 36 px)* | **100%** | 620 DIP *(24,2% · 620 px)* |
| Màn rời 27" 4K `3840×2160` @ 150% | `2560 × 1440` | **100%** | 36,0 DIP *(2,50% · 54 px)* | **100%** | 620 DIP *(24,2% · 930 px)* |
| Màn rời 24" FHD `1920×1080` @ 100% | `1920 × 1080` | **100%** | 36,0 DIP *(3,33% · 36 px)* | **100%** | 620 DIP *(32,3% · 620 px)* |
| Laptop 14"/16" WQXGA `2560×1600` @ 150% | `1707 × 1067` | **100%** | 36,0 DIP *(3,38% · 54 px)* | **98,8%** | 612 DIP *(35,9% · 919 px)* |
| **Laptop 14" WQXGA `2560×1600` @ 175%** | **`1463 × 914`** | **90,2%** | **32,5 DIP *(3,55% · 57 px)*** | **84,7%** | **525 DIP *(35,9% · 919 px)*** |
| Laptop 14" 2.8K `2880×1800` @ 200% | `1440 × 900` | **88,8%** | 32,0 DIP *(3,55% · 64 px)* | **83,3%** | 517 DIP *(35,9% · 1033 px)* |
| Laptop 16" 4K+ `3840×2400` @ 250% | `1536 × 960` | **94,7%** | 34,1 DIP *(3,55% · 85 px)* | **88,9%** | 551 DIP *(35,9% · 1378 px)* |
| Laptop 15.6" FHD `1920×1080` @ 125% | `1536 × 864` | **85,2%** | 30,7 DIP *(3,55% · 38 px)* | **80,0%** | 496 DIP *(32,3% · 620 px)* |
| Laptop 14" WQXGA `2560×1600` @ 200% | `1280 × 800` | **78,9%** | 28,4 DIP *(3,55% · 57 px)* | **75,0%** *(sàn)* | 465 DIP *(36,3% · 930 px)* |
| Laptop 14" FHD `1920×1080` @ 150% | `1280 × 720` | **75,0%** *(sàn)* | 27,0 DIP *(3,75% · 41 px)* | **75,0%** *(sàn)* | 465 DIP *(36,3% · 698 px)* |
| Màn dọc Portrait `1080×1920` @ 100% | `1080 × 1920` | **100%** | 36,0 DIP *(1,88% · 36 px)* | **75,0%** *(sàn)* | 465 DIP *(43,1% · 465 px)* |

*Ngoại lệ ghi rõ:*
- Panel chỉ giữ `≤ 35,9%` bề ngang khi **chưa chạm sàn 75%**; các cấu hình chạm sàn (VD `1280×800`, `1280×720` ở 36,3%) và màn dọc Portrait (`1080×1920` ở 43,1%) sẽ vượt 35,9% để bảo toàn độ dễ đọc.
- Màn rời QHD `2560×1440 @ 100%` và 4K `3840×2160 @ 150%` giữ trần `100%` (cao 36 DIP = 2,50% H — chuẩn desktop gốc, không gọi là tỉ lệ Mac).

#### Phân loại hệ số theo kích thước gốc (ngưỡng thân gốc `≤ 400` DIP)
| Trạng thái (`NotchVisualState`) | Kích thước gốc (thân, chưa cộng ear) | Nhóm hệ số | Lý do |
|---|---:|---|---|
| `AutoHidden` | `96 × 4` DIP | `CollapsedScale` | Dải thu gọn |
| `UltraThinStrip` | `96 – 160 × 24` DIP | `CollapsedScale` | Dải mảnh |
| `FullPill` (+ Vệ tinh) | `128 – 396 × 36` DIP *(Transfer: cao 44)* | `CollapsedScale` | Đảo thu gọn + vệ tinh |
| `CaptureResult` | **`380 × 104` DIP** | **`CollapsedScale`** | Thẻ gọn ≤ 400 DIP, giữ rõ chữ & nút Copy/Save/Share |
| `QrShare` | **`380 × 216` DIP** | **`CollapsedScale`** | Thẻ gọn ≤ 400 DIP, giữ mã QR rõ dễ quét |
| `IncomingApproval` | **`380 × 120 – 246` DIP** | **`CollapsedScale`** | Thẻ gọn ≤ 400 DIP, giữ rõ cảnh báo & nút Chấp nhận/Từ chối |
| `DropToSend` | **`480 – 620 × 120 – 252` DIP** | **`PanelScale`** | Panel lớn > 400 DIP |
| `Expanded` (6 tab) | **`620 × 264 – 444` DIP** | **`PanelScale`** | Panel lớn > 400 DIP |

#### 5 Điều khoản đã khóa chặt
1. **Giữ nguyên `HeaderActivityChip` khi mở `Expanded`:** Không bỏ và không đổi hành vi từ spec `2026-12-24-satellite-persistence-arbitrator-design.md`. `HeaderActivityChip` nằm trong `ExpandedView` (bên trong `MainIslandLayer`) nên tự scale đồng bộ theo `PanelScale`. Chỉ khối vệ tinh nổi bên ngoài (`SatelliteContainer`) là ẩn ở các trạng thái thẻ/panel.
2. **Quy tắc xác định cho vệ tinh lúc morph & Hệ tọa độ duy nhất:**
   - Mọi giá trị layout gốc (`_curW`, `_curH`, `_curTopOffset`, `_curSatX`, `_curSatW`, `_curSatH`, `SatelliteGap = 8`, bước trượt `+12,0`) nằm ở hệ tọa độ gốc chưa scale (`BaseLayoutWidth = 700` DIP, tâm `BaseCenterX = 350`) trong `MainIslandLayer` và `SatelliteLayer`.
   - Hai lớp này đặt căn giữa ngang trong `RootGrid` (`720 × 490` DIP, tâm `CanvasCenterX = 360`), gắn `ScaleTransform(s, s, CenterX = 350, CenterY = 0)`.
   - Mức trượt `_curSatX + 12.0` là **+12,0 DIP ở hệ tọa độ gốc trong `SatelliteLayer`** (tương đương `+12 × CollapsedScale` DIP màn hình).
   - `ScaleRectAroundTopCenter(rawRect, scale, baseWidth: 700, canvasWidth: 720)` **chỉ áp scale đúng 1 lần** lên rect gốc để ra tọa độ DIP của `RootGrid`.
   - **Khi rời nhóm thu gọn (morph sang thẻ / panel):** Tắt hit-test tức thì (`_satHitTestable = false`, `SatelliteContainer.IsHitTestVisible = false`); `SatelliteLayer` đặt **dưới** `MainIslandLayer`. Nếu `ReducedMotion == true` thì ẩn tức thì. Nếu `ReducedMotion == false` thì trượt ra `_curSatX + 12.0`, `SatOpacity → 0`, `SatScale → 0.96`, đồng thời mỗi frame tính `clearance = satScaledLeft - mainScaledRight`:
     - `clearance <= 0.0`: cắt ẩn ngay lập tức (`SatOpacity = 0`, `Visibility = Collapsed`) → 0% chồng lấp.
     - `0 < clearance < 16.0 * CollapsedScale`: giới hạn trần opacity hiển thị thực `min(_curSatOpacity, clearance / (16.0 * CollapsedScale))`.
   - **Khi thu ngược về nhóm thu gọn:** Nếu `ReducedMotion == true` thì hiện & bật hit-test tức thì. Nếu `ReducedMotion == false` thì giữ vệ tinh ẩn và tắt hit-test cho tới khi `mainScaledRight <= targetSatScaledLeft - (SatelliteGap * 0.5 * CollapsedScale)` thì mới bắt đầu hiện (`SatOpacity → 1`, `SatScale → 1`) và bật `_satHitTestable = true`.
3. **`TopDragCatchStrip` & Tách bạch `keepOpenRect` với `WM_NCHITTEST`:**
   - `TopDragCatchStrip` đặt trực tiếp trên `RootGrid` (ngoài `ScaleTransform`), neo `y = 0`, kích thước tường minh ở DIP canvas: `Width = 220.0 * CollapsedScale`, `Height = Math.Max(3.0, 3.0 * CollapsedScale)` (luôn ≥ 3,0 DIP thực tế sau scale).
   - Chỉ bật ở nhóm thu gọn (`AutoHidden`, `UltraThinStrip`, `FullPill`, khi không `IsWindowMovingOrResizing`); tắt ở nhóm thẻ/panel (`CaptureResult`, `QrShare`, `IncomingApproval`, `DropToSend`, `Expanded`).
   - `keepOpenRect` (kéo lên `y = 0` và mở đệm) **chỉ dùng cho logic hover giữ mở** trong `IslandPointerTracker.Evaluate`; `WM_NCHITTEST` **không bao giờ dùng `keepOpenRect`**, chỉ nhận hit trên `GetCurrentShellRect()`, `GetCurrentSatelliteRect()`, và `dragStrip` (khi ở nhóm thu gọn).
4. **Hover giữ mở lúc morph dùng hợp `Current ∪ Target`:**
   - `GetCurrentShellRect()` dùng `_curMainScale` tức thời của frame hiện tại (qua `ScaleRectAroundTopCenter` đúng 1 lần); `GetTargetShellRect()` dùng `_targetMainScale`.
   - `IslandPointerTracker.Evaluate` dùng `CurrentShellRect.Union(TargetShellRect)` cho cả panel và `FullPill`/`UltraThinStrip` để chuột đứng yên ở mép đảo không gây nhấp nháy đóng/mở lúc morph.
5. **Trần chỉnh tay & Nới canvas theo cả 2 chiều:**
   - Mức `115%` trên canvas cũ `700 × 460` bị cắt **cả 2 chiều** ngay cả khi chưa tính tai thỏ, bóng và vệ tinh (`Expanded` rộng `620 × 1,15 = 713 > 700` DIP, cao `444 × 1,15 = 510,6 > 460` DIP).
   - **Quyết định khóa:** Hạ trần chỉnh tay `IslandScale` về **`75% – 100%`** (bước 5%, **thay thế hoàn toàn Auto**, không nhân chồng), và **nới canvas cố định cả 2 chiều từ `700 × 460` lên `720 × 490` DIP** (tâm `360`, hệ layout gốc giữ `700 × 460`):
     - Ngang tối đa ở 100%: `Expanded` Notch `644` DIP → dư `38` DIP/bên cho bóng 18 DIP; vệ tinh phải nhất `694` DIP → dư `26` DIP cho bóng 9 DIP.
     - Dọc tối đa ở 100%: `Expanded` LocalSend Pill `8 + 444 + 23 bóng = 475 ≤ 490` DIP (dư `15` DIP).
   - *Ràng buộc tương lai:* Nếu nâng trần chỉnh tay lên `> 100%`, bắt buộc nới canvas đồng bộ cả 2 chiều `ceil(720 × maxScale) × ceil(490 × maxScale)`.

---

## 4. Empirical Verification Plan
1. **Automated Unit Tests:**
   - 2 công thức `CollapsedScale`/`PanelScale` trên cả 11 cấu hình màn hình + invalid inputs + manual override clamping + `UsesPanelScale`.
   - `ScaleRectAroundTopCenter`, `ComputeTopDragCatchStripRect` (đảm bảo `Height = 3.0` ở `s = 0.75`), `ComputeSatelliteClearanceDip`, `ComputeSatelliteExitOpacityCap`, `CanRevealSatelliteAfterCollapse`.
   - `IslandPointerTracker`: `dragStrip = null` không chặn click vùng trống trên cùng của panel Pill; hover giữ mở dùng `Current ∪ Target` ở `FullPill`/`UltraThinStrip`; `TopTriggerStripRect` đã scale ở `AutoHidden`.
   - `SettingsStore`: defaults v2, legacy JSON migration từ `DISPLAY1` không có `monitorSelectionVersion`, round-trip v2 pinned monitor & manual scale.
2. **Kiểm chứng độ nét thực tế trên màn `2560×1600 @ 175%` (chưa giả định):** Chụp ảnh crop 100% nguyên bản (không resize) ở cả `CollapsedScale` (~90,2%) và `PanelScale` (~84,7%) và quan sát lúc morph để đánh giá chữ/viền/QR dưới `RenderTransform` + `AllowsTransparency="True"`.
3. **Đo frame time thực tế lúc morph:** Hỗ trợ bật opt-in qua `FLOATINGISLAND_PERF_LOG=1` trong `SpringAnimator` để ghi `avg / p95 / max` ms ra `%LocalAppData%\FloatingIsland\morph-perf.log` (mục tiêu p95 ≤ 16,7 ms ở 60Hz).
4. **Kiểm chứng `Win+P` & lệch trục:** Chuyển *PC screen only ↔ Extend* (màn rời 100% là Primary, màn lap 175%) và tắt mở lại app ở cả 2 cấu hình, xác nhận tự về đúng màn chính và căn giữa `±1 px`.

## 5. What's Left to the Builder
- Kiểu bố trí dòng cài đặt *Kích thước đảo* (`Tự động` / `Tùy chỉnh` + slider `75% – 100%` + dòng trạng thái) khớp style card hiện có trong `SettingsWindow.xaml`.
- Định dạng dòng log trong `morph-perf.log` khi bật `FLOATINGISLAND_PERF_LOG=1`.
