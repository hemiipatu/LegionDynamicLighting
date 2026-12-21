using System.Text.Json;
using LegionLightingProfiles.Core;

namespace LegionLightingProfiles.Tests;

public class KeyboardLayoutTests
{
    public static TheoryData<string> Layouts => ["uk", "us"];

    private static KeyboardLayout Get(string name) => name == "uk" ? KeyboardLayout.Uk : KeyboardLayout.Us;

    [Theory]
    [MemberData(nameof(Layouts))]
    public void EveryKeyHasAKnownCanonicalName(string name)
    {
        foreach (var cap in Get(name).Keys.Where(k => k.Key is not null))
            Assert.Equal(cap.Key, ProfileDocument.Canonical(cap.Key!));
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void KeysDoNotOverlap(string name)
    {
        var parts = Get(name).Keys.SelectMany(k => k.Parts.Select(p => (k.Label, p))).ToList();
        for (var i = 0; i < parts.Count; i++)
        {
            for (var j = i + 1; j < parts.Count; j++)
            {
                var (a, b) = (parts[i].p, parts[j].p);
                var overlap = a.X < b.X + b.W - 0.001f && b.X < a.X + a.W - 0.001f
                    && a.Y < b.Y + b.H - 0.001f && b.Y < a.Y + a.H - 0.001f;
                Assert.False(overlap, $"{parts[i].Label} overlaps {parts[j].Label}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void MainRowsEndAtTheSameEdge(string name)
    {
        // Rows 1 to 5 of the main block (left of the numpad) are all 15 keys wide.
        var parts = Get(name).Keys.SelectMany(k => k.Parts).Where(p => p.Y >= 1 && p.X < 15.5f);
        foreach (var row in parts.GroupBy(p => p.Y))
            Assert.Equal(15f, row.Max(p => p.X + p.W), 3);
    }

    [Theory]
    [MemberData(nameof(Layouts))]
    public void FunctionRowLinesUpWithTheKeysBelow(string name)
    {
        KeyRect Of(string key) => Get(name).Keys.First(k => k.Key == key).Bounds;
        Assert.Equal(0f, Of("Escape").X);
        Assert.Equal(Of("Backspace").X + Of("Backspace").W, Of("Delete").X + Of("Delete").W, 3);
        Assert.Equal(Of("NumLock").X, Of("Home").X, 3);
        Assert.Equal(Of("NumSubtract").X, Of("PageDown").X, 3);
        // F1 to Delete are evenly spaced.
        var row = Get(name).Keys.Where(k => k.Bounds.Y == 0 && k.Bounds.X > 0 && k.Bounds.X < 15).Select(k => k.Bounds).OrderBy(b => b.X).ToList();
        Assert.Equal(15, row.Count);
        Assert.All(row.Zip(row.Skip(1)), p => Assert.Equal(p.First.X + p.First.W, p.Second.X, 3));
    }

    [Fact]
    public void UkHasTheIsoKeys()
    {
        var keys = KeyboardLayout.Uk.Keys.Select(k => k.Key).ToHashSet();
        Assert.Contains("Oem7", keys);   // #~
        Assert.Contains("Oem5", keys);   // \| beside Left Shift
        Assert.Contains("Oem8", keys);   // `¬
        Assert.DoesNotContain("Oem102", keys);
        Assert.Contains(KeyboardLayout.Uk.Keys, k => k.Label == "Fn" && k.Key is null);
    }

    [Fact]
    public void HitTestFindsTheIsoEnterInBothRows()
    {
        var enter = KeyboardLayout.Uk.Keys.First(k => k.Key == "Enter" && k.Parts.Count == 2);
        var top = enter.Parts[0];
        var bottom = enter.Parts[1];
        Assert.Same(enter, KeyboardLayout.Uk.HitTest(top.X + 0.1f, top.Y + 0.5f));
        Assert.Same(enter, KeyboardLayout.Uk.HitTest(bottom.X + 0.5f, bottom.Y + 0.5f));
        // The # key sits under the overhanging top of Enter.
        Assert.Equal("Oem7", KeyboardLayout.Uk.HitTest(top.X + 0.1f, bottom.Y + 0.5f)?.Key);
    }
}

public class ProfileDocumentTests
{
    private static ProfileFile Parse(string json) => JsonSerializer.Deserialize<ProfileFile>(json, ProfileLoader.JsonOptions)!;

    [Fact]
    public void ReadsAliasesAsOneKeyAndLaterGroupsWin()
    {
        var doc = ProfileDocument.FromFile(Parse("""
            { "name": "X", "base": "#000010", "keys": [
              { "colour": "#FF0000", "keys": ["Esc", "W"] },
              { "colour": "#00FF00", "keys": ["Escape"] } ] }
            """), "x");
        Assert.Equal(new Rgb(0, 255, 0), doc.ColourOf("Esc"));
        Assert.Equal(new Rgb(255, 0, 0), doc.ColourOf("W"));
        Assert.Equal(new Rgb(0, 0, 16), doc.ColourOf("Q"));
        Assert.Equal(2, doc.KeyColours.Count);
    }

    [Fact]
    public void KeepsNamesWithoutAKey()
    {
        var doc = ProfileDocument.FromFile(Parse("""
            { "keys": [ { "colour": "#FF0000", "keys": ["Lamp:120", "W", "Nonsense"] } ] }
            """), "fallback");
        Assert.Equal("fallback", doc.Name);
        var kept = Assert.Single(doc.Kept);
        Assert.Equal(["Lamp:120", "Nonsense"], kept.Keys);
        var file = doc.ToFile();
        Assert.Equal(["Lamp:120", "Nonsense"], file.Keys![0].Keys);
        Assert.Equal(["W"], file.Keys[1].Keys);
    }

    [Fact]
    public void PaintingTheBaseColourClearsAKey()
    {
        var doc = new ProfileDocument { Base = new Rgb(1, 2, 3) };
        doc.Paint("W", new Rgb(9, 9, 9));
        Assert.Single(doc.KeyColours);
        doc.Paint("w", new Rgb(1, 2, 3));
        Assert.Empty(doc.KeyColours);
    }

    [Fact]
    public void WritesOneGroupPerColourInKeyboardOrder()
    {
        var doc = new ProfileDocument { Name = "Idle", Base = Rgb.Parse("#6500FF") };
        foreach (var k in new[] { "D", "W", "S", "A" })
            doc.Paint(k, Rgb.Parse("#FFFFFF"));
        doc.Paint("LeftWin", Rgb.Parse("#0064FF"));
        doc.Paint("Esc", Rgb.Parse("#FF0000"));

        var file = doc.ToFile(KeyboardLayout.Uk.Keys.Select(k => k.Key).OfType<string>());
        Assert.Null(file.Games);
        Assert.Collection(file.Keys!,
            g => { Assert.Equal("#FF0000", g.Colour); Assert.Equal(["Escape"], g.Keys); },
            g => { Assert.Equal("#FFFFFF", g.Colour); Assert.Equal(["W", "A", "S", "D"], g.Keys); },
            g => { Assert.Equal("#0064FF", g.Colour); Assert.Equal(["LeftWin"], g.Keys); });
    }

    [Fact]
    public void RoundTripsThroughTheLoader()
    {
        var doc = new ProfileDocument { Name = "Game", Games = ["Game.exe"], Priority = 2, Brightness = 0.5, Base = new Rgb(10, 0, 0) };
        doc.Paint("Space", new Rgb(0, 0, 255));
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = ProfileDocument.NewFileName(dir.FullName, doc.Name);
            File.WriteAllText(path, doc.ToJson());
            var warnings = new List<string>();
            var loaded = ProfileLoader.Load(path, warnings);
            Assert.Empty(warnings);
            Assert.Equal(["game"], loaded.Games);
            Assert.Equal(2, loaded.Priority);
            Assert.Equal(0.5, loaded.Brightness);
            Assert.Equal(new Rgb(0, 0, 255), Assert.Single(loaded.Groups).Colour);

            var again = ProfileDocument.Load(path);
            Assert.Equal(doc.ToJson(), again.ToJson());
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void NewFileNamesAreUnique()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            Assert.Equal("call-of-duty-warzone.json", Path.GetFileName(ProfileDocument.NewFileName(dir.FullName, "Call of Duty: Warzone")));
            File.WriteAllText(Path.Combine(dir.FullName, "idle.json"), "{}");
            Assert.Equal("idle-2.json", Path.GetFileName(ProfileDocument.NewFileName(dir.FullName, "Idle")));
            Assert.Equal("profile.json", Path.GetFileName(ProfileDocument.NewFileName(dir.FullName, "!!!")));
        }
        finally
        {
            dir.Delete(true);
        }
    }
}

public class KeyGroupTests
{
    private static ProfileFile Parse(string json) => JsonSerializer.Deserialize<ProfileFile>(json, ProfileLoader.JsonOptions)!;

    private static readonly Rgb Red = new(255, 0, 0), Green = new(0, 255, 0), Blue = new(0, 0, 255);

    [Fact]
    public void LoadsAndSavesNamedGroups()
    {
        var doc = ProfileDocument.FromFile(Parse("""
            { "base": "#000000", "keys": [
              { "name": "Movement", "colour": "#FF0000", "keys": ["W", "A", "S", "D"] },
              { "colour": "#0000FF", "keys": ["Esc"] } ] }
            """), "x");
        var group = Assert.Single(doc.Groups);
        Assert.Equal("Movement", group.Name);
        Assert.Equal(["W", "A", "S", "D"], group.Keys);
        Assert.Equal(Red, doc.ColourOf("a"));
        Assert.Equal(Blue, doc.ColourOf("Escape"));
        Assert.DoesNotContain("W", doc.KeyColours.Keys);

        var file = doc.ToFile(KeyboardLayout.Uk.Keys.Select(k => k.Key).OfType<string>());
        Assert.Collection(file.Keys!,
            g => { Assert.Equal("Movement", g.Name); Assert.Equal("#FF0000", g.Colour); Assert.Equal(["W", "A", "S", "D"], g.Keys); },
            g => { Assert.Null(g.Name); Assert.Equal(["Escape"], g.Keys); });
        Assert.Contains("\"name\": \"Movement\"", doc.ToJson());
    }

    [Fact]
    public void LaterGroupsTakeKeysFromEarlierOnes()
    {
        var doc = ProfileDocument.FromFile(Parse("""
            { "keys": [
              { "name": "One", "colour": "#FF0000", "keys": ["W", "A"] },
              { "name": "Two", "colour": "#00FF00", "keys": ["A", "S"] },
              { "colour": "#0000FF", "keys": ["S"] } ] }
            """), "x");
        Assert.Equal(["W"], doc.Groups[0].Keys);
        Assert.Equal(["A"], doc.Groups[1].Keys);
        Assert.Equal(Green, doc.ColourOf("A"));
        Assert.Equal(Blue, doc.ColourOf("S"));
        Assert.Null(doc.GroupOf("S"));
    }

    [Fact]
    public void UnknownNamesInANamedGroupAreKept()
    {
        var doc = ProfileDocument.FromFile(Parse("""
            { "keys": [ { "name": "Odd", "colour": "#FF0000", "keys": ["W", "Lamp:120", "Nonsense"] } ] }
            """), "x");
        Assert.Equal(["W"], Assert.Single(doc.Groups).Keys);
        Assert.Equal(["Lamp:120", "Nonsense"], Assert.Single(doc.Kept).Keys);
    }

    [Fact]
    public void PaintingAGroupedKeyTakesItOutOfTheGroup()
    {
        var doc = new ProfileDocument();
        var group = doc.CreateGroup("Movement", ["W", "A", "S", "D"]);
        group.Colour = Red;
        doc.Paint("W", Red);
        Assert.Contains("W", group.Keys);
        doc.Paint("W", Blue);
        Assert.DoesNotContain("W", group.Keys);
        Assert.Equal(Blue, doc.ColourOf("W"));
        Assert.Equal(Red, doc.ColourOf("A"));
    }

    [Fact]
    public void CreatingAGroupKeepsTheMostCommonColourAndMovesKeys()
    {
        var doc = new ProfileDocument();
        doc.Paint("W", Red);
        doc.Paint("A", Red);
        doc.Paint("S", Blue);
        var first = doc.CreateGroup("First", ["W", "A", "S"]);
        Assert.Equal(Red, first.Colour);
        Assert.Empty(doc.KeyColours);
        Assert.Equal(Red, doc.ColourOf("S"));

        var second = doc.CreateGroup(doc.UniqueGroupName("First"), ["S", "D"]);
        Assert.Equal("First 2", second.Name);
        Assert.Equal(["W", "A"], first.Keys);
        Assert.Equal(["S", "D"], second.Keys);
    }

    [Fact]
    public void RemovingOrDeletingKeepsTheColour()
    {
        var doc = new ProfileDocument { Base = Green };
        var group = doc.CreateGroup("G", ["W", "A", "S"]);
        group.Colour = Red;
        doc.RemoveFromGroup(group, ["W"]);
        Assert.Equal(Red, doc.ColourOf("W"));
        Assert.Null(doc.GroupOf("W"));
        doc.DeleteGroup(group);
        Assert.Empty(doc.Groups);
        Assert.Equal(Red, doc.ColourOf("A"));
        Assert.Equal(Red, doc.KeyColours["S"]);
    }

    [Fact]
    public void KeysCanBeAddedToALayerAndTakenOut()
    {
        var doc = new ProfileDocument { Base = Green };
        var movement = doc.CreateGroup("Movement", ["W", "A", "S"]);
        movement.Colour = Red;
        var other = doc.CreateGroup("Other", ["Q", "E"]);
        other.Colour = Blue;

        doc.AddToGroup(movement, ["d", "E"]);
        Assert.Equal(["W", "A", "S", "D", "E"], movement.Keys);
        Assert.Equal(["Q"], other.Keys);
        Assert.Equal(Red, doc.ColourOf("E"));

        Assert.Equal(2, doc.TakeFromLayer(movement, ["w", "E", "Q"]));
        Assert.Equal(["A", "S", "D"], movement.Keys);
        Assert.Equal(Green, doc.ColourOf("W"));
        Assert.Empty(doc.KeyColours);

        other.Locked = true;
        Assert.Equal(0, doc.TakeFromLayer(other, ["Q"]));
        doc.AddToGroup(movement, ["Q"]);
        Assert.Equal(["Q"], other.Keys);

        doc.TakeFromLayer(movement, ["A", "S", "D"]);
        Assert.DoesNotContain(movement, doc.Groups);
    }

    [Fact]
    public void NamedGroupsLightTheKeyboardLikeAnyOther()
    {
        var doc = new ProfileDocument { Name = "G", Games = ["g.exe"] };
        var group = doc.CreateGroup("Movement", ["W", "A"]);
        group.Colour = Red;
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "g.json");
            File.WriteAllText(path, doc.ToJson());
            var warnings = new List<string>();
            var loaded = ProfileLoader.Load(path, warnings);
            Assert.Empty(warnings);
            Assert.Equal(Red, Assert.Single(loaded.Groups).Colour);
            Assert.Equal(doc.ToJson(), ProfileDocument.Load(path).ToJson());
        }
        finally
        {
            dir.Delete(true);
        }
    }
}

public class ZoneAndOffTests
{
    private static ProfileFile Parse(string json) => JsonSerializer.Deserialize<ProfileFile>(json, ProfileLoader.JsonOptions)!;

    [Fact]
    public void OffIsBlack()
    {
        Assert.True(Rgb.TryParse("Off", out var c));
        Assert.Equal(Rgb.Black, c);
        Assert.Equal("off", Rgb.Black.ToProfileText());
        Assert.Equal("#010000", new Rgb(1, 0, 0).ToProfileText());
    }

    [Theory]
    [InlineData(0x1F5, LightingZone.LightBar)]
    [InlineData(0x1FE, LightingZone.LightBar)]
    [InlineData(0x3E9, LightingZone.Vents)]
    [InlineData(0x3F0, LightingZone.Vents)]
    [InlineData(0x5DD, LightingZone.Logo)]
    public void SpectrumCodesHaveZones(int code, LightingZone zone) => Assert.Equal(zone, LightingZones.ForSpectrumCode(code));

    /// <summary>The real lamps of a Legion 7 16IAX7, from Fixtures.</summary>
    private static List<LampSpot> Legion7Lamps() =>
        [.. File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "legion7-16iax7-lamps.txt"))
            .Where(l => !l.StartsWith('#'))
            .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Select(f => new LampSpot(int.Parse(f[0]), double.Parse(f[1], System.Globalization.CultureInfo.InvariantCulture) / 1000,
                double.Parse(f[2], System.Globalization.CultureInfo.InvariantCulture) / 1000, f[4] != "-"))];

