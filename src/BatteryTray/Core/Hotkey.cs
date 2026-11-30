namespace BatteryTray.Core;

internal readonly record struct Hotkey(uint Modifiers, uint Key)
{
    public static bool TryParse(string text, out Hotkey hotkey)
    {
        hotkey = default;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        if (parts.Length < 2) return false;
        uint modifiers = 0;
        foreach (var part in parts[..^1])
        {
            uint flag = part.ToUpperInvariant() switch { "ALT" => 1, "CTRL" => 2, "SHIFT" => 4, "WIN" => 8, _ => 0 };
            if (flag == 0 || (modifiers & flag) != 0) return false;
            modifiers |= flag;
        }
        var key = parts[^1].ToUpperInvariant();
        if (key.Length != 1 || key[0] is not (>= 'A' and <= 'Z' or >= '0' and <= '9')) return false;
        hotkey = new Hotkey(modifiers, key[0]);
        return true;
    }
}
