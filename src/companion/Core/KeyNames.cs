using System.Globalization;

namespace LegionLightingProfiles.Core;

/// <summary>
/// What a key name in a profile points at: either a lamp index, or one or more
/// virtual-key choices tried in order until Windows reports lamps for one.
/// </summary>
public sealed record KeyTarget(int? LampIndex, IReadOnlyList<IReadOnlyList<ushort>> VirtualKeyChoices)
{
    public static KeyTarget Lamp(int index) => new(index, []);
    public static KeyTarget Keys(params ushort[][] choices) => new(null, choices);
}

/// <summary>
/// Key names used in profiles, mapped to Windows virtual-key codes. Windows finds
/// the lamp under a key from the HID usage the driver gives each lamp, through the
/// active keyboard layout, so punctuation keys follow the virtual key they type:
/// the US names (Quote, Backtick and so on) are for the US layout, and the Oem
/// names work on any layout.
/// </summary>
public static class KeyNames
{
    // Canonical is filled by Build, so it must be declared (and initialised) first.
    private static readonly Dictionary<ushort, string> Canonical = new();
    private static readonly Dictionary<string, KeyTarget> Names = Build();

    /// <summary>Resolves a key name, "Lamp:12" or "VK:0x41". Case is ignored.</summary>
    public static bool TryResolve(string name, out KeyTarget target)
    {
        var s = name.Trim();
        if (s.StartsWith("Lamp:", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(s[5..], NumberStyles.None, CultureInfo.InvariantCulture, out var lamp))
        {
            target = KeyTarget.Lamp(lamp);
            return true;
        }
        if (s.StartsWith("VK:", StringComparison.OrdinalIgnoreCase))
        {
            var v = s[3..];
            var ok = v.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? ushort.TryParse(v[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var vk)
                : ushort.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out vk);
            if (ok && vk is > 0 and < 0xFF)
            {
                target = KeyTarget.Keys([vk]);
                return true;
            }
        }
        return Names.TryGetValue(s, out target!);
    }

    /// <summary>The name the converter writes for a virtual key, if it has one.</summary>
    public static string? CanonicalName(ushort vk) => Canonical.GetValueOrDefault(vk);

    private static Dictionary<string, KeyTarget> Build()
    {
        var d = new Dictionary<string, KeyTarget>(StringComparer.OrdinalIgnoreCase);

        void Key(ushort vk, string canonical, params string[] aliases)
        {
            Canonical[vk] = canonical;
            var t = KeyTarget.Keys([vk]);
            d[canonical] = t;
            foreach (var a in aliases)
                d[a] = t;
        }

        // Modifiers: the side-specific key first; the generic key if Windows binds lamps to that instead.
        void Modifier(ushort vk, ushort generic, string canonical, params string[] aliases)
        {
            Canonical[vk] = canonical;
            var t = KeyTarget.Keys([vk], [generic]);
            d[canonical] = t;
            foreach (var a in aliases)
                d[a] = t;
        }

        for (var c = 'A'; c <= 'Z'; c++)
            Key(c, c.ToString());
        for (var n = 0; n <= 9; n++)
            Key((ushort)(0x30 + n), n.ToString(CultureInfo.InvariantCulture), $"Number{n}", $"D{n}");
        for (var f = 1; f <= 24; f++)
            Key((ushort)(0x6F + f), $"F{f}");
        for (var n = 0; n <= 9; n++)
            Key((ushort)(0x60 + n), $"Num{n}", $"NumberPad{n}", $"Numpad{n}");

        Key(0x08, "Backspace", "Back");
        Key(0x09, "Tab");
        Key(0x0D, "Enter", "Return", "NumEnter");
        Key(0x13, "Pause");
        Key(0x14, "CapsLock", "Caps", "CapitalLock");
        Key(0x1B, "Escape", "Esc");
        Key(0x20, "Space", "Spacebar");
        Key(0x21, "PageUp", "PgUp", "Prior");
        Key(0x22, "PageDown", "PgDn", "Next");
        Key(0x23, "End");
        Key(0x24, "Home");
        Key(0x25, "Left", "LeftArrow");
        Key(0x26, "Up", "UpArrow");
        Key(0x27, "Right", "RightArrow");
        Key(0x28, "Down", "DownArrow");
        Key(0x2C, "PrintScreen", "PrtSc", "Snapshot");
        Key(0x2D, "Insert", "Ins");
        Key(0x2E, "Delete", "Del");
        Key(0x5B, "LeftWin", "Win", "Windows", "LeftWindows");
        Key(0x5C, "RightWin", "RightWindows");
        Key(0x5D, "Menu", "Application", "ContextMenu");
        Key(0x6A, "NumMultiply", "Multiply");
        Key(0x6B, "NumAdd", "Add", "NumPlus");
        Key(0x6D, "NumSubtract", "Subtract", "NumMinus");
        Key(0x6E, "NumDecimal", "Decimal");
        Key(0x6F, "NumDivide", "Divide");
        Key(0x90, "NumLock", "NumberKeyLock");
        Key(0x91, "ScrollLock", "Scroll");

        Modifier(0xA0, 0x10, "LeftShift", "Shift", "LShift");
        Modifier(0xA1, 0x10, "RightShift", "RShift");
        Modifier(0xA2, 0x11, "LeftCtrl", "Ctrl", "Control", "LeftControl", "LCtrl");
        Modifier(0xA3, 0x11, "RightCtrl", "RightControl", "RCtrl");
        Modifier(0xA4, 0x12, "LeftAlt", "Alt", "LeftMenu", "LAlt");
        Modifier(0xA5, 0x12, "RightAlt", "AltGr", "RightMenu", "RAlt");

        // Punctuation: Oem names (any layout) and US-layout names.
        Key(0xBA, "Oem1", "Semicolon");
        Key(0xBB, "OemPlus", "Equals", "Plus");
        Key(0xBC, "OemComma", "Comma");
        Key(0xBD, "OemMinus", "Minus");
        Key(0xBE, "OemPeriod", "Period", "Dot");
        Key(0xBF, "Oem2", "Slash");
        Key(0xC0, "Oem3", "Backtick", "Grave", "Tilde");
        Key(0xDB, "Oem4", "LeftBracket");
        Key(0xDC, "Oem5", "Backslash");
        Key(0xDD, "Oem6", "RightBracket");
        Key(0xDE, "Oem7", "Quote", "Apostrophe");
        Key(0xDF, "Oem8");
        Key(0xE2, "Oem102", "IntlBackslash");

        return d;
    }
}
