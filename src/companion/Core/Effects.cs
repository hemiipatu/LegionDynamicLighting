using System.Globalization;
using System.Text.Json.Serialization;

namespace LegionLightingProfiles.Core;

public enum EffectKind { Solid, Gradient, Wave, Breathing, ColourCycle, Ripple, Reactive, Starlight, Rain }

public static class EffectKinds
{
    public static readonly EffectKind[] All = Enum.GetValues<EffectKind>();

    /// <summary>The effects offered for a new layer. Solid is a colour layer instead, and still loads from older profiles.</summary>
    public static readonly EffectKind[] ToAdd = [.. All.Where(k => k != EffectKind.Solid)];

    /// <summary>The name used in profile files.</summary>
    public static string FileName(EffectKind kind) => kind switch
    {
        EffectKind.ColourCycle => "colourCycle",
        _ => char.ToLowerInvariant(kind.ToString()[0]) + kind.ToString()[1..],
    };

    public static string DisplayName(EffectKind kind) => kind switch
    {
        EffectKind.ColourCycle => "Colour cycle",
        _ => kind.ToString(),
    };

    public static bool TryParse(string? text, out EffectKind kind)
    {
        foreach (var k in All)
        {
            if (string.Equals(text?.Replace(" ", ""), FileName(k), StringComparison.OrdinalIgnoreCase) ||
                (k == EffectKind.ColourCycle && string.Equals(text, "colorCycle", StringComparison.OrdinalIgnoreCase)) ||
                (k == EffectKind.Solid && string.Equals(text, "static", StringComparison.OrdinalIgnoreCase)))
            {
                kind = k;
                return true;
            }
        }
        kind = default;
        return false;
    }

    /// <summary>Changes over time, so the lamps need new frames.</summary>
    public static bool IsAnimated(EffectKind kind) => kind is not (EffectKind.Solid or EffectKind.Gradient);

    /// <summary>Reacts to key presses.</summary>
    public static bool UsesKeyPresses(EffectKind kind) => kind is EffectKind.Ripple or EffectKind.Reactive;

    /// <summary>Drawn over the colours beneath it rather than replacing them.</summary>
    public static bool IsOverlay(EffectKind kind) => kind is EffectKind.Ripple or EffectKind.Reactive or EffectKind.Starlight or EffectKind.Rain;

    /// <summary>Takes a direction.</summary>
    public static bool HasDirection(EffectKind kind) => kind is EffectKind.Gradient or EffectKind.Wave;

    /// <summary>Takes a size (band width, ring width, density or trail length).</summary>
    public static bool HasSize(EffectKind kind) => kind is EffectKind.Wave or EffectKind.Ripple or EffectKind.Starlight or EffectKind.Rain;
}

/// <summary>The JSON shape of one effect in a profile file.</summary>
public sealed class ProfileEffect
{
    [JsonPropertyName("type")] public string? Type { get; set; }

    /// <summary>Colours; some effects use a rainbow when there are none.</summary>
    [JsonPropertyName("colours")] public List<string>? Colours { get; set; }

    /// <summary>1 is normal; 0.1 to 5.</summary>
    [JsonPropertyName("speed")] public double? Speed { get; set; }

    /// <summary>right, left, up, down, or an angle in degrees (0 is right, 90 is down).</summary>
    [JsonPropertyName("direction")] public string? Direction { get; set; }

    /// <summary>0.05 to 2: band width, ring width, how many keys twinkle, or trail length.</summary>
    [JsonPropertyName("size")] public double? Size { get; set; }

    /// <summary>Keys the effect covers. With no keys and no zones it covers the whole keyboard.</summary>
    [JsonPropertyName("keys")] public List<string>? Keys { get; set; }

    /// <summary>lightBar, vents and logo.</summary>
    [JsonPropertyName("zones")] public List<string>? Zones { get; set; }

    /// <summary>Kept from being changed in the editor until it is unlocked. The lighting ignores it.</summary>
    [JsonPropertyName("locked")] public bool? Locked { get; set; }

    /// <summary>Left out of what the editor shows while it is open; not saved, and the lighting ignores it.</summary>
    [JsonIgnore] public bool Hidden { get; set; }

    public ProfileEffect Clone() => new()
    {
        Locked = Locked,
        Hidden = Hidden,
        Type = Type,
        Colours = Colours is null ? null : [.. Colours],
        Speed = Speed,
        Direction = Direction,
        Size = Size,
        Keys = Keys is null ? null : [.. Keys],
        Zones = Zones is null ? null : [.. Zones],
    };
}

