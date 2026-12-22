# FloatingIsland — Đặc Tả Ngôn Ngữ Dynamic Island Hợp Nhất (Hướng 2)

- **Tên tài liệu:** Dynamic Island Unified Design Language (Hướng 2)
- **Ngày lập:** 2026-12-22
- **Liên quan:** [2026-12-22-ui-ux-overhaul-design.md](2026-12-22-ui-ux-overhaul-design.md)
- **Nền tảng:** Windows 10 (1903+) / Windows 11 — **C# + WPF (.NET 8)**
- **Phạm vi:** Chuẩn hoá ngôn ngữ thị giác, kích thước, chuyển động lò xo, typography, hitbox và hợp nhất `IncomingPopupWindow` vào **Fixed-Canvas `NotchWindow` (`700 × 460 DIP`)**. Không sửa đổi giao thức hay backend cục bộ.

---

## 1. Mục tiêu & Lý do (Intent & Why)

Người dùng đã chốt **Hướng 2 — Dynamic Island Hợp nhất**: áp dụng hệ ngôn ngữ thiết kế Dynamic Island (Apple) nhất quán, sắc nét và đồng tâm quang học lên toàn bộ đảo FloatingIsland, **giữ trọn 100% chức năng** đang hoạt động ổn định:
- 2 hình thái vỏ (`Notch` tai lõm sát đỉnh và `Pill` viên thuốc nổi).
- Game Mode thủ công & tự động theo exclusive fullscreen, cùng `AutoSlim` / `AlwaysFullPill` / `MakeRoom`.
- Media + Synced Lyrics + sóng nhạc thích ứng màu bìa album.
- AI Agent hooks/watchers (Antigravity & Codex).
- Clipboard History, Notes, File Tray, LocalSend LAN (kéo-thả thẳng tới nhiều thiết bị).
- Luồng nhận file & văn bản đến (`IncomingApproval`: duyệt / từ chối, preview text 3 dòng, tiến trình tải, mở file / mở thư mục, tự copy văn bản).

Đây là đặc tả suy ra theo ngôn ngữ Apple và tỉ lệ Dynamic Island trên nền Windows/WPF, không phải thông số chính thức Apple công bố cho Windows.

---

## 2. Phạm vi: Goals, Non-Goals & Anti-Goals

