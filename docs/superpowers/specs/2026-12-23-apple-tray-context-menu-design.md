# Apple-Style Tray Context Menu Design

Date: 2026-12-23
Status: Approved

## Intent & Why
The system tray right-click menu looked cluttered and misaligned compared to Apple/macOS standards:
1. Only the checkable `Chế độ Game (Ẩn hoàn toàn)` item reserved a `24px` left checkmark column, pushing its label right and breaking vertical text alignment across the menu.
2. There was no custom `MenuItem.SeparatorStyleKey` style, so WPF rendered the bright, indented default Windows separator.
3. The outer frame and inner hover highlight both used `CornerRadius="12"` instead of concentric radii.
4. Quick controls, app/system actions, and the exit action lacked clear grouping, hierarchy, and subtle destructive styling.

## Approaches Considered
- **Hướng 1 — macOS Context Menu tinh gọn (Chosen):** Keep the lightweight shared WPF `ContextMenu` with a single shared icon column, trailing checkmark/badge/chevron indicators, styled `Separator` hairlines, concentric radii, and subtle destructive styling. Fast, clean, and immediately improves every `ContextMenu` in the app (tray, Clipboard, File Tray, LocalSend).
- **Hướng 2 — macOS Menu Bar Popover (Rejected):** Build a separate custom popover window with an app/version header and a toggle switch for Game Mode. More visual weight and diverges from the app's shared `ContextMenu` styling.

## Visual & Structural Specification
- **Surface:** `Background="#F517171D"`, `BorderBrush="#24FFFFFF"`, `BorderThickness="1"`, `CornerRadius="11"`, `Padding="5"`, `MinWidth="192"` (tray menu `MinWidth="220"`), `HasDropShadow="False"`.
- **Drop shadow:** Transparent outer `<Grid Margin="10,6,10,14" Background="Transparent">` so `DropShadowEffect` (`BlurRadius="20"`, `ShadowDepth="6"`, `Direction="270"`, `Opacity="0.48"`, `Color="#000000"`) never clips at popup edges.
- **Row geometry:** Concentric `CornerRadius="6"` (`6 + 5 = 11`), `Padding="9,6"`, `Margin="0,1"`, `FontSize="12"`.
- **Shared left icon column:** `Grid.IsSharedSizeScope="True"` with `SharedSizeGroup="MenuIconCol"` (`14×14` Lucide icon in `#A6FFFFFF`, `#FFFFFF` on hover/checked). Automatically collapses to `0` for menus that do not set icons.
- **Trailing status column:**
  - `HasBadgeDot` (`6×6` `AccentPrimaryBrush` dot) for available updates.
  - `CheckMark` (`12×12` `IconCheck` in `AccentPrimaryBrush`) for checked `IsCheckable` items.
  - `SubmenuArrow` (`11×11` `IconChevronRight`) for `SubmenuHeader` items, with a matching dark rounded `PART_Popup`.
- **Separator (`MenuItem.SeparatorStyleKey`):** `1px` `#18FFFFFF`, `Margin="8,4"`, non-focusable.
- **Destructive items (`MenuItemAssist.IsDestructive`):** Foreground and icon in `DangerFgBrush`; hover background in `DangerBgBrush`.
- **Tray menu groups (3 groups separated by `Separator`):**
  1. `Mở / Thu gọn Notch` (`IconPanelTop`), `Chế độ Game` (`IconEyeOff`, checkable, tooltip: `"Ẩn hoàn toàn Notch khi chơi game hoặc trình chiếu"`).
  2. `Cài đặt…` (`IconSettings`), `Kiểm tra cập nhật` / `Có bản mới v{version}` (`IconRefresh`, trailing blue dot when an update is available).
  3. `Thoát FloatingIsland` (`IconLogOut`, destructive).
- **Clipboard sync:** Apply `MenuItemAssist.IsDestructive="True"` to `Xóa thư mục` and `Xóa mục`.

## Non-Goals
- Do not replace `ContextMenu` with a separate popover `Window`.
- Do not change tray click/right-click handling, events, or Game Mode persistence logic.
- Do not store visual metadata in `MenuItem.Tag` (domain objects already use `Tag`).
