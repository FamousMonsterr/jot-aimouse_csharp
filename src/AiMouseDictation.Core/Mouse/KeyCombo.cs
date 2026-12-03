namespace AiMouseDictation.Core.Mouse;

/// <summary>A key combination as people write it — «ctrl+shift+m», «win+d», «enter»: the keys in the order they
/// are pressed. For the cell of the quick menu the user fills in themselves.</summary>
public static class KeyCombo
{
    private static readonly Dictionary<string, ushort> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ctrl"] = 0x11, ["control"] = 0x11, ["shift"] = 0x10, ["alt"] = 0x12, ["win"] = 0x5B, ["winkey"] = 0x5B,
        ["enter"] = 0x0D, ["return"] = 0x0D, ["esc"] = 0x1B, ["escape"] = 0x1B, ["tab"] = 0x09, ["space"] = 0x20,
        ["backspace"] = 0x08, ["delete"] = 0x2E, ["del"] = 0x2E, ["insert"] = 0x2D, ["ins"] = 0x2D,
        ["home"] = 0x24, ["end"] = 0x23, ["pageup"] = 0x21, ["pgup"] = 0x21, ["pagedown"] = 0x22, ["pgdn"] = 0x22,
        ["up"] = 0x26, ["down"] = 0x28, ["left"] = 0x25, ["right"] = 0x27, ["printscreen"] = 0x2C, ["prtscn"] = 0x2C,
        ["plus"] = 0xBB, ["minus"] = 0xBD, ["comma"] = 0xBC, ["period"] = 0xBE,
    };

    private static readonly ushort[] Modifiers = [0x10, 0x11, 0x12, 0x5B, 0x5C];

    /// <summary>The virtual-key codes of a combination, or null when a word in it is not a key.</summary>
    public static ushort[]? Parse(string text)
    {
        var list = new List<ushort>();
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (Named.TryGetValue(part, out var key))
            {
                list.Add(key);
                continue;
            }
            if (part.Length == 1)
            {
                var ch = char.ToUpperInvariant(part[0]);
                if (ch is >= 'A' and <= 'Z')
                {
                    list.Add((ushort)ch);
                    continue;
                }
                if (ch is >= '0' and <= '9')
                {
                    list.Add((ushort)ch);
                    continue;
                }
            }
            if (part.Length is 2 or 3 && part[0] is 'f' or 'F' && int.TryParse(part[1..], out var f) && f is >= 1 and <= 24)
            {
                list.Add((ushort)(0x70 + f - 1));
                continue;
            }
            return null;
        }
        if (list.Count == 0 || list.Count > 5 || list.All(k => Modifiers.Contains(k)))
            return null;
        return list.ToArray();
    }

    private static readonly Dictionary<ushort, string> Display = new()
    {
        [0x10] = "Shift", [0x11] = "Ctrl", [0x12] = "Alt", [0x5B] = "Win", [0x5C] = "Win", [0x0D] = "Enter", [0x1B] = "Esc",
        [0x09] = "Tab", [0x20] = "Space", [0x08] = "Backspace", [0x2E] = "Delete", [0x2D] = "Insert", [0x24] = "Home",
        [0x23] = "End", [0x21] = "Page Up", [0x22] = "Page Down", [0x26] = "Up", [0x28] = "Down", [0x25] = "Left",
        [0x27] = "Right", [0x2C] = "Print Screen", [0xBB] = "Plus", [0xBD] = "Minus", [0xBC] = "Comma", [0xBE] = "Period",
    };

    private static string NameOf(ushort key) =>
        Display.TryGetValue(key, out var name) ? name : key is >= 0x70 and <= 0x87 ? "F" + (key - 0x70 + 1) : ((char)key).ToString();

    /// <summary>The keys of the combination, in the order they are pressed. Null when a word in it is not a key,
    /// when it is only modifiers («ctrl» alone) or when there are more than five.</summary>
    public static string Describe(string text)
    {
        var keys = Parse(text);
        return keys is null ? text : string.Join(" + ", keys.Select(NameOf));
    }
}