### Goals (Mục tiêu bắt buộc)
1. **Một khung đen duy nhất biến hình (`NotchWindow`):** Gộp `IncomingPopupWindow` vào trạng thái mới `NotchVisualState.IncomingApproval`, xoá hoàn toàn cảm giác hai cửa sổ đen rời nhau.
2. **3 mốc chiều cao pill chuẩn:** `24 DIP` (`UltraThinStrip`), `36 DIP` (`Clock` / `Media` / `TransientToast` / `AgentWorking`), `44 DIP` (`ActiveTransfer` 2 dòng có thanh tiến trình). Bo góc pill luôn bằng đúng nửa chiều cao (`12 / 18 / 22`).
3. **Chiều ngang pill đo động từ nội dung thực:** `contentWidth + 32` (đệm ngang tối thiểu `16 DIP` mỗi bên), kẹp trong khoảng `[min, max]` của từng trạng thái; nội dung quá dài cắt bằng `…`.
4. **Panel mở đồng tâm chuẩn Apple:** `outerRadius = 28`, `padding = 16`, `innerCardRadius = 12` (thỏa `12 + 16 = 28`). Chiều ngang thống nhất `620 DIP`, chiều cao linh hoạt theo từng tab (`232–328 DIP`) để không thừa khoảng trống ở tab ít nội dung.
5. **`DropToSend` thích ứng số máy LAN:** `360 × 120` gồm đúng 2 ô viền đứt cạnh nhau khi có `0–1` thiết bị online; tự mở rộng ngang gọn (`h = 136`, tối đa 4 ô/hàng) khi có `2+` thiết bị online để giữ thao tác thả thẳng 1 bước vào đúng thiết bị đích.
6. **Vật lý lò xo `ζ ≈ 0.82` & Morph-first 60%:** Chỉnh `SpringScalar` đạt `dampingRatio ≈ 0.82` (~420ms, overshoot nhẹ `4–6px`). Khi chuyển trạng thái hoặc chuyển mode trong pill, khung biến hình trước và nội dung mới chỉ fade-in khi khung đạt `~60%` kích thước đích. Chữ tuyệt đối không bị kéo giãn hoặc scale.
7. **Chuẩn chữ & số học:** Font **Inter** chỉ dùng weight `400 / 500 / 600` (không dùng Light ở cỡ nhỏ), bật `tabular-nums` cho giờ, phần trăm, thời lượng. Chữ chính `13–15` Medium/Semibold trắng `95%` (`#F2FFFFFF`), chữ phụ `11–12` Regular trắng `60%` (`#99FFFFFF`). Có quy trình kiểm tra dấu tiếng Việt chồng ở cỡ `11–13` và phương án chuyển sang `Be Vietnam Pro` nếu render xấu.
8. **Viền, bóng & màu nhấn tiết chế:** Viền hairline `1px` trắng `8%` (`#14FFFFFF`) quanh khung đen (không viền màu), bóng đổ mềm 1 lớp tách riêng khỏi text (`ShadowLayer`), mỗi trạng thái tối đa 1 màu nhấn (phần còn lại trắng và xám).
9. **Thanh tab pill giữ cố định icon:** Thanh tab cao `36` bo `18`; **mọi tab** (kể cả `Now`, bỏ `HideIconWhenActive`) giữ nguyên vị trí icon; chỉ tab đang chọn hoặc hover mới bung nhãn bằng fade + trượt nhẹ `6px`. Nền tab đang chọn sáng rõ hơn nền tab hover.
10. **Tuỳ chọn đồng hồ kèm ngày:** Thêm `ShowClockDateOnPill` trong Settings (`132 × 36` rảnh / `196 × 36` kèm ngày).

### Non-Goals (Không làm trong đợt này)
- Không thay đổi backend cục bộ: `LocalSendServer`, `LocalSendClient`, `LocalSendDiscoveryService`, `PeerRegistry`, `FileTrayStore`, `NamedPipeHookServer`, `CodexSessionWatcher`, `ClipboardHistoryStore`, `NotesStore`, `TelegramNotifier`, `WasapiSpectrumService`, `SyncedLyricsService`.
- Không thêm Light theme, Liquid Glass/Acrylic blur vibrancy, hoặc hệ skin nhiều màu.
- Không triển khai tính năng chụp/quay màn hình Chặng 3 (`Screenshot` / `Record` giữ preview card đồng bộ style mới).

### Anti-Goals (Lỗi tuyệt đối tránh)
- Không thay đổi `Window.Width` / `Window.Height` hoặc gọi `SetWindowPos` trong callback animation.
- Không dùng `ScaleTransform` làm co/mờ chữ trên `FullPillView`.
- Không gắn `DropShadowEffect` lên container chứa chữ (làm hỏng ClearType).
- Không giữ dải hit-test `220 × 3` khi đang ở trạng thái `Hidden` (Game Mode hoặc exclusive fullscreen) để tránh cướp chuột / giật focus game.
- Không mở rộng hitbox gây chồng lấn giữa các nút đặt sát nhau.

---

## 3. Ràng buộc kỹ thuật (Constraints)

1. **Tương thích ngược `settings.json`:**
   - Giữ property `IslandScale` trong `AppSettings` để đọc được file cấu hình cũ không lỗi.
   - Khoá render pill ở tỉ lệ 100% đúng 3 mốc `24 / 36 / 44` và bỏ `FullPillScaleTransform` cùng thanh trượt `IslandScale` khỏi `SettingsWindow` (đã duyệt).
