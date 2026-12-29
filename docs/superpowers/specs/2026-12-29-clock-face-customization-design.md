# Thiết kế: Tùy chỉnh mặt đồng hồ "Phông chữ & Màu" (iOS 26 Style) cho FloatingIsland

- **Ngày:** 2026-12-29
- **Trạng thái:** Chờ duyệt
- **Quy mô:** Dự án vừa (Full Design Doc — chạm `FloatingIsland.Core`, `FloatingIsland.App`, `FloatingIsland.Tests`, tài nguyên font & giấy phép)

---

## 1. Mục tiêu & Bối cảnh (Intent & Why)

Người dùng muốn đưa trải nghiệm tùy chỉnh mặt đồng hồ **"Phông chữ & Màu"** theo ngôn ngữ thiết kế iOS 26 lên FloatingIsland — đặc biệt tái hiện đúng chất quang học của chế độ **`Thủy tinh`** (4 lớp kính vát Fresnel từ ảnh tham chiếu iOS 26) và đảm bảo đồng bộ thẩm mỹ mượt mà giữa các chế độ thu gọn của đảo:

- **Áp dụng đồng bộ cho:**
  1. **Pill bình thường (`36px`)** — `PillClockHost` trong `src/FloatingIsland.App/Views/NotchWindow.xaml`.
  2. **Thanh siêu mỏng (`24px`)** — `UltraThinView` trong `src/FloatingIsland.App/Views/NotchWindow.xaml`.
  3. **Khung Live Preview** trong `src/FloatingIsland.App/Views/SettingsWindow.xaml` (kèm công tắc xem nhanh `Bình thường (36) | Siêu mỏng (24)`).
- **Trạng thái mở rộng (`NowTabView.xaml`):** Giữ nguyên header gọn `Inter 15px` hiện có — chủ đích theo quyết định người dùng vì khi mở rộng, đảo tập trung cho các tiện ích (Focus, Agents, LocalSend, Lyrics...).
- **Pháp lý & RAM cực thấp:** Tuyệt đối không dùng font độc quyền của Apple (SF Pro / New York / Apple Rails). Chỉ dùng font mã nguồn mở từ Google Fonts (OFL 1.1 / Apache 2.0) kết hợp bộ ký tự vector `Rails` thiết kế gốc 100%, tuân thủ nghiêm ngặt mục tiêu tiết kiệm RAM của `docs/superpowers/specs/2026-12-29-resource-optimization-design.md`.

---

## 2. Mục tiêu, Ngoài phạm vi & Phản mục tiêu

### Mục tiêu (Goals)
- **8 style mặt đồng hồ** (lưới 4×2 chuẩn iPhone Lock Screen) kèm bản hiệu chỉnh quang học riêng cho `36px` và `24px`.
- **Thanh trượt độ dày 5 nấc hình nêm thuôn nhọn** (dùng weight tĩnh, không dùng variable font; tự vô hiệu/ẩn khi chọn `Rails`).
- **Hàng màu preset + Popover chọn màu tùy ý kiểu Apple (WPF thuần) + Thanh trượt sắc độ/độ đậm màu** đặt ngay dưới hàng màu.
- **Hai chế độ chất liệu `Thủy tinh` / `Khối`** (theo đúng thuật ngữ tiếng Việt của iOS 26); `Thủy tinh` tái hiện công thức quang học 4 lớp (pha màu được — tinted glass) và tự thích ứng quang học ở `24px`.
- **Zero width jitter:** đổi phút/giây không làm giật chiều rộng pill hay xô lệch chữ số ở cả 8 style (kể cả font không có OpenType `tnum`).
- **Tương phản đạt chuẩn theo chất liệu đảo:** tối thiểu **`>= 4.5:1`** (WCAG AA) trên nền tối (`Obsidian`, `MidnightGlass`, `AdaptiveTint`); tối thiểu **`>= 3.0:1`** (WCAG AA cho chữ display lớn / đồ họa có viền nổi) trên nền worst-case sáng `#6B6B6B` của `LiquidGlass` (có tăng nhẹ bóng đáy và độ đục kính để giữ trọn sắc màu preset mà không bị bạc trắng).
- **Khả năng tiếp cận đầy đủ:** điều hướng bàn phím, nhãn Narrator tiếng Việt cho từng style/điều khiển, fallback cho Windows High Contrast và Reduce Transparency.
- **Quản lý bản quyền chuẩn mực:** file `OFL.txt` / `LICENSE-APACHE.txt` của toàn bộ font trong repo, cập nhật `THIRD_PARTY_NOTICES.md` và mục giấy phép trong trang *Giới thiệu & Cập nhật* của `SettingsWindow`.
- **Kiểm soát RAM/CPU chặt chẽ:** tách thư mục từng họ font + lazy-load + cache 1 slot đóng băng (`Freeze`), đo trước/sau bằng `scripts/measure-footprint.ps1`.

