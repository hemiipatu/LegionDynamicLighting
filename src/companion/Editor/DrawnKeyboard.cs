using LegionLightingProfiles.Core;

namespace LegionLightingProfiles.Editor;

/// <summary>One light bar, vent or logo panel, where it is on the laptop.</summary>
internal sealed record ZonePart(LightingZone Zone, string Name, KeyRect Bounds);

/// <summary>The keyboard the editor draws, and its keys and zones as lamps for the effects engine.</summary>
internal sealed class DrawnKeyboard
{
    public const float DeckPad = 0.2f;
    private const float RearTop = -1.2f, RearHeight = 0.6f;
    private const float BarTop = 0.45f, BarHeight = 0.45f;

    /// <summary>Room around the drawing for the glow to fade out in, in key units.</summary>
    private const float Halo = 0.45f;

    public KeyboardLayout Layout { get; }
    public IReadOnlyList<ZonePart> Zones { get; }
    public KeyRect Extent { get; }

    public DrawnKeyboard(KeyboardLayout layout)
    {
        Layout = layout;
        var w = layout.Width;
        var h = layout.Height;
        Zones = new ZonePart[]
        {
            new(LightingZone.Vents, "Left vent", new KeyRect(0, RearTop, 3.6f, RearHeight)),
            new(LightingZone.Logo, "Logo", new KeyRect(w / 2 - 1.6f, RearTop, 3.2f, RearHeight)),
            new(LightingZone.Vents, "Right vent", new KeyRect(w - 3.6f, RearTop, 3.6f, RearHeight)),
            new(LightingZone.LightBar, "Light bar", new KeyRect(-DeckPad, h + BarTop, w + 2 * DeckPad, BarHeight)),
        };
        const float left = -DeckPad - Halo, top = RearTop - Halo;
        Extent = new KeyRect(left, top, w + DeckPad + Halo - left, h + BarTop + BarHeight + Halo - top);
    }

    /// <summary>The lamps in order: the keys Windows can light, then the zone parts.</summary>
    public (ILampLayout Layout, (float X, float Y)[] Positions) Lamps()
    {
        var centres = new List<(float X, float Y)>();
        var byKey = new Dictionary<ushort, List<int>>();
        var zones = new Dictionary<int, LightingZone>();
        // Every key, Fn too: Windows gives Fn no key code, but the keyboard lights it like the rest,
        // in the base colour and any effect over the whole keyboard.
        foreach (var cap in Layout.Keys)
        {
            var b = cap.Bounds;
            if (cap.Key is not null && KeyNames.TryResolve(cap.Key, out var target) && target.VirtualKeyChoices.Count > 0)
            {
                foreach (var vk in target.VirtualKeyChoices[0])
                {
                    if (!byKey.TryGetValue(vk, out var list))
                        byKey[vk] = list = [];
                    list.Add(centres.Count);
                }
            }
            centres.Add((b.X + b.W / 2, b.Y + b.H / 2));
        }
        foreach (var part in Zones)
        {
            zones[centres.Count] = part.Zone;
            centres.Add((part.Bounds.X + part.Bounds.W / 2, part.Bounds.Y + part.Bounds.H / 2));
        }
        var left = centres.Min(c => c.X);
        var top = centres.Min(c => c.Y);
        var width = Math.Max(centres.Max(c => c.X) - left, 1e-3f);
        return (new LampMap(centres.Count, byKey, zones), centres.Select(c => ((c.X - left) / width, (c.Y - top) / width)).ToArray());
    }

    private sealed class LampMap(int count, Dictionary<ushort, List<int>> byKey, Dictionary<int, LightingZone> zones) : ILampLayout
    {
        public int LampCount => count;
        public IReadOnlyList<int> IndicesForKey(ushort virtualKey) => byKey.TryGetValue(virtualKey, out var l) ? l : Array.Empty<int>();
        public IReadOnlyList<int> AccentIndices => zones.Keys.ToArray();
        public IReadOnlyDictionary<int, LightingZone> ZoneLamps => zones;
    }
}
