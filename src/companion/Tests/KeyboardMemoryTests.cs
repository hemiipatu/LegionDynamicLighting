using LegionLightingProfiles.Core;

namespace LegionLightingProfiles.Tests;

public class KeyboardMemoryTests
{
    private static readonly Rgb Red = new(255, 0, 0), White = new(255, 255, 255);

    // A small ISO-style map: Esc, W, A, S, D, the ISO key beside Enter, then light bar and logo lamps.
    private static SpectrumKeyMap Map() => new(
        [
            [0x01, 0x00, 0x43, 0x00],   // Esc, W
            [0x6D, 0x6E, 0x58, 0x58],   // A, S, D (two cells, one lamp)
            [0xA8, 0x1F5, 0x1F6, 0x00], // #~ (ISO), light bar
        ],
        [0x5DD, 0x1F5, 0x00]);           // logo; light bar again (already placed)

    [Fact]
    public void NumbersLampsLikeTheDriver()
    {
        Assert.Equal([0x01, 0x43, 0x6D, 0x6E, 0x58, 0xA8, 0x1F5, 0x1F6, 0x5DD], Map().LampCodes());
        Assert.True(Map().IsIso);
    }

    [Fact]
    public void LayoutFindsKeysAndZones()
    {
        var layout = new SpectrumLampLayout(Map().LampCodes(), iso: true, ukLayout: true);
        Assert.Equal([1], layout.IndicesForKey('W'));
        Assert.Equal([5], layout.IndicesForKey(0xDE)); // #~ is Oem7 on the UK layout
        Assert.Equal([6, 7, 8], layout.AccentIndices);
        Assert.Equal(LightingZone.LightBar, layout.ZoneLamps[6]);
        Assert.Equal(LightingZone.Logo, layout.ZoneLamps[8]);
    }

    [Fact]
    public void PlansOneStaticEffectPerColour()
    {
        var doc = new ProfileDocument { Base = new Rgb(0, 0, 255) };
        foreach (var k in new[] { "W", "A", "S", "D" })
            doc.Paint(k, White);
        doc.Paint(LightingZone.LightBar, Red);
        doc.Paint(LightingZone.Logo, Rgb.Black);
        var unmatched = new List<string>();
        var effects = KeyboardLayoutPlanner.Effects(doc.ToLightingProfile("x.json"), Map(), WindowsKeyboardLayout.Auto, unmatched);
        Assert.Equal([], unmatched);
        Assert.Collection(effects,
            e => { Assert.Equal([new Rgb(0, 0, 255)], e.Colours); Assert.Equal([0x01, 0xA8], e.Keys); },
            e => { Assert.Equal([White], e.Colours); Assert.Equal([0x43, 0x6D, 0x6E, 0x58], e.Keys); },
            e => { Assert.Equal([Red], e.Colours); Assert.Equal([0x1F5, 0x1F6], e.Keys); });
        Assert.All(effects, e => Assert.Equal(SpectrumProtocol.EffectAlways, e.Type));
    }

    [Fact]
    public void BrightnessScalesTheStoredColours()
    {
        var doc = new ProfileDocument { Base = new Rgb(200, 100, 0), Brightness = 0.5 };
        var effects = KeyboardLayoutPlanner.Effects(doc.ToLightingProfile("x.json"), Map(), WindowsKeyboardLayout.Auto);
        Assert.Equal(new Rgb(100, 50, 0), Assert.Single(effects).Colours[0]);
    }

    [Fact]
    public void AllOffStillWritesAnEffect()
    {
        var doc = new ProfileDocument { Base = Rgb.Black };
        var e = Assert.Single(KeyboardLayoutPlanner.Effects(doc.ToLightingProfile("x.json"), Map(), WindowsKeyboardLayout.Auto));
        Assert.Equal([Rgb.Black], e.Colours);
    }

    private static List<SpectrumEffect> Plan(Rgb @base, double? brightness, List<string>? differences, params ProfileEffect[] effects)
    {
        var doc = new ProfileDocument { Base = @base, Brightness = brightness };
        doc.Effects.AddRange(effects);
        return KeyboardLayoutPlanner.Effects(doc.ToLightingProfile("x.json"), Map(), WindowsKeyboardLayout.Auto, null, differences);
    }