### Ngoài phạm vi (Non-Goals)
- Không đổi font/màu/chất liệu cho header đồng hồ trong `NowTabView.xaml` (trạng thái mở rộng).
- Không dùng variable font (`wght` axis).
- Không viết shader HLSL/DirectComposition khúc xạ nền cho từng con số.
- Không gọi WinForms `ColorDialog`.
- Không thêm hiệu ứng kính lên `SettingsWindow` (giữ nguyên 100% flat dark đúng chuẩn `2026-12-26-liquid-glass-buttons-v2-ios-control-center-design.md`).

### Phản mục tiêu (Anti-Goals)
- **Không** đổ chung toàn bộ ~31 file `.ttf` vào một thư mục `Assets/Fonts/` duy nhất (vì WPF sẽ quét và nạp toàn bộ họ font cùng thư mục khi khởi động).
- **Không** dùng `DropShadowEffect`, `BitmapCache`, hay `RenderTargetBitmap` cho chữ đồng hồ.
- **Không** dùng cache không giới hạn kích thước cho `Geometry`/`Brush`/`Pen`.
- **Không** cho phép người dùng chọn màu quá tối làm chữ "tàng hình" trên nền `Obsidian`.
- **Không** đưa ra cam kết RAM/CPU chưa được đo bằng số liệu thật.

---

## 3. Ràng buộc (Constraints)

- Bảo toàn kiến trúc fixed-canvas của `NotchWindow.xaml` và smooth spring animation 120–165 Hz (`2026-12-26-smooth-vsync-animations-design.md`).
- Giữ nguyên logic privacy dot, inline indicators và spectrum bars của `UltraThinView` và `PillClockHost`.
- Tương thích ngược `settings.json`: các trường mới đều có giá trị mặc định an toàn (`Default`, `Khối`, `#FFFFFF`, sắc độ `0.75`).
- Build Release `0 warning`, toàn bộ unit/WPF tests hiện có + tests mới đều pass.
- Theo quy tắc `AGENTS.md`: khi hoàn tất triển khai phải đóng gói bản cài `Setup.exe` + Portable qua `scripts/build-release.ps1` và không tự ý kill tiến trình `FloatingIsland.exe` đang chạy.

---

## 4. Các phương án kiến trúc đã cân nhắc (Approaches)

| Phương án | Mô tả | Đánh đổi | Quyết định |
| --- | --- | --- | --- |
| **A. Control vector hợp nhất `ClockFaceText` + `Core` Optical Math** | Tách toàn bộ catalog, optical scaling, color/contrast math vào `FloatingIsland.Core` (`ClockFaceCatalog`, `ClockFaceMath`). Xây 1 control WPF duy nhất `ClockFaceText` dùng `DrawingContext` + frozen `FormattedText.BuildGeometry` (4 lớp kính) + `StreamGeometry` gốc cho `Rails` + slot chữ số cố định cho font thiếu `tnum`. | Tốn công dựng chuẩn 11 hình học `Rails` và căn baseline/DPI với dòng ngày; bù lại đạt đúng thẩm mỹ 4 lớp iOS 26, sắc nét tuyệt đối ở cả `24px` và `36px`, RAM/CPU cực nhẹ (0 shader, 0 `DropShadowEffect`), preview giống 100% thực tế, dễ unit test. | **Đã chọn** |
| **B. `TextBlock` chuẩn + xếp lớp `DropShadowEffect` + font tĩnh cho `Rails`** | Giữ `TextBlock`, giả lập `Thủy tinh` bằng nhiều `TextBlock` + `LinearGradientBrush` + `DropShadowEffect`, nhúng `Train One`/`Monoton` cho `Rails`. | Code ban đầu ít hơn nhưng không vẽ được viền Fresnel 2 chiều, `DropShadowEffect` làm mờ và tốn VRAM/GPU, font tĩnh `Rails` bệt ở `24px`, không khóa được slot cho font thiếu `tnum`. | Loại |
| **C. Shader HLSL/DirectComposition khúc xạ nền cho từng ký tự** | Xuất mặt nạ chữ sang DComp surface và khúc xạ nền desktop xuyên qua số. | Đẹp nhất khi bật `LiquidGlass` trên nền sáng nhưng vô tác dụng trên `Obsidian`/`MidnightGlass`, độ phức tạp morph `24px ↔ 36px` cao và tăng mạnh RAM/GPU. | Loại |

---

## 5. Danh mục 8 Style, Optical Scaling (36px ↔ 24px) & Quản lý Font

### 5.1 Bảng thông số 8 style (Lưới 4×2)

