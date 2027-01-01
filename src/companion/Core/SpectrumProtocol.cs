using System.Text.Json.Serialization;

namespace LegionLightingProfiles.Core;

/// <summary>
/// The Spectrum keyboard's packets for its own stored lighting profiles: reading the key
/// map, reading which profile is current, and reading and writing a profile's effects.
/// The packet layouts are the ones Lenovo Legion Toolkit uses (credited in
/// THIRD_PARTY_NOTICES.md); the driver's src/core/spectrum.c builds the others.
/// Every packet is one 960-byte feature report with report ID 7.
/// </summary>
public static class SpectrumProtocol
{
    public const int ReportLength = 960;
    public const byte ReportId = 7;

    public const byte OpKeyCount = 0xC4;
    public const byte OpKeyPage = 0xC5;
    public const byte OpGetProfile = 0xCA;
    public const byte OpSetEffects = 0xCB;
    public const byte OpGetEffects = 0xCC;
    public const byte OpCompatibility = 0xD1;

    /// <summary>The keyboard's stored profiles are numbered 1 to 6.</summary>
    public const int FirstSlot = 1, LastSlot = 6;

    /// <summary>LLT's effect type for a fixed colour ("Always").</summary>
    public const byte EffectAlways = 11;

    /// <summary>
    /// The effect Lenovo's software puts in a profile that Aurora (colours sent from Windows) runs on:
    /// it lights nothing itself, so only the colours sent show.
    /// </summary>
    public const byte EffectAuroraSync = 13;

    /// <summary>The key code an effect lists to cover every light, keys and zones.</summary>
    public const ushort AllLights = 0x65;

    /// <summary>LLT's colour mode for an effect with its own colour list.</summary>
    public const byte ColourList = 2;

    /// <summary>Codes from here up are the light bar, vents and logo, not keys.</summary>
    public const ushort FirstZoneCode = 0x100;

    private const int HeaderLength = 4;
    private const int EffectHeaderLength = 14;

    private static byte[] Request(byte op)
    {
        var buf = new byte[ReportLength];
        buf[0] = ReportId;
        buf[1] = op;
        buf[2] = 0xC0; // ReportLength % 256, as Lenovo's software sends it
        buf[3] = 0x03;
        return buf;
    }

    public static byte[] CompatibilityRequest() => Request(OpCompatibility);

    public static byte[] KeyCountRequest()
    {
        var buf = Request(OpKeyCount);
        buf[4] = 7;
        return buf;
    }

    public static byte[] KeyPageRequest(int row, bool extra)
    {
        var buf = Request(OpKeyPage);
        buf[4] = (byte)(extra ? 8 : 7);
        buf[5] = (byte)row;
        return buf;
    }

    public static byte[] GetProfileRequest() => Request(OpGetProfile);

    public static byte[] GetEffectsRequest(int slot)
    {
        CheckSlot(slot);
        var buf = Request(OpGetEffects);
        buf[4] = (byte)slot;
        return buf;
    }

    public static bool IsCompatible(byte[] response) => response[4] == 0;

    public static (int Rows, int Cols)? KeyCount(byte[] response)
    {
        int rows = response[5], cols = response[6];
        return rows is > 0 and <= 16 && cols is > 0 and <= 32 ? (rows, cols) : null;
    }

    public static ushort[] KeyPage(byte[] response, int cols)
    {
        var codes = new ushort[cols];
        for (var x = 0; x < cols; x++)
        {
            var item = 6 + 3 * x;
            codes[x] = (ushort)(response[item + 1] | (response[item + 2] << 8));
        }
        return codes;
    }

    public static int Profile(byte[] response) => response[4];

    public static void CheckSlot(int slot)
    {
        if (slot is < FirstSlot or > LastSlot)
            throw new ArgumentOutOfRangeException(nameof(slot), $"The keyboard's profiles are {FirstSlot} to {LastSlot}, not {slot}");
    }

