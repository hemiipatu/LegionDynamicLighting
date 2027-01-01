using System.Text.Json;

namespace LegionLightingProfiles.Core;

/// <summary>A named set of keys sharing one colour, such as "Movement" for WASD.</summary>
public sealed class NamedKeyGroup(string name, Rgb colour)
{
    public string Name { get; set; } = name;
    public Rgb Colour { get; set; } = colour;

    /// <summary>Its colour and keys stay as they are until it is unlocked. Saved in the file.</summary>
    public bool Locked { get; set; }

    /// <summary>Left out of what the editor shows while it is open. Not saved.</summary>
    public bool Hidden { get; set; }

    /// <summary>Canonical key names, in the order they were added.</summary>
    public List<string> Keys { get; } = [];

    public bool Contains(string canonical) => Keys.Contains(canonical, StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// A profile as the editor changes it: one colour per key, plus named key groups whose
/// keys share the group's colour. Key names are stored in their canonical form
/// (KeyNames.CanonicalName), so "Esc" and "Escape" are one key. Entries the editor
/// cannot show on a key, such as "Lamp:12", are kept as they are and written back first.
/// A key is in at most one named group, and a grouped key is not in KeyColours.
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
    public Dictionary<string, Rgb> KeyColours { get; } = [with(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Named key groups, in the order they are listed and saved.</summary>
    public List<NamedKeyGroup> Groups { get; } = [];

    /// <summary>Effects drawn over the colours, in order (see LightingEffect).</summary>
    public List<ProfileEffect> Effects { get; } = [];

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

    public Rgb ColourOf(string key)
    {
        var name = Canonical(key) ?? key;
        if (GroupOf(name) is { } group)
            return group.Colour;
        return KeyColours.TryGetValue(name, out var c) ? c : Base;
    }

    /// <summary>The named group a key is in, or null.</summary>
    public NamedKeyGroup? GroupOf(string key)
    {
        var name = Canonical(key) ?? key;
        return Groups.FirstOrDefault(g => g.Contains(name));
    }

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

    /// <summary>
    /// Paints a key; painting it the base colour clears it. A key in a named group leaves
    /// the group, as it no longer shares the group's colour.
    /// </summary>
    public void Paint(string key, Rgb colour)
    {
        var name = Canonical(key) ?? key;
        if (GroupOf(name) is { } group)
        {
            if (group.Colour == colour)
                return;
            group.Keys.RemoveAll(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
        }
        if (colour == Base)
            KeyColours.Remove(name);
        else
            KeyColours[name] = colour;
    }

    /// <summary>
    /// Paints several keys at once. Groups wholly among them change colour and keep their
    /// keys; a key from a group only partly among them leaves it.
    /// </summary>
    public void Paint(IEnumerable<string> keys, Rgb colour)
    {
        var rest = keys.Select(k => Canonical(k) ?? k).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var group in Groups.Where(g => g.Keys.Count > 0 && g.Keys.All(rest.Contains)))
        {
            group.Colour = colour;
            rest.ExceptWith(group.Keys);
        }
        foreach (var key in rest)
            Paint(key, colour);
    }

    /// <summary>Sets every key and zone back to the base colour. Groups stay, at the base colour.</summary>
    public void ResetColours()
    {
        KeyColours.Clear();
        Zones.Clear();
        foreach (var group in Groups)
            group.Colour = Base;
    }

    /// <summary>
    /// Makes a named group of keys. They take the colour most of them already have, and
    /// leave any group they were in.
    /// </summary>
    public NamedKeyGroup CreateGroup(string name, IEnumerable<string> keys)
    {
        var names = keys.Select(k => Canonical(k) ?? k).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var colour = names.Count == 0 ? Base : names.GroupBy(ColourOf).OrderByDescending(g => g.Count()).First().Key;
        var group = new NamedKeyGroup(name, colour);
        Groups.Add(group);
        AddToGroup(group, names);
        return group;
    }

    /// <summary>Adds keys to a group: they take its colour and leave any other group.</summary>
    public void AddToGroup(NamedKeyGroup group, IEnumerable<string> keys)
    {
        foreach (var key in keys)
        {
            var name = Canonical(key) ?? key;
            if (group.Contains(name) || Groups.Any(g => g != group && g.Locked && g.Contains(name)))
                continue;
            foreach (var other in Groups.Where(g => g != group))
                other.Keys.RemoveAll(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
            KeyColours.Remove(name);
            group.Keys.Add(name);
        }
    }

    /// <summary>Takes keys out of a group; they keep the group's colour on their own.</summary>
    public void RemoveFromGroup(NamedKeyGroup group, IEnumerable<string> keys)
    {
        foreach (var key in keys)
        {
            var name = Canonical(key) ?? key;
            if (group.Keys.RemoveAll(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase)) > 0 && group.Colour != Base)
                KeyColours[name] = group.Colour;
        }
    }

    /// <summary>Deletes a group; its keys keep its colour.</summary>
    public void DeleteGroup(NamedKeyGroup group)
    {
        RemoveFromGroup(group, [.. group.Keys]);
        Groups.Remove(group);
    }

    /// <summary>
    /// Colours keys as layers do. Keys that are exactly one layer recolour it. Other keys
    /// become a new layer on top, named for the colour, and leave the layers they were in;
    /// with the base colour they only leave them. Layers this leaves with no keys go.
    /// Nothing changes when every key already shows the colour.
    /// </summary>
    /// <param name="nameOf">The name of a colour, such as "Red", for naming new layers.</param>
    /// <returns>The layer the keys are in afterwards, or null when they are in none, or in several.</returns>
    public NamedKeyGroup? ColourKeys(IEnumerable<string> keys, Rgb colour, Func<Rgb, string> nameOf)
    {
        // Keys in a locked layer stay as they are.
        var names = keys.Select(k => Canonical(k) ?? k).Distinct(StringComparer.OrdinalIgnoreCase).Where(k => GroupOf(k) is not { Locked: true }).ToList();
        if (names.Count == 0)
            return null;
        var exact = Groups.FirstOrDefault(g => g.Keys.Count == names.Count && names.All(g.Contains));
        if (exact is not null)
        {
            Recolour(exact, colour, nameOf);
            return exact;
        }
        if (names.All(n => ColourOf(n) == colour))
            return names.Select(GroupOf).Distinct().ToList() is [var shared] ? shared : null;

        var had = Groups.Where(g => g.Keys.Count > 0).ToList();
        NamedKeyGroup? layer = null;
        if (colour == Base)
        {
            foreach (var name in names)
            {
                foreach (var group in Groups)
                    group.Keys.RemoveAll(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
                KeyColours.Remove(name);
            }
        }
        else
        {
            layer = new NamedKeyGroup(UniqueGroupName(nameOf(colour)), colour);
            Groups.Add(layer);
            AddToGroup(layer, names);
        }
        Groups.RemoveAll(g => g.Keys.Count == 0 && had.Contains(g));
        return layer;
    }

    /// <summary>Changes a layer's colour. A layer still named for its old colour is named for the new one.</summary>
    public void Recolour(NamedKeyGroup group, Rgb colour, Func<Rgb, string> nameOf)
    {
        if (group.Colour == colour)
            return;
        var named = IsNamedFor(group.Name, nameOf(group.Colour));
        group.Colour = colour;
        if (named)
            RenameGroup(group, nameOf(colour));
    }

    /// <summary>"Red" or "Red 2" for red.</summary>
    private static bool IsNamedFor(string name, string colourName) =>
        string.Equals(name, colourName, StringComparison.OrdinalIgnoreCase)
        || name.StartsWith(colourName + " ", StringComparison.OrdinalIgnoreCase) && int.TryParse(name[(colourName.Length + 1)..], out _);

    /// <summary>
    /// Puts keys painted on their own into layers, one per colour and named for it, under
    /// the named layers. The lighting stays the same.
    /// </summary>
    public void GroupLooseKeys(Func<Rgb, string> nameOf)
    {
        var layers = new List<NamedKeyGroup>();
        foreach (var colour in KeyColours.GroupBy(kv => kv.Value))
        {
            var layer = new NamedKeyGroup(UniqueName(Groups.Concat(layers).Select(g => g.Name), nameOf(colour.Key)), colour.Key);
            layer.Keys.AddRange(colour.Select(kv => kv.Key));
            layers.Add(layer);
        }
        KeyColours.Clear();
        Groups.InsertRange(0, layers);
    }

    /// <summary>Moves a layer or effect up (towards the end, drawn later) or down the list. False if it is already at that end.</summary>
    public static bool Move<T>(List<T> list, int index, int by)
    {
        var to = index + by;
        if (index < 0 || index >= list.Count || to < 0 || to >= list.Count)
            return false;
        var moved = list[index];
        list.RemoveAt(index);
        list.Insert(to, moved);
        return true;
    }

    /// <summary>The profile as the editor shows it: this one, or a copy without its hidden layers and effects.</summary>
    public ProfileDocument WithoutHidden()
    {
        if (!Groups.Any(g => g.Hidden) && !Effects.Any(e => e.Hidden))
            return this;
        var shown = Clone();
        shown.Groups.RemoveAll(g => g.Hidden);
        shown.Effects.RemoveAll(e => e.Hidden);
        return shown;
    }

    /// <summary>Deletes a layer: its keys show the base colour again, and the effects over them.</summary>
    public void DeleteLayer(NamedKeyGroup group) => Groups.Remove(group);

    /// <summary>
    /// Takes keys out of a layer, as layers do: they show the base colour again, and a layer left with
    /// no keys goes. A locked layer keeps its keys. Returns how many were taken out.
    /// </summary>
    public int TakeFromLayer(NamedKeyGroup group, IEnumerable<string> keys)
    {
        if (group.Locked)
            return 0;
        var taken = 0;
        foreach (var key in keys)
        {
            var name = Canonical(key) ?? key;
            taken += group.Keys.RemoveAll(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
        }
        if (group.Keys.Count == 0)
            Groups.Remove(group);
        return taken;
    }

    /// <summary>Renames a group, with a number after the name if another group has it.</summary>
    public void RenameGroup(NamedKeyGroup group, string name)
    {
        group.Name = "";
        group.Name = UniqueGroupName(name.Trim());
    }

    /// <summary>
    /// Adds a game by its program's name, with or without a folder and ".exe". False if
    /// it is blank or already there.
    /// </summary>
    public bool AddGame(string program)
    {
        var name = Path.GetFileName(program.Trim().Trim('"').Replace('\\', '/'));
        var process = LightingProfile.NormaliseGame(name);
        if (process.Length == 0 || Games.Any(g => LightingProfile.NormaliseGame(g) == process))
            return false;
        Games.Add(name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : name + ".exe");
        return true;
    }

    /// <summary>A group name not used yet: the given one, or it with a number after it.</summary>
    public string UniqueGroupName(string name) => UniqueName(Groups.Select(g => g.Name), name);

    /// <summary>A name not among these: the given one, or it with a number after it.</summary>
    public static string UniqueName(IEnumerable<string> names, string name)
    {
        var taken = names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var candidate = name;
        for (var n = 2; taken.Contains(candidate); n++)
            candidate = $"{name} {n}";
        return candidate;
    }

    /// <summary>The colours used on keys, most used first.</summary>
    public IReadOnlyList<Rgb> UsedColours() => [.. KeyColours.Values.Concat(Zones.Values)
        .Concat(Groups.SelectMany(g => g.Keys.Select(_ => g.Colour)))
        .GroupBy(c => c)
        .OrderByDescending(g => g.Count())
        .Select(g => g.Key)];

    /// <summary>A separate copy: changing one leaves the other as it was.</summary>
    public ProfileDocument Clone()
    {
        var copy = new ProfileDocument { Name = Name, Games = [.. Games], Priority = Priority, Brightness = Brightness, Base = Base };
        foreach (var (zone, colour) in Zones)
            copy.Zones[zone] = colour;
        foreach (var (key, colour) in KeyColours)
            copy.KeyColours[key] = colour;
        foreach (var group in Groups)
        {
            var same = new NamedKeyGroup(group.Name, group.Colour) { Locked = group.Locked, Hidden = group.Hidden };
            same.Keys.AddRange(group.Keys);
            copy.Groups.Add(same);
        }
        copy.Effects.AddRange(Effects.Select(e => e.Clone()));
        copy.Kept.AddRange(Kept.Select(g => new ProfileKeyGroup { Name = g.Name, Colour = g.Colour, Keys = g.Keys is null ? null : [.. g.Keys] }));
        return copy;
    }

    /// <exception cref="ProfileException">A group, effect, key or zone in it is null.</exception>
    public static ProfileDocument FromFile(ProfileFile file, string fallbackName)
    {
        file.CheckItems(fallbackName);
        var doc = new ProfileDocument
        {
            Name = string.IsNullOrWhiteSpace(file.Name) ? fallbackName : file.Name.Trim(),
            Games = [.. (file.Games ?? []).Where(g => !string.IsNullOrWhiteSpace(g)).Select(g => g.Trim())],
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
            var named = string.IsNullOrWhiteSpace(group.Name) ? null : new NamedKeyGroup(group.Name.Trim(), colour) { Locked = group.Locked == true };
            if (named is not null)
                doc.Groups.Add(named);
            var other = new List<string>();
            foreach (var name in group.Keys ?? [])
            {
                var canonical = Canonical(name);
                if (canonical is null)
                {
                    other.Add(name);
                    continue;
                }
                // Later groups win, as when loading: a key leaves any group it was in before.
                foreach (var g in doc.Groups.Where(g => g != named))
                    g.Keys.RemoveAll(k => string.Equals(k, canonical, StringComparison.OrdinalIgnoreCase));
                if (named is not null)
                {
                    doc.KeyColours.Remove(canonical);
                    if (!named.Contains(canonical))
                        named.Keys.Add(canonical);
                }
                else
                {
                    doc.KeyColours[canonical] = colour;
                }
            }
            if (other.Count > 0)
                doc.Kept.Add(new ProfileKeyGroup { Colour = group.Colour, Keys = other });
        }
        foreach (var key in doc.KeyColours.Where(kv => kv.Value == doc.Base).Select(kv => kv.Key).ToList())
            doc.KeyColours.Remove(key);
        doc.Effects.AddRange((file.Effects ?? []).Select(e => e.Clone()));
        return doc;
    }

    /// <summary>
    /// The file shape: kept groups, then the named groups, then one group per colour for
    /// the other keys, in order of first use, with keys in the order given (normally the
    /// keyboard's, top left to bottom right).
    /// </summary>
    public ProfileFile ToFile(IEnumerable<string>? keyOrder = null)
    {
        var order = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var k in keyOrder ?? [])
            order.TryAdd(k, order.Count);

        var groups = new List<ProfileKeyGroup>(Kept.Select(g => new ProfileKeyGroup { Colour = g.Colour, Keys = [.. g.Keys ?? []] }));
        foreach (var named in Groups)
        {
            groups.Add(new ProfileKeyGroup
            {
                Name = named.Name,
                Colour = named.Colour.ToProfileText(),
                Locked = named.Locked ? true : null,
                Keys = [.. named.Keys.OrderBy(k => order.GetValueOrDefault(k, int.MaxValue)).ThenBy(k => k, StringComparer.OrdinalIgnoreCase)],
            });
        }
        foreach (var colourGroup in KeyColours
            .OrderBy(kv => order.GetValueOrDefault(kv.Key, int.MaxValue))
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .GroupBy(kv => kv.Value))
        {
            groups.Add(new ProfileKeyGroup { Colour = colourGroup.Key.ToProfileText(), Keys = [.. colourGroup.Select(kv => kv.Key)] });
        }

        var file = new ProfileFile
        {
            Name = Name.Trim(),
            Games = Games.Count == 0 ? null : [.. Games],
            Priority = Priority,
            Brightness = Brightness,
            Base = Base.ToProfileText(),
            Keys = groups.Count == 0 ? null : groups,
            Effects = Effects.Count == 0 ? null : [.. Effects.Select(e => e.Clone())],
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

    public static ProfileDocument Load(string path) => Parse(File.ReadAllText(path), path);

    /// <summary>Reads a profile from its text; path is for messages, and its name if it has none.</summary>
    public static ProfileDocument Parse(string text, string path)
    {
        ProfileFile? file;
        try
        {
            file = JsonSerializer.Deserialize<ProfileFile>(text, ProfileLoader.JsonOptions);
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
        var stem = new string([.. name.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')]);
        stem = string.Join('-', stem.Split('-', StringSplitOptions.RemoveEmptyEntries));
        if (stem.Length == 0)
            stem = "profile";
        var path = Path.Combine(folder, stem + ".json");
        for (var n = 2; File.Exists(path); n++)
            path = Path.Combine(folder, $"{stem}-{n}.json");
        return path;
    }
}