2. **Tương thích ngược hợp đồng kiểm thử:**
   - Tham số mới `bool HasIncomingApproval = false` trên `NotchEnvironmentSnapshot` có giá trị mặc định để toàn bộ test cũ trong `NotchStateMachineTests` và `OuterPillModeResolverTests` tiếp tục hợp lệ.
3. **Sức chứa Fixed-Canvas `700 × 460 DIP`:**
   - Trạng thái lớn nhất `620 × 328` cộng `topOffset = 8` và overshoot `6px` vẫn dư lề ngang mỗi bên `~40 DIP` và lề dưới `~124 DIP` — đủ cho bóng đổ mềm 1 lớp mà không cần tăng kích thước HWND.
4. **Đa màn hình & DPI `100%–200%`:**
   - `PillWidthMeasurer` phải truyền đúng `PixelsPerDip` của màn hình đang neo đảo khi gọi `FormattedText`, và tính lại khi `DisplaySettingsChanged` hoặc đổi màn hình.

---

## 4. Các hướng tiếp cận đã cân nhắc (Approaches)

| Hướng | Mô tả | Đánh đổi | Kết luận |
| :--- | :--- | :--- | :--- |
| **Hướng 1 — Nâng cấp vỏ & chuyển động trên khung cũ** | Giữ `IncomingPopupWindow` là cửa sổ rời, giữ nguyên layout `DropToSend` (`484px`); chỉ áp mốc chiều cao pill, typography, hairline 8%, lò xo 0.82 và hover 6px. | Rủi ro thấp, sửa nhanh nhưng khi có file đến vẫn là 2 khung đen tách rời, chưa đạt cảm giác "một thực thể duy nhất biến hình". | Không chọn |
| **Hướng 2 — Dynamic Island Hợp nhất, giữ trọn 100% tính năng *(Đã chọn)*** | Gộp `IncomingPopupWindow` vào `NotchWindow` (`IncomingApproval`), sửa góc bo đồng tâm `28 / 16 / 12`, `DropToSend` thích ứng `0–1` vs `2+` peer LAN, giữ 2 dáng Notch/Pill, chuẩn `24/36/44` + đo rộng động + lò xo `0.82` + fade 60%. | Chạm vào state machine, `NotchWindow`, `Styles`, `ExpandingNavTabButton`, `SettingsWindow` và xoá `IncomingPopupWindow`; đổi lại đạt chuẩn thẩm mỹ Apple và giữ trọn mọi chức năng. | **Đã chọn** |
| **Hướng 3 — Dynamic Island tối giản tuyệt đối** | Bỏ dáng Notch tai lõm, bỏ `IslandScale`, cố định mọi tab `640 × 330`, cố định `DropToSend` đúng 2 ô `360 × 120`. | Ít biến thể nhất, nhưng mất dáng Notch, mất thao tác thả thẳng vào từng peer LAN, và tab ít nội dung bị thừa khoảng trống. | Không chọn |

---

## 5. Đặc tả kiến trúc & thiết kế chi tiết

### 5.1. Hệ màu, viền, bóng & typography (`DesignTokens.xaml`, `Styles.xaml`)

| Token | Giá trị mới | Ghi chú |
| :--- | :--- | :--- |
| `NotchBgColor` | `#0C0C0F` | Nền đen obsidian duy nhất của đảo |
| `ShellRimColor` | `#14FFFFFF` | Viền hairline `1px` trắng `8%` (thay cho `#1AFFFFFF` ~10%) |
| `TextPrimaryColor` | `#F2FFFFFF` | Trắng `95%` (chữ chính) |
| `TextSecondaryColor` | `#99FFFFFF` | Trắng `60%` (chữ phụ, ngày, nghệ sĩ, phụ đề) |
| `DropShadowEffect` (trên `ShadowLayer`) | `BlurRadius="18" ShadowDepth="5" Direction="270" Opacity="0.38"` | Bóng mềm 1 lớp duy nhất, tách rời hoàn toàn khỏi `ContentHost` |