/// <summary>An effect as the lighting runs it.</summary>
public sealed record LightingEffect(
    EffectKind Kind,
    IReadOnlyList<Rgb> Colours,
    double Speed,
    double Angle,
    double Size,
    IReadOnlyList<KeyTarget> Targets,
    IReadOnlyList<LightingZone> Zones)
{
    public bool CoversEverything => Targets.Count == 0 && Zones.Count == 0;

    public const double DefaultSpeed = 1, DefaultSize = 0.5;

    public static double AngleOf(string? direction) => direction?.Trim().ToLowerInvariant() switch
    {
        null or "" or "right" => 0,
        "down" => 90,
        "left" => 180,
        "up" => 270,
        var text => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var a) && double.IsFinite(a) ? a
            : throw new FormatException($"direction '{direction}' is not right, left, up, down or an angle"),
    };

    /// <summary>Reads one effect from a file; unknown keys and zones are skipped with a warning.</summary>
    public static LightingEffect FromFile(ProfileEffect e, string where, List<string> warnings)
    {
        if (!EffectKinds.TryParse(e.Type, out var kind))
            throw new ProfileException($"{where}: type '{e.Type}' is not an effect ({string.Join(", ", EffectKinds.All.Select(EffectKinds.FileName))})");
        var colours = new List<Rgb>();
        foreach (var text in e.Colours ?? [])
        {
            if (!Rgb.TryParse(text, out var c))
                throw new ProfileException($"{where}: colour '{text}' is not a colour (use #RRGGBB, r,g,b or off)");
            colours.Add(c);
        }
        if (kind is EffectKind.Solid or EffectKind.Gradient && colours.Count == 0)
            throw new ProfileException($"{where}: a {EffectKinds.FileName(kind)} effect needs at least one colour");
        if (e.Speed is < 0.1 or > 5)
            throw new ProfileException($"{where}: speed must be between 0.1 and 5");
        if (e.Size is < 0.05 or > 2)
            throw new ProfileException($"{where}: size must be between 0.05 and 2");
        double angle;
        try
        {
            angle = AngleOf(e.Direction);
        }
        catch (FormatException x)
        {
            throw new ProfileException($"{where}: {x.Message}");
        }

        var targets = new List<KeyTarget>();
        foreach (var name in e.Keys ?? [])
        {
            if (KeyNames.TryResolve(name, out var t))
                targets.Add(t);
            else
                warnings.Add($"{where}: unknown key '{name}', skipped");
        }
        var zones = new List<LightingZone>();
        foreach (var name in e.Zones ?? [])
        {
            var match = LightingZones.All.Where(z => string.Equals(LightingZones.FieldName(z), name, StringComparison.OrdinalIgnoreCase))
                .Cast<LightingZone?>().FirstOrDefault();
            if (match is { } zone)
                zones.Add(zone);
            else
                warnings.Add($"{where}: unknown zone '{name}' (use lightBar, vents or logo), skipped");
        }
        if ((e.Keys?.Count ?? 0) + (e.Zones?.Count ?? 0) > 0 && targets.Count == 0 && zones.Count == 0)
            warnings.Add($"{where}: none of its keys or zones are known, so it covers nothing");
        return new LightingEffect(kind, colours, e.Speed ?? DefaultSpeed, angle, e.Size ?? DefaultSize, targets, zones)
        {
            CoversNothing = (e.Keys?.Count ?? 0) + (e.Zones?.Count ?? 0) > 0 && targets.Count == 0 && zones.Count == 0,
        };
    }

    /// <summary>Set when every key and zone it names is unknown: it then lights nothing.</summary>
    public bool CoversNothing { get; init; }
}

/// <summary>
/// Works out each lamp's colour at a moment in time: the profile's fixed colours, then
/// each effect in order. Positions are the lamps' centres, in keyboard widths from the
/// top left (so x runs 0 to 1). Times are in seconds from any fixed start.
/// </summary>
public sealed class EffectEngine
{
    private readonly Rgb[] _base;
    private readonly (float X, float Y)[] _pos;
    private readonly List<(LightingEffect Effect, int[] Lamps, Line Line)> _effects = [];
    private readonly ILampLayout _layout;
    private readonly List<(int Lamp, double Time)> _presses = [];
    private readonly double[] _lastPress;
    private readonly float _height;

    public EffectEngine(LightingProfile profile, ILampLayout layout, IReadOnlyList<(float X, float Y)> positions, ICollection<string>? unmatched = null)
    {
        if (positions.Count != layout.LampCount)
            throw new ArgumentException("One position per lamp");
        _layout = layout;
        _base = FramePlanner.Plan(profile, layout, unmatched);
        _pos = [.. positions];
        _height = _pos.Length == 0 ? 0 : _pos.Max(p => p.Y);
        _lastPress = [.. Enumerable.Repeat(double.NegativeInfinity, layout.LampCount)];
        foreach (var effect in profile.Effects)
        {
            if (effect.CoversNothing)
                continue;
            _effects.Add((effect, LampsOf(effect, layout), LineOf(effect.Angle)));
        }
        IsAnimated = _effects.Any(e => EffectKinds.IsAnimated(e.Effect.Kind));
        UsesKeyPresses = _effects.Any(e => EffectKinds.UsesKeyPresses(e.Effect.Kind));
    }

