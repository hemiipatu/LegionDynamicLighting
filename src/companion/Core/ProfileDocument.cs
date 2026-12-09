using System.Text.Json;

namespace LegionLightingProfiles.Core;

/// <summary>
/// A profile as the editor changes it: one colour per key instead of key groups.
/// Key names are stored in their canonical form (KeyNames.CanonicalName), so "Esc"
/// and "Escape" are one key. Entries the editor cannot show on a key, such as
/// "Lamp:12", are kept as they are and written back first.
/// </summary>
public sealed class ProfileDocument
{
    public string Name { get; set; } = "New profile";
    public List<string> Games { get; set; } = [];
    public int Priority { get; set; }
    public double? Brightness { get; set; }
    public Rgb Base { get; set; } = Rgb.Black;

    /// <summary>Colours of the light bar, vents and logo. A zone not here shows the base colour.</summary>
    public Dictionary<LightingZone, Rgb> Zones { get; } = [];

    /// <summary>Colours of single keys, by canonical key name. Keys not here show the base colour.</summary>
    public Dictionary<string, Rgb> KeyColours { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Groups or names the editor has no key for, kept unchanged.</summary>
    public List<ProfileKeyGroup> Kept { get; } = [];

    public bool IsIdleLayout => Games.Count == 0;

    /// <summary>The canonical name for a profile key name, or null if it is not a single virtual key.</summary>
    public static string? Canonical(string name)
    {
        if (!KeyNames.TryResolve(name, out var target) || target.LampIndex is not null || target.VirtualKeyChoices.Count == 0)
            return null;
        return KeyNames.CanonicalName(target.VirtualKeyChoices[0][0]);
    }

    public Rgb ColourOf(string key) => KeyColours.TryGetValue(Canonical(key) ?? key, out var c) ? c : Base;

    public Rgb ColourOf(LightingZone zone) => Zones.TryGetValue(zone, out var c) ? c : Base;

    /// <summary>Paints a zone; painting it the base colour makes it follow the base.</summary>
    public void Paint(LightingZone zone, Rgb colour)
    {
        if (colour == Base)
            Zones.Remove(zone);
        else
            Zones[zone] = colour;
    }

    /// <summary>Changes the base colour; keys and zones already that colour then follow the base.</summary>
    public void SetBase(Rgb colour)
    {
        Base = colour;
        foreach (var key in KeyColours.Where(kv => kv.Value == colour).Select(kv => kv.Key).ToList())
            KeyColours.Remove(key);
        foreach (var zone in Zones.Where(kv => kv.Value == colour).Select(kv => kv.Key).ToList())
            Zones.Remove(zone);
    }

    /// <summary>Paints a key; painting it the base colour clears it.</summary>
    public void Paint(string key, Rgb colour)
    {
        var name = Canonical(key) ?? key;
        if (colour == Base)
            KeyColours.Remove(name);
        else
            KeyColours[name] = colour;
    }

    /// <summary>The colours used on keys, most used first.</summary>
    public IReadOnlyList<Rgb> UsedColours() => KeyColours.Values.Concat(Zones.Values)
        .GroupBy(c => c)
        .OrderByDescending(g => g.Count())
        .Select(g => g.Key)
        .ToList();

    public static ProfileDocument FromFile(ProfileFile file, string fallbackName)
    {
        var doc = new ProfileDocument
        {
            Name = string.IsNullOrWhiteSpace(file.Name) ? fallbackName : file.Name.Trim(),
            Games = (file.Games ?? []).Where(g => !string.IsNullOrWhiteSpace(g)).Select(g => g.Trim()).ToList(),
            Priority = file.Priority,
            Brightness = file.Brightness,
            Base = Rgb.TryParse(file.Base, out var b) ? b : Rgb.Black,
        };
        Rgb? accent = Rgb.TryParse(file.Accent, out var a) ? a : null;
        foreach (var zone in LightingZones.All)
        {
            Rgb? colour = Rgb.TryParse(file.ZoneText(zone), out var z) ? z : accent;
            if (colour is { } c && c != doc.Base)
                doc.Zones[zone] = c;
        }

        foreach (var group in file.Keys ?? [])
        {
            if (!Rgb.TryParse(group.Colour, out var colour))
            {
                doc.Kept.Add(group);
                continue;
            }
            var other = new List<string>();
            foreach (var name in group.Keys ?? [])
            {
                var canonical = Canonical(name);
                if (canonical is null)
                    other.Add(name);
                else
                    doc.KeyColours[canonical] = colour; // later groups win, as when loading
            }
            if (other.Count > 0)
                doc.Kept.Add(new ProfileKeyGroup { Colour = group.Colour, Keys = other });
        }
        foreach (var key in doc.KeyColours.Where(kv => kv.Value == doc.Base).Select(kv => kv.Key).ToList())
            doc.KeyColours.Remove(key);
        return doc;
    }

    /// <summary>
    /// The file shape: one group per colour, groups in order of first use and keys in
    /// the order given (normally the keyboard's, top left to bottom right).
    /// </summary>
    public ProfileFile ToFile(IEnumerable<string>? keyOrder = null)
    {
        var order = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var k in keyOrder ?? [])
            order.TryAdd(k, order.Count);

        var groups = new List<ProfileKeyGroup>(Kept.Select(g => new ProfileKeyGroup { Colour = g.Colour, Keys = [.. g.Keys ?? []] }));
        foreach (var colourGroup in KeyColours
            .OrderBy(kv => order.GetValueOrDefault(kv.Key, int.MaxValue))
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .GroupBy(kv => kv.Value))
        {
            groups.Add(new ProfileKeyGroup { Colour = colourGroup.Key.ToProfileText(), Keys = colourGroup.Select(kv => kv.Key).ToList() });
        }

        var file = new ProfileFile
        {
            Name = Name.Trim(),
            Games = Games.Count == 0 ? null : [.. Games],
            Priority = Priority,
            Brightness = Brightness,
            Base = Base.ToProfileText(),
            Keys = groups.Count == 0 ? null : groups,
        };

        // One accent when the three zones match (it also works on keyboards whose
        // zones are not known); otherwise one field per zone that is not the base.
        var zoneColours = LightingZones.All.Select(ColourOf).Distinct().ToList();
        if (zoneColours.Count == 1)
        {
            if (zoneColours[0] != Base)
                file.Accent = zoneColours[0].ToProfileText();
        }
        else
        {
            foreach (var (zone, colour) in Zones)
                file.SetZoneText(zone, colour.ToProfileText());
        }
        return file;
    }

