using LegionLightingProfiles.Core;
using Windows.UI;

namespace LegionLightingProfiles.Editor;

/// <summary>The drawn keyboard's own colours, the same in both themes because the laptop is dark.</summary>
internal static class Stage
{
    public static readonly Color Back = Color.FromArgb(255, 22, 23, 27);
    public static readonly Color Line = Color.FromArgb(255, 58, 61, 70);
    public static readonly Color Deck = Color.FromArgb(255, 30, 32, 38);
    public static readonly Color Cap = Color.FromArgb(255, 38, 41, 48);
    public static readonly Color Off = Color.FromArgb(255, 18, 19, 22);
    public static readonly Color Muted = Color.FromArgb(255, 150, 155, 165);
    public static readonly Color Text = Color.FromArgb(255, 255, 255, 255);

    public static Color Mix(Color a, Color b, double t) => Color.FromArgb(255,
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    /// <summary>A lamp's colour at the profile's brightness, keeping some so dim keys stay readable.</summary>
    public static Color Lit(Rgb c, double brightness)
    {
        var f = 0.35 + 0.65 * brightness;
        return Color.FromArgb(255, (byte)(c.R * f), (byte)(c.G * f), (byte)(c.B * f));
    }

    public static Color ToColor(Rgb c) => Color.FromArgb(255, c.R, c.G, c.B);

    /// <summary>A colour's name for text and screen readers, for example "Red" or "Off".</summary>
    public static string NameOf(Rgb c) => c.IsOff ? "Off" : Microsoft.UI.ColorHelper.ToDisplayName(ToColor(c));
}