    /// <summary>The lamps an effect covers, in lamp order.</summary>
    public static int[] LampsOf(LightingEffect effect, ILampLayout layout)
    {
        if (effect.CoversNothing)
            return [];
        if (effect.CoversEverything)
            return [.. Enumerable.Range(0, layout.LampCount)];
        var set = new SortedSet<int>();
        foreach (var t in effect.Targets)
            set.UnionWith(FramePlanner.Resolve(t, layout));
        foreach (var (i, zone) in layout.ZoneLamps)
        {
            if (effect.Zones.Contains(zone))
                set.Add(i);
        }
        return [.. set.Where(i => i >= 0 && i < layout.LampCount)];
    }

    /// <summary>Rain's colour when none is chosen.</summary>
    public static readonly Rgb RainColour = new(0, 160, 255);

    /// <summary>True when frames change over time, so they must be sent repeatedly.</summary>
    public bool IsAnimated { get; }

    /// <summary>True when an effect reacts to key presses.</summary>
    public bool UsesKeyPresses { get; }

    public int LampCount => _base.Length;

    /// <summary>A key went down. Only which lamps it lights is kept, for a few seconds.</summary>
    public void Press(ushort virtualKey, double time)
    {
        foreach (var lamp in _layout.IndicesForKey(virtualKey))
        {
            if (lamp < 0 || lamp >= _base.Length)
                continue;
            _lastPress[lamp] = time;
            _presses.Add((lamp, time));
        }
        _presses.RemoveAll(p => time - p.Time > 4);
        if (_presses.Count > 48)
            _presses.RemoveRange(0, _presses.Count - 48);
    }

    public Rgb[] Frame(double time)
    {
        var frame = (Rgb[])_base.Clone();
        foreach (var (effect, lamps, line) in _effects)
        {
            foreach (var i in lamps)
                frame[i] = Shade(effect, line, i, time, frame[i]);
        }
        return frame;
    }

    private Rgb Shade(LightingEffect e, in Line line, int i, double t, Rgb below)
    {
        var (x, y) = _pos[i];
        var colours = e.Colours;
        switch (e.Kind)
        {
            case EffectKind.Solid:
                return colours[0];

            case EffectKind.Gradient:
            {
                var length = line.Hi - line.Lo;
                var s = length < 1e-6 ? 0 : (line.Along(x, y) - line.Lo) / length;
                return Sample(colours, s, wrap: false);
            }

            case EffectKind.Wave:
            {
                var s = (line.Along(x, y) - t * e.Speed * 0.25) / Math.Max(e.Size, 0.05);
                return colours.Count == 0 ? Hue(s) : Sample(colours, Frac(s), wrap: true);
            }

            case EffectKind.Breathing:
            {
                var cycle = t * e.Speed / 3;
                var level = 0.5 - 0.5 * Math.Cos(2 * Math.PI * cycle);
                var colour = colours.Count == 0 ? Hue(Math.Floor(cycle) * 0.17) : colours[(int)Math.Floor(cycle) % colours.Count];
                return Scale(colour, level);
            }

            case EffectKind.ColourCycle:
            {
                var s = t * e.Speed / 6;
                return colours.Count == 0 ? Hue(s) : Sample(colours, Frac(s), wrap: true);
            }

            case EffectKind.Ripple:
            {
                double strongest = 0;
                var colour = colours.Count == 0 ? Rgb.Black : colours[0];
                var life = 1.6 / e.Speed;
                var width = Math.Max(e.Size, 0.05) * 0.25;
                for (var n = 0; n < _presses.Count; n++)
                {
                    var (lamp, at) = _presses[n];
                    var age = t - at;
                    if (age < 0 || age > life)
                        continue;
                    var radius = age * e.Speed * 0.6;
                    var (px, py) = _pos[lamp];
                    var d = Math.Sqrt((x - px) * (x - px) + (y - py) * (y - py));
                    var level = Math.Max(0, 1 - Math.Abs(d - radius) / width) * (1 - age / life);
                    if (level > strongest)
                    {
                        strongest = level;
                        if (colours.Count == 0)
                            colour = Hue(at * 0.37);
                        else
                            colour = colours[n % colours.Count];
                    }
                }
                return Mix(below, colour, strongest);
            }

            case EffectKind.Reactive:
            {
                var age = t - _lastPress[i];
                var life = 1.0 / e.Speed;
                if (age < 0 || age > life)
                    return below;
                var colour = colours.Count == 0 ? Hue(_lastPress[i] * 0.37) : colours[0];
                return Mix(below, colour, 1 - age / life);
            }

            case EffectKind.Starlight:
            {
                var period = 2.0 / e.Speed;
                var phase = Hash(i, 0);
                var cycle = t / period + phase;
                var n = (long)Math.Floor(cycle);
                var density = Math.Clamp(e.Size * 0.3, 0.02, 0.9);
                if (Hash(i, n + 1) >= density)
                    return below;
                var level = Math.Sin(Math.PI * Frac(cycle));
                var pick = Hash(i, n + 7);
                var colour = colours.Count == 0 ? Hue(pick) : colours[(int)(pick * colours.Count) % colours.Count];
                return Mix(below, colour, level);
            }

            case EffectKind.Rain:
            {
                var column = (int)Math.Round(x * 22);
                var span = _height + 0.3;
                var head = Frac(t * e.Speed * 0.35 / span + Hash(column, 3)) * (span + 0.2) - 0.1;
                var trail = Math.Max(e.Size, 0.05) * 0.4;
                var behind = head - y;
                if (behind < 0 || behind > trail)
                    return below;
                var colour = colours.Count == 0 ? RainColour : colours[column % colours.Count];
                return Mix(below, colour, 1 - behind / trail);
            }
        }
        return below;
    }

