using System.Text.Json;
using LegionLightingProfiles.Core;

namespace LegionLightingProfiles.Tests;

public class EffectTests
{
    private static readonly Rgb Red = new(255, 0, 0), Blue = new(0, 0, 255), Base = new(10, 10, 10);

    [Fact]
    public void KeysAndZonesCanBeAddedToAnEffectOrTakenOut()
    {
        string[] keys = ["Q", "W", "E"], zones = ["lightBar", "logo"];
        var effect = new ProfileEffect { Type = "wave", Keys = ["Q"] };

        Assert.True(effect.ChangeCover(["w", "Q"], ["logo"], add: true, keys, zones));
        Assert.Equal(["Q", "w"], effect.Keys);
        Assert.Equal(["logo"], effect.Zones);

        Assert.True(effect.ChangeCover(["Q", "W"], [], add: false, keys, zones));
        Assert.Null(effect.Keys);
        Assert.False(effect.ChangeCover([], ["logo"], add: false, keys, zones)); // it would cover nothing
        Assert.Equal(["logo"], effect.Zones);

        // The whole keyboard, less one key, is every other key and zone.
        var whole = new ProfileEffect { Type = "wave" };
        Assert.True(whole.ChangeCover(["Q"], [], add: true, keys, zones));
        Assert.Null(whole.Keys);
        Assert.True(whole.ChangeCover(["Q"], [], add: false, keys, zones));
        Assert.Equal(["W", "E"], whole.Keys);
        Assert.Equal(zones, whole.Zones);
    }

    // Five lamps in a row (Q W E R T across the keyboard) and a light bar lamp under them.
    private sealed class Row : ILampLayout
    {
        private static readonly ushort[] Keys = ['Q', 'W', 'E', 'R', 'T'];
        public int LampCount => 6;
        public IReadOnlyList<int> IndicesForKey(ushort vk) => Array.IndexOf(Keys, vk) is var i and >= 0 ? [i] : [];
        public IReadOnlyList<int> AccentIndices => [5];
        public IReadOnlyDictionary<int, LightingZone> ZoneLamps => new Dictionary<int, LightingZone> { [5] = LightingZone.LightBar };
    }

    private static readonly (float, float)[] Positions = [(0f, 0f), (0.25f, 0f), (0.5f, 0f), (0.75f, 0f), (1f, 0f), (0.5f, 0.3f)];