    /// <summary>
    /// The packet that stores effects in a profile. Throws if they do not fit in one
    /// packet, which is all the keyboard takes.
    /// </summary>
    public static byte[] SetEffectsRequest(int slot, IReadOnlyList<SpectrumEffect> effects)
    {
        CheckSlot(slot);
        if (effects.Count is 0 or > 255)
            throw new ArgumentException("A keyboard profile holds 1 to 255 effects");
        var needed = HeaderLength + 3 + effects.Sum(e => e.Size);
        if (needed > ReportLength)
            throw new SpectrumException($"The layout needs {needed} bytes but the keyboard takes {ReportLength}; use fewer colours");

        var buf = Request(OpSetEffects);
        var p = HeaderLength;
        buf[p++] = (byte)slot;
        buf[p++] = 1;
        buf[p++] = 1;
        for (var i = 0; i < effects.Count; i++)
        {
            var e = effects[i];
            if (e.Colours.Count > 255 || e.Keys.Count > 255)
                throw new ArgumentException("An effect holds at most 255 colours and 255 keys");
            buf[p++] = (byte)(i + 1);
            foreach (var b in new byte[] { 6, 1, e.Type, 2, e.Speed, 3, e.Clockwise, 4, e.Direction, 5, e.ColourMode, 6, 0 })
                buf[p++] = b;
            buf[p++] = (byte)e.Colours.Count;
            foreach (var c in e.Colours)
            {
                buf[p++] = c.R;
                buf[p++] = c.G;
                buf[p++] = c.B;
            }
            buf[p++] = (byte)e.Keys.Count;
            foreach (var k in e.Keys)
            {
                buf[p++] = (byte)(k & 0xFF);
                buf[p++] = (byte)(k >> 8);
            }
        }
        // The length byte is the bytes used, modulo 255, as Lenovo Legion Toolkit writes it.
        buf[2] = (byte)(p % 255);
        return buf;
    }

    /// <summary>Reads the effects in a GetEffects response. Returns the profile number and its effects.</summary>
    public static (int Slot, List<SpectrumEffect> Effects) ParseEffects(byte[] response)
    {
        if (response.Length < ReportLength || response[1] != OpGetEffects)
            throw new SpectrumException("The keyboard did not answer with a profile's effects");
        var slot = response[4];
        var p = 7;
        var effects = new List<SpectrumEffect>();
        var last = 1;
        while (p + 1 + EffectHeaderLength < ReportLength)
        {
            var number = response[p];
            if (number < last || number == 0)
                break;
            last = number;
            var h = p + 1;
            byte type = response[h + 2], speed = response[h + 4], clockwise = response[h + 6], direction = response[h + 8], mode = response[h + 10];
            p = h + EffectHeaderLength - 1;
            var colours = new List<Rgb>();
            int count = response[p++];
            for (var i = 0; i < count && p + 3 <= ReportLength; i++, p += 3)
                colours.Add(new Rgb(response[p], response[p + 1], response[p + 2]));
            if (p >= ReportLength)
                break;
            var keys = new List<ushort>();
            count = response[p++];
            for (var i = 0; i < count && p + 2 <= ReportLength; i++, p += 2)
                keys.Add((ushort)(response[p] | (response[p + 1] << 8)));
            effects.Add(new SpectrumEffect(type, speed, clockwise, direction, mode, colours, keys));
        }
        return (slot, effects);
    }

    /// <summary>
    /// Fixed-colour effects for a layout: one per colour, in order of first use, keys in
    /// lamp order. Lamps that are off get no effect, which leaves them unlit.
    /// </summary>
    public static List<SpectrumEffect> StaticEffects(IReadOnlyList<ushort> codes, IReadOnlyList<Rgb> colours)
    {
        if (codes.Count != colours.Count)
            throw new ArgumentException("One colour per lamp");
        var effects = new List<SpectrumEffect>();
        foreach (var group in codes.Zip(colours).Where(p => !p.Second.IsOff).GroupBy(p => p.Second))
        {
            foreach (var chunk in group.Select(p => p.First).Chunk(255))
                effects.Add(SpectrumEffect.Static(group.Key, chunk));
        }
        if (effects.Count == 0)
        {
            // Everything off: one black effect, as an empty profile may show the keyboard's default.
            effects.Add(SpectrumEffect.Static(Rgb.Black, [.. codes.Take(255)]));
        }
        return effects;
    }
}

