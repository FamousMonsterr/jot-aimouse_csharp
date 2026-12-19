using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.Core.Mouse;

/// <summary>A key the way a combination or a button is written with: its virtual-key code, the word it is written as
/// and its English name (a sign that is written the same in every language has the sign for both).</summary>
public sealed record KeyDef(ushort Vk, string Word, string Name);

/// <summary>The keys of the keyboard as Windows numbers them (the low-level hook gives these codes).</summary>
public static class Keys
{
    public static readonly KeyDef[] All =
    [
        new(0x08, "backspace", "Backspace"), new(0x09, "tab", "Tab"), new(0x0D, "enter", "Enter"), new(0x13, "pause", "Pause"),
        // The general Shift / Ctrl / Alt: as a hand never presses them (it presses the left or the right one), but as they are written.
        new(0x10, "shift", "Shift"), new(0x11, "ctrl", "Ctrl"), new(0x12, "alt", "Alt"),
        new(0x14, "capslock", "Caps Lock"), new(0x1B, "esc", "Esc"), new(0x21, "pageup", "Page Up"), new(0x22, "pagedown", "Page Down"),
        new(0x23, "end", "End"), new(0x24, "home", "Home"), new(0x25, "left", "Left"), new(0x26, "up", "Up"), new(0x27, "right", "Right"),
        new(0x28, "down", "Down"), new(0x2C, "printscreen", "Print Screen"), new(0x2D, "insert", "Insert"), new(0x2E, "delete", "Delete"),
        new(0x20, "space", "Space"), new(0x5B, "win", "Win"), new(0x5D, "menu", "Menu"), new(0x90, "numlock", "Num Lock"), new(0x91, "scrolllock", "Scroll Lock"),
        new(0xA0, "lshift", "Shift"), new(0xA1, "rshift", "Shift"), new(0xA2, "lctrl", "Ctrl"), new(0xA3, "rctrl", "Ctrl"),
        new(0xA4, "lalt", "Alt"), new(0xA5, "ralt", "Alt"),
        new(0xAD, "mute", "Volume mute"), new(0xAE, "volumeup", "Volume up"), new(0xAF, "volumedown", "Volume down"),
        new(0xB0, "nexttrack", "Next track"), new(0xB1, "prevtrack", "Previous track"), new(0xB2, "stopmedia", "Stop"), new(0xB3, "playpause", "Play / Pause"),
        new(0xB4, "mail", "Mail"), new(0xB5, "media", "Media"), new(0xB6, "app1", "App 1"), new(0xB7, "app2", "App 2"),
        new(0xA6, "browserback", "Browser back"), new(0xA7, "browserforward", "Browser forward"), new(0xA8, "browserrefresh", "Browser refresh"),
        new(0xA9, "browserstop", "Browser stop"), new(0xAA, "browsersearch", "Browser search"), new(0xAB, "browserfavorites", "Browser favorites"),
        new(0xAC, "browserhome", "Browser home"),
        new(0xBA, ";", ";"), new(0xBB, "=", "="), new(0xBC, ",", ","), new(0xBD, "-", "-"), new(0xBE, ".", "."),
        new(0xBF, "/", "/"), new(0xC0, "`", "`"), new(0xDB, "[", "["), new(0xDC, "\\", "\\"), new(0xDD, "]", "]"),
        new(0xDE, "'", "'"),
        new(0x60, "num0", "Num 0"), new(0x61, "num1", "Num 1"), new(0x62, "num2", "Num 2"), new(0x63, "num3", "Num 3"), new(0x64, "num4", "Num 4"),
        new(0x65, "num5", "Num 5"), new(0x66, "num6", "Num 6"), new(0x67, "num7", "Num 7"), new(0x68, "num8", "Num 8"), new(0x69, "num9", "Num 9"),
        new(0x6A, "nummul", "Num *"), new(0x6B, "numadd", "Num +"), new(0x6D, "numsub", "Num -"), new(0x6E, "numdot", "Num ."), new(0x6F, "numdiv", "Num /"),
    ];

