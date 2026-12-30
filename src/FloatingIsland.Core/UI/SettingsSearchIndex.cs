using System.Globalization;
using System.Text;

namespace FloatingIsland.Core.UI;

public sealed record SettingsSearchEntry(
    string Id,
    SettingsSectionId Section,
    SettingsSubPageId SubPage,
    string Title,
    string Breadcrumb,
    string Keywords);

public static class SettingsSearchIndex
{
    private sealed record IndexedEntry(
        SettingsSearchEntry Entry,
        string NormTitle,
        string NormBreadcrumb,
        string NormKeywords,
        string NormAll);

    private static readonly IReadOnlyList<SettingsSearchEntry> Entries = new List<SettingsSearchEntry>
    {
        // 1. General
        new("general.root", SettingsSectionId.General, SettingsSubPageId.None,
            "Cài đặt chung", "Cài đặt chung", "general he thong system"),
        new("general.startup", SettingsSectionId.General, SettingsSubPageId.None,
            "Khởi động cùng Windows", "Cài đặt chung", "startup autostart boot tu chay nen dang nhap"),
        new("general.gamemode", SettingsSectionId.General, SettingsSubPageId.None,
            "Chế độ chơi game", "Cài đặt chung", "game mode an hoan toan gaming"),
        new("general.fullscreen", SettingsSectionId.General, SettingsSubPageId.None,
            "Tự ẩn khi toàn màn hình", "Cài đặt chung", "fullscreen xem phim choi game khong vien"),
        new("general.holdtohide", SettingsSectionId.General, SettingsSubPageId.None,
            "Giữ phím để tạm ẩn đảo", "Cài đặt chung", "hold to hide peek click through xuyen chuot tam an dao phim z alt ctrl shift capslock"),
        new("general.remember", SettingsSectionId.General, SettingsSubPageId.None,
            "Nhớ mục cài đặt mở gần nhất", "Cài đặt chung", "state restoration luu trang khoi phuc"),
        new("general.about", SettingsSectionId.General, SettingsSubPageId.AboutUpdate,
            "Giới thiệu & Cập nhật", "Cài đặt chung › Giới thiệu & Cập nhật", "about update phien ban github release notes tu kiem tra gpl"),
        new("general.autoupdate", SettingsSectionId.General, SettingsSubPageId.AboutUpdate,
            "Tự kiểm tra cập nhật", "Cài đặt chung › Giới thiệu & Cập nhật", "auto update check release"),
        new("about.licenses", SettingsSectionId.General, SettingsSubPageId.AboutUpdate,
            "Giấy phép mã nguồn mở & Phông chữ", "Cài đặt chung › Giới thiệu & Cập nhật", "giay phep phong chu license ofl apache font google fonts third party notices"),

        // 2. Appearance
        new("appearance.root", SettingsSectionId.Appearance, SettingsSubPageId.None,
            "Giao diện & Đảo", "Giao diện & Đảo", "appearance dynamic island theme mau sac"),
        new("appearance.shape", SettingsSectionId.Appearance, SettingsSubPageId.None,
            "Hình thái vỏ", "Giao diện & Đảo", "shape pill notch vien thuoc tai tho"),
        new("appearance.theme", SettingsSectionId.Appearance, SettingsSubPageId.None,
            "Chất liệu đảo", "Giao diện & Đảo", "theme obsidian midnight glass adaptive tint liquid glass kinh long"),
        new("appearance.lg.style", SettingsSectionId.Appearance, SettingsSubPageId.None,
            "Phong cách kính", "Giao diện & Đảo", "liquid glass crystal smoky kinh long"),
        new("appearance.lg.refraction", SettingsSectionId.Appearance, SettingsSubPageId.None,
            "Độ khúc xạ", "Giao diện & Đảo", "refraction liquid glass kinh long"),
        new("appearance.lg.blur", SettingsSectionId.Appearance, SettingsSubPageId.None,
            "Độ mờ kính", "Giao diện & Đảo", "blur liquid glass kinh long"),
        new("appearance.lg.morph", SettingsSectionId.Appearance, SettingsSubPageId.None,
            "Hiệu ứng giọt nước", "Giao diện & Đảo", "morphing droplet satellite pill liquid glass"),
        new("appearance.lg.buttons", SettingsSectionId.Appearance, SettingsSubPageId.None,
            "Nút bấm kính lỏng", "Giao diện & Đảo", "liquid glass buttons glossy nut bam kinh"),
        new("appearance.displaymode", SettingsSectionId.Appearance, SettingsSubPageId.None,
            "Chế độ khi phóng to ứng dụng", "Giao diện & Đảo", "display mode dai mong luon hien tu an"),
        new("appearance.scale", SettingsSectionId.Appearance, SettingsSubPageId.None,
            "Kích thước đảo", "Giao diện & Đảo", "scale size ti le tu dong tuy chinh"),
        new("appearance.monitor", SettingsSectionId.Appearance, SettingsSubPageId.None,
            "Màn hình hiển thị", "Giao diện & Đảo", "monitor display screen win+p man hinh chinh"),
        new("appearance.spring", SettingsSectionId.Appearance, SettingsSubPageId.None,
            "Tốc độ lò xo", "Giao diện & Đảo", "animation speed spring chuyen dong mo thu gon"),

        // 3. Media & Clock
        new("media.root", SettingsSectionId.MediaClock, SettingsSubPageId.None,
            "Nhạc & Đồng hồ", "Nhạc & Đồng hồ", "media music clock am nhac dong ho"),
        new("media.spectrum", SettingsSectionId.MediaClock, SettingsSubPageId.None,
            "Hiển thị sóng nhạc", "Nhạc & Đồng hồ", "spectrum visualizer song nhac audio apple music 6 thanh"),
        new("media.lyrics.sync", SettingsSectionId.MediaClock, SettingsSubPageId.None,
            "Đồng bộ lời bài hát", "Nhạc & Đồng hồ", "lyrics lyricsplus kpoe apple music lrc.red lrclib loi bai hat"),
        new("media.lyrics.pill", SettingsSectionId.MediaClock, SettingsSubPageId.None,
            "Hiện lời bài hát trên mặt đảo", "Nhạc & Đồng hồ", "lyrics pill loi bai hat mat dao"),
        new("media.lyrics.sweep", SettingsSectionId.MediaClock, SettingsSubPageId.None,
            "Quét mềm từng chữ cho lời theo dòng", "Nhạc & Đồng hồ", "lyrics word sweep karaoke tung chu"),
        new("media.lyrics.offsets", SettingsSectionId.MediaClock, SettingsSubPageId.LyricsOffsets,
            "Tinh chỉnh độ lệch lời bài hát", "Nhạc & Đồng hồ › Tinh chỉnh độ lệch lời bài hát", "offset sync delay tre som thiet bi ung dung bai dang phat"),
        new("media.clock.24h", SettingsSectionId.MediaClock, SettingsSubPageId.None,
            "Đồng hồ 24 giờ", "Nhạc & Đồng hồ", "clock 24h time gio"),
        new("media.clock.seconds", SettingsSectionId.MediaClock, SettingsSubPageId.None,
            "Hiển thị giây trên đồng hồ", "Nhạc & Đồng hồ", "clock seconds giay"),
        new("media.clock.date", SettingsSectionId.MediaClock, SettingsSubPageId.None,
            "Hiển thị ngày cạnh giờ", "Nhạc & Đồng hồ", "clock date ngay thang"),
        new("media.clock.face", SettingsSectionId.MediaClock, SettingsSubPageId.None,
            "Phông chữ & Màu đồng hồ", "Nhạc & Đồng hồ", "phong chu mat dong ho mau dong ho clock face font rails stencil serif slab mono condensed rounded default"),
        new("media.clock.material", SettingsSectionId.MediaClock, SettingsSubPageId.None,
            "Chất liệu chữ đồng hồ (Thủy tinh / Khối)", "Nhạc & Đồng hồ", "thuy tinh khoi glass solid sac do do day shade weight material"),

        // 4. Indicators & Privacy
        new("indicators.root", SettingsSectionId.IndicatorsPrivacy, SettingsSubPageId.None,
            "Chỉ báo & Riêng tư", "Chỉ báo & Riêng tư", "indicators privacy flyouts tien ich he thong"),
        new("indicators.volume", SettingsSectionId.IndicatorsPrivacy, SettingsSubPageId.None,
            "Thanh âm lượng", "Chỉ báo & Riêng tư", "volume flyout am luong loa"),
        new("indicators.brightness", SettingsSectionId.IndicatorsPrivacy, SettingsSubPageId.None,
            "Thanh độ sáng", "Chỉ báo & Riêng tư", "brightness flyout do sang man hinh"),
        new("indicators.mic", SettingsSectionId.IndicatorsPrivacy, SettingsSubPageId.None,
            "Chỉ báo Micro", "Chỉ báo & Riêng tư", "mic microphone privacy indicator quyen rieng tu cham cam"),
        new("indicators.camera", SettingsSectionId.IndicatorsPrivacy, SettingsSubPageId.None,
            "Chỉ báo Camera", "Chỉ báo & Riêng tư", "camera webcam privacy indicator quyen rieng tu cham xanh"),
        new("indicators.mask", SettingsSectionId.IndicatorsPrivacy, SettingsSubPageId.None,
            "Che nội dung nhạy cảm mặc định", "Chỉ báo & Riêng tư", "mask sensitive preview privacy chia se man hinh"),

        // 5. Battery
        new("battery.root", SettingsSectionId.Battery, SettingsSubPageId.None,
            "Pin thiết bị", "Pin thiết bị", "battery power bluetooth 2.4ghz chuot tai nghe ban phim"),
        new("battery.enable", SettingsSectionId.Battery, SettingsSubPageId.None,
            "Theo dõi pin thiết bị", "Pin thiết bị", "battery monitor popover vong pin"),
        new("battery.laptop", SettingsSectionId.Battery, SettingsSubPageId.None,
            "Hiện pin laptop", "Pin thiết bị", "laptop battery pin may tinh"),
        new("battery.alerts", SettingsSectionId.Battery, SettingsSubPageId.None,
            "Cảnh báo pin yếu", "Pin thiết bị", "low battery alerts toast nguong warning critical"),
        new("battery.thresholds", SettingsSectionId.Battery, SettingsSubPageId.None,
            "Ngưỡng cảnh báo pin", "Pin thiết bị", "threshold warning critical tung thiet bi an xoa thiet bi 2.4ghz"),
        new("battery.advanced", SettingsSectionId.Battery, SettingsSubPageId.BatteryAdvanced,
            "Thiết bị tùy chỉnh & Chẩn đoán", "Pin thiết bị › Thiết bị tùy chỉnh & Chẩn đoán", "custom driver json external gateway named pipe hid diagnostics"),

        // 6. Capture
        new("capture.root", SettingsSectionId.Capture, SettingsSubPageId.None,
            "Quay & Chụp", "Quay & Chụp", "capture screenshot record anh video mp4"),
        new("capture.dir", SettingsSectionId.Capture, SettingsSubPageId.None,
            "Thư mục lưu ảnh & video", "Quay & Chụp", "save folder directory thu muc luu"),
        new("capture.hideisland", SettingsSectionId.Capture, SettingsSubPageId.None,
            "Ẩn đảo khỏi ảnh chụp & video quay", "Quay & Chụp", "exclude capture hide island"),
        new("capture.autosavepng", SettingsSectionId.Capture, SettingsSubPageId.None,
            "Tự lưu thêm file PNG khi chụp", "Quay & Chụp", "auto save png screenshot"),
        new("capture.video", SettingsSectionId.Capture, SettingsSubPageId.None,
            "Tốc độ khung hình (FPS) & Chất lượng MP4", "Quay & Chụp", "fps 30 60 quality video mp4"),
        new("capture.hotkeys", SettingsSectionId.Capture, SettingsSubPageId.None,
            "Phím tắt chụp & quay", "Quay & Chụp", "hotkey shortcut phim tat chup vung quay dung"),

        // 7. Clipboard
        new("clipboard.root", SettingsSectionId.Clipboard, SettingsSubPageId.None,
            "Clipboard", "Clipboard", "clipboard lich su sao chep copy"),
        new("clipboard.toast", SettingsSectionId.Clipboard, SettingsSubPageId.None,
            "Hiện thông báo \"Đã sao chép\" trên thanh đảo", "Clipboard", "copy toast notification da sao chep"),
        new("clipboard.persist", SettingsSectionId.Clipboard, SettingsSubPageId.None,
            "Lưu lịch sử Clipboard lên ổ đĩa", "Clipboard", "persist disk storage ram xoa lich su so muc dung luong"),

        // 8. LocalSend
        new("localsend.root", SettingsSectionId.LocalSend, SettingsSubPageId.None,
            "LocalSend (LAN)", "LocalSend (LAN)", "localsend lan wifi truyen tep qr firewall tuong lua"),
        new("localsend.server", SettingsSectionId.LocalSend, SettingsSubPageId.None,
            "Máy chủ nhận, Alias & Cổng LAN", "LocalSend (LAN)", "server alias port 53317 download folder thu muc luu"),
        new("localsend.privacy", SettingsSectionId.LocalSend, SettingsSubPageId.None,
            "Quyền riêng tư LocalSend", "LocalSend (LAN)", "auto accept trusted hide preview an noi dung dien thoai"),
        new("localsend.devices", SettingsSectionId.LocalSend, SettingsSubPageId.LocalSendDevices,
            "Thiết bị của tôi & Thiết bị tin cậy", "LocalSend (LAN) › Thiết bị của tôi & Thiết bị tin cậy", "my devices trusted devices chung chi fingerprint"),

        // 9. AI Agents
        new("agents.root", SettingsSectionId.AiAgents, SettingsSubPageId.None,
            "AI Agents", "AI Agents", "ai agents hooks antigravity codex claude code"),
        new("agents.hooks", SettingsSectionId.AiAgents, SettingsSubPageId.None,
            "Hook chính thức (Antigravity, Codex, Claude Code)", "AI Agents", "hooks settings.json hooks.json watcher"),
        new("agents.telegram", SettingsSectionId.AiAgents, SettingsSubPageId.TelegramBot,
            "Telegram Bot (1 chiều)", "AI Agents › Telegram Bot (1 chiều)", "telegram notify chat id spam debounce thong bao tu xa")
    };