    private static EffectEngine Engine(string effectsJson, List<string>? warnings = null)
    {
        var file = JsonSerializer.Deserialize<ProfileFile>($$"""{ "base": "{{Base}}", "effects": {{effectsJson}} }""", ProfileLoader.JsonOptions)!;
        var profile = ProfileLoader.FromFile(file, "test.json", warnings ?? []);
        return new EffectEngine(profile, new Row(), Positions);
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    [InlineData("1e999")]
    public void ADirectionHasToBeARealAngle(string direction)
    {
        var e = Assert.Throws<ProfileException>(() => Engine($$"""[ { "type": "gradient", "colours": ["#FF0000", "#0000FF"], "direction": "{{direction}}" } ]"""));
        Assert.Contains("direction", e.Message);
    }

    [Theory]
    [InlineData(""" "keys": [null] """, "keys[0]")]
    [InlineData(""" "keys": [{ "colour": "#FF0000", "keys": ["W", null] }] """, "keys[0].keys[1]")]
    [InlineData(""" "effects": [null] """, "effects[0]")]
    [InlineData(""" "effects": [{ "type": "wave", "colours": [null] }] """, "effects[0].colours[0]")]
    [InlineData(""" "effects": [{ "type": "wave", "keys": [null] }] """, "effects[0].keys[0]")]
    [InlineData(""" "effects": [{ "type": "wave", "zones": [null] }] """, "effects[0].zones[0]")]
    public void AProfileWithAnEmptyItemIsReportedAndTheRestStillLoad(string json, string where)
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "bad.json"), $"{{ {json} }}");
            File.WriteAllText(Path.Combine(folder, "good.json"), """{ "name": "Good" }""");
            var problems = new List<string>();
            Assert.Equal("Good", Assert.Single(ProfileLoader.LoadFolder(folder, problems)).Name);
            Assert.Contains(where, Assert.Single(problems));
            Assert.Throws<ProfileException>(() => ProfileDocument.Load(Path.Combine(folder, "bad.json"))); // as the editor does
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("ripple")]
    [InlineData("reactive")]
    public void EffectsThatWaitForAKeyRepeatTheSameFrameUntilOneIsPressed(string type)
    {
        // The app sends a frame only when it differs from the last, so these must be equal colour for colour.
        var engine = Engine($$"""[ { "type": "{{type}}", "colours": ["#FF0000"] } ]""");
        Assert.True(engine.IsAnimated);
        Assert.Equal(engine.Frame(1), engine.Frame(2));
        engine.Press('E', 3);
        Assert.NotEqual(engine.Frame(2), engine.Frame(3.1));
        Assert.Equal(engine.Frame(1), engine.Frame(60)); // faded back to the colours beneath
    }

    [Fact]
    public void SolidCoversOnlyItsKeysAndZones()
    {
        var engine = Engine("""[ { "type": "solid", "colours": ["#FF0000"], "keys": ["W"], "zones": ["lightBar"] } ]""");
        var frame = engine.Frame(0);
        Assert.Equal([Base, Red, Base, Base, Base, Red], frame);
        Assert.False(engine.IsAnimated);
    }

    [Fact]
    public void GradientRunsAcrossTheKeyboard()
    {
        var frame = Engine("""[ { "type": "gradient", "colours": ["#FF0000", "#0000FF"] } ]""").Frame(0);
        Assert.Equal(Red, frame[0]);
        Assert.Equal(Blue, frame[4]);
        Assert.Equal(new Rgb(128, 0, 128), frame[2]);
    }

    [Fact]
    public void GradientFollowsItsDirection()
    {
        var frame = Engine("""[ { "type": "gradient", "colours": ["#FF0000", "#0000FF"], "direction": "left" } ]""").Frame(0);
        Assert.Equal(Blue, frame[0]);
        Assert.Equal(Red, frame[4]);
    }

    [Fact]
    public void WaveMovesWithTime()
    {
        var engine = Engine("""[ { "type": "wave", "colours": ["#FF0000", "#0000FF"], "size": 1 } ]""");
        Assert.True(engine.IsAnimated);
        // Speed 1 moves the band a quarter of the keyboard per second: what lamp 0 shows at 0 s, lamp 1 shows at 1 s.
        Assert.Equal(engine.Frame(0)[0], engine.Frame(1)[1]);
        Assert.NotEqual(engine.Frame(0)[0], engine.Frame(0.5)[0]);
    }

    [Fact]
    public void BreathingFadesInAndOut()
    {
        var engine = Engine("""[ { "type": "breathing", "colours": ["#FF0000"] } ]""");
        Assert.Equal(Rgb.Black, engine.Frame(0)[0]);
        Assert.Equal(Red, engine.Frame(1.5)[0]);
    }

    [Fact]
    public void ColourCycleGoesRoundTheWheel()
    {
        var engine = Engine("""[ { "type": "colourCycle" } ]""");
        Assert.Equal(Red, engine.Frame(0)[2]);
        Assert.Equal(new Rgb(0, 255, 255), engine.Frame(3)[2]);
        Assert.Equal(engine.Frame(0)[2], engine.Frame(0)[4]);
    }

    [Fact]
    public void RippleSpreadsFromAPressedKey()
    {
        var engine = Engine("""[ { "type": "ripple", "colours": ["#0000FF"] } ]""");
        Assert.True(engine.UsesKeyPresses);
        Assert.Equal(Base, engine.Frame(10)[0]);
        engine.Press('Q', 10);
        Assert.Equal(Blue, engine.Frame(10)[0]);     // the ring starts on the key
        Assert.Equal(Base, engine.Frame(10)[4]);     // and has not reached the far end yet
        var later = engine.Frame(10 + 0.75 / 0.6);    // radius 0.75: the ring is on lamp 3
        Assert.True(later[3].B > later[0].B);
        Assert.Equal([Base, Base, Base, Base, Base, Base], engine.Frame(20));
    }

    [Fact]
    public void ReactiveLightsTheKeyAndFades()
    {
        var engine = Engine("""[ { "type": "reactive", "colours": ["#FF0000"], "speed": 2 } ]""");
        engine.Press('E', 5);
        Assert.Equal(Red, engine.Frame(5)[2]);
        Assert.Equal(EffectEngine.Mix(Base, Red, 0.5), engine.Frame(5.25)[2]);
        Assert.Equal(Base, engine.Frame(5.6)[2]);
        Assert.Equal(Base, engine.Frame(5)[1]);
        engine.Press('Z', 6); // not on this keyboard: ignored
    }

    [Fact]
    public void StarlightAndRainStayOnTheBaseMostOfTheTime()
    {
        foreach (var type in new[] { "starlight", "rain" })
        {
            var engine = Engine($$"""[ { "type": "{{type}}", "colours": ["#FFFFFF"], "size": 0.2 } ]""");
            var lit = Enumerable.Range(0, 200).Select(n => engine.Frame(n * 0.05)).SelectMany(f => f).Count(c => c != Base);
            Assert.InRange(lit, 1, 200 * 6 - 1);
            Assert.Equal(engine.Frame(3.3), engine.Frame(3.3)); // the same moment always looks the same
        }
    }

    [Fact]
    public void LaterEffectsDrawOverEarlierOnes()
    {
        var frame = Engine("""[ { "type": "gradient", "colours": ["#FF0000", "#0000FF"] }, { "type": "solid", "colours": ["#FFFFFF"], "keys": ["W"] } ]""").Frame(0);
        Assert.Equal(new Rgb(255, 255, 255), frame[1]);
        Assert.Equal(Red, frame[0]);
    }

    [Fact]
    public void ChecksEffectSettings()
    {
        Assert.Throws<ProfileException>(() => Engine("""[ { "type": "sparkle" } ]"""));
        Assert.Throws<ProfileException>(() => Engine("""[ { "type": "solid" } ]"""));
        Assert.Throws<ProfileException>(() => Engine("""[ { "type": "wave", "speed": 9 } ]"""));
        Assert.Throws<ProfileException>(() => Engine("""[ { "type": "wave", "direction": "sideways" } ]"""));
        var warnings = new List<string>();
        var engine = Engine("""[ { "type": "solid", "colours": ["#FF0000"], "keys": ["Nonsense"], "zones": ["roof"] } ]""", warnings);
        Assert.Equal(3, warnings.Count);
        Assert.Equal(Base, engine.Frame(0)[0]); // covers nothing, rather than everything
    }

    [Fact]
    public void ProfilesWithoutEffectsAreUnchanged()
    {
        var engine = Engine("[]");
        Assert.False(engine.IsAnimated);
        Assert.All(engine.Frame(1), c => Assert.Equal(Base, c));
    }

    [Fact]
    public void TheEditorKeepsEffects()
    {
        var json = """
            { "name": "Fx", "base": "#000000", "effects": [
              { "type": "wave", "colours": ["#FF0000", "#00FF00"], "speed": 1.5, "direction": "up", "size": 0.3, "keys": ["W", "A"] },
              { "type": "ripple" } ] }
            """;
        var doc = ProfileDocument.FromFile(JsonSerializer.Deserialize<ProfileFile>(json, ProfileLoader.JsonOptions)!, "fx");
        Assert.Equal(2, doc.Effects.Count);
        var again = ProfileDocument.FromFile(JsonSerializer.Deserialize<ProfileFile>(doc.ToJson(), ProfileLoader.JsonOptions)!, "fx");
        Assert.Equal(doc.ToJson(), again.ToJson());
        Assert.Contains("\"direction\": \"up\"", doc.ToJson());
        Assert.Equal(2, doc.ToLightingProfile("fx.json").Effects.Count);
    }
}
