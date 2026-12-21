namespace LegionLightingProfiles.Core;

/// <summary>Something an effect can cover. With no keys and no zones it is the whole keyboard.</summary>
public sealed record EffectCoverage(string Label, IReadOnlyList<string> Keys, IReadOnlyList<string> Zones)
{
    public bool Matches(ProfileEffect effect) => Same(Keys, effect.Keys) && Same(Zones, effect.Zones);

    private static bool Same(IEnumerable<string> a, IEnumerable<string>? b) =>
        a.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(b ?? []);
}

/// <summary>Changes an editor makes to effects, keeping them valid to load.</summary>
public static class EffectEditing
{
    public const int MaxColours = 8;

    /// <summary>The speeds and sizes to choose from: the whole range a file may have, finer at the low end.</summary>
    public static readonly IReadOnlyList<double> Speeds = [0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1, 1.25, 1.5, 1.75, 2, 2.5, 3, 3.5, 4, 4.5, 5];
    public static readonly IReadOnlyList<double> Sizes = [0.05, 0.1, 0.15, 0.2, 0.25, 0.3, 0.35, 0.4, 0.45, 0.5, 0.6, 0.7, 0.8, 0.9, 1, 1.25, 1.5, 1.75, 2];

    /// <summary>Solid and gradient have nothing to show without a colour; the others have colours of their own.</summary>
    public static bool NeedsColour(EffectKind kind) => kind is EffectKind.Solid or EffectKind.Gradient;

    /// <summary>Changes the type, dropping settings the new one does not have and adding a colour if it needs one.</summary>
    public static void SetKind(this ProfileEffect effect, EffectKind kind, Rgb colour)
    {
        effect.Type = EffectKinds.FileName(kind);
        if (NeedsColour(kind) && effect.Colours is not { Count: > 0 })
            effect.Colours = [colour.ToProfileText()];
        if (!EffectKinds.IsAnimated(kind))
            effect.Speed = null;
        if (!EffectKinds.HasSize(kind))
            effect.Size = null;
        if (!EffectKinds.HasDirection(kind))
            effect.Direction = null;
    }

    /// <summary>Sets the speed; the normal speed is left out of the file.</summary>
    public static void SetSpeed(this ProfileEffect effect, double speed) =>
        effect.Speed = speed == LightingEffect.DefaultSpeed ? null : Math.Clamp(speed, Speeds[0], Speeds[^1]);

    /// <summary>Sets the size; the normal size is left out of the file.</summary>
    public static void SetSize(this ProfileEffect effect, double size) =>
        effect.Size = size == LightingEffect.DefaultSize ? null : Math.Clamp(size, Sizes[0], Sizes[^1]);

    public static void Cover(this ProfileEffect effect, EffectCoverage coverage)
    {
        effect.Keys = coverage.Keys.Count == 0 ? null : [.. coverage.Keys];
        effect.Zones = coverage.Zones.Count == 0 ? null : [.. coverage.Zones];
    }

    /// <summary>
    /// Makes an effect cover keys and zones too, or stop covering them. One covering the whole keyboard first
    /// lists every key and zone, so taking one away leaves it on the rest. Nothing changes, and false is returned,
    /// when it would be left covering nothing, which a file would read as the whole keyboard.
    /// </summary>
    public static bool ChangeCover(this ProfileEffect effect, IReadOnlyCollection<string> keys, IReadOnlyCollection<string> zones, bool add,
        IReadOnlyCollection<string> everyKey, IReadOnlyCollection<string> everyZone)
    {
        var whole = effect.Keys is not { Count: > 0 } && effect.Zones is not { Count: > 0 };
        if (whole && add)
            return true;
        List<string> newKeys = whole ? [.. everyKey] : [.. effect.Keys ?? []];
        List<string> newZones = whole ? [.. everyZone] : [.. effect.Zones ?? []];
        if (add)
        {
            newKeys.AddRange(keys.Where(k => !newKeys.Contains(k, StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase));
            newZones.AddRange(zones.Where(z => !newZones.Contains(z, StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase));
        }
        else
        {
            newKeys.RemoveAll(k => keys.Contains(k, StringComparer.OrdinalIgnoreCase));
            newZones.RemoveAll(z => zones.Contains(z, StringComparer.OrdinalIgnoreCase));
        }
        if (newKeys.Count == 0 && newZones.Count == 0)
            return false;
        effect.Keys = newKeys.Count == 0 ? null : newKeys;
        effect.Zones = newZones.Count == 0 ? null : newZones;
        return true;
    }

    /// <summary>
    /// What an effect could cover: everything, the selection if there is one, each group,
    /// the zones and, last, its own keys when they are none of those.
    /// </summary>
    public static List<EffectCoverage> Coverages(this ProfileDocument doc, ProfileEffect effect, IReadOnlyList<string> selectedKeys, IReadOnlyList<LightingZone> selectedZones)
    {
        var choices = new List<EffectCoverage> { new("Whole keyboard", [], []) };
        choices.AddRange(doc.Groups.Where(g => g.Keys.Count > 0).Select(g => new EffectCoverage($"Layer: {g.Name}", [.. g.Keys], [])));
        choices.Add(new("Light bar, vents and logo", [], [.. LightingZones.All.Select(LightingZones.FieldName)]));
        if (selectedKeys.Count + selectedZones.Count > 0)
        {
            var selection = new EffectCoverage($"Selected: {Count(selectedKeys.Count, selectedZones.Count)}", selectedKeys, [.. selectedZones.Select(LightingZones.FieldName)]);
            choices.Insert(1, selection);
        }
        if (!choices.Any(c => c.Matches(effect)))
            choices.Add(new($"Now: {Count(effect.Keys?.Count ?? 0, effect.Zones?.Count ?? 0)}", effect.Keys ?? [], effect.Zones ?? []));
        return choices;
    }

    /// <summary>What an effect covers, in a few words.</summary>
    public static string Covers(this ProfileDocument doc, ProfileEffect effect)
    {
        var match = doc.Coverages(effect, [], []).First(c => c.Matches(effect)).Label;
        return match[(match.IndexOf(": ", StringComparison.Ordinal) is var i && i < 0 ? 0 : i + 2)..];
    }

    /// <summary>"3 keys", "1 zone" or "3 keys and 1 zone".</summary>
    private static string Count(int keys, int zones)
    {
        var k = keys == 1 ? "1 key" : $"{keys} keys";
        var z = zones == 1 ? "1 zone" : $"{zones} zones";
        return zones == 0 ? k : keys == 0 ? z : $"{k} and {z}";
    }
}