| STT | Tên hiển thị | Font / Nguồn | License | Cỡ Pill 36 | Cỡ Siêu mỏng 24 | 5 nấc Weight tĩnh (mặc định / sàn 24px) | Dòng ngày | Tabular / Anti-jitter |
| :---: | --- | --- | --- | :---: | :---: | --- | --- | --- |
| 1 | `Default` | `Inter` (Google Fonts) | OFL 1.1 | `17px` | `12.5px` | `300 / 400 / 500 / 600 / 700` (mặc định `600`, sàn 24px `400`) | `Inter` | OpenType `tnum` |
| 2 | `Rounded` | `Nunito` (Google Fonts) | OFL 1.1 | `18px` | `13px` | `400 / 600 / 700 / 800 / 900` (mặc định `700`, sàn 24px `600`) | `Nunito` | `tnum` / fixed digit slots |
| 3 | `Stencil` | `Big Shoulders Stencil` (Google Fonts) | OFL 1.1 | `20px` | `15px` | `400 / 500 / 600 / 700 / 800` (mặc định `600`, sàn 24px `500`) | `Inter` *(fallback dễ đọc ở 11px)* | Fixed digit slots |
| 4 | `Serif` | `Source Serif 4` (**bản 18pt Text**, *không* dùng `opsz 60`) | OFL 1.1 | `19px` | `13.5px` | `400 / 500 / 600 / 700 / 800` (mặc định `600`, sàn 24px `500`) | `Source Serif 4` | OpenType `tnum` |
| 5 | `Slab` | `Roboto Slab` (Google Fonts) | Apache 2.0 | `17px` | `12.5px` | `400 / 500 / 600 / 700 / 800` (mặc định `600`, sàn 24px `500`) | `Roboto Slab` | `tnum` / fixed digit slots |
| 6 | `Rails` | **Bespoke Vector Multi-Rail** (`StreamGeometry` gốc `0–9`, `:`; `AM/PM`/`SA/CH` dùng `Inter`) | Gốc repo (GPL-3.0) | `18.5px` | `13.5px` | 1 độ dày cố định (slider độ dày khóa/ẩn như iOS 26) | `Inter` | Native fixed-width |
| 7 | `Mono` | `JetBrains Mono` (Google Fonts) | OFL 1.1 | `16.5px` | `12px` | `300 / 400 / 500 / 600 / 700` (mặc định `600`, sàn 24px `400`) | `JetBrains Mono` | Native monospace |
| 8 | `Condensed` | `Barlow Condensed` (Google Fonts) | OFL 1.1 | `20px` | `14.5px` | `400 / 500 / 600 / 700 / 800` (mặc định `600`, sàn 24px `500`) | `Barlow Condensed` | `tnum` / fixed digit slots |

> **Lý do kỹ thuật cho `Serif`:** Bản `opsz 60` được thiết kế cho tiêu đề cực lớn (60pt) với nét ngang siêu mảnh, thu về `13.5–19px` ở 100% DPI sẽ đứt nét. Bản `18pt Text` giữ trọn khí chất serif cổ điển mà vẫn sắc nét ở cả `24px` lẫn `36px`.
>
> **Sàn độ dày 24px:** Khi hiển thị ở thanh siêu mỏng `24px`, nấc 1 được tự động nâng lên mức sàn độ dày (cột trên) để tránh chữ quá mảnh bị mờ ở 96 DPI; các nấc 2–5 giữ nguyên độ phân tách khi người dùng kéo slider.

### 5.2 Tách thư mục Font & Lazy-Load (Bắt buộc để giữ RAM cực thấp)

- Mỗi họ font nằm trong **một thư mục con riêng biệt**:
  - `src/FloatingIsland.App/Assets/Fonts/Inter/` (chuyển 4 file `Inter-*.ttf` hiện có vào đây + thêm `Inter-Light.ttf` `300`)
  - `src/FloatingIsland.App/Assets/Fonts/Nunito/`
  - `src/FloatingIsland.App/Assets/Fonts/BigShouldersStencil/`
  - `src/FloatingIsland.App/Assets/Fonts/SourceSerif4/`
  - `src/FloatingIsland.App/Assets/Fonts/RobotoSlab/`
  - `src/FloatingIsland.App/Assets/Fonts/JetBrainsMono/`
  - `src/FloatingIsland.App/Assets/Fonts/BarlowCondensed/`