    private static readonly Dictionary<ushort, KeyDef> ByCode = All.ToDictionary(k => k.Vk);

    /// <summary>Every word a key is written as: the words of the table and the other names of some of them («control», «prtscn»).</summary>
    private static readonly Dictionary<string, ushort> Words = Build();

    private static Dictionary<string, ushort> Build()
    {
        var words = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase)
        {
            ["control"] = 0x11, ["winkey"] = 0x5B,
            ["return"] = 0x0D, ["escape"] = 0x1B, ["del"] = 0x2E, ["ins"] = 0x2D, ["pgup"] = 0x21, ["pgdn"] = 0x22,
            ["prtscn"] = 0x2C, ["prtscr"] = 0x2C, ["print"] = 0x2C, ["printscreen"] = 0x2C,
            ["plus"] = 0xBB, ["minus"] = 0xBD, ["comma"] = 0xBC, ["period"] = 0xBE,
        };
        foreach (var key in All)
            words.TryAdd(key.Word, key.Vk);
        return words;
    }

    /// <summary>The key of a code: the table, a letter, a digit or F1–F24; null for any other code.</summary>
    public static KeyDef? Of(ushort vk) =>
        ByCode.TryGetValue(vk, out var def) ? def
        : vk is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A ? new KeyDef(vk, char.ToLowerInvariant((char)vk).ToString(), ((char)vk).ToString())
        : vk is >= 0x70 and <= 0x87 ? new KeyDef(vk, "f" + (vk - 0x6F), "F" + (vk - 0x6F))
        : null;

    /// <summary>The code of a key written as in a combination («ctrl», «f5», «m», «;»): false when the word is not a key.</summary>
    public static bool TryParse(string word, out ushort vk)
    {
        vk = 0;
        if (word.Length == 0)
            return false;
        if (Words.TryGetValue(word, out var known))
        {
            vk = known;
            return true;
        }
        if (word.Length == 1)
        {
            var ch = char.ToUpperInvariant(word[0]);
            if (ch is >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                vk = ch;
                return true;
            }
            return false;
        }
        if (word.Length is 2 or 3 && word[0] is 'f' or 'F' && int.TryParse(word[1..], out var f) && f is >= 1 and <= 24)
        {
            vk = (ushort)(0x70 + f - 1);
            return true;
        }
        return false;
    }

    /// <summary>Shift, Ctrl, Alt or Win: the general codes and the left / right ones the hook tells apart.</summary>
    public static bool IsModifier(ushort vk) => vk is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or >= 0xA0 and <= 0xA5;

    /// <summary>Shift, Ctrl, Alt or Win as they are written in a combination with another key («ctrl», «win»).</summary>
    public static bool IsChordModifier(ushort vk) => vk is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C;

    /// <summary>The English name of a key: «F9», «M», «Print Screen», «;».</summary>
    public static string Name(ushort vk) =>
        Of(vk) is { } def ? def.Name : "0x" + vk.ToString("X2");

    /// <summary>The name of a key in the language of the interface («Пробел», «Стрелка влево», «Правый Ctrl»).</summary>
    public static string Title(ushort vk) => vk switch
    {
        0x20 => T("Пробел"),
        0x25 => T("Стрелка влево"), 0x26 => T("Стрелка вверх"), 0x27 => T("Стрелка вправо"), 0x28 => T("Стрелка вниз"),
        0xA0 => T("Левый Shift"), 0xA1 => T("Правый Shift"), 0xA2 => T("Левый Ctrl"), 0xA3 => T("Правый Ctrl"), 0xA4 => T("Левый Alt"), 0xA5 => T("Правый Alt"),
        _ => Name(vk),
    };
}