- **Typography:**
  - `AppFontFamily`: **Inter** (embedded `Regular 400`, `Medium 500`, `SemiBold 600`; bỏ sử dụng `Bold`/`Light` ở chữ nhỏ trong đảo).
  - Bật `Typography.NumeralAlignment="Tabular"` cho đồng hồ, phần trăm gửi/nhận, thời lượng nhạc, thời gian elapsed của AI.
  - **Cổng kiểm tra dấu tiếng Việt:** Kiểm tra trực quan các ký tự dấu chồng `Ệ`, `Ứ`, `Ẫ`, `Ộ`, `ế`, `ừ`, `ẩ`, `ộ` ở cỡ `11`, `12`, `13` trên DPI `100%`, `125%`, `150%`. Nếu nét dấu dính hoặc lệch baseline trên DirectWrite/ClearType, bổ sung asset **Be Vietnam Pro** (400/500/600) và đổi `AppFontFamily` sang `Be Vietnam Pro`.
- **Quy tắc 1 màu nhấn / trạng thái:**
  - `UltraThin` rảnh / `Clock`: chỉ trắng & xám.
  - `UltraThin` có nhạc / `Media`: palette thích ứng từ bìa album (trên `SpectrumBars`).
  - `TransientToast`: Copy dùng trắng; hoàn tất (AI xong / gửi xong) dùng xanh `#4ADE80`.
  - `AgentWorking`: tím lam `#93A3FF`.
  - `ActiveTransfer`: xanh dương `#4F7CFF`.
  - `IncomingApproval`: nút chính `Nhận` / `Copy` / `Mở file` dùng nền sáng `#F4F4F7` chữ tối `#0C0C0F`; nút phụ `Từ chối` / `Mở thư mục` dùng nền xám `#26262E` chữ trắng `95%`.

### 5.2. State Machine & Thứ tự ưu tiên (`NotchModels.cs`, `NotchStateMachine.cs`, `OuterPillModeResolver.cs`)

- **`NotchVisualState`** thêm giá trị: `IncomingApproval`.
- **`NotchEnvironmentSnapshot`** thêm tham số cuối (tương thích ngược):
  ```csharp
  bool HasIncomingApproval = false
  ```
- **Thứ tự đánh giá mới trong `NotchStateMachine.Evaluate`:**
  1. `Hidden`: `IsGameModeManual || (IsExclusiveFullscreen && HideOnExclusiveFullscreen)` — ẩn window, tắt hoàn toàn `TopDragCatchStrip.IsHitTestVisible = false`.
  2. `DropToSend`: `IsDragOverDropZone && !IsWindowMovingOrResizing`.
  3. `IncomingApproval`: `HasIncomingApproval` — **không** bị huỷ khi người dùng kéo/resize cửa sổ khác, và **không** bị hover biến thành `Expanded`. Phím `Esc` khi focus trong đảo gọi `IncomingApproval.DismissCommand` để đóng/từ chối.
  4. `IsWindowMovingOrResizing` → trả về `restingState`.
  5. `Expanded`: `IsPinnedOpen || IsPointerInsideNotch || (trong collapseDelay 300ms)`.
  6. `FullPill`: `HasInterruptiveToast || HasTransientToast`.
  7. `restingState`: `AutoHidden` (`MakeRoom`), `UltraThinStrip` (`AutoSlim`), hoặc `FullPill` (`AlwaysFullPill` / khi không có cửa sổ maximize).

- **`OuterPillModeResolver`** giữ nguyên thứ tự ưu tiên đang chạy đúng (và khớp test hiện có):
  ```
  TransientToast > Media > AgentWorking > ActiveTransfer > Clock
  ```
  - Thời lượng `TransientToast` mặc định nâng từ `1.8s` (và `2.0s` cho AI done) lên **`2.5s`** (`TimeSpan.FromMilliseconds(2500)`).
  - Khi toast hết hạn, `NotchViewModel.EvaluateState()` hạ `HasActiveToast = false`, `OuterPillModeResolver` tự trả về trạng thái hoạt động ngay bên dưới (ví dụ nhạc vẫn phát thì quay lại `Media`, không về `Clock`), chuyển bằng cùng một lò xo.