- Cập nhật URI trong `DesignTokens.xaml` và `PillWidthMeasurer.cs` sang `pack://application:,,,/Assets/Fonts/Inter/#Inter, Segoe UI Variable Display, Segoe UI`.
- **`ClockFontRegistry` (lazy):** Chỉ khởi tạo `FontFamily` của một họ khi nó thực sự được render lần đầu. Khi khởi động app ở cấu hình mặc định (`Default`) hoặc `Rails`, **0 họ font mới nào bị nạp vào RAM**. Trong `SettingsWindow`, lưới 4×2 ô `"12"` chỉ nạp đúng weight mặc định (1 file/họ), không nạp cả 5 weight.
- **Đóng gói file `.ttf` (Đề xuất thiết kế):** Ưu tiên dùng bản `.ttf` tĩnh nguyên bản từ Google Fonts (an toàn tuyệt đối về metrics, OpenType `tnum`, dấu tiếng Việt và điều khoản OFL/Apache). Nếu dung lượng gói cài vượt ngân sách mong muốn sau khi đo thực tế, có thể subset sang Latin + Tiếng Việt + Số (`tnum`) theo đúng quy tắc OFL (giữ nguyên tên Reserved Font Name nếu sửa).
- **Kiểm tra WPF weight mapping:** Khi tích hợp từng font, phải kiểm chứng bằng test/screenshot rằng cả 5 nấc `FontWeight` render ra 5 độ đậm khác biệt rõ rệt, không bị WPF gộp nhầm hoặc synthetic bold.

---

## 6. Hệ thống chất liệu `Thủy tinh` / `Khối`, Màu sắc, Sắc độ & Vector `Rails`

### 6.1 Hai chế độ chất liệu (`ClockFaceMaterial`)

1. **`Khối` (`Solid`):**
   - Vẽ sắc nét bằng `SolidColorBrush` đóng băng (`Freeze`) theo màu sau khi đã tính `(ColorHex, ColorShade)` và kẹp tương phản tối thiểu.
2. **`Thủy tinh` (`Glass` — Công thức quang học 4 lớp học từ 5 ảnh iOS 26):**
   - **Lớp 1 — Bóng đáy siêu dịu (Micro grounding edge):** vẽ geometry chữ dịch `(0, +0.75px)` màu đen mờ alpha `18–24%` (tăng nhẹ lên `~30%` khi ở theme `LiquidGlass` trên nền sáng để tách khối khỏi hình nền).
   - **Lớp 2 — Ruột kính chuyển sắc pha màu (Translucent tinted body):** `LinearGradientBrush` chéo nhẹ (trên-trái trong/trầm hơn, dưới-phải sáng hơn), pha từ màu người dùng chọn:
     - Preview `"12"` / bản lớn: độ đục `~52–65%` (đủ trong để nhìn rõ chiều sâu kính).
     - Pill `36px`: độ đục `~62–74%`.
     - Siêu mỏng `24px`: độ đục `~84–90%` (ưu tiên đọc rõ nhưng vẫn giữ chuyển sắc kính đồng bộ khi morph `24px ↔ 36px`).
   - **Lớp 3 — Điểm bắt sáng nội bộ (Clipped inner highlight):** `dc.PushClip(glyphGeometry)` rồi vẽ vệt sáng trắng mờ (`~18–24%` alpha) dịch `(0, +0.6px)` nằm gọn *bên trong* lòng chữ, tạo cảm giác độ dày kính. *(Bỏ qua lớp này ở `24px` để giữ lòng chữ sạch.)*
   - **Lớp 4 — Viền vát Fresnel 2 chiều (Directional bevel rim):** nét stroke dùng `LinearGradientBrush` sáng sắc ở cạnh đón sáng trên-trái (`~80%` trắng pha nhẹ màu chọn) → dịu hẳn ở đoạn giữa (`~22%`) → bắt sáng đối diện ở cạnh dưới-phải (`~55%`). Độ dày viền:
     - Preview / cỡ lớn: `~0.85px`.
     - Pill `36px`: `~0.65–0.75px`.
     - Siêu mỏng `24px`: `~0.4px` tập trung ánh đỉnh nhẹ (không lấn ruột chữ).

### 6.2 Bộ ký tự vector `Rails` gốc (`ClockRailsGlyphBuilder`)

- Thiết kế nguyên bản **11 ký tự (`0–9` và `:`)** bằng `StreamGeometry` chuẩn hóa trong em-box `100×140`, phong cách **đường ray song song hở đầu kiến trúc** + dấu `:` là **2 vòng tròn đồng tâm**, không sao chép đường path của Apple.
- **Hiệu chỉnh quang học tự động:**
  - `Pill 36px` & `Preview "12"`: dùng bản **ống kính đa đường** (mỗi cạnh là cặp/nhóm đường ray song song có khe hở căn pixel) — phối cùng 4 lớp `Thủy tinh` cho cảm giác ống thủy tinh phát sáng.
  - `UltraThin 24px`: tự chuyển sang bản **2 đường ray thoáng** (khóa khe hở tối thiểu `>= 1.2px` tại 100% DPI) để không bao giờ bị bệt xám.