    public string ToJson(IEnumerable<string>? keyOrder = null) =>
        JsonSerializer.Serialize(ToFile(keyOrder), ProfileLoader.JsonOptions) + Environment.NewLine;

    public static ProfileDocument Load(string path)
    {
        ProfileFile? file;
        try
        {
            file = JsonSerializer.Deserialize<ProfileFile>(File.ReadAllText(path), ProfileLoader.JsonOptions);
        }
        catch (JsonException e)
        {
            throw new ProfileException($"{Path.GetFileName(path)}: not valid JSON ({e.Message})");
        }
        return FromFile(file ?? new ProfileFile(), Path.GetFileNameWithoutExtension(path));
    }

    /// <summary>The profile the lighting controller shows, for a live preview.</summary>
    public LightingProfile ToLightingProfile(string path) => ProfileLoader.FromFile(ToFile(), path, []);

    /// <summary>A file name for a new profile: the name in lower case with dashes, not yet used in the folder.</summary>
    public static string NewFileName(string folder, string name)
    {
        var stem = new string(name.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray());
        stem = string.Join('-', stem.Split('-', StringSplitOptions.RemoveEmptyEntries));
        if (stem.Length == 0)
            stem = "profile";
        var path = Path.Combine(folder, stem + ".json");
        for (var n = 2; File.Exists(path); n++)
            path = Path.Combine(folder, $"{stem}-{n}.json");
        return path;
    }
}