### 5.3. Bảng kích thước & bố cục từng trạng thái (`NotchWindow.xaml/.cs`)

| Trạng thái / Mode | Kích thước (`W × H` DIP) | Bo góc / Ear | Bố cục & quy tắc |
| :--- | :--- | :--- | :--- |
| **`Hidden`** | `0 × 0` (ẩn window) | — | Game mode / Exclusive fullscreen. Tắt `TopDragCatchStrip`. |
| **`AutoHidden`** | `h = 0`, `opacity = 0` | `r = 6`, `ear = 0` | Chế độ `MakeRoom`. Giữ dải kéo-thả vô hình `220 × 3` ở đỉnh giữa. |
| **`UltraThinStrip` — rảnh** | `96–132 × 24` *(chuẩn `96 × 24`)* | `r = 12`, `ear = 6` (Notch) | Giờ `11px Medium` căn giữa, `tabular-nums`, **không chấm trạng thái**. Mở rộng tối đa `132` nếu bật giây/12h AM-PM. |
| **`UltraThinStrip` — có nhạc** | `120 × 24` | `r = 12`, `ear = 6` (Notch) | `SpectrumBars` 4 cột (`24 × 12`) căn giữa, màu lấy từ bìa album, **không chấm trạng thái**. |
| **`FullPill` — Clock** | `132–168 × 36` *(chuẩn `132 × 36`)* | `r = 18`, `ear = 8` | Giờ `15px Medium` trắng `95%` căn giữa, không chấm xanh, không icon, dấu `:` không nhấp nháy. |
| **`FullPill` — Clock + Ngày** | `196–240 × 36` *(chuẩn `196 × 36`)* | `r = 18`, `ear = 8` | Bật khi `ShowClockDateOnPill = true`. Ngày `12px Regular` trắng `60%` trái, cách `10px`, giờ `15px Medium` trắng `95%` phải. |
| **`FullPill` — Media** | `264–320 × 36` | `r = 18`, `ear = 8` | Bìa `24 × 24` bo `6` trái, tên bài `13px Semibold` cắt `…`, nghệ sĩ `12px Regular` trắng `60%` cắt `…`, spectrum `24 × 14` phải màu bìa album. |
| **`FullPill` — Toast** | `200–340 × 36` | `r = 18`, `ear = 8` | Vòng tròn `20 × 20` chứa icon trái, tiêu đề `13px Semibold`, phụ đề `12px Regular` trắng `60%` cắt `…`. Tự thu sau `2.5s`. |
| **`FullPill` — AI Working** | `168–220 × 36` | `r = 18`, `ear = 8` | Icon sparkles `14 × 14`, chữ `AI` `13px Semibold`, badge pill nhỏ bên phải (`Working`). |
| **`FullPill` — ActiveTransfer** | `220–300 × 44` | `r = 22`, `ear = 9` | **2 dòng:** Dòng trên icon gửi `13 × 13` + nhãn ngắn + phần trăm `tabular-nums`; dòng dưới thanh tiến trình cao `4px` bo tròn đầy đủ (`r = 2`). |
| **`DropToSend` (0–1 peer)** | `360 × 120` | `r = 24`, padding `12`, ô bo `12` | 2 ô viền đứt cạnh nhau: **Khay file** và **LocalSend** (hoặc tên máy nếu có đúng 1 máy online). Icon `24 × 24`, nhãn `12px Medium`. Khi `0` máy online mà thả file vào ô `LocalSend`: tự lưu tạm vào `FileTray` và thu về `FullPill` hiện `TransientToast` (`2.5s`: *"Chưa có thiết bị LAN · đã giữ ở Khay file"*) thay vì mở đè `Expanded` (vì `Expanded` ẩn toast của `FullPill`). |
| **`DropToSend` (2+ peers)** | `W ≤ 620 × 136` *(>4 ô: 2 hàng `h = 244`)* | `r = 24`, padding `12`, ô bo `12` | Giữ thao tác thả thẳng 1 bước vào đúng thiết bị LAN. Ô đang kéo qua sáng viền (`DashedHoverBrush`) và nền nhẹ. |
| **`IncomingApproval` — chờ file** | `380 × 96` | `r = 24`, padding `14` | Tên file `14px Semibold` cắt `…`, nguồn gửi + dung lượng `12px Regular` trắng `60%`, 2 nút cao `32` bo `16` cách `8px` (`Từ chối` phụ / `Nhận` chính sáng). |
| **`IncomingApproval` — chờ text** | `380 × 156` | `r = 24`, padding `14`, preview bo `10` | Tiêu đề + nguồn, khung preview tối đa 3 dòng (`12px`), 2 nút `Từ chối` / `Copy` cao `32` bo `16`. |
| **`IncomingApproval` — đang nhận** | `380 × 96` | `r = 24`, padding `14` | Tên file `14px Semibold` + phần trăm `tabular-nums` + thanh tiến trình cao `4px` bo tròn đầy đủ (`r = 2`). |
| **`IncomingApproval` — xong file** | `380 × 96` | `r = 24`, padding `14` | Tên file đã lưu + nút đóng nhỏ `×` góc phải + 2 nút `Mở thư mục` (phụ) và `Mở file` (chính sáng) cao `32` bo `16`. Tự thu sau `8s` nếu người dùng không bấm (tạm dừng timer khi đang hover) để tránh treo cả đảo ở `IncomingApproval`. |
| **`Expanded`** | `620 × H` *(theo tab)* | `r = 28`, padding `16`, thẻ bo `12` | Thanh tab pill cao `36` bo `18` trên cùng; chiều cao theo tab: `Now` có nhạc `276`, `Now` rảnh `248`, `Clipboard` `316`, `FileTray` `304`, `Notes` `316`, `LocalSend` `328`, `Screenshot`/`Record` `232`. |