- **Hậu tố 12 giờ (`AM`/`PM`/`SA`/`CH`):** lấy từ định dạng hệ thống ở `NowTabViewModel.UpdateClock()`, hiển thị bằng `Inter` nhỏ gọn bên cạnh cụm số `Rails` và dùng chung chất liệu màu/kính.
- Toàn bộ `StreamGeometry` được build 1 lần duy nhất (lazy) và gọi `.Freeze()`.

### 6.3 Màu sắc, Thanh trượt sắc độ & Bảo vệ tương phản (`ClockFaceMath`)

- **Hàng màu preset (8 chấm tròn):**
  - Mặc định: **Trắng (`#FFFFFF`)**.
  - 7 màu pastel/hiện đại lấy cảm hứng từ iOS 26: `#7DD3FC` (Cyan), `#93C5FD` (Sky Blue), `#D8B4FE` (Lavender), `#F0ABFC` (Orchid), `#FDA4AF` (Rose), `#FCD34D` (Warm Amber), `#6EE7B7` (Mint).
  - Nút chấm cuối: **Bộ chọn màu tùy ý (Custom Color Popover)** — `Popup` WPF phẳng nền tối theo chuẩn `SettingsWindow` (ô 2D Saturation/Brightness + thanh Hue + ô nhập `#HEX` có validate + nút đặt lại Trắng). *(Đề xuất thiết kế)*
- **Thanh trượt sắc độ (`ClockColorShade`, `0.0..1.0`, mặc định `0.75` — *Đề xuất thiết kế*):**
  - **`0.75` là mốc trung tính:** mặc định `#FFFFFF` và 7 màu preset hiển thị đúng mã hex gốc.
  - Ở chế độ **`Khối` (`Solid`):** giữ **độ đục 100%** (luôn tách biệt rõ với `Thủy tinh`). Kéo trái (`0.0`) → pha nhạt pastel hướng về trắng dịu; kéo phải (`1.0`) → màu đậm/rực hơn (với `#FFFFFF`, điều chỉnh độ sáng trắng sương dịu → trắng tinh sắc nét, luôn nằm trên sàn tương phản).
  - Ở chế độ **`Thủy tinh` (`Glass`):** ngoài điều chỉnh độ đậm sắc màu như trên, thanh trượt còn tinh chỉnh **độ đục ruột kính `±15%`** quanh mức chuẩn của từng bề mặt (vẫn kẹp sàn đọc rõ ở `UltraThin24`).
- **Bảo vệ tương phản theo từng chất liệu đảo (chỉ kẹp lúc render — *Đề xuất thiết kế*):**
  - **Không bao giờ ghi đè** `AppSettings.ClockColorHex` hay `ClockColorShade` trong `ClockFaceSettingsClamp.Normalize`; chỉ tính màu hiển thị an toàn tại thời điểm render theo `IslandTheme` hiện hành (đổi qua lại giữa `LiquidGlass ↔ Obsidian` vẫn khôi phục nguyên màu người dùng chọn).
  - **Nền tối (`Obsidian` `#0C0C0F`, `MidnightGlass` / `AdaptiveTint` `#181A24`):** kẹp relative luminance để đạt **`>= 4.5:1`** (WCAG AA) sau khi compositing.
  - **`LiquidGlass` (worst-case wallpaper sáng `#6B6B6B`, `L ≈ 0.147`):** áp ngưỡng **`>= 3.0:1`** (do nếu ép `4.5:1` trên `#6B6B6B` sẽ đòi `L >= 0.837`, làm bạc trắng cả 7 màu preset và bất khả thi toán học với ruột kính `52–74%`). Đồng thời ở chế độ `Thủy tinh` trên `LiquidGlass`, tự động tăng **bóng đáy (grounding edge) lên `~34–40%` đen** và **độ đục ruột kính thêm `+10–15%`** để chữ vừa giữ được màu sắc đẹp vừa đọc rõ.
  - Khi màu người dùng chọn bị nâng sáng trên **theme đảo đang dùng**, Popover chọn màu hiển thị nhắc nhẹ: `"Đã tự tăng độ sáng để dễ đọc"`.

### 6.4 Fallback Trợ năng hệ thống (`IslandThemeService`)

- **`IsHighContrastActive == true`:** tự động ép về chế độ `Khối`, dùng `SystemColors.WindowTextBrush` (không áp hiệu ứng kính hay màu tùy chỉnh).
- **`IsReduceTransparencyActive == true`:** chế độ `Thủy tinh` chuyển sang nền đặc mờ (`alpha >= 92%`) kèm viền Fresnel mảnh nhẹ, đảm bảo dễ đọc.

---

## 7. Chống giật chiều rộng (Zero Jitter) & Tích hợp `NotchWindow`