    private sealed class Layout(int lamps, int[] accent, Dictionary<int, LightingZone> zones) : ILampLayout
    {
        public int LampCount => lamps;
        public IReadOnlyList<int> AccentIndices => accent;
        public IReadOnlyDictionary<int, LightingZone> ZoneLamps => zones;
        public IReadOnlyList<int> IndicesForKey(ushort virtualKey) => [];
    }

    private static readonly Rgb Base = new(1, 1, 1), Accent = new(2, 2, 2), Bar = new(3, 3, 3), Logo = new(4, 4, 4);

    private static LightingProfile Profile(Dictionary<LightingZone, Rgb>? zones, Rgb? accent = null) =>
        new("t", [], 0, null, Base, accent ?? Accent, [], "t.json", zones);

    [Fact]
    public void ClassifiesTheLegion7Lamps()
    {
        var zones = LightingZones.Classify(Legion7Lamps());
        int[] Of(LightingZone z) => [.. zones.Where(kv => kv.Value == z).Select(kv => kv.Key).Order()];
        Assert.Equal([0, 1, 2, 3, 4, 25, 44, 63], Of(LightingZone.Vents));
        Assert.Equal([80, 98, 109, 113, 114, 115, 116, 117, 118, 119], Of(LightingZone.LightBar));
        Assert.Equal([120], Of(LightingZone.Logo));
        Assert.False(zones.ContainsKey(100)); // Fn: no key binding, but among the keys
    }

