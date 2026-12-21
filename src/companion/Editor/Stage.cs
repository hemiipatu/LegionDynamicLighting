using LegionLightingProfiles.Core;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace LegionLightingProfiles.Editor;

/// <summary>
/// The drawn keyboard's own colours, the same in both themes because the laptop is dark.
/// In a Windows contrast theme they are that theme's, and only the lamps keep their colours.
/// </summary>
internal static class Stage
{
    public static Color Back { get; private set; }
    public static Color Line { get; private set; }
    public static Color Deck { get; private set; }
    public static Color Cap { get; private set; }
    public static Color Off { get; private set; }
    public static Color Muted { get; private set; }
    public static Color Text { get; private set; }
    public static Color Selection { get; private set; }

    /// <summary>The name of a selected key in a contrast theme, on the selection colour.</summary>
    public static Color SelectionText { get; private set; }

    /// <summary>True in a Windows contrast theme.</summary>
    public static bool Contrast { get; private set; }

    static Stage() => Use(contrast: false);

    /// <summary>Takes up the colours; what is already drawn has to be drawn again.</summary>
    public static void Use(bool contrast)
    {
        Contrast = contrast;
        if (contrast)
        {
            var windows = new UISettings();
            Back = Deck = Cap = Off = windows.UIElementColor(UIElementType.Window);
            Line = Muted = Text = windows.UIElementColor(UIElementType.WindowText);
            Selection = windows.UIElementColor(UIElementType.Highlight);
            SelectionText = windows.UIElementColor(UIElementType.HighlightText);
            return;
        }
        Back = Color.FromArgb(255, 22, 23, 27);
        Line = Color.FromArgb(255, 58, 61, 70);
        Deck = Color.FromArgb(255, 30, 32, 38);
        Cap = Color.FromArgb(255, 38, 41, 48);
        Off = Color.FromArgb(255, 18, 19, 22);
        Muted = Color.FromArgb(255, 150, 155, 165);
        Text = Selection = SelectionText = Color.FromArgb(255, 255, 255, 255);
    }

    /// <summary>Black or white, whichever is easier to read on a colour. One of them always has a contrast of at least 4.5 to 1.</summary>
    public static Color InkOn(Color c)
    {
        static double Linear(byte v) => v <= 10 ? v / 255.0 / 12.92 : Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4);
        var light = 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
        return light > 0.18 ? Color.FromArgb(255, 0, 0, 0) : Color.FromArgb(255, 255, 255, 255);
    }

    public static Color Mix(Color a, Color b, double t) => Color.FromArgb(255,
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    /// <summary>A lamp's colour at the profile's brightness, keeping some so dim keys stay readable.</summary>
    public static Color Lit(Rgb c, double brightness)
    {
        var f = 0.35 + 0.65 * brightness;
        return Color.FromArgb(255, (byte)(c.R * f), (byte)(c.G * f), (byte)(c.B * f));
    }

    public static Color ToColor(Rgb c) => Color.FromArgb(255, c.R, c.G, c.B);

    /// <summary>
    /// A colour's name for text and screen readers, for example "Red" or "Off". WinUI looks the
    /// names up in its resources; if they cannot be found, the colour's code is used instead.
    /// </summary>
    public static string NameOf(Rgb c)
    {
        if (c.IsOff)
            return "Off";
        try
        {
            return Microsoft.UI.ColorHelper.ToDisplayName(ToColor(c));
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        }
    }
}