### 7.1 Cơ chế khóa chiều rộng mẫu (`ClockFaceMeasurer`)
- Thay vì đo theo `ClockTime` hiện hành như hiện tại (`NotchWindow.xaml.cs`), đo theo **chuỗi mẫu rộng nhất**:
  - 24h: `"88:88"` (hoặc `"88:88:88"` khi bật `ShowClockSeconds`).
  - 12h: `"88:88 "` + chuỗi rộng nhất giữa `"AM"`, `"PM"`, `"SA"`, `"CH"` (theo `CultureInfo.CurrentCulture`, hoặc có thêm `:88` khi bật giây).
- Trong `ClockFaceText`: nếu style không có bảng `tnum` bẩm sinh (ví dụ `Stencil`, hoặc bất kỳ font nào đo ra `width('1') != width('8')`), control tự vẽ **từng ký tự số vào cell đồng rộng** (bằng chiều rộng ký tự rộng nhất trong `'0'..'9'`), căn giữa từng số trong cell. Dấu `:` giữ cell hẹp cố định riêng. Nhờ vậy cả chiều rộng ngoài của pill lẫn vị trí từng chữ số đều **đứng yên tuyệt đối** khi đổi phút/giây.

### 7.2 Trần chiều rộng mới (`NotchWindow.xaml.cs`)
Cập nhật giới hạn min/max cho phù hợp cỡ chữ `16.5–20px` và `12–15px` (vẫn chạy qua `AddTrailingWidth` / `AddMicIndicatorWidth` / `AddNotchInlineIndicatorsWidth`):

| Chế độ | Hiện tại | Đề xuất mới |
| --- | :---: | :---: |
| `FullPill (36px)` — chỉ giờ | `132..168px` | **`132..196px`** |
| `FullPill (36px)` — giờ + ngày | `196..240px` | **`196..284px`** |
| `UltraThinStrip (24px)` — giờ | `96..132px` | **`96..160px`** |

### 7.3 Điểm tích hợp giao diện
- `NotchWindow.xaml`:
  - `PillClockHost` (`36px`): thay `TextBlock` giờ bằng `controls:ClockFaceText` (`SurfaceKind="Pill36"`). `TextBlock` ngày áp `FontFamily` theo bảng mục 5.1 (riêng `Stencil` và `Rails` fallback `Inter`), `FontSize="11"`, màu dịu hài hòa với màu đồng hồ.
  - `UltraThinView` (`24px`): thay `TextBlock` giờ bằng `controls:ClockFaceText` (`SurfaceKind="UltraThin24"`).
- `NowTabView.xaml`: **giữ nguyên 100%** (header `Inter 15px` hiện tại).

---

## 8. Bảng cài đặt `Phông chữ & Màu`, Lưu trữ & Giấy phép

### 8.1 Bố cục trong `SettingsWindow.xaml` (`Nhạc & Đồng hồ` → nhóm `Đồng hồ`)
Giữ phong cách 100% flat dark của `SettingsWindow`, trình tự đúng flow iOS 26:
1. **Khung Live Preview:** nền mô phỏng đảo đen (hoặc màu theme đang chọn), hiển thị giờ thật (kèm ngày nếu đang bật `Hiển thị ngày cạnh giờ`), bên dưới có `SegmentedControl` nhỏ: **`Bình thường (36) | Siêu mỏng (24)`**.
2. **Lưới 4×2 mẫu `"12"` (8 style):**
   - Mẫu đang chọn có viên nền xám `NavActiveBgBrush` (`#383844`) + viền mảnh `HairlineBrush` (đúng quy tắc nút Control Center đã chốt).
   - Mẫu chưa chọn hoàn toàn phẳng, hover nâng sáng nhẹ.
   - Mỗi ô render bằng chính `ClockFaceText` với chất liệu/màu đang chọn (ở `weight` mặc định của style đó để preview trực quan).
   - Điều hướng đầy đủ bằng bàn phím (Tab / phím mũi tên / Enter / Space); mỗi ô có `AutomationProperties.Name` rõ ràng bằng tiếng Việt (ví dụ: `"Kiểu đồng hồ Rails — đường ray song song"`).
3. **Thanh trượt độ dày 5 nấc hình nêm thuôn nhọn (wedge track):**
   - Hai đầu là ký tự `A` mảnh ↔ `A` đậm.
   - Khi chọn `Rails`: slider bị vô hiệu (`IsEnabled="False"`, mờ nhẹ) kèm chú thích nhỏ `"Rails dùng độ dày cố định"`.
4. **Hàng màu + Popover chọn màu tùy ý:**
   - 8 chấm màu preset (chấm đang chọn có vòng tròn trắng bao ngoài) + 1 nút phổ màu mở Popover chọn màu tùy ý.
5. **Thanh trượt sắc độ/độ đậm màu:**
   - Đặt ngay dưới hàng chấm màu, cập nhật trực tiếp Live Preview và đảo thật.