/// <summary>One effect in a keyboard profile, with LLT's raw field values.</summary>
public sealed record SpectrumEffect(
    byte Type,
    byte Speed,
    byte Clockwise,
    byte Direction,
    byte ColourMode,
    IReadOnlyList<Rgb> Colours,
    IReadOnlyList<ushort> Keys)
{
    public static SpectrumEffect Static(Rgb colour, IReadOnlyList<ushort> keys) =>
        new(SpectrumProtocol.EffectAlways, 0, 0, 0, SpectrumProtocol.ColourList, [colour], keys);

    /// <summary>Aurora sync over every light: a profile of just this shows only the colours Windows sends.</summary>
    public static SpectrumEffect AuroraSync() =>
        new(SpectrumProtocol.EffectAuroraSync, 0, 0, 0, 0, [], [SpectrumProtocol.AllLights]);

    /// <summary>Bytes this effect takes in a packet.</summary>
    [JsonIgnore]
    public int Size => 1 + 13 + 1 + 3 * Colours.Count + 1 + 2 * Keys.Count;

    public bool SameAs(SpectrumEffect other) =>
        Type == other.Type && Speed == other.Speed && Clockwise == other.Clockwise && Direction == other.Direction &&
        ColourMode == other.ColourMode && Colours.SequenceEqual(other.Colours) && Keys.SequenceEqual(other.Keys);
}

public sealed class SpectrumException(string message) : Exception(message);

/// <summary>
/// The keyboard's key map: a grid of Spectrum key codes and a row of extra lamps,
/// numbered into lamps the way the driver numbers them (row by row, each code once,
/// then the extra lamps), so "Lamp:N" in a profile means the same lamp.
/// </summary>
public sealed class SpectrumKeyMap(IReadOnlyList<ushort[]> rows, IReadOnlyList<ushort> extra)
{
    public IReadOnlyList<ushort[]> Rows { get; } = rows;
    public IReadOnlyList<ushort> Extra { get; } = extra;

    public IReadOnlyList<ushort> LampCodes()
    {
        var seen = new HashSet<ushort>();
        var codes = new List<ushort>();
        foreach (var code in Rows.SelectMany(r => r).Concat(Extra))
        {
            if (code != 0 && seen.Add(code))
                codes.Add(code);
        }
        return codes;
    }

    public bool SameAs(SpectrumKeyMap other) =>
        Rows.Count == other.Rows.Count && Rows.Zip(other.Rows).All(p => p.First.SequenceEqual(p.Second)) && Extra.SequenceEqual(other.Extra);

    /// <summary>ISO keyboards (UK and most of Europe) have the extra key beside Enter, code 0xA8.</summary>
    public bool IsIso => Rows.Any(r => r.Contains((ushort)0xA8));
}

/// <summary>A lamp layout made from the keyboard's key codes, for FramePlanner.</summary>
public sealed class SpectrumLampLayout : ILampLayout
{
    private readonly Dictionary<ushort, List<int>> _byKey = [];

    public SpectrumLampLayout(IReadOnlyList<ushort> codes, bool iso, bool ukLayout)
    {
        Codes = codes;
        var accent = new List<int>();
        var zones = new Dictionary<int, LightingZone>();
        for (var i = 0; i < codes.Count; i++)
        {
            var code = codes[i];
            if (code >= SpectrumProtocol.FirstZoneCode)
            {
                accent.Add(i);
                if (LightingZones.ForSpectrumCode(code) is { } zone)
                    zones[i] = zone;
                continue;
            }
            var usage = LltConverter.UsageFor(code, iso);
            var vk = usage == 0 ? (ushort)0 : LltConverter.VirtualKeyFor(usage, ukLayout);
            if (vk == 0)
                continue;
            if (!_byKey.TryGetValue(vk, out var list))
                _byKey[vk] = list = [];
            list.Add(i);
        }
        AccentIndices = accent;
        ZoneLamps = zones;
    }

    public IReadOnlyList<ushort> Codes { get; }
    public int LampCount => Codes.Count;
    public IReadOnlyList<int> AccentIndices { get; }
    public IReadOnlyDictionary<int, LightingZone> ZoneLamps { get; }
    public IReadOnlyList<int> IndicesForKey(ushort virtualKey) => _byKey.TryGetValue(virtualKey, out var l) ? l : [];
}