    [Fact]
    public void MovingEffectsBecomeTheKeyboardsOwn()
    {
        var notes = new List<string>();
        var effects = Plan(White, 0.5, notes,
            new() { Type = "wave", Direction = "up", Speed = 2 }, // a rainbow, over everything
            new() { Type = "breathing", Colours = ["#FF0000"], Speed = 0.5, Keys = ["W", "A"] },
            new() { Type = "colourCycle", Zones = ["logo"] });
        Assert.Empty(notes);
        Assert.Collection(effects, // no fixed colours: every light moves, and each has one effect
            e => { Assert.Equal((2, 3, 1, 0), (e.Type, e.Speed, e.Direction, e.ColourMode)); Assert.Equal([0x01, 0x6E, 0x58, 0xA8, 0x1F5, 0x1F6], e.Keys); },
            e => { Assert.Equal((4, 1, 0, 2), (e.Type, e.Speed, e.Direction, e.ColourMode)); Assert.Equal([new Rgb(128, 0, 0)], e.Colours); Assert.Equal([0x43, 0x6D], e.Keys); },
            e => { Assert.Equal((6, 2, 0, 1), (e.Type, e.Speed, e.Direction, e.ColourMode)); Assert.Equal([0x5DD], e.Keys); });
    }

    [Theory]
    [InlineData("ripple", 8, false)]
    [InlineData("reactive", 12, false)]
    [InlineData("rain", 7, true)]
    public void EffectsOverDarkKeysAreStoredAndOverColoursLeftOut(string type, int stored, bool zones)
    {
        var dark = Assert.Single(Plan(Rgb.Black, null, null, new ProfileEffect { Type = type, Colours = ["#FF0000"] }), e => e.Type != SpectrumProtocol.EffectAlways);
        Assert.Equal(stored, dark.Type);
        Assert.Equal(zones, dark.Keys.Contains((ushort)0x1F5));

        var notes = new List<string>();
        Assert.Equal([White], Assert.Single(Plan(White, null, notes, new ProfileEffect { Type = type })).Colours);
        Assert.Contains("colours beneath", Assert.Single(notes));
    }

    [Fact]
    public void WhatTheKeyboardCannotDoIsSaid()
    {
        var notes = new List<string>();
        var effects = Plan(Rgb.Black, null, notes,
            new() { Type = "wave", Colours = ["#FF0000", "#00FF00", "#0000FF", "#FFFFFF"], Direction = "350" },
            new() { Type = "starlight" });
        var wave = Assert.Single(effects);
        Assert.Equal((5, 4), (wave.Type, wave.Direction)); // 350 degrees is nearest to right
        Assert.Equal(3, wave.Colours.Count);
        Assert.Equal(2, notes.Count);
        Assert.Contains("first 3 colours", notes[0]);
        Assert.Contains("Starlight is left out", notes[1]);
    }

    [Fact]
    public void GradientsAndOneColourWavesAreStoredAsFixedColours()
    {
        var effects = Plan(Rgb.Black, null, null,
            new() { Type = "gradient", Colours = ["#FF0000", "#0000FF"] },
            new() { Type = "wave", Colours = ["#FFFFFF"], Zones = ["lightBar", "logo"] });
        Assert.All(effects, e => Assert.Equal(SpectrumProtocol.EffectAlways, e.Type));
        Assert.Equal([0x1F5, 0x1F6, 0x5DD], Assert.Single(effects, e => e.Colours[0] == White).Keys);
        var esc = Assert.Single(effects, e => e.Keys.Contains((ushort)0x01)).Colours[0];
        var d = Assert.Single(effects, e => e.Keys.Contains((ushort)0x58)).Colours[0];
        Assert.True(esc.R > d.R && esc.B < d.B, $"{esc} should be redder than {d}");
    }