6. **Cặp chọn chất liệu:** `SegmentedControl` hai mục **`Thủy tinh` | `Khối`**.
7. **3 công tắc đồng hồ hiện có:** giữ nguyên ngay bên dưới (`Đồng hồ 24 giờ`, `Hiển thị giây trên đồng hồ`, `Hiển thị ngày cạnh giờ`) và đồng bộ ngay vào Live Preview.

- Bổ sung từ khóa tìm kiếm (tiếng Việt + tiếng Anh) trong `src/FloatingIsland.Core/UI/SettingsSearchIndex.cs` (`phông chữ`, `mặt đồng hồ`, `màu đồng hồ`, `thủy tinh`, `khối`, `rails`, `stencil`, `serif`, `slab`, `mono`, `condensed`, `rounded`, `clock face`, `font`).

### 8.2 Lưu trữ cấu hình (`AppSettings.cs` & `SettingsStore.cs`)
Thêm 5 trường vào `AppSettings` và chuẩn hóa bằng `ClockFaceSettingsClamp.Normalize(settings)` trong cả `Load()` và `Save()`:

```csharp
public enum ClockFaceStyle
{
    Default,
    Rounded,
    Stencil,
    Serif,
    Slab,
    Rails,
    Mono,
    Condensed
}

public enum ClockFaceMaterial
{
    Solid,
    Glass
}

// Trong AppSettings:
public ClockFaceStyle ClockStyle { get; set; } = ClockFaceStyle.Default;
public int ClockWeightStep { get; set; } = 0;       // 0 = mặc định theo từng style; 1..5 = nấc người dùng chọn
public string ClockColorHex { get; set; } = "#FFFFFF";
public double ClockColorShade { get; set; } = 0.75; // 0.0..1.0
public ClockFaceMaterial ClockMaterial { get; set; } = ClockFaceMaterial.Solid;
```

- **Quy ước đổi style (Đề xuất thiết kế):** Khi người dùng bấm đổi sang style khác trong `SettingsWindow`, đặt `ClockWeightStep = 0` để tự động nhận đúng độ dày mặc định đẹp nhất của style mới (ví dụ `Default` → `600`, `Rounded` → `700`); khi người dùng kéo slider độ dày, lưu nấc `1..5` vào settings và giữ nguyên sau khi khởi động lại.
- Validate `ClockColorHex` phải đúng định dạng `#RRGGBB` (nếu sai/hỏng file JSON thì fallback `#FFFFFF`), clamp `ClockColorShade` trong `[0.0, 1.0]`, fallback enum không hợp lệ về `Default` / `Solid`.

### 8.3 Bản quyền & Ghi công (Licensing)
- Lưu file license gốc (`OFL.txt` hoặc `LICENSE-APACHE.txt`) ngay trong thư mục của từng họ font (`Assets/Fonts/<Family>/OFL.txt`) — đóng gói kèm Resource hoặc Content để luôn có mặt trong cả repo và bản phát hành.
- Cập nhật `THIRD_PARTY_NOTICES.md` liệt kê đầy đủ 7 họ font Google Fonts (tên, tác giả/nguồn, năm bản quyền, giấy phép OFL 1.1 / Apache 2.0) cùng Wireless-Device-Battery-Monitor hiện có.
- Thêm một thẻ **`"Giấy phép mã nguồn mở & Phông chữ"`** gọn gàng dưới mục *Cam kết cục bộ* trong trang **Giới thiệu & Cập nhật** (`SettingsWindow.xaml`), hiển thị rõ giấy phép của 7 font + BatteryHub.

---

## 9. Ngân sách RAM/Hiệu năng, Kiểm thử & Nghiệm thu

### 9.1 Ngân sách RAM & Hiệu năng (Mục tiêu kỹ thuật)
- **Single-slot bounded cache:** mỗi instance `ClockFaceText` chỉ cache **1** bản ghi `(CacheKey, FrozenDrawingGroup/Geometry, FrozenBrushes, MeasuredWidth)`. Khi đổi phút/giây, ghi đè slot cũ (không lưu lịch sử).
- **0 effect bitmap:** không `DropShadowEffect`, không `BitmapCache`, không `RenderTargetBitmap`.
- **Lazy per-folder font loading:** đo kiểm thực tế bằng `scripts/measure-footprint.ps1` ở hai trạng thái:
  1. Khởi động & chạy nền với `Default` (kỳ vọng chênh lệch `Private WS` ≈ `0 MB` so với baseline).
  2. Chuyển sang 1 font mới bất kỳ (ví dụ `Serif` hoặc `Condensed`) và đóng `SettingsWindow` (ghi nhận số đo `Private WS`, `Private Bytes`, `CPU idle` thật).