    [Fact]
    public void OffTurnsEveryZoneLampOff()
    {
        var zones = LightingZones.Classify(Legion7Lamps());
        var unmatched = new List<string>();
        var frame = FramePlanner.Plan(Profile(null, Rgb.Black), new Layout(121, [120], zones), unmatched);
        Assert.Empty(unmatched);
        Assert.Equal(19, frame.Count(c => c == Rgb.Black));
        Assert.All(zones.Keys, i => Assert.Equal(Rgb.Black, frame[i]));
        Assert.Equal(Base, frame[100]);
    }

    [Fact]
    public void ZonesGetTheirOwnColours()
    {
        var zones = LightingZones.Classify(Legion7Lamps());
        var frame = FramePlanner.Plan(Profile(new() { [LightingZone.LightBar] = Bar, [LightingZone.Logo] = Logo }), new Layout(121, [120], zones));
        Assert.Equal(Bar, frame[80]);
        Assert.Equal(Bar, frame[116]);
        Assert.Equal(Accent, frame[0]);   // vents: no colour of their own
        Assert.Equal(Accent, frame[63]);
        Assert.Equal(Logo, frame[120]);
    }

    [Fact]
    public void UnknownZonesFallBackToTheAccent()
    {
        var unmatched = new List<string>();
        var frame = FramePlanner.Plan(Profile(new() { [LightingZone.Logo] = Logo }), new Layout(10, [8, 9], []), unmatched);
        Assert.Equal(Accent, frame[8]);
        Assert.Equal(Accent, frame[9]);
        Assert.Equal(Base, frame[0]);
        Assert.Equal(["logo"], unmatched);
    }