    [Fact]
    public void EffectsPacketRoundTrips()
    {
        var effects = new List<SpectrumEffect>
        {
            SpectrumEffect.Static(Red, [0x01, 0x43]),
            new(2, 3, 0, 4, 0, [], [0x65]),
            SpectrumEffect.Static(White, [0x1F5]),
        };
        var packet = SpectrumProtocol.SetEffectsRequest(3, effects);
        Assert.Equal(960, packet.Length);
        Assert.Equal([7, 0xCB], packet[..2]);
        Assert.Equal([3, 1, 1, 1, 6, 1, 11, 2, 0, 3, 0, 4, 0, 5, 2, 6, 0, 1, 255, 0, 0, 2, 0x01, 0x00, 0x43, 0x00], packet[4..30]);
        var used = 7 + effects.Sum(e => e.Size);
        Assert.Equal(used % 255, packet[2]);

        // The keyboard answers a read with the same layout under the read operation.
        var answer = (byte[])packet.Clone();
        answer[1] = SpectrumProtocol.OpGetEffects;
        var (slot, read) = SpectrumProtocol.ParseEffects(answer);
        Assert.Equal(3, slot);
        Assert.Equal(effects.Count, read.Count);
        Assert.All(effects.Zip(read), p => Assert.True(p.First.SameAs(p.Second)));
    }

    [Fact]
    public void AuroraSyncCoversEveryLightWithNoColours()
    {
        var packet = SpectrumProtocol.SetEffectsRequest(6, [SpectrumEffect.AuroraSync()]);
        // Profile 6, then effect 1: Aurora sync (13), no speed, clockwise, direction or colour mode,
        // no colours, and the one code for every light.
        Assert.Equal([6, 1, 1, 1, 6, 1, 13, 2, 0, 3, 0, 4, 0, 5, 0, 6, 0, 0, 1, 0x65, 0x00], packet[4..25]);
    }

    [Fact]
    public void RefusesLayoutsThatDoNotFit()
    {
        var effects = Enumerable.Range(0, 60).Select(i => SpectrumEffect.Static(new Rgb((byte)i, 0, 0), [(ushort)(i + 1), (ushort)(i + 100)])).ToList();
        Assert.Throws<SpectrumException>(() => SpectrumProtocol.SetEffectsRequest(1, effects));
        Assert.Throws<ArgumentOutOfRangeException>(() => SpectrumProtocol.SetEffectsRequest(7, [SpectrumEffect.Static(Red, [1])]));
    }

    [Fact]
    public void ReadsKeyMapPackets()
    {
        var count = new byte[960];
        count[5] = 9;
        count[6] = 22;
        Assert.Equal((9, 22), SpectrumProtocol.KeyCount(count));
        var page = new byte[960];
        page[6 + 1] = 0x01;
        page[6 + 3 + 1] = 0xF5;
        page[6 + 3 + 2] = 0x01;
        Assert.Equal([0x01, 0x1F5, 0x00], SpectrumProtocol.KeyPage(page, 3));
        Assert.Equal([7, 0xC5, 0xC0, 3, 8, 0], SpectrumProtocol.KeyPageRequest(0, extra: true)[..6]);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{ "slot": 1, "effects": null }""")]
    [InlineData("""{ "slot": 1, "effects": [null] }""")]
    [InlineData("""{ "slot": 1, "effects": [{ "type": 11, "colours": null, "keys": [1] }] }""")]
    [InlineData("""{ "slot": 1, "effects": [{ "type": 11, "colours": [null], "keys": [1] }] }""")]
    [InlineData("""{ "slot": 1, "effects": [{ "type": 11, "colours": [], "keys": null }] }""")]
    public void ABackupWithNothingWhereItsContentsShouldBeIsRefused(string json) =>
        Assert.Throws<ProfileException>(() => KeyboardBackup.FromJson(json));

    [Fact]
    public void BackupsRoundTrip()
    {
        var effects = new List<SpectrumEffect> { SpectrumEffect.Static(Red, [0x01, 0x5DD]), new(8, 2, 0, 0, 1, [], [0x65]) };
        var again = KeyboardBackup.FromJson(KeyboardBackup.From(2, effects).ToJson());
        Assert.Equal(2, again.Slot);
        Assert.All(effects.Zip(again.ToEffects()), p => Assert.True(p.First.SameAs(p.Second)));
    }
}
