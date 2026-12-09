namespace LegionLightingProfiles.Core;

/// <summary>What the planner needs to know about one LampArray device.</summary>
public interface ILampLayout
{
    int LampCount { get; }

    /// <summary>Lamps Windows binds to this virtual key (may be empty).</summary>
    IReadOnlyList<int> IndicesForKey(ushort virtualKey);

    /// <summary>Lamps Windows marks as accent lamps.</summary>
    IReadOnlyList<int> AccentIndices { get; }

    /// <summary>The light bar, vent and logo lamps by index (see LightingZones.Classify); may be empty.</summary>
    IReadOnlyDictionary<int, LightingZone> ZoneLamps { get; }
}

public static class FramePlanner
{
    /// <summary>
    /// Works out one colour per lamp: the base colour, then the accent lamps (each
    /// zone's own colour where the zones are known, else the accent), then each key
    /// group in order (later groups win). Key names, and zones, that match no lamp on
    /// this device are added to unmatched.
    /// </summary>
    public static Rgb[] Plan(LightingProfile profile, ILampLayout layout, ICollection<string>? unmatched = null)
    {
        var frame = new Rgb[layout.LampCount];
        Array.Fill(frame, profile.Base);

        var zoneLamps = layout.ZoneLamps;
        foreach (var zone in profile.Zones?.Keys ?? [])
        {
            if (!zoneLamps.Values.Contains(zone))
                unmatched?.Add(LightingZones.FieldName(zone));
        }
        if (zoneLamps.Count > 0)
        {
            foreach (var (i, zone) in zoneLamps)
            {
                if (i >= 0 && i < frame.Length)
                    frame[i] = profile.ZoneColour(zone);
            }
        }
        else if (profile.Accent is { } accent)
        {
            foreach (var i in layout.AccentIndices)
            {
                if (i >= 0 && i < frame.Length)
                    frame[i] = accent;
            }
        }

        foreach (var group in profile.Groups)
        {
            for (var t = 0; t < group.Targets.Count; t++)
            {
                var lamps = Resolve(group.Targets[t], layout);
                if (lamps.Count == 0)
                {
                    unmatched?.Add(group.Names[t]);
                    continue;
                }
                foreach (var i in lamps)
                    frame[i] = group.Colour;
            }
        }
        return frame;
    }

    /// <summary>The lamps a key target covers on this device.</summary>
    public static IReadOnlyList<int> Resolve(KeyTarget target, ILampLayout layout)
    {
        if (target.LampIndex is { } lamp)
            return lamp >= 0 && lamp < layout.LampCount ? [lamp] : [];

        foreach (var choice in target.VirtualKeyChoices)
        {
            var lamps = choice
                .SelectMany(layout.IndicesForKey)
                .Where(i => i >= 0 && i < layout.LampCount)
                .Distinct()
                .ToList();
            if (lamps.Count > 0)
                return lamps;
        }
        return [];
    }
}
