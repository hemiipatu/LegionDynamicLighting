using System.Text.Json;

namespace LegionLightingProfiles.Core;

public enum WindowsKeyboardLayout
{
    /// <summary>Pick from the keyboard: UK for ISO keyboards, US otherwise.</summary>
    Auto,
    Us,
    Uk,
}

/// <summary>
/// Converts a Spectrum keyboard profile exported from Lenovo Legion Toolkit
/// (Keyboard page, Export) into a profile. LLT stores a list of effects, each
/// with colours and Spectrum key codes; later effects win where they overlap.
/// Animated ones become the nearest effect here.
/// </summary>
public static class LltConverter
{
    // Spectrum key code to HID usage (Keyboard/Keypad page), as in the driver's
    // src/core/spectrum.c table (Legion 7 Gen 7 and 8, US layout).
    private static readonly Dictionary<ushort, byte> Usages = new()
    {
        [0x01] = 0x29, [0x02] = 0x3A, [0x03] = 0x3B, [0x04] = 0x3C, [0x05] = 0x3D, [0x06] = 0x3E,
        [0x07] = 0x3F, [0x08] = 0x40, [0x09] = 0x41, [0x0A] = 0x42, [0x0B] = 0x43, [0x0C] = 0x44,
        [0x0D] = 0x45, [0x0E] = 0x49, [0x0F] = 0x46, [0x10] = 0x4C, [0x11] = 0x4A, [0x12] = 0x4D,
        [0x13] = 0x4B, [0x14] = 0x4E, [0x16] = 0x35, [0x17] = 0x1E, [0x18] = 0x1F, [0x19] = 0x20,
        [0x1A] = 0x21, [0x1B] = 0x22, [0x1C] = 0x23, [0x1D] = 0x24, [0x1E] = 0x25, [0x1F] = 0x26,
        [0x20] = 0x27, [0x21] = 0x2D, [0x22] = 0x2E, [0x26] = 0x53, [0x27] = 0x54, [0x28] = 0x55,
        [0x29] = 0x56, [0x38] = 0x2A, [0x40] = 0x2B, [0x42] = 0x14, [0x43] = 0x1A, [0x44] = 0x08,
        [0x45] = 0x15, [0x46] = 0x17, [0x47] = 0x1C, [0x48] = 0x18, [0x49] = 0x0C, [0x4A] = 0x12,
        [0x4B] = 0x13, [0x4C] = 0x2F, [0x4D] = 0x30, [0x4E] = 0x31, [0x4F] = 0x5F, [0x50] = 0x60,
        [0x51] = 0x61, [0x55] = 0x39, [0x58] = 0x07, [0x59] = 0x09, [0x5A] = 0x0A, [0x5B] = 0x0E,
        [0x5C] = 0x0F, [0x5D] = 0x33, [0x5F] = 0x34, [0x68] = 0x57, [0x6A] = 0xE1, [0x6D] = 0x04,
        [0x6E] = 0x16, [0x6F] = 0x06, [0x70] = 0x19, [0x71] = 0x0B, [0x72] = 0x0D, [0x73] = 0x10,
        [0x74] = 0x36, [0x75] = 0x37, [0x76] = 0x38, [0x77] = 0x28, [0x79] = 0x5C, [0x7B] = 0x5D,
        [0x7C] = 0x5E, [0x7F] = 0xE0, [0x82] = 0x1D, [0x83] = 0x1B, [0x87] = 0x05, [0x88] = 0x11,
        [0x8D] = 0xE5, [0x8E] = 0x59, [0x90] = 0x5A, [0x92] = 0x5B, [0x96] = 0xE3, [0x97] = 0xE2,
        [0x98] = 0x2C, [0x9A] = 0xE6, [0x9B] = 0xE4, [0x9C] = 0x50, [0x9D] = 0x52, [0x9F] = 0x51,
        [0xA1] = 0x4F, [0xA3] = 0x62, [0xA5] = 0x63, [0xA7] = 0x58,
    };

    /// <summary>The HID usage of a Spectrum key code, or 0 (Fn, unknown codes).</summary>
    public static byte UsageFor(ushort code, bool iso)
    {
        if (iso && code == 0x4E)
            return 0x64; // \| beside Left Shift
        if (iso && code == 0xA8)
            return 0x32; // #~ beside Enter
        return Usages.GetValueOrDefault(code);
    }

    /// <summary>The Fn key, which has a light but no HID usage.</summary>
    public const ushort FnCode = 0x80;