    /// <summary>An effect's direction, and how far along it the first and last lamps are.</summary>
    private readonly record struct Line(double Cos, double Sin, double Lo, double Hi)
    {
        public double Along(double x, double y) => x * Cos + y * Sin;
    }

    /// <summary>Worked out once for each effect rather than for each lamp in each frame.</summary>
    private Line LineOf(double angle)
    {
        var a = angle * Math.PI / 180;
        var line = new Line(Math.Cos(a), Math.Sin(a), 0, 1);
        if (_pos.Length == 0)
            return line;
        double lo = double.MaxValue, hi = double.MinValue;
        foreach (var (x, y) in _pos)
        {
            var s = line.Along(x, y);
            lo = Math.Min(lo, s);
            hi = Math.Max(hi, s);
        }
        return line with { Lo = lo, Hi = hi };
    }

    private static double Frac(double v) => v - Math.Floor(v);

    /// <summary>A colour along a list: s from 0 to 1 runs through them in order.</summary>
    public static Rgb Sample(IReadOnlyList<Rgb> colours, double s, bool wrap)
    {
        if (colours.Count == 1)
            return colours[0];
        s = Math.Clamp(s, 0, 1);
        var steps = wrap ? colours.Count : colours.Count - 1;
        var pos = s * steps;
        var k = Math.Min((int)Math.Floor(pos), steps - 1);
        var a = colours[k % colours.Count];
        var b = colours[(k + 1) % colours.Count];
        return Mix(a, b, pos - k);
    }

    public static Rgb Mix(Rgb a, Rgb b, double f)
    {
        f = Math.Clamp(f, 0, 1);
        return new((byte)Math.Round(a.R + (b.R - a.R) * f), (byte)Math.Round(a.G + (b.G - a.G) * f), (byte)Math.Round(a.B + (b.B - a.B) * f));
    }

    private static Rgb Scale(Rgb c, double f) => Mix(Rgb.Black, c, f);

    /// <summary>A fully saturated colour around the colour wheel; h from 0 to 1 is one turn.</summary>
    public static Rgb Hue(double h)
    {
        h = Frac(h) * 6;
        var x = 1 - Math.Abs(h % 2 - 1);
        var (r, g, b) = (int)h switch
        {
            0 => (1.0, x, 0.0),
            1 => (x, 1.0, 0.0),
            2 => (0.0, 1.0, x),
            3 => (0.0, x, 1.0),
            4 => (x, 0.0, 1.0),
            _ => (1.0, 0.0, x),
        };
        return new((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));
    }

    /// <summary>A repeatable number from 0 to 1 for a lamp and a step.</summary>
    private static double Hash(int a, long b)
    {
        unchecked
        {
            var h = (ulong)(a * 73856093) ^ ((ulong)b * 19349663UL) ^ 0x9E3779B97F4A7C15UL;
            h ^= h >> 33;
            h *= 0xFF51AFD7ED558CCDUL;
            h ^= h >> 33;
            h *= 0xC4CEB9FE1A85EC53UL;
            h ^= h >> 33;
            return (h >> 11) * (1.0 / (1UL << 53));
        }
    }
}
