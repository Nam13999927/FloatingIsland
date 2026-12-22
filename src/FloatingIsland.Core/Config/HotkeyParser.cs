namespace FloatingIsland.Core.Config;

[Flags]
public enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,
    Win = 0x0008
}

public readonly record struct ParsedHotkey(
    HotkeyModifiers Modifiers,
    uint VirtualKey,
    string NormalizedText);

public static class HotkeyParser
{
    public static bool TryParse(string? input, out ParsedHotkey parsed)
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        var parts = input.Split('+', StringSplitOptions.None);
        HotkeyModifiers modifiers = HotkeyModifiers.None;
        uint? virtualKey = null;
        string? keyDisplay = null;

        foreach (var raw in parts)
        {
            var token = raw.Trim();
            if (token.Length == 0)
                return false;

            if (TryParseModifier(token, out var mod))
            {
                if ((modifiers & mod) != 0)
                    return false;
                modifiers |= mod;
                continue;
            }

            if (virtualKey.HasValue)
                return false;

            if (!TryParseKey(token, out var vk, out var display))
                return false;

            virtualKey = vk;
            keyDisplay = display;
        }

        if (modifiers == HotkeyModifiers.None || !virtualKey.HasValue || keyDisplay is null)
            return false;

        var segments = new List<string>(5);
        if ((modifiers & HotkeyModifiers.Control) != 0) segments.Add("Ctrl");
        if ((modifiers & HotkeyModifiers.Alt) != 0) segments.Add("Alt");
        if ((modifiers & HotkeyModifiers.Shift) != 0) segments.Add("Shift");
        if ((modifiers & HotkeyModifiers.Win) != 0) segments.Add("Win");
        segments.Add(keyDisplay);

        parsed = new ParsedHotkey(modifiers, virtualKey.Value, string.Join('+', segments));
        return true;
    }

    private static bool TryParseModifier(string token, out HotkeyModifiers modifier)
    {
        switch (token.ToUpperInvariant())
        {
            case "CTRL":
            case "CONTROL":
                modifier = HotkeyModifiers.Control;
                return true;
            case "ALT":
            case "MENU":
                modifier = HotkeyModifiers.Alt;
                return true;
            case "SHIFT":
                modifier = HotkeyModifiers.Shift;
                return true;
            case "WIN":
            case "WINDOWS":
            case "LWIN":
            case "RWIN":
                modifier = HotkeyModifiers.Win;
                return true;
            default:
                modifier = HotkeyModifiers.None;
                return false;
        }
    }

    private static bool TryParseKey(string token, out uint vk, out string display)
    {
        string upper = token.ToUpperInvariant();
        if (upper.Length == 1)
        {
            char c = upper[0];
            if (c is >= 'A' and <= 'Z')
            {
                vk = c;
                display = c.ToString();
                return true;
            }
            if (c is >= '0' and <= '9')
            {
                vk = c;
                display = c.ToString();
                return true;
            }
        }

        if (upper.StartsWith('F') && int.TryParse(upper[1..], out int fn) && fn is >= 1 and <= 12)
        {
            vk = (uint)(0x70 + fn - 1);
            display = $"F{fn}";
            return true;
        }

        switch (upper)
        {
            case "PRINTSCREEN":
            case "PRTSC":
            case "SNAPSHOT":
                vk = 0x2C;
                display = "PrintScreen";
                return true;
            case "SPACE":
                vk = 0x20;
                display = "Space";
                return true;
            default:
                vk = 0;
                display = string.Empty;
                return false;
        }
    }
}