    [Fact]
    public void LoaderReadsZonesAndOff()
    {
        var warnings = new List<string>();
        var p = ProfileLoader.FromFile(Parse("""{ "base": "off", "accent": "#020202", "logo": "#040404", "keys": [ { "colour": "off", "keys": ["W"] } ] }"""), "x.json", warnings);
        Assert.Equal(Rgb.Black, p.Base);
        Assert.Equal(Rgb.Black, p.Groups[0].Colour);
        Assert.Equal(Logo, p.ZoneColour(LightingZone.Logo));
        Assert.Equal(Accent, p.ZoneColour(LightingZone.Vents));
    }

    [Fact]
    public void DocumentWritesOneAccentWhenTheZonesMatch()
    {
        var doc = ProfileDocument.FromFile(Parse("""{ "base": "#010101", "accent": "#020202" }"""), "x");
        Assert.Equal(Accent, doc.ColourOf(LightingZone.LightBar));
        var file = doc.ToFile();
        Assert.Equal("#020202", file.Accent);
        Assert.Null(file.LightBar);

        doc.Paint(LightingZone.Logo, Rgb.Black);
        file = doc.ToFile();
        Assert.Null(file.Accent);
        Assert.Equal("#020202", file.LightBar);
        Assert.Equal("#020202", file.Vents);
        Assert.Equal("off", file.Logo);
    }