> **Lưu ý hợp nhất `IncomingApproval`:**
> - Khi nhận **văn bản** xong (`IsTextCopied`), VM tự copy vào Clipboard, kích hoạt `TransientToast` (`Đã copy`, `2.5s`) rồi đóng `IncomingApproval` để đảo thu mượt về trạng thái trước đó (vd: đang nghe nhạc thì về pill nhạc).
> - **Chống bật nhầm `Expanded` sau khi đóng `IncomingApproval` (quyết định kỹ thuật):** Khi người dùng bấm `Từ chối`, `Mở file`, `Mở thư mục`, `×`, hoặc `Esc` trong lúc con trỏ đang nằm trên đảo, `NotchWindow` đặt cờ `_suppressHoverUntilExit = true` (bỏ qua `IsPointerInsideNotch` cho đến khi chuột rời hẳn vùng đảo + `6 DIP` rồi quay lại). Nhờ đó đảo luôn thu mượt về `restingState` thay vì bật ngay sang panel `620px` dưới tay người dùng.
> - Loại bỏ cửa sổ `IncomingPopupWindow.xaml/.cs` và các hook `LayoutPositionUpdated` chỉ phục vụ neo popup; gắn `IncomingPopupViewModel` làm `NotchViewModel.IncomingApproval` (giữ tên class hoặc đổi nhẹ trong giai đoạn implement).
> - Khi `IncomingApproval` đang hiển thị, gọi `NotchWindow` tự đảm bảo `Topmost` và không lấy focus của ứng dụng đang gõ (`ShowActivated="False"`).

### 5.4. Thanh tab pill (`ExpandingNavTabButton.cs`, `NotchWindow.xaml`)

