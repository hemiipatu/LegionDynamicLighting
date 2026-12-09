namespace LegionLightingProfiles.Core;

/// <summary>A rectangle in key units (1 = one letter key).</summary>
public readonly record struct KeyRect(float X, float Y, float W, float H);

/// <summary>
/// One key drawn in the editor. Key is the profile key name it paints, or null for
/// a key Windows cannot light on its own (Fn). Most keys are one rectangle; the ISO
/// Enter key is two.
/// </summary>
public sealed record KeyCap(string Label, string? Key, IReadOnlyList<KeyRect> Parts)
{
    public KeyRect Bounds
    {
        get
        {
            var x = Parts.Min(p => p.X);
            var y = Parts.Min(p => p.Y);
            return new KeyRect(x, y, Parts.Max(p => p.X + p.W) - x, Parts.Max(p => p.Y + p.H) - y);
        }
    }

    public bool Contains(float x, float y) => Parts.Any(p => x >= p.X && x < p.X + p.W && y >= p.Y && y < p.Y + p.H);
}

/// <summary>
/// The Legion 7 Gen 7 keyboard as the editor draws it, with the punctuation keys named
/// for the Windows layout that types them (see KeyNames).
/// </summary>
public sealed class KeyboardLayout
{
    public string Name { get; }
    public IReadOnlyList<KeyCap> Keys { get; }
    public float Width => Keys.Max(k => k.Bounds.X + k.Bounds.W);
    public float Height => Keys.Max(k => k.Bounds.Y + k.Bounds.H);

    private KeyboardLayout(string name, List<KeyCap> keys)
    {
        Name = name;
        Keys = keys;
    }

    public static KeyboardLayout Uk { get; } = Build(iso: true);
    public static KeyboardLayout Us { get; } = Build(iso: false);

    public static KeyboardLayout For(WindowsKeyboardLayout layout) => layout == WindowsKeyboardLayout.Us ? Us : Uk;

    public KeyCap? HitTest(float x, float y) => Keys.FirstOrDefault(k => k.Contains(x, y));

    private static KeyboardLayout Build(bool iso)
    {
        var keys = new List<KeyCap>();
        float x = 0, y = 0;
        const float FRow = 0.75f;   // the function row is shorter
        const float Gap = 0.25f;    // gap below the function row
        const float Pad = 15.5f;    // where the numpad starts

        void Add(string label, string? key, float w = 1, float h = 1)
        {
            keys.Add(new KeyCap(label, key, [new KeyRect(x, y, w, h)]));
            x += w;
        }
        void Row(float top) { x = 0; y = top; }

        // Function row: Esc at the left edge; F1 to Delete spread evenly so Delete ends
        // where Backspace does; Home, End, PgUp and PgDn over the numpad columns.
        Row(0);
        const float EscWidth = 0.975f;
        Add("Esc", "Escape", EscWidth, FRow);
        string[][] fRow =
        [
            ["F1", "F1"], ["F2", "F2"], ["F3", "F3"], ["F4", "F4"], ["F5", "F5"], ["F6", "F6"],
            ["F7", "F7"], ["F8", "F8"], ["F9", "F9"], ["F10", "F10"], ["F11", "F11"], ["F12", "F12"],
            ["Ins", "Insert"], ["PrtSc", "PrintScreen"], ["Del", "Delete"],
        ];
        foreach (var k in fRow)
            Add(k[0], k[1], (15 - EscWidth) / fRow.Length, FRow);
        x = Pad;
        Add("Home", "Home", 1, FRow);
        Add("End", "End", 1, FRow);
        Add("PgUp", "PageUp", 1, FRow);
        Add("PgDn", "PageDown", 1, FRow);

        var r1 = FRow + Gap;
        Row(r1);
        Add("`", iso ? "Oem8" : "Oem3");
        foreach (var d in "1234567890")
            Add(d.ToString(), d.ToString());
        Add("-", "OemMinus");
        Add("=", "OemPlus");
        Add("Backspace", "Backspace", 2);
        x = Pad;
        Add("Num", "NumLock");
        Add("/", "NumDivide");
        Add("*", "NumMultiply");
        Add("-", "NumSubtract");

        var r2 = r1 + 1;
        Row(r2);
        Add("Tab", "Tab", 1.5f);
        foreach (var c in "QWERTYUIOP")
            Add(c.ToString(), c.ToString());
        Add("[", "Oem4");
        Add("]", "Oem6");
        if (iso)
        {
            // ISO Enter: a wide top over a narrower part in the next row.
            keys.Add(new KeyCap("Enter", "Enter", [new KeyRect(x, y, 1.5f, 1), new KeyRect(x + 0.25f, y + 1, 1.25f, 1)]));
        }
        else
        {
            Add("\\", "Oem5", 1.5f);
        }
        x = Pad;
        Add("7", "Num7");
        Add("8", "Num8");
        Add("9", "Num9");
        Add("+", "NumAdd", 1, 2);

        var r3 = r2 + 1;
        Row(r3);
        Add("Caps", "CapsLock", 1.75f);
        foreach (var c in "ASDFGHJKL")
            Add(c.ToString(), c.ToString());
        Add(";", "Oem1");
        Add("'", iso ? "Oem3" : "Oem7");
        if (iso)
            Add("#", "Oem7");
        else
            Add("Enter", "Enter", 2.25f);
        x = Pad;
        Add("4", "Num4");
        Add("5", "Num5");
        Add("6", "Num6");

        var r4 = r3 + 1;
        Row(r4);
        if (iso)
        {
            Add("Shift", "LeftShift", 1.25f);
            Add("\\", "Oem5");
        }
        else
        {
            Add("Shift", "LeftShift", 2.25f);
        }
        foreach (var c in "ZXCVBNM")
            Add(c.ToString(), c.ToString());
        Add(",", "OemComma");
        Add(".", "OemPeriod");
        Add("/", "Oem2");
        Add("Shift", "RightShift", 1.75f);
        Add("↑", "Up");
        x = Pad;
        Add("1", "Num1");
        Add("2", "Num2");
        Add("3", "Num3");
        Add("Enter", "Enter", 1, 2);

        var r5 = r4 + 1;
        Row(r5);
        Add("Ctrl", "LeftCtrl", 1.25f);
        Add("Fn", null);
        Add("Win", "LeftWin");
        Add("Alt", "LeftAlt", 1.25f);
        Add("", "Space", 5);
        Add(iso ? "AltGr" : "Alt", "RightAlt", 1.25f);
        Add("Ctrl", "RightCtrl", 1.25f);
        Add("←", "Left");
        Add("↓", "Down");
        Add("→", "Right");
        x = Pad;
        Add("0", "Num0", 2);
        Add(".", "NumDecimal");

        return new KeyboardLayout(iso ? "UK (ISO)" : "US (ANSI)", keys);
    }
}