    [Fact]
    public void ZonesThatAreTheBaseFollowIt()
    {
        var doc = new ProfileDocument { Base = Base };
        doc.Paint(LightingZone.Vents, Bar);
        doc.Paint(LightingZone.Vents, Base);
        Assert.Empty(doc.Zones);
        Assert.Null(doc.ToFile().Accent);

        doc.Paint(LightingZone.Logo, Logo);
        doc.SetBase(Logo);
        Assert.Empty(doc.Zones);
        Assert.Equal(Logo, doc.ColourOf(LightingZone.LightBar));
    }

    [Fact]
    public void LltImportKeepsZoneColours()
    {
        var json = """
            [
              { "Type": "Always", "Colors": [ { "R": 0, "G": 0, "B": 255 } ], "Keys": [ 1, 501, 502, 1001, 1002 ] },
              { "Type": "Always", "Colors": [ { "R": 255, "G": 0, "B": 0 } ], "Keys": [ 1501 ] }
            ]
            """;
        var warnings = new List<string>();
        var f = LltConverter.Convert(json, "x", [], WindowsKeyboardLayout.Us, warnings);
        Assert.Empty(warnings);
        Assert.Equal("#0000FF", f.Accent);
        Assert.Null(f.LightBar);
        Assert.Null(f.Vents);
        Assert.Equal("#FF0000", f.Logo);
    }
}

