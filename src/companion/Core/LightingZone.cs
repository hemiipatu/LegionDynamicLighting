namespace LegionLightingProfiles.Core;

/// <summary>The lamps on a Legion 7 that are not keys.</summary>
public enum LightingZone
{
    /// <summary>The strip along the front edge, round the front corners.</summary>
    LightBar,

    /// <summary>The rear vents, left and right.</summary>
    Vents,

    /// <summary>The logo on the back of the lid.</summary>
    Logo,
}

public static class LightingZones
{
    public static readonly LightingZone[] All = [LightingZone.LightBar, LightingZone.Vents, LightingZone.Logo];

    /// <summary>The profile field for a zone.</summary>
    public static string FieldName(LightingZone zone) => zone switch
    {
        LightingZone.LightBar => "lightBar",
        LightingZone.Vents => "vents",
        _ => "logo",
    };

    public static string DisplayName(LightingZone zone) => zone switch
    {
        LightingZone.LightBar => "Light bar",
        LightingZone.Vents => "Vents",
        _ => "Logo",
    };

    /// <summary>
    /// The zone of a Spectrum lamp code, as Lenovo Legion Toolkit draws them:
    /// 0x1F5 to 0x1FE the front light bar, 0x3E9 to 0x3F0 the rear vents
    /// (0x3E9 to 0x3EC left, 0x3ED to 0x3F0 right) and 0x5DD the logo.
    /// </summary>
    public static LightingZone? ForSpectrumCode(int code) => code switch
    {
        >= 0x1F5 and <= 0x1FE => LightingZone.LightBar,
        >= 0x3E9 and <= 0x3F0 => LightingZone.Vents,
        0x5DD => LightingZone.Logo,
        _ => null,
    };

    /// <summary>
    /// Works out which lamps are the light bar, vents and logo from what Windows
    /// reports: the driver places every lamp where the keyboard's map puts it, and
    /// these lamps are the ones with no key. On the Legion 7 Gen 7 the map has them
    /// round the keys: vents along the back and down the sides towards the back,
    /// the light bar down the sides towards the front and along the front, and the
    /// logo alone in the driver's extra row at the very bottom. Lamps with no key
    /// among the keys (Fn) are left out. Returns lamp index to zone; empty when the
    /// device has no keys to measure against. Laptops without some of these are told apart too.
    /// </summary>
    public static Dictionary<int, LightingZone> Classify(IReadOnlyList<LampSpot> lamps)
    {
        const double Same = 0.0005; // positions within half a millimetre are one row
        var zones = new Dictionary<int, LightingZone>();
        var keys = lamps.Where(l => l.IsKey).ToList();
        if (keys.Count == 0)
            return zones;

        var minX = keys.Min(k => k.X);
        var maxX = keys.Max(k => k.X);
        var minY = keys.Min(k => k.Y);
        var maxY = keys.Max(k => k.Y);
        var middle = (minY + maxY) / 2;
        var others = lamps.Where(l => !l.IsKey).ToList();

        // The logo: one lamp alone in the bottom row, in front of the keys. The light bar has several there.
        var bottom = lamps.Max(l => l.Y);
        var logoRow = bottom > maxY + Same && others.Count(l => l.Y >= bottom - Same) == 1;

        foreach (var l in others)
        {
            var side = l.X < minX - Same || l.X > maxX + Same;
            if (logoRow && l.Y >= bottom - Same)
                zones[l.Index] = LightingZone.Logo;
            else if (l.Y < minY - Same)
                zones[l.Index] = LightingZone.Vents;
            else if (side)
                zones[l.Index] = l.Y < middle ? LightingZone.Vents : LightingZone.LightBar;
            else if (l.Y > maxY + Same)
                zones[l.Index] = LightingZone.LightBar;
        }
        return zones;
    }
}

/// <summary>Where Windows says a lamp is, in metres, and whether a key is bound to it.</summary>
public readonly record struct LampSpot(int Index, double X, double Y, bool IsKey);