/// <summary>Turns a profile into the effects stored on the keyboard.</summary>
public static class KeyboardLayoutPlanner
{
    // A gradient is stored as this many fixed colours, as one for each light would not fit.
    private const int GradientSteps = 16;

    /// <summary>
    /// The effects that show a profile on this key map: fixed colours, and the keyboard's own
    /// version of the moving effects. The profile's brightness is multiplied into the colours; the
    /// keyboard's own brightness setting is left as it is. Names that match no lamp go in unmatched,
    /// and what the keyboard cannot do goes in differences, as sentences.
    /// </summary>
    public static List<SpectrumEffect> Effects(LightingProfile profile, SpectrumKeyMap keyMap, WindowsKeyboardLayout layout, ICollection<string>? unmatched = null, ICollection<string>? differences = null)
    {
        var codes = keyMap.LampCodes();
        if (codes.Count == 0)
            throw new SpectrumException("The keyboard reported no keys");
        var iso = keyMap.IsIso;
        var uk = layout switch { WindowsKeyboardLayout.Uk => true, WindowsKeyboardLayout.Us => false, _ => iso };
        var lamps = new SpectrumLampLayout(codes, iso, uk);
        var frame = FramePlanner.Plan(profile, lamps, unmatched);
        var level = Math.Clamp(profile.Brightness ?? 1.0, 0, 1);

        // Which moving effect has each lamp. A later one takes lamps from an earlier one, as on the screen.
        var owner = new LightingEffect?[frame.Length];
        var moving = new List<LightingEffect>();
        foreach (var effect in profile.Effects)
        {
            var covered = EffectEngine.LampsOf(effect, lamps);
            if (covered.Length == 0)
                continue;
            var name = EffectKinds.DisplayName(effect.Kind);
            if (effect.Kind == EffectKind.Gradient)
            {
                var along = Along(keyMap, codes, effect.Angle);
                foreach (var i in covered)
                    (owner[i], frame[i]) = (null, EffectEngine.Sample(effect.Colours, Math.Round(along[i] * (GradientSteps - 1)) / (GradientSteps - 1), wrap: false));
                continue;
            }
            // A wave or cycle of one colour stands still.
            if (effect.Kind == EffectKind.Solid || (effect.Kind is EffectKind.Wave or EffectKind.ColourCycle && effect.Colours.Count == 1))
            {
                foreach (var i in covered)
                    (owner[i], frame[i]) = (null, effect.Colours[0]);
                continue;
            }
            if (EffectKinds.UsesKeyPresses(effect.Kind))
                covered = [.. covered.Where(i => codes[i] < SpectrumProtocol.FirstZoneCode)]; // only keys are pressed
            if (KeyboardEffects.From(effect, [], level) is null)
            {
                differences?.Add($"{name} is left out: the keyboard has no such effect of its own.");
                continue;
            }
            if (EffectKinds.IsOverlay(effect.Kind) && covered.Any(i => owner[i] is not null || !frame[i].IsOff))
            {
                differences?.Add($"{name} is left out: the keyboard can only run it over keys that are off, and here there are colours beneath it.");
                continue;
            }
            if (effect.Colours.Count > KeyboardEffects.MaxColours)
                differences?.Add($"{name} uses its first {KeyboardEffects.MaxColours} colours, as many as the keyboard takes.");
            moving.Add(effect);
            foreach (var i in covered)
                owner[i] = effect;
        }

        var still = Enumerable.Range(0, codes.Count).Where(i => owner[i] is null).ToList();
        var effects = still.Count == 0 ? [] : SpectrumProtocol.StaticEffects([.. still.Select(i => codes[i])], [.. still.Select(i => EffectEngine.Mix(Rgb.Black, frame[i], level))]);
        foreach (var effect in moving)
        {
            var keys = Enumerable.Range(0, codes.Count).Where(i => ReferenceEquals(owner[i], effect)).Select(i => codes[i]).ToList();
            foreach (var chunk in keys.Chunk(255))
                effects.Add(KeyboardEffects.From(effect, chunk, level)!);
        }
        return effects;
    }