- Khi `ClockFaceText` đổi từ `Thủy tinh` → `Khối`, giải phóng tham chiếu geometry/brush không dùng.
- Lưu ý đồng bộ với `NotchWindow._clockTimer`: vẫn giữ cơ chế adaptive interval hiện có (`1000ms` khi chỉ hiện giờ:phút và rảnh, `250ms` khi bật giây hoặc cần nhịp cao).

### 9.2 Kiểm thử tự động (`FloatingIsland.Tests`)
- `ClockFaceCatalogTests`: kiểm tra đủ 8 style, ánh xạ 5 nấc weight tĩnh + sàn 24px, fallback dòng ngày (`Stencil`/`Rails` → `Inter`), tính hợp lệ URI font cô lập thư mục.
- `ClockFaceMathTests`: kiểm tra kẹp tương phản **`>= 4.5:1`** trên `Obsidian`/`MidnightGlass`/`AdaptiveTint` và **`>= 3.0:1`** (kèm tăng bóng đáy + độ đục `Thủy tinh`) trên `#6B6B6B` của `LiquidGlass`, nội suy thanh trượt sắc độ (mốc trung tính `0.75`, `Khối` giữ opaque `100%`, `Thủy tinh` đổi cả sắc lẫn độ đục), kẹp chỉ ở render-time (không mutate `AppSettings`), chuẩn hóa `ClockFaceSettingsClamp`, khóa width mẫu `"88:88"` / `"88:88:88"` / 12h.
- `ClockFaceSettingsTests`: round-trip lưu/đọc `settings.json`, tương thích file cũ thiếu trường mới, phục hồi giá trị hỏng (`#XYZ`, shade `NaN`/ngoài `[0..1]`, enum lạ).
- `ClockFaceTextWpfTests` (`[WpfFact]` / STA): kiểm tra `Rails` tạo geometry hợp lệ cho đủ `0–9` và `:`, chế độ `Thủy tinh` và `Khối` render không ném lỗi trên cả `Pill36` lẫn `UltraThin24`, cache không phình sau 120 lần đổi phút, fallback `HighContrast` và `ReduceTransparency`.

### 9.3 Tiêu chí Nghiệm thu (Acceptance Checklist)
- [ ] Screenshot đủ **8 style** ở cả **`Pill 36`** và **`UltraThin 24`**, tỉ lệ **100% DPI** (chụp cả hai chế độ **`Thủy tinh`** và **`Khối`**).
- [ ] Screenshot bảng **`Phông chữ & Màu`** trong *Nhạc & Đồng hồ* (bao gồm trạng thái chọn `Rails` khóa slider, mở popover màu tùy ý, và chuyển preview `36 | 24`).
- [ ] Đổi phút (và đổi giây khi bật `ShowClockSeconds`) từ `11:11` → `08:08` không làm giật chiều rộng pill lẫn nhảy vị trí chữ số ở cả 8 style.
- [ ] Kiểm tra tương phản đọc được trên cả `Obsidian`, `MidnightGlass`, `AdaptiveTint` và `LiquidGlass` (nền sáng).
- [ ] Điều hướng bàn phím + Narrator đọc đúng tên tiếng Việt từng style.
- [ ] Build Release **0 warning**, toàn bộ tests cũ + tests mới đều pass.
- [ ] Báo cáo đo `Private WS` / `Private Bytes` / `CPU idle` bằng `scripts/measure-footprint.ps1` trước và sau.
- [ ] Đầy đủ file license OFL/Apache của 7 họ font trong repo, `THIRD_PARTY_NOTICES.md`, và mục *Giới thiệu & Cập nhật* trong app.
- [ ] Bản phát hành đóng gói sẵn qua `scripts/build-release.ps1` (`Setup.exe`, portable `.zip`, `SHA256SUMS.txt`).

---

## 10. Các quyết định để lại cho bước lập kế hoạch / triển khai (Left to the Builder)
- Mã path chính xác của 11 ký tự vector `Rails` (`StreamGeometry`) trong em-box `100×140` — miễn đảm bảo cân đối thị giác, khe hở sạch ở 100% DPI và khớp tinh thần đường ray song song trong ảnh tham chiếu.
- Tinh chỉnh cuối cùng (±`0.5px` size hoặc ±`5%` alpha) sau khi chụp screenshot thực tế 100% DPI cho cả `Pill 36` và `UltraThin 24`.
- Thứ tự và chi tiết XAML nội bộ của Popover chọn màu tùy ý miễn đúng phong cách flat dark của `SettingsWindow` và điều hướng bàn phím đầy đủ.
- Kiểm tra xem nên đặt `OFL.txt`/`LICENSE-APACHE.txt` làm `Content` (copy cạnh `.exe`) hay `Resource` hiển thị trực tiếp trong trang *Giới thiệu & Cập nhật* để tiện nhất cho người dùng cuối.