    /// <summary>The virtual key Windows gives a HID usage on the US or UK layout, or 0.</summary>
    public static ushort VirtualKeyFor(byte usage, bool ukLayout)
    {
        if (ukLayout)
        {
            switch (usage)
            {
                case 0x32: return 0xDE; // #~  -> Oem7
                case 0x34: return 0xC0; // '@  -> Oem3
                case 0x35: return 0xDF; // `¬  -> Oem8
                case 0x64: return 0xDC; // \|  -> Oem5
            }
        }

        return usage switch
        {
            >= 0x04 and <= 0x1D => (ushort)('A' + usage - 0x04),
            >= 0x1E and <= 0x26 => (ushort)('1' + usage - 0x1E),
            0x27 => '0',
            0x28 => 0x0D, 0x29 => 0x1B, 0x2A => 0x08, 0x2B => 0x09, 0x2C => 0x20,
            0x2D => 0xBD, 0x2E => 0xBB, 0x2F => 0xDB, 0x30 => 0xDD, 0x31 => 0xDC,
            0x32 => 0xDC, 0x33 => 0xBA, 0x34 => 0xDE, 0x35 => 0xC0,
            0x36 => 0xBC, 0x37 => 0xBE, 0x38 => 0xBF, 0x39 => 0x14,
            >= 0x3A and <= 0x45 => (ushort)(0x70 + usage - 0x3A),
            0x46 => 0x2C, 0x49 => 0x2D, 0x4A => 0x24, 0x4B => 0x21, 0x4C => 0x2E,
            0x4D => 0x23, 0x4E => 0x22, 0x4F => 0x27, 0x50 => 0x25, 0x51 => 0x28, 0x52 => 0x26,
            0x53 => 0x90, 0x54 => 0x6F, 0x55 => 0x6A, 0x56 => 0x6D, 0x57 => 0x6B, 0x58 => 0x0D,
            >= 0x59 and <= 0x61 => (ushort)(0x61 + usage - 0x59),
            0x62 => 0x60, 0x63 => 0x6E, 0x64 => 0xE2,
            0xE0 => 0xA2, 0xE1 => 0xA0, 0xE2 => 0xA4, 0xE3 => 0x5B,
            0xE4 => 0xA3, 0xE5 => 0xA1, 0xE6 => 0xA5,
            _ => 0,
        };
    }

    // LLT effects that light everything from another source; they have no key colours.
    private static readonly HashSet<string> AllLightsEffects = [with(StringComparer.OrdinalIgnoreCase), "AudioBounce", "AudioRipple", "AuroraSync", "10", "11", "12"];

    // LLT's SpectrumKeyboardBacklightEffectType values, for files that store numbers.
    private static readonly string[] EffectNames =
    [
        "Always", "RainbowScrew", "RainbowWave", "ColorChange", "ColorWave", "ColorPulse",
        "Smooth", "Rain", "Ripple", "Type", "AudioBounce", "AudioRipple", "AuroraSync",
    ];

    private const string NotAnExport = "Not an LLT Spectrum export: expected a list of effects";

    /// <exception cref="ProfileException">It is not an export, or has no colours to take.</exception>
    public static ProfileFile Convert(
        string lltJson,
        string name,
        IEnumerable<string> games,
        WindowsKeyboardLayout layout,
        List<string> warnings)
    {
        try
        {
            return Read(lltJson, name, games, layout, warnings);
        }
        catch (JsonException e)
        {
            throw new ProfileException($"Not valid JSON ({e.Message})");
        }
        catch (InvalidOperationException)
        {
            throw new ProfileException(NotAnExport); // a list, but of something else
        }
    }