    private static readonly IReadOnlyList<IndexedEntry> Indexed = Entries
        .Select(e =>
        {
            var nt = NormalizeVietnamese(e.Title);
            var nb = NormalizeVietnamese(e.Breadcrumb);
            var nk = NormalizeVietnamese(e.Keywords);
            return new IndexedEntry(e, nt, nb, nk, $"{nt} {nb} {nk}");
        })
        .ToList();

    public static IReadOnlyList<SettingsSearchEntry> AllEntries => Entries;

    public static string NormalizeVietnamese(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return string.Empty;

        var decomposed = input.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        bool prevSpace = true;

        foreach (char ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
                continue;

            char mapped = ch switch
            {
                'đ' or 'Đ' => 'd',
                _ => char.ToLowerInvariant(ch)
            };

            if (char.IsWhiteSpace(mapped))
            {
                if (!prevSpace)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
            else
            {
                sb.Append(mapped);
                prevSpace = false;
            }
        }

        return sb.ToString().Trim();
    }

    public static IReadOnlyList<SettingsSearchEntry> Search(string? query)
    {
        var normalized = NormalizeVietnamese(query);
        if (string.IsNullOrEmpty(normalized))
            return Array.Empty<SettingsSearchEntry>();

        var tokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var matches = new List<(int Rank, SettingsSearchEntry Entry)>();

        foreach (var item in Indexed)
        {
            bool allMatch = true;
            for (int i = 0; i < tokens.Length; i++)
            {
                if (!item.NormAll.Contains(tokens[i], StringComparison.Ordinal))
                {
                    allMatch = false;
                    break;
                }
            }
            if (!allMatch)
                continue;

            int rank;
            if (item.NormTitle.StartsWith(normalized, StringComparison.Ordinal))
                rank = 0;
            else if (item.NormTitle.Contains(normalized, StringComparison.Ordinal))
                rank = 1;
            else if (item.NormBreadcrumb.Contains(normalized, StringComparison.Ordinal))
                rank = 2;
            else
                rank = 3;

            matches.Add((rank, item.Entry));
        }

        return matches
            .OrderBy(m => m.Rank)
            .ThenBy(m => m.Entry.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(m => m.Entry)
            .ToList();
    }
}