    /// <summary>How far along a direction each lamp is, 0 to 1, from where the key map has it (as the driver places them).</summary>
    private static double[] Along(SpectrumKeyMap map, IReadOnlyList<ushort> codes, double angle)
    {
        // The keyboard deck is about 330 by 115 mm.
        const double Height = 115.0 / 330;
        var rows = map.Rows.Select(r => (IReadOnlyList<ushort>)r).Append(map.Extra).ToList();
        var cells = new Dictionary<ushort, List<double>>();
        var placed = map.Rows.SelectMany(r => r).ToHashSet(); // the extra row repeats some
        var radians = angle * Math.PI / 180;
        for (var y = 0; y < rows.Count; y++)
        {
            for (var x = 0; x < rows[y].Count; x++)
            {
                var code = rows[y][x];
                if (code == 0 || (y == map.Rows.Count && placed.Contains(code)))
                    continue;
                if (!cells.TryGetValue(code, out var list))
                    cells[code] = list = [];
                list.Add((x + 0.5) / rows[y].Count * Math.Cos(radians) + (y + 0.5) / rows.Count * Height * Math.Sin(radians));
            }
        }
        var along = codes.Select(c => cells[c].Average()).ToArray();
        double lo = along.Min(), hi = along.Max();
        return [.. along.Select(a => hi - lo < 1e-6 ? 0 : (a - lo) / (hi - lo))];
    }
}

/// <summary>A copy of one keyboard profile's effects, saved before it is replaced.</summary>
public sealed class KeyboardBackup
{
    [JsonPropertyName("slot")] public int Slot { get; set; }
    [JsonPropertyName("saved")] public DateTimeOffset Saved { get; set; }
    [JsonPropertyName("effects")] public List<KeyboardBackupEffect> Effects { get; set; } = [];

    public static KeyboardBackup From(int slot, IEnumerable<SpectrumEffect> effects) => new()
    {
        Slot = slot,
        Saved = DateTimeOffset.Now,
        Effects = [.. effects.Select(e => new KeyboardBackupEffect
        {
            Type = e.Type, Speed = e.Speed, Clockwise = e.Clockwise, Direction = e.Direction, ColourMode = e.ColourMode,
            Colours = [.. e.Colours.Select(c => c.ToString())],
            Keys = [.. e.Keys.Select(k => (int)k)],
        })],
    };

    public List<SpectrumEffect> ToEffects() => [.. Effects.Select(e => new SpectrumEffect(
        e.Type, e.Speed, e.Clockwise, e.Direction, e.ColourMode,
        [.. e.Colours.Select(Rgb.Parse)],
        [.. e.Keys.Select(k => k is >= 0 and <= ushort.MaxValue ? (ushort)k : throw new ProfileException($"Key code {k} is out of range"))]))];

    public string ToJson() => System.Text.Json.JsonSerializer.Serialize(this, KeyboardBackupJsonContext.Default.KeyboardBackup) + Environment.NewLine;

    /// <exception cref="ProfileException">It is not a backup, or has a null where its contents should be.</exception>
    public static KeyboardBackup FromJson(string json)
    {
        var backup = System.Text.Json.JsonSerializer.Deserialize(json, KeyboardBackupJsonContext.Default.KeyboardBackup);
        return backup?.Effects is { } effects && effects.All(e => e is { Keys: not null, Colours: { } colours } && colours.All(c => c is not null))
            ? backup : throw new ProfileException("Not a keyboard backup");
    }
}

public sealed class KeyboardBackupEffect
{
    [JsonPropertyName("type")] public byte Type { get; set; }
    [JsonPropertyName("speed")] public byte Speed { get; set; }
    [JsonPropertyName("clockwise")] public byte Clockwise { get; set; }
    [JsonPropertyName("direction")] public byte Direction { get; set; }
    [JsonPropertyName("colourMode")] public byte ColourMode { get; set; }
    [JsonPropertyName("colours")] public List<string> Colours { get; set; } = [];
    [JsonPropertyName("keys")] public List<int> Keys { get; set; } = [];
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(KeyboardBackup))]
internal sealed partial class KeyboardBackupJsonContext : JsonSerializerContext;