public class LayerTests
{
    private static readonly Rgb Red = new(255, 0, 0), Green = new(0, 255, 0), Blue = new(0, 0, 255);

    private static string NameOf(Rgb c) => c == Red ? "Red" : c == Green ? "Green" : c == Blue ? "Blue" : c.ToString();

    [Fact]
    public void ColouringNewKeysMakesALayerNamedForTheColour()
    {
        var doc = new ProfileDocument();
        var layer = doc.ColourKeys(["W", "A", "S", "D"], Red, NameOf);
        Assert.NotNull(layer);
        Assert.Equal("Red", layer.Name);
        Assert.Equal(["W", "A", "S", "D"], layer.Keys);
        Assert.Empty(doc.KeyColours);

        var second = doc.ColourKeys(["Q", "E"], Red, NameOf);
        Assert.Equal("Red 2", second!.Name);
    }

    [Fact]
    public void ColouringExactlyALayersKeysRecoloursIt()
    {
        var doc = new ProfileDocument();
        var movement = doc.CreateGroup("Movement", ["W", "A", "S", "D"]);
        Assert.Same(movement, doc.ColourKeys(["d", "s", "a", "w"], Blue, NameOf));
        Assert.Single(doc.Groups);
        Assert.Equal(Blue, movement.Colour);
        Assert.Equal("Movement", movement.Name);
    }

