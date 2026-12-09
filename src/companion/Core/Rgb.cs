using System.Globalization;

namespace LegionLightingProfiles.Core;

/// <summary>An opaque colour. Parses "#RRGGBB", "RRGGBB", "r,g,b" and "off" (black: the lamp is off).</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static readonly Rgb Black = new(0, 0, 0);

    public static Rgb Parse(string text)
    {
        if (TryParse(text, out var colour))
            return colour;
        throw new FormatException($"'{text}' is not a colour: use #RRGGBB, r,g,b or off");
    }

    public static bool TryParse(string? text, out Rgb colour)
    {
        colour = Black;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var s = text.Trim();
        if (s.Equals("off", StringComparison.OrdinalIgnoreCase))
            return true;
        if (s.Contains(','))
        {
            var parts = s.Split(',');
            if (parts.Length != 3)
                return false;
            var values = new byte[3];
            for (var i = 0; i < 3; i++)
            {
                if (!byte.TryParse(parts[i].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out values[i]))
                    return false;
            }
            colour = new Rgb(values[0], values[1], values[2]);
            return true;
        }

        if (s.StartsWith('#'))
            s = s[1..];
        if (s.Length != 6 || !uint.TryParse(s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var v))
            return false;
        colour = new Rgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    public bool IsOff => this == Black;

    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";

    /// <summary>How profiles write a colour: "off" for black, otherwise #RRGGBB.</summary>
    public string ToProfileText() => IsOff ? "off" : ToString();
}
