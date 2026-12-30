# Thiết kế: Giữ phím để tạm ẩn đảo (Hold-to-Hide)

- **Ngày:** 2026-12-29
- **Trạng thái:** Đã duyệt

## Mục đích & lý do
Khi thanh đảo che tab trình duyệt, thanh công cụ hoặc nút bấm phía trên cùng màn hình, người dùng chỉ cần giữ một phím để đảo ẩn hoàn toàn và xuyên chuột, bấm thoải mái nội dung phía dưới rồi thả phím cho đảo hiện lại — không cần tắt đảo hay bật Game Mode.

## Mục tiêu
- Giữ phím **`Z`** (mặc định) khi chuột ở trên hoặc sát vùng đảo (`+36 DIP`) → đảo xuyên chuột ngay lập tức và mờ mượt về **0%** (ẩn hẳn cả vỏ đảo, vệ tinh và nền kính `LiquidGlass`).
- Thả phím → đảo hiện mượt trở lại.
- Có tùy chọn bật/tắt và chọn phím giữ trong **Cài đặt → Chung** (gồm các lựa chọn an toàn: `Z` mặc định, `Alt trái`, `Ctrl trái`, `Shift trái`, `CapsLock`).

## Không làm (Non-goals)
- Không thay thế Game Mode hay tự ẩn khi toàn màn hình.
- Không hỗ trợ gán tổ hợp phím tự do hoặc phím hệ thống dễ gây lỗi (như `Win`, `Esc`, `Space`).
- Không kích hoạt khi chuột đang ở giữa màn hình để tránh cản trở việc gõ chữ hàng ngày.

## Điều tuyệt đối tránh (Anti-goals)
- Phá bộ gõ tiếng Việt (UniKey/EVKey Telex phím `z`), `Ctrl+Z` hoàn tác, hoặc spam `zzzzzz` vào ô nhập liệu.
- Xóa toast đang hiển thị, hủy bộ đếm giờ, hoặc ngắt quay màn hình khi chỉ tạm ẩn đảo.
- Bị "kẹt ẩn" vĩnh viễn nếu Windows làm mất sự kiện thả phím (ví dụ khi hộp thoại UAC hiện lên).

## Ràng buộc kỹ thuật
- Phải hoạt động mượt trên cả theme thường lẫn `LiquidGlass` (không `Pause`/`Resume` DirectComposition mỗi lần bấm/thả).
- Không gắn hook bàn phím toàn thời gian khi chuột không ở gần vùng đảo.

## Các phương án đã cân nhắc
- **Phương án A — Hook theo vùng đảo (On-Demand) + Ẩn mềm xuyên chuột *(Đã chọn)*:** Chỉ gắn `WH_KEYBOARD_LL` khi chuột vào vùng đảo (`+36 DIP`) và gỡ ngay khi chuột rời đi (trừ khi đang giữ phím); xuyên chuột tức thì qua `WM_NCHITTEST` (`HTTRANSPARENT`) và fade `RootGrid.Opacity` cùng hệ số độ mờ `LiquidGlass` về `0%`. Chọn vì an toàn tối đa cho bộ gõ tiếng Việt/game và chuyển cảnh mượt nhất.
- **Phương án B — Hook bàn phím toàn thời gian + Ẩn mềm:** Phản hồi ngay cả trước khi chuột tới vùng đảo với phím bổ trợ, nhưng phải treo hook toàn cục suốt thời gian app chạy nên tăng rủi ro xung đột với bộ gõ/game.
- **Phương án C — Hook theo vùng + Ẩn cứng (`Visibility.Hidden`):** Đơn giản hơn nhưng mất hiệu ứng mượt và dễ nháy khung hình khi bật/tắt lại `LiquidGlass`.

## Hành vi đã chốt & mặc định kỹ thuật
- **Điều kiện kích hoạt:** Tính năng đang bật, đảo không ở trạng thái `Hidden` (Game Mode / Fullscreen), người dùng không đang gõ chữ trong ô nhập liệu bên trong đảo, và không có phím bổ trợ xung đột (với `Z` / `CapsLock`: không giữ `Ctrl/Alt/Shift/Win`; với `LeftAlt` / `LeftCtrl` / `LeftShift`: không giữ thêm phím bổ trợ khác).
- **Chặn phím:** Chặn `WM_KEYDOWN`/`WM_KEYUP` cho `Z` (không spam `zzzz`) và `CapsLock` (không đổi trạng thái chữ HOA); bỏ qua sự kiện injected (`LLKHF_INJECTED`, `LLKHF_LOWER_IL_INJECTED`) để không ảnh hưởng bộ gõ tiếng Việt; riêng nhóm phím bổ trợ chỉ lắng nghe mà không nuốt phím để không lệch trạng thái phím của Windows.
- **Xử lý khi đang ẩn:** Chặn mở rộng hover và đóng popover pin nếu đang mở; trong `OnPointerTick` (25ms) luôn đối chiếu `GetAsyncKeyState` để tự nhả nếu mất `WM_KEYUP`. Khi thả phím vẫn gọi `SuppressHoverUntilExit()` để tránh bật bung đảo ngay khi chuột đang nằm trên tab vừa bấm.
- **Tốc độ hiệu ứng:** Lò xo nhanh `"PeekHideOpacity"` (`stiffness: 900.0`, `damping: 60.0`), snap ngay khi bật Giảm chuyển động.