    [Fact]
    public void ALayerNamedForItsColourIsRenamedWithIt()
    {
        var doc = new ProfileDocument();
        var layer = doc.ColourKeys(["W", "A"], Red, NameOf)!;
        doc.ColourKeys(["W", "A"], Green, NameOf);
        Assert.Equal("Green", layer.Name);
        doc.RenameGroup(layer, "Movement");
        doc.ColourKeys(["W", "A"], Blue, NameOf);
        Assert.Equal("Movement", layer.Name);
    }

    [Fact]
    public void SomeOfALayersKeysMakeANewLayerOnTop()
    {
        var doc = new ProfileDocument();
        var movement = doc.CreateGroup("Movement", ["W", "A", "S", "D"]);
        movement.Colour = Red;
        var top = doc.ColourKeys(["W"], Blue, NameOf);
        Assert.Equal(["A", "S", "D"], movement.Keys);
        Assert.Equal(["W"], top!.Keys);
        Assert.Same(top, doc.Groups[^1]);
        Assert.Equal(Blue, doc.ColourOf("W"));
    }

    [Fact]
    public void LayersLeftWithNoKeysGo()
    {
        var doc = new ProfileDocument();
        doc.CreateGroup("One", ["W"]).Colour = Red;
        doc.CreateGroup("Two", ["A"]).Colour = Green;
        var both = doc.ColourKeys(["W", "A"], Blue, NameOf);
        Assert.Same(both, Assert.Single(doc.Groups));
    }

    [Fact]
    public void TheBaseColourTakesKeysOutOfTheirLayers()
    {
        var doc = new ProfileDocument { Base = Green };
        var movement = doc.CreateGroup("Movement", ["W", "A"]);
        movement.Colour = Red;
        Assert.Null(doc.ColourKeys(["W"], Green, NameOf));
        Assert.Equal(["A"], movement.Keys);
        Assert.Equal(Green, doc.ColourOf("W"));
        Assert.Single(doc.Groups);
    }

    [Fact]
    public void KeysAlreadyThatColourAreLeftAlone()
    {
        var doc = new ProfileDocument();
        var movement = doc.CreateGroup("Movement", ["W", "A", "S"]);
        movement.Colour = Red;
        var before = doc.ToJson();
        Assert.Same(movement, doc.ColourKeys(["W", "A"], Red, NameOf));
        Assert.Equal(before, doc.ToJson());
        Assert.Null(doc.ColourKeys([], Red, NameOf));
    }

    [Fact]
    public void LooseKeysBecomeLayersUnderTheNamedOnes()
    {
        var doc = new ProfileDocument();
        doc.CreateGroup("Movement", ["W", "A"]).Colour = Red;
        doc.Paint("Q", Blue);
        doc.Paint("E", Blue);
        doc.Paint("R", Red);
        var lighting = KeyboardLayout.Uk.Keys.Select(k => k.Key).OfType<string>().Select(k => doc.ColourOf(k)).ToList();

        doc.GroupLooseKeys(NameOf);
        Assert.Empty(doc.KeyColours);
        Assert.Equal(["Blue", "Red", "Movement"], doc.Groups.Select(g => g.Name));
        Assert.Equal(["Q", "E"], doc.Groups[0].Keys);
        Assert.Equal(lighting, KeyboardLayout.Uk.Keys.Select(k => k.Key).OfType<string>().Select(k => doc.ColourOf(k)));
    }

    [Fact]
    public void DeletingALayerShowsTheBaseColourAgain()
    {
        var doc = new ProfileDocument { Base = Green };
        var layer = doc.ColourKeys(["W", "A"], Red, NameOf)!;
        doc.DeleteLayer(layer);
        Assert.Empty(doc.Groups);
        Assert.Empty(doc.KeyColours);
        Assert.Equal(Green, doc.ColourOf("W"));
    }

    [Fact]
    public void SolidIsNotOfferedForNewLayers()
    {
        Assert.DoesNotContain(EffectKind.Solid, EffectKinds.ToAdd);
        Assert.Equal(EffectKinds.All.Length - 1, EffectKinds.ToAdd.Length);
    }
}