    private static ProfileFile Read(string lltJson, string name, IEnumerable<string> games, WindowsKeyboardLayout layout, List<string> warnings)
    {
        using var doc = JsonDocument.Parse(lltJson, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            throw new ProfileException(NotAnExport);

        // What each Spectrum code shows, in the order LLT applies effects: a later one replaces an earlier one.
        // Animated effects also leave a colour beneath, which is what saving to the keyboard stores.
        var colours = new Dictionary<ushort, Rgb>();
        var animated = new Dictionary<ushort, ProfileEffect?>();
        var effects = new List<ProfileEffect>();
        var effectNo = 0;
        foreach (var effect in doc.RootElement.EnumerateArray())
        {
            effectNo++;
            var type = EffectType(effect);
            if (AllLightsEffects.Contains(type))
            {
                warnings.Add($"Effect {effectNo} ({type}) takes its colours from audio or the screen; skipped");
                continue;
            }

            var effectColours = Colours(effect);
            var moving = Animated(effect, type, effectColours);
            if (moving is null && effectColours.Count == 0)
            {
                warnings.Add($"Effect {effectNo} ({type}) has no fixed colour; skipped");
                continue;
            }
            if (moving is null && !type.Equals("Always", StringComparison.OrdinalIgnoreCase))
                warnings.Add($"Effect {effectNo} ({type}) is not one this app knows; shown as a steady {effectColours[0]}");
            if (type.Equals("RainbowScrew", StringComparison.OrdinalIgnoreCase))
                warnings.Add($"Effect {effectNo} ({type}) turns round the keyboard in LLT; here it moves across as a wave");
            if (moving is not null)
                effects.Add(moving);

            // LLT's Rain, Ripple and Type light keys that are otherwise dark.
            var beneath = moving is not null && EffectKinds.TryParse(moving.Type, out var kind) && EffectKinds.IsOverlay(kind)
                ? Rgb.Black : effectColours.Select(c => (Rgb?)c).FirstOrDefault();
            foreach (var code in Keys(effect))
            {
                animated[code] = moving;
                if (beneath is { } colour)
                    colours[code] = colour;
            }
        }

        if (animated.Count == 0)
            throw new ProfileException(effectNo == 0 ? "The export has no effects" : "None of the effects in the export can be shown here");

        var iso = animated.ContainsKey(0xA8);
        var uk = layout switch
        {
            WindowsKeyboardLayout.Uk => true,
            WindowsKeyboardLayout.Us => false,
            _ => iso,
        };

        // Key colours by name; lamps that are not keys (code 0x100 and up) become the
        // light bar, vents and logo.
        var keyColours = new List<(string Name, Rgb Colour)>();
        var zoneColours = LightingZones.All.ToDictionary(z => z, _ => new List<Rgb>());
        var zoneEffects = LightingZones.All.ToDictionary(z => z, _ => new List<ProfileEffect?>());
        var accentColours = new List<Rgb>();
        var named = new HashSet<string>();
        foreach (var (code, effect) in animated.OrderBy(kv => kv.Key))
        {
            Rgb? colour = colours.TryGetValue(code, out var c) ? c : null;
            if (code >= 0x100)
            {
                if (colour is { } lamp)
                    accentColours.Add(lamp);
                if (LightingZones.ForSpectrumCode(code) is { } zone)
                {
                    zoneEffects[zone].Add(effect);
                    if (colour is { } inZone)
                        zoneColours[zone].Add(inZone);
                }
                continue;
            }
            var usage = UsageFor(code, iso);
            var vk = usage == 0 ? (ushort)0 : VirtualKeyFor(usage, uk);
            var keyName = vk == 0 ? null : KeyNames.CanonicalName(vk);
            if (keyName is null)
            {
                if (code != FnCode) // Fn has no lamp binding; not worth a warning
                    warnings.Add($"Spectrum key code 0x{code:X2} has no key name; left at the base colour");
                continue;
            }
            if (!named.Add(keyName))
                continue; // both Enter keys are one key here
            if (colour is { } key)
                keyColours.Add((keyName, key));
            if (effect is not null)
                (effect.Keys ??= []).Add(keyName);
        }
        foreach (var (zone, list) in zoneEffects)
        {
            if (list.Count == 0)
                continue;
            // The zone moves as one here, so it takes the effect most of its lamps have.
            var most = list.GroupBy(e => e).MaxBy(g => g.Count())!.Key;
            if (most is not null)
                (most.Zones ??= []).Add(LightingZones.FieldName(zone));
            if (list.Distinct().Count() > 1)
                warnings.Add($"The {LightingZones.DisplayName(zone).ToLowerInvariant()} lamps have different effects in LLT; all use the most common one");
        }
        effects.RemoveAll(e => e.Keys is null && e.Zones is null); // replaced by later ones
        foreach (var effect in effects)
        {
            // With no keys or zones named, an effect covers the whole keyboard.
            if (effect.Zones?.Count == LightingZones.All.Length && AllKeys(uk).IsSubsetOf(effect.Keys ?? []))
                effect.Keys = effect.Zones = null;
        }

        var baseColour = MostCommon(keyColours.Select(k => k.Colour)) ?? Rgb.Black;
        // The accent is the most common colour; zones that differ get their own.
        var accent = MostCommon(accentColours);
        var zoneFields = new Dictionary<LightingZone, Rgb>();
        foreach (var (zone, list) in zoneColours)
        {
            if (MostCommon(list) is not { } c)
                continue;
            if (c != accent)
                zoneFields[zone] = c;
            if (list.Distinct().Count() > 1)
                warnings.Add($"The {LightingZones.DisplayName(zone).ToLowerInvariant()} lamps have different colours in LLT; all use {c}");
        }

        var groups = keyColours
            .Where(k => k.Colour != baseColour)
            .GroupBy(k => k.Colour)
            .Select(g => new ProfileKeyGroup { Colour = g.Key.ToString(), Keys = [.. g.Select(k => k.Name)] })
            .ToList();

        var file = new ProfileFile
        {
            Name = name,
            Games = [.. games],
            Base = baseColour.ToString(),
            Accent = accent?.ToString(),
            Keys = groups,
            Effects = effects.Count == 0 ? null : effects,
        };
        foreach (var (zone, c) in zoneFields)
            file.SetZoneText(zone, c.ToString());
        return file;
    }

    private static HashSet<string> AllKeys(bool uk) =>
        [.. (uk ? KeyboardLayout.Uk : KeyboardLayout.Us).Keys.Select(k => k.Key).OfType<string>().Select(k => ProfileDocument.Canonical(k) ?? k)];

    /// <summary>The nearest effect here to an animated one in LLT, without what it covers, or null for a steady colour.</summary>
    private static ProfileEffect? Animated(JsonElement effect, string type, List<Rgb> colours)
    {
        EffectKind? kind = type.ToLowerInvariant() switch
        {
            "rainbowscrew" or "rainbowwave" or "colorwave" => EffectKind.Wave,
            "colorchange" or "smooth" => EffectKind.ColourCycle,
            "colorpulse" => EffectKind.Breathing,
            "rain" => EffectKind.Rain,
            "ripple" => EffectKind.Ripple,
            "type" => EffectKind.Reactive,
            _ => null,
        };
        if (kind is not { } k)
            return null;
        var list = type.StartsWith("Rainbow", StringComparison.OrdinalIgnoreCase) ? [] : colours.Select(c => c.ToString()).ToList();
        // A wave of one colour would not be seen to move.
        if (k == EffectKind.Wave && list.Count == 1)
            list.Add(Rgb.Black.ToString());
        return new ProfileEffect
        {
            Type = EffectKinds.FileName(k),
            Colours = list.Count == 0 ? null : list,
            Speed = Option(effect, "Speed", "None", "Speed1", "Speed2", "Speed3") switch { "speed1" => 0.5, "speed3" => 2, _ => null },
            Direction = k != EffectKind.Wave ? null
                : Option(effect, "Direction", "None", "BottomToTop", "TopToBottom", "LeftToRight", "RightToLeft") switch
                {
                    "bottomtotop" => "up", "toptobottom" => "down", "righttoleft" => "left", "lefttoright" => "right",
                    _ => Option(effect, "ClockwiseDirection", "None", "Clockwise", "CounterClockwise") == "counterclockwise" ? "left" : "right",
                },
        };
    }

    /// <summary>An LLT setting in lower case, stored as its name or its number.</summary>
    private static string Option(JsonElement effect, string property, params string[] names)
    {
        if (!effect.TryGetProperty(property, out var v))
            return "none";
        var name = v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n >= 0 && n < names.Length ? names[n] : "None" : v.GetString();
        return (name ?? "None").ToLowerInvariant();
    }

    private static Rgb? MostCommon(IEnumerable<Rgb> colours) =>
        colours.GroupBy(c => c).OrderByDescending(g => g.Count()).Select(g => (Rgb?)g.Key).FirstOrDefault();

    private static string EffectType(JsonElement effect)
    {
        if (!effect.TryGetProperty("Type", out var t))
            return "Always";
        if (t.ValueKind == JsonValueKind.Number && t.TryGetInt32(out var n))
            return n >= 0 && n < EffectNames.Length ? EffectNames[n] : n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return t.GetString() ?? "Always";
    }

    private static List<Rgb> Colours(JsonElement effect)
    {
        var list = new List<Rgb>();
        if (!effect.TryGetProperty("Colors", out var colours) || colours.ValueKind != JsonValueKind.Array)
            return list;
        foreach (var c in colours.EnumerateArray())
        {
            byte Part(string n) => c.TryGetProperty(n, out var v) && v.TryGetByte(out var b) ? b : (byte)0;
            list.Add(new Rgb(Part("R"), Part("G"), Part("B")));
        }
        return list;
    }

    private static IEnumerable<ushort> Keys(JsonElement effect)
    {
        if (!effect.TryGetProperty("Keys", out var keys) || keys.ValueKind != JsonValueKind.Array)
            yield break;
        foreach (var k in keys.EnumerateArray())
        {
            if (k.TryGetUInt16(out var code))
                yield return code;
        }
    }
}