/// <summary>A key combination as people write it — «ctrl+shift+m», «win+d», «enter»: the keys in the order they
/// are pressed. For a command of the list.</summary>
public static class KeyCombo
{
    /// <summary>The virtual-key codes of a combination, or null when a word in it is not a key.</summary>
    public static ushort[]? Parse(string text)
    {
        var list = new List<ushort>();
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Keys.TryParse(part, out var key))
                return null;
            list.Add(key);
        }
        if (list.Count == 0 || list.Count > 5 || list.All(Keys.IsModifier))
            return null;
        return list.ToArray();
    }

    /// <summary>The English names of the keys of a combination, in the order they are pressed: «Ctrl + Shift + M».</summary>
    public static string Describe(string text)
    {
        var keys = Parse(text);
        return keys is null ? text : string.Join(" + ", keys.Select(Keys.Name));
    }
}

/// <summary>The key — or the key with the modifiers held with it — that a button of the keyboard is bound to.</summary>
public static class KeyTrigger
{
    public const ushort Shift = 1, Ctrl = 2, Alt = 4, Win = 8;

    /// <summary>The bit of a modifier for a key code (0 when the key is no modifier).</summary>
    public static ushort BitOf(ushort vk) => vk switch
    {
        0x10 or 0xA0 or 0xA1 => Shift,
        0x11 or 0xA2 or 0xA3 => Ctrl,
        0x12 or 0xA4 or 0xA5 => Alt,
        0x5B or 0x5C => Win,
        _ => 0,
    };

    /// <summary>The modifiers of the keys that are held now.</summary>
    public static ushort ModifiersOf(IEnumerable<ushort> held)
    {
        ushort modifiers = 0;
        foreach (var vk in held)
            modifiers |= BitOf(vk);
        return modifiers;
    }

    /// <summary>«printscreen», «rctrl», «Ctrl + Alt + P» → the key and the modifiers that are held with it. Null when a word is not
    /// a key, when there is no key besides the modifiers («ctrl», «ctrl+alt») or when the same modifier is named twice.</summary>
    public static (ushort Key, ushort Modifiers)? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        ushort key = 0, modifiers = 0;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Keys.TryParse(part, out var vk))
                return null;
            if (Keys.IsChordModifier(vk))
            {
                var bit = BitOf(vk);
                if ((modifiers & bit) != 0)
                    return null;
                modifiers |= bit;
            }
            else if (key == 0)
                key = vk;
            else
                return null;
        }
        // The left / right modifier alone is a button («Правый Ctrl»); with another modifier named it is no combination of ours.
        if (key == 0 || (modifiers != 0 && BitOf(key) != 0))
            return null;
        return (key, modifiers);
    }

    /// <summary>The text the settings keep for a key with its modifiers: «printscreen», «ctrl+alt+p» (the words a combination is written with).</summary>
    public static string Format(ushort key, ushort modifiers)
    {
        var words = new List<string>();
        if ((modifiers & Ctrl) != 0) words.Add("ctrl");
        if ((modifiers & Alt) != 0) words.Add("alt");
        if ((modifiers & Shift) != 0) words.Add("shift");
        if ((modifiers & Win) != 0) words.Add("win");
        words.Add(Keys.Of(key)?.Word ?? "0x" + key.ToString("X2"));
        return string.Join("+", words);
    }

    /// <summary>«Print Screen», «Ctrl + Alt + P» — in the language of the interface.</summary>
    public static string Describe(ushort key, ushort modifiers)
    {
        var names = new List<string>();
        if ((modifiers & Ctrl) != 0) names.Add(T("Ctrl"));
        if ((modifiers & Alt) != 0) names.Add(T("Alt"));
        if ((modifiers & Shift) != 0) names.Add(T("Shift"));
        if ((modifiers & Win) != 0) names.Add(T("Win"));
        names.Add(Keys.Title(key));
        return string.Join(" + ", names);
    }

    /// <summary>The button as it reads in the interface; what was written when it is no key.</summary>
    public static string Describe(string text) => Parse(text) is { } t ? Describe(t.Key, t.Modifiers) : text;

    /// <summary>Is this the key going down now, with exactly these modifiers held?</summary>
    public static bool Matches(string? text, ushort vk, ushort modifiers) => Parse(text) is { } t && t.Key == vk && t.Modifiers == modifiers;
}