public class LockAndHideTests
{
    private static readonly Rgb Red = new(255, 0, 0), Green = new(0, 255, 0), Blue = new(0, 0, 255);

    private static string NameOf(Rgb c) => c == Red ? "Red" : c == Green ? "Green" : c == Blue ? "Blue" : c.ToString();

    private static ProfileDocument Parse(string json) => ProfileDocument.Parse(json, "x.json");

    [Fact]
    public void LocksAreSavedAndOlderFilesHaveNone()
    {
        var doc = Parse("""{ "keys": [ { "name": "Mods", "colour": "#FF0000", "keys": ["Shift"], "locked": true }, { "name": "Move", "colour": "#00FF00", "keys": ["W"] } ], "effects": [ { "type": "wave", "locked": true }, { "type": "rain" } ] }""");
        Assert.True(doc.Groups[0].Locked);
        Assert.False(doc.Groups[1].Locked);
        Assert.True(doc.Effects[0].Locked);
        Assert.Null(doc.Effects[1].Locked);

        var again = Parse(doc.ToJson());
        Assert.True(again.Groups[0].Locked);
        Assert.False(again.Groups[1].Locked);
        Assert.True(again.Effects[0].Locked);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(doc.ToJson(), "\"locked\": true") - 1);
    }

    [Fact]
    public void ColouringLeavesLockedKeysAsTheyAre()
    {
        var doc = new ProfileDocument();
        var mods = doc.CreateGroup("Mods", ["Shift", "Ctrl"]);
        mods.Colour = Red;
        mods.Locked = true;
        var layer = doc.ColourKeys(["Shift", "W"], Blue, NameOf);
        Assert.Equal(["W"], layer!.Keys);
        Assert.Equal(["LeftShift", "LeftCtrl"], mods.Keys);
        Assert.Equal(Red, doc.ColourOf("Shift"));

        Assert.Null(doc.ColourKeys(["Shift", "Ctrl"], Green, NameOf));
        Assert.Equal(Red, mods.Colour);
        Assert.Null(doc.ColourKeys(["Ctrl"], doc.Base, NameOf));
        Assert.Contains("LeftCtrl", mods.Keys);
    }

    [Fact]
    public void ANewLayerCannotTakeLockedKeys()
    {
        var doc = new ProfileDocument();
        var mods = doc.CreateGroup("Mods", ["Shift"]);
        mods.Locked = true;
        var other = doc.CreateGroup("Other", ["Shift", "W"]);
        Assert.Equal(["W"], other.Keys);
        Assert.Equal(["LeftShift"], mods.Keys);
    }

    [Fact]
    public void HiddenLayersAreLeftOutOfWhatIsShownButNotSaved()
    {
        var doc = new ProfileDocument { Base = Green };
        var move = doc.ColourKeys(["W"], Red, NameOf)!;
        doc.Effects.Add(new ProfileEffect { Type = "wave" });
        Assert.Same(doc, doc.WithoutHidden());

        move.Hidden = true;
        doc.Effects[0].Hidden = true;
        var before = doc.ToJson();
        var shown = doc.WithoutHidden();
        Assert.NotSame(doc, shown);
        Assert.Equal(Green, shown.ColourOf("W"));
        Assert.Empty(shown.Effects);
        Assert.Equal(Red, doc.ColourOf("W"));
        Assert.DoesNotContain("hidden", before, StringComparison.OrdinalIgnoreCase);
        Assert.True(doc.Clone().Groups[0].Hidden);
        Assert.True(doc.Clone().Effects[0].Hidden);
    }

    [Fact]
    public void MovingStopsAtTheEnds()
    {
        var list = new List<string> { "a", "b", "c" };
        Assert.True(ProfileDocument.Move(list, 0, 1));
        Assert.Equal(["b", "a", "c"], list);
        Assert.False(ProfileDocument.Move(list, 2, 1));
        Assert.False(ProfileDocument.Move(list, 0, -1));
        Assert.Equal(["b", "a", "c"], list);
    }
}