- Container capsule trái: `Height="36"`, `CornerRadius="18"`, `Padding="4"`.
- Tab nút con: `Height="28"`, `CornerRadius="14"`, **giữ nguyên vị trí icon cho mọi tab** (xoá property `HideIconWhenActive` đang bật trên `BtnNow`).
- Nền tab phân cấp rõ:
  - Không chọn, không hover: `Transparent`.
  - Hover: `#202029` (nhẹ).
  - Đang chọn (`IsActive`): `#383844` (sáng rõ hơn hover).
- Hoạt ảnh nhãn khi `IsActive` hoặc `IsMouseOver`: mở rộng `Width` + fade `Opacity` + `TranslateTransform.X: -6 → 0` (`180ms EaseOut`), icon không bị xô lệch.

### 5.5. Đo chiều rộng động & Vật lý lò xo (`SpringScalar`, `SpringAnimator`, `NotchWindow`)

- **`PillWidthMeasurer`** (helper mới trong `FloatingIsland.App`):
  - Dùng `FormattedText` với `Typeface` của **Inter** (đúng `FontWeight`), `emSize` đúng cỡ chữ, và `VisualTreeHelper.GetDpi(window).PixelsPerDip`.
  - Công thức tổng quát: `width = Math.Clamp(leadingWidth + contentTextWidth + trailingWidth + totalGaps + 32.0, minW, maxW)`.
  - `32.0` là tổng đệm ngang (`16 DIP` trái + `16 DIP` phải).
- **Thông số lò xo `SpringScalar` (giảm chấn `ζ ≈ 0.82`, tổng `~420ms`):**
  - Với phương trình `a = k*(target - x) - c*v` (`mass = 1`):
    - **`Stiffness = 280.0`, `Damping = 27.4`** → $\zeta = c / (2\sqrt{k}) = 27.4 / (2 \times 16.733) \approx 0.819$.
    - Overshoot lý thuyết của bước đơn vị: $e^{-\pi \zeta / \sqrt{1 - \zeta^2}} \approx 1.1\%$ (tương đương ~`3–5px` trên bước nhảy `300–450px`; nếu kiểm thử thực tế thấy ít hơn `4px` có thể tinh chỉnh `Damping` về `25.5` — $\zeta \approx 0.76$, vẫn trong khoảng cảm giác mềm mượt Apple).
    - Tần số ổn định `~400–440ms`.
- **Morph-first Content Reveal (ngưỡng `60%`):**
  - Mỗi khi đổi đích `(targetW, targetH)` do chuyển `VisualState` hoặc đổi `OuterPillMode`, ghi lại `(_morphStartW, _morphStartH)` và ẩn nội dung mới (`Opacity = 0`) nếu biên độ thay đổi đáng kể (`max(|ΔW|, |ΔH|) >= 12 DIP`).
  - Trong tick render của `SpringAnimator`, tính tiến độ chuẩn hoá:
    $$p = \mathrm{clamp}\left(\max\left(\frac{|W - W_0|}{\max(1, |W_t - W_0|)},\ \frac{|H - H_0|}{\max(1, |H_t - H_0|)}\right),\ 0,\ 1\right)$$
  - Khi `p >= 0.60`, bắt đầu fade-in nội dung mới (`~140ms`) để chữ xuất hiện khi khung đã gần thành hình và **không bao giờ bị kéo giãn**.
  - Các mode bên trong `FullPillView` (Media / Toast / AI / Transfer / Clock) được đặt opacity riêng theo active mode để fade-in đúng ngưỡng `60%` thay vì bật/tắt `Visibility` cứng tức thì.

### 5.6. Vùng bấm & vùng hover (`IslandPointerTracker.cs`, `Styles.xaml`)

- **Hover mở đảo (`IslandPointerTracker`):**
  - `FullPill` / `UltraThinStrip`: mở rộng **`6.0 DIP`** mỗi phía (trái, phải, dưới), cạnh trên khoá tại `Y = 0` (thay cho `4.0 DIP` hiện tại).
  - `Expanded` / `DropToSend` / `IncomingApproval`: giữ đệm chống rơi chuột **`14.0 DIP`** mỗi phía, cạnh trên khoá tại `Y = 0`.
  - Khi `IncomingApproval` vừa đóng (bằng nút bấm hoặc `Esc`), bỏ qua hover-to-`Expanded` cho đến khi chuột rời hẳn khỏi vùng đảo rồi đi vào lại (xem Mục 5.3).
- **Hitbox nút (`32px` vẽ / `38–40px` vùng bấm):**
  - Các nút hành động chính (`Nhận`, `Từ chối`, `Copy`, `Mở file`, `Mở thư mục`, media transport) vẽ cao tối thiểu `32 DIP` (`CornerRadius = 16`).
  - Bọc vùng bấm mở rộng bằng `Border` trong suốt `MinHeight="38–40"` tại nơi thoáng, **bảo đảm khoảng cách giữa 2 nút liền kề ≥ `8 DIP`** để không chồng hitbox.
  - Trên thanh tab capsule `36px`, giữ nút con cao `28px` + padding trên/dưới `4px` để khớp khít khung `36px` mà không chồng lấn.

### 5.7. Cài đặt (`AppSettings`, `SettingsViewModel`, `SettingsWindow`)

- Thêm vào `AppSettings`:
  ```csharp
  public bool ShowClockDateOnPill { get; set; } = false;
  ```
- Thêm toggle **"Hiện ngày cạnh giờ"** trong mục `Dynamic Island` của `SettingsWindow` (nhóm Đồng hồ).
- Cập nhật khung **Live Preview** ở đầu mục `Dynamic Island` cho đúng tỉ lệ mới (`h = 36`, `r = 18`, viền `#14FFFFFF`, bìa `24 × 24` bo `6`, spectrum `24 × 14`, chữ Inter `13 Semibold` / `12 Regular`).
- Giữ `IslandScale` trong `AppSettings` để đọc được `settings.json` cũ, và bỏ slider `IslandScale` khỏi `SettingsWindow` vì chiều cao pill đã khoá chuẩn `24 / 36 / 44` để chữ không bị mờ/co.

---

## 6. Phần để lại cho bước lập kế hoạch & triển khai (Left to Builder)

- Cách tổ chức class/namespace cho `PillWidthMeasurer` và việc có giữ hay đổi tên `IncomingPopupViewModel`.
- Tinh chỉnh chi tiết padding/spacing bên trong từng `TabView` (`NowTabView`, `ClipboardTabView`, `FileTrayTabView`, `NotesTabView`, `LocalSendTabView`) để đồng bộ `padding 16` và `innerCardRadius 12` trong bề ngang `620 DIP`.
- Danh sách unit test cần cập nhật/bổ sung:
  - `NotchStateMachineTests`: thêm case cho `IncomingApproval` (ưu tiên trên `IsWindowMovingOrResizing` và `Expanded`, bị `Hidden` / `DropToSend` ghi đè).
  - `IslandPointerTrackerTests`: cập nhật vùng hover `6.0 DIP` cho pill/ultra-thin và `IncomingApproval` dùng keep-open `14.0 DIP`.
  - `SpringScalarTests`: kiểm chứng `Stiffness = 280`, `Damping = 27.4` settle `~420ms` và overshoot nhẹ trong giới hạn mong muốn.
  - `OuterPillModeResolverTests`: xác nhận giữ nguyên thứ tự `TransientToast > Media > AgentWorking > ActiveTransfer > Clock`.
  - `SettingsStoreTests`: kiểm chứng đọc/ghi `ShowClockDateOnPill` và tương thích ngược JSON cũ thiếu field này / còn `IslandScale`.
- Kịch bản kiểm tra trực quan dấu tiếng Việt chồng (`Ệ`, `Ứ`, `Ẫ`, `Ộ`) ở 11–13px trước khi quyết định có cần đóng gói `Be Vietnam Pro` hay không.
