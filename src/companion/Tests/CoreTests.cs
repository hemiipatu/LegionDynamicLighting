using LegionLightingProfiles.Core;

namespace LegionLightingProfiles.Tests;

public class RgbTests
{
    [Theory]
    [InlineData("#FF8000", 255, 128, 0)]
    [InlineData("ff8000", 255, 128, 0)]
    [InlineData(" 255, 128 ,0 ", 255, 128, 0)]
    public void Parses(string text, byte r, byte g, byte b) => Assert.Equal(new Rgb(r, g, b), Rgb.Parse(text));

    [Theory]
    [InlineData("")]
    [InlineData("#FFF")]
    [InlineData("256,0,0")]
    [InlineData("1,2")]
    [InlineData("#GG0000")]
    public void RejectsBadColours(string text) => Assert.False(Rgb.TryParse(text, out _));

    [Fact]
    public void FormatsAsHex() => Assert.Equal("#0A0B0C", new Rgb(10, 11, 12).ToString());
}

public class KeyNameTests
{
    [Theory]
    [InlineData("W", 0x57)]
    [InlineData("w", 0x57)]
    [InlineData("1", 0x31)]
    [InlineData("Number1", 0x31)]
    [InlineData("Space", 0x20)]
    [InlineData("Esc", 0x1B)]
    [InlineData("F12", 0x7B)]
    [InlineData("Num0", 0x60)]
    [InlineData("Oem7", 0xDE)]
    [InlineData("Quote", 0xDE)]
    [InlineData("VK:0x41", 0x41)]
    [InlineData("VK:65", 0x41)]
    public void ResolvesToVirtualKey(string name, int vk)
    {
        Assert.True(KeyNames.TryResolve(name, out var t));
        Assert.Null(t.LampIndex);
        Assert.Equal((ushort)vk, t.VirtualKeyChoices[0][0]);
    }

    [Fact]
    public void ModifiersFallBackToTheGenericKey()
    {
        Assert.True(KeyNames.TryResolve("Shift", out var t));
        Assert.Equal(new ushort[] { 0xA0 }, t.VirtualKeyChoices[0]);
        Assert.Equal(new ushort[] { 0x10 }, t.VirtualKeyChoices[1]);
    }

    [Fact]
    public void ResolvesLampIndex()
    {
        Assert.True(KeyNames.TryResolve("Lamp:12", out var t));
        Assert.Equal(12, t.LampIndex);
    }

    [Theory]
    [InlineData("Wibble")]
    [InlineData("VK:0")]
    [InlineData("VK:0x1FF")]
    [InlineData("Lamp:-1")]
    public void RejectsUnknownNames(string name) => Assert.False(KeyNames.TryResolve(name, out _));

    [Fact]
    public void EveryCanonicalNameResolvesBackToItsKey()
    {
        for (ushort vk = 1; vk < 0xFF; vk++)
        {
            var name = KeyNames.CanonicalName(vk);
            if (name is null)
                continue;
            Assert.True(KeyNames.TryResolve(name, out var t), name);
            Assert.Equal(vk, t.VirtualKeyChoices[0][0]);
        }
    }
}

public sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("llp-tests-").FullName;

    public string Write(string name, string text)
    {
        var p = System.IO.Path.Combine(Path, name);
        File.WriteAllText(p, text);
        return p;
    }

    public void Dispose() => Directory.Delete(Path, true);
}

public class ProfileLoaderTests
{
    [Fact]
    public void LoadsAProfile()
    {
        using var dir = new TempFolder();
        var path = dir.Write("wz.json", """
            {
              // comments and trailing commas are allowed
              "name": "Warzone",
              "games": ["cod.exe", "C:\\Games\\Other.EXE"],
              "priority": 2,
              "brightness": 0.5,
              "base": "#100000",
              "accent": "255,0,0",
              "keys": [ { "colour": "#FFFFFF", "keys": ["W", "A", "S", "D", "Nope"] }, ],
            }
            """);
        var warnings = new List<string>();
        var p = ProfileLoader.Load(path, warnings);

        Assert.Equal("Warzone", p.Name);
        Assert.Equal(new[] { "cod", "other" }, p.Games);
        Assert.Equal(2, p.Priority);
        Assert.Equal(0.5, p.Brightness);
        Assert.Equal(new Rgb(16, 0, 0), p.Base);
        Assert.Equal(new Rgb(255, 0, 0), p.Accent);
        Assert.Equal(new[] { "W", "A", "S", "D" }, p.Groups[0].Names);
        Assert.Contains(warnings, w => w.Contains("'Nope'"));
        Assert.False(p.IsIdleLayout);
    }

    [Fact]
    public void NameDefaultsToTheFileName()
    {
        using var dir = new TempFolder();
        var p = ProfileLoader.Load(dir.Write("idle.json", "{}"), []);
        Assert.Equal("idle", p.Name);
        Assert.True(p.IsIdleLayout);
        Assert.Equal(Rgb.Black, p.Base);
    }

    [Theory]
    [InlineData("""{ "base": "red" }""", "base")]
    [InlineData("""{ "brightness": 1.5 }""", "brightness")]
    [InlineData("""{ "keys": [ { "keys": ["W"] } ] }""", "keys[0].colour")]
    [InlineData("""{ "name": """, "not valid JSON")]
    public void RejectsBadFiles(string json, string expected)
    {
        using var dir = new TempFolder();
        var path = dir.Write("bad.json", json);
        var e = Assert.Throws<ProfileException>(() => ProfileLoader.Load(path, []));
        Assert.Contains(expected, e.Message);
    }

    [Fact]
    public void FolderLoadKeepsGoodFilesAndReportsBadOnes()
    {
        using var dir = new TempFolder();
        dir.Write("a.json", """{ "games": ["a.exe"] }""");
        dir.Write("b.json", """{ "base": "nope" }""");
        dir.Write("c.json", "{}");
        dir.Write("d.json", "{}");
        dir.Write("notes.txt", "ignored");

        var problems = new List<string>();
        var profiles = ProfileLoader.LoadFolder(dir.Path, problems);

        Assert.Equal(new[] { "a", "c", "d" }, profiles.Select(p => p.Name));
        Assert.Contains(problems, p => p.Contains("b.json"));
        Assert.Contains(problems, p => p.Contains("using c.json as the idle layout"));
    }

    [Fact]
    public void MissingFolderLoadsNothing() =>
        Assert.Empty(ProfileLoader.LoadFolder(System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString()), []));
}

public class ProfileSelectorTests
{
    private static LightingProfile P(string name, int priority, params string[] games) =>
        new(name, games.Select(LightingProfile.NormaliseGame).ToList(), priority, null, Rgb.Black, null, [], name + ".json");

    private readonly List<LightingProfile> _profiles =
    [
        P("idle", 0),
        P("warzone", 0, "cod.exe"),
        P("apex", 0, "r5apex.exe"),
        P("fortnite", 5, "FortniteClient-Win64-Shipping.exe"),
    ];

    [Fact]
    public void UsesTheIdleLayoutWhenNoGameIsInFocus() =>
        Assert.Equal("idle", new ProfileSelector().Select(_profiles, "explorer")?.Name);

    [Fact]
    public void UsesTheIdleLayoutWhenNothingIsInFocus()
    {
        Assert.Equal("idle", new ProfileSelector().Select(_profiles, null)?.Name);
        Assert.Equal("idle", new ProfileSelector().Select(_profiles, "")?.Name);
    }

    [Fact]
    public void NoIdleLayoutMeansNoProfile() =>
        Assert.Null(new ProfileSelector().Select(_profiles.Skip(1).ToList(), "explorer"));

    [Fact]
    public void MatchesProcessNamesWithoutCaseOrExtension() =>
        Assert.Equal("warzone", new ProfileSelector().Select(_profiles, "COD")?.Name);

    [Fact]
    public void FollowsTheFocusBetweenGamesAndOtherWindows()
    {
        var s = new ProfileSelector();
        Assert.Equal("apex", s.Select(_profiles, "r5apex")?.Name);
        Assert.Equal("idle", s.Select(_profiles, "discord")?.Name);
        Assert.Equal("warzone", s.Select(_profiles, "cod")?.Name);
        Assert.Equal("apex", s.Select(_profiles, "r5apex")?.Name);
    }

    [Fact]
    public void HigherPriorityWinsForTheSameGame()
    {
        List<LightingProfile> profiles = [P("idle", 0), P("first", 0, "cod.exe"), P("second", 3, "cod.exe")];
        Assert.Equal("second", new ProfileSelector().Select(profiles, "cod")?.Name);
    }

    [Fact]
    public void FileOrderBreaksATieForTheSameGame()
    {
        List<LightingProfile> profiles = [P("idle", 0), P("first", 0, "cod.exe"), P("second", 0, "cod.exe")];
        Assert.Equal("first", new ProfileSelector().Select(profiles, "cod")?.Name);
    }
}

public class FramePlannerTests
{
    private sealed class FakeLayout : ILampLayout
    {
        public Dictionary<ushort, int[]> Keys { get; } = new();
        public int LampCount { get; init; } = 10;
        public IReadOnlyList<int> AccentIndices { get; init; } = [8, 9];
        public IReadOnlyDictionary<int, LightingZone> ZoneLamps { get; init; } = new Dictionary<int, LightingZone>();
        public IReadOnlyList<int> IndicesForKey(ushort vk) => Keys.GetValueOrDefault(vk) ?? [];
    }

    private static readonly Rgb White = new(255, 255, 255);
    private static readonly Rgb Red = new(255, 0, 0);
    private static readonly Rgb Dim = new(10, 0, 0);

    private static LightingProfile Profile(Rgb? accent, params (Rgb Colour, string[] Keys)[] groups) =>
        new("t", ["t"], 0, null, Dim, accent,
            groups.Select(g => new KeyGroup(g.Colour, g.Keys, g.Keys.Select(k =>
            {
                Assert.True(KeyNames.TryResolve(k, out var t));
                return t;
            }).ToList())).ToList(), "t.json");

    [Fact]
    public void FillsBaseAccentThenGroupsInOrder()
    {
        var layout = new FakeLayout { Keys = { [0x57] = [1], [0x41] = [2], [0x20] = [3] } };
        var unmatched = new List<string>();
        var frame = FramePlanner.Plan(Profile(Red, (White, ["W", "A", "Space"]), (Red, ["Space", "Q"])), layout, unmatched);

        Assert.Equal(Dim, frame[0]);
        Assert.Equal(White, frame[1]);
        Assert.Equal(White, frame[2]);
        Assert.Equal(Red, frame[3]);   // the later group wins
        Assert.Equal(Red, frame[8]);   // accent
        Assert.Equal(new[] { "Q" }, unmatched);
    }

    [Fact]
    public void NoAccentLeavesAccentLampsAtBase()
    {
        var frame = FramePlanner.Plan(Profile(null), new FakeLayout());
        Assert.All(frame, c => Assert.Equal(Dim, c));
    }

    [Fact]
    public void ModifierUsesTheGenericKeyOnlyWhenTheSideKeyHasNoLamp()
    {
        var generic = new FakeLayout { Keys = { [0x10] = [4, 5] } };
        Assert.Equal(new[] { 4, 5 }, FramePlanner.Resolve(Target("Shift"), generic));

        var both = new FakeLayout { Keys = { [0xA0] = [4], [0x10] = [4, 5] } };
        Assert.Equal(new[] { 4 }, FramePlanner.Resolve(Target("Shift"), both));
    }

    [Fact]
    public void LampIndexOutsideTheDeviceMatchesNothing()
    {
        Assert.Equal(new[] { 7 }, FramePlanner.Resolve(Target("Lamp:7"), new FakeLayout()));
        Assert.Empty(FramePlanner.Resolve(Target("Lamp:10"), new FakeLayout()));
    }

    [Fact]
    public void IgnoresOutOfRangeIndicesFromWindows()
    {
        var layout = new FakeLayout { Keys = { [0x57] = [1, 99] } };
        Assert.Equal(new[] { 1 }, FramePlanner.Resolve(Target("W"), layout));
    }

    private static KeyTarget Target(string name)
    {
        Assert.True(KeyNames.TryResolve(name, out var t));
        return t;
    }
}

public class LltConverterTests
{
    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static Dictionary<string, string> ColourByKey(ProfileFile f) =>
        f.Keys!.SelectMany(g => g.Keys!.Select(k => (k, g.Colour!))).ToDictionary(x => x.k, x => x.Item2);

    [Fact]
    public void ConvertsTheWarzoneExport()
    {
        var warnings = new List<string>();
        var f = LltConverter.Convert(Fixture("llt-warzone.json"), "Warzone", ["cod.exe"], WindowsKeyboardLayout.Auto, warnings);

        Assert.Empty(warnings);
        Assert.Equal("#280C00", f.Base);
        Assert.Equal("#FF3C00", f.Accent);
        var keys = ColourByKey(f);
        foreach (var k in new[] { "W", "A", "S", "D" })
            Assert.Equal("#FFFFFF", keys[k]);
        foreach (var k in new[] { "LeftShift", "LeftCtrl", "LeftAlt", "Space", "C" })
            Assert.Equal("#FFAA00", keys[k]);
        foreach (var k in new[] { "Q", "E", "R", "F", "G", "V", "X", "Z", "B", "T" })
            Assert.Equal("#FF0000", keys[k]);
        foreach (var k in new[] { "1", "2", "3", "4", "5" })
            Assert.Equal("#00FF3C", keys[k]);
        foreach (var k in new[] { "Escape", "Tab", "M", "CapsLock" })
            Assert.Equal("#00AAFF", keys[k]);
        Assert.False(keys.ContainsKey("6")); // base-coloured keys are not listed
    }

    [Fact]
    public void ConvertedProfileLoadsWithoutWarnings()
    {
        var f = LltConverter.Convert(Fixture("llt-warzone.json"), "Warzone", ["cod.exe"], WindowsKeyboardLayout.Auto, []);
        var warnings = new List<string>();
        var p = ProfileLoader.FromFile(f, "warzone.json", warnings);
        Assert.Empty(warnings);
        Assert.Equal(new[] { "cod" }, p.Games);
    }

    [Theory]
    [InlineData(WindowsKeyboardLayout.Uk, "Oem8", "Oem5")]   // ` and \ on a UK layout
    [InlineData(WindowsKeyboardLayout.Us, "Oem3", "Oem102")]
    public void IsoPunctuationFollowsTheWindowsLayout(WindowsKeyboardLayout layout, string backtick, string backslash)
    {
        // 0x16 is the key left of 1; 0x4E is \| beside Left Shift on ISO; 0xA8 marks an ISO keyboard.
        const string json = """
            [ { "Type": "Always", "Colors": [ { "R": 0, "G": 0, "B": 0 } ], "Keys": [ 1, 2, 3, 168 ] },
              { "Type": "Always", "Colors": [ { "R": 255, "G": 0, "B": 0 } ], "Keys": [ 22 ] },
              { "Type": "Always", "Colors": [ { "R": 0, "G": 255, "B": 0 } ], "Keys": [ 78 ] } ]
            """;
        var keys = ColourByKey(LltConverter.Convert(json, "t", [], layout, []));
        Assert.Equal("#FF0000", keys[backtick]);
        Assert.Equal("#00FF00", keys[backslash]);
    }

    [Fact]
    public void ReportsEffectsItCannotShow()
    {
        const string json = """
            [ { "Type": "Glitter", "Colors": [], "Keys": [ 67 ] },
              { "Type": "Sparkle", "Colors": [ { "R": 1, "G": 2, "B": 3 } ], "Keys": [ 67 ] },
              { "Type": "AudioBounce", "Colors": [], "Keys": [] },
              { "Type": "Always", "Colors": [ { "R": 9, "G": 9, "B": 9 } ], "Keys": [ 128, 21 ] } ]
            """;
        var warnings = new List<string>();
        var f = LltConverter.Convert(json, "t", [], WindowsKeyboardLayout.Us, warnings);

        Assert.Contains(warnings, w => w.Contains("Sparkle") && w.Contains("steady #010203"));
        Assert.Contains(warnings, w => w.Contains("Glitter") && w.Contains("skipped"));
        Assert.Contains(warnings, w => w.Contains("AudioBounce"));
        Assert.Contains(warnings, w => w.Contains("0x15"));
        Assert.DoesNotContain(warnings, w => w.Contains("0x80")); // Fn is skipped quietly
        Assert.Equal("#010203", f.Base);
    }

    private static List<ProfileEffect> Effects(string json, List<string>? warnings = null)
    {
        var f = LltConverter.Convert(json, "t", [], WindowsKeyboardLayout.Us, warnings ?? []);
        ProfileLoader.FromFile(f, "t.json", []); // the app accepts it
        return f.Effects ?? [];
    }

    [Theory]
    [InlineData("\"RainbowWave\"", "wave", false)]
    [InlineData("2", "wave", false)]
    [InlineData("\"ColorWave\"", "wave", true)]
    [InlineData("\"ColorChange\"", "colourCycle", true)]
    [InlineData("\"Smooth\"", "colourCycle", true)]
    [InlineData("\"ColorPulse\"", "breathing", true)]
    [InlineData("\"Rain\"", "rain", true)]
    [InlineData("\"Ripple\"", "ripple", true)]
    [InlineData("\"Type\"", "reactive", true)]
    public void KeepsAnimatedEffects(string type, string expected, bool hasColours)
    {
        var warnings = new List<string>();
        var e = Assert.Single(Effects($$"""[ { "Type": {{type}}, "Speed": "Speed3", "Colors": [ { "R": 1, "G": 2, "B": 3 }, { "R": 255, "G": 0, "B": 0 } ], "Keys": [ 1, 67, 1501 ] } ]""", warnings));
        Assert.Empty(warnings);
        Assert.Equal(expected, e.Type);
        Assert.Equal(2, e.Speed);
        Assert.Equal(hasColours ? ["#010203", "#FF0000"] : null, e.Colours);
        Assert.Equal(2, e.Keys!.Count);
        Assert.Equal(["logo"], e.Zones!);
    }

    [Theory]
    [InlineData("\"BottomToTop\"", "up")]
    [InlineData("\"TopToBottom\"", "down")]
    [InlineData("\"LeftToRight\"", "right")]
    [InlineData("4", "left")]
    public void WavesKeepTheirDirection(string direction, string expected) =>
        Assert.Equal(expected, Assert.Single(Effects($$"""[ { "Type": "RainbowWave", "Speed": 1, "Direction": {{direction}}, "Colors": [], "Keys": [ 67 ] } ]""")).Direction);

    [Fact]
    public void AWaveOfOneColourStillMoves() =>
        Assert.Equal(["#0000FF", "#000000"], Assert.Single(Effects("""[ { "Type": "ColorWave", "Colors": [ { "R": 0, "G": 0, "B": 255 } ], "Keys": [ 67 ] } ]""")).Colours!);

    [Fact]
    public void ATurningRainbowBecomesAWaveWithAWarning()
    {
        var warnings = new List<string>();
        var e = Assert.Single(Effects("""[ { "Type": "RainbowScrew", "ClockwiseDirection": "CounterClockwise", "Colors": [], "Keys": [ 67 ] } ]""", warnings));
        Assert.Equal(("wave", "left"), (e.Type, e.Direction));
        Assert.Contains("RainbowScrew", Assert.Single(warnings));
    }

    [Fact]
    public void ALaterEffectTakesItsKeysFromAnEarlierOne()
    {
        var effects = Effects("""
            [ { "Type": "Rain", "Colors": [ { "R": 0, "G": 0, "B": 255 } ], "Keys": [ 1 ] },
              { "Type": "RainbowWave", "Colors": [], "Keys": [ 1, 2, 3 ] },
              { "Type": "Always", "Colors": [ { "R": 255, "G": 0, "B": 0 } ], "Keys": [ 2 ] } ]
            """);
        var wave = Assert.Single(effects); // nothing is left of the rain
        Assert.Equal(["Escape", "F2"], wave.Keys!);
    }

    [Fact]
    public void RainFallsOnDarkKeys()
    {
        var f = LltConverter.Convert("""
            [ { "Type": "Always", "Colors": [ { "R": 255, "G": 0, "B": 0 } ], "Keys": [ 1, 2, 3 ] },
              { "Type": "Rain", "Colors": [ { "R": 0, "G": 0, "B": 255 } ], "Keys": [ 3 ] } ]
            """, "t", [], WindowsKeyboardLayout.Us, []);
        Assert.Equal("#FF0000", f.Base);
        Assert.Equal("#000000", ColourByKey(f)["F2"]);
    }

    [Fact]
    public void AnEffectOnEveryLampCoversTheWholeKeyboard()
    {
        // The keys and zones of a real keyboard, all with one effect.
        using var export = System.Text.Json.JsonDocument.Parse(Fixture("llt-warzone.json"));
        var keys = string.Join(",", export.RootElement.EnumerateArray().SelectMany(e => e.GetProperty("Keys").EnumerateArray()).Select(k => k.GetInt32()).Distinct());
        var f = LltConverter.Convert($$"""[ { "Type": "RainbowWave", "Colors": [], "Keys": [ {{keys}} ] } ]""", "t", [], WindowsKeyboardLayout.Auto, []);
        var e = Assert.Single(f.Effects!);
        Assert.Null(e.Keys);
        Assert.Null(e.Zones);
    }

    [Theory]
    [InlineData("""{ "a": 1 }""")]
    [InlineData("[ 1, 2 ]")]
    [InlineData("""[ { "Type": "Always", "Colors": [ 5 ], "Keys": [ 67 ] } ]""")]
    [InlineData("""[ { "Type": "Always", "Colors": [ { "R": 1, "G": 2, "B": 3 } ], "Keys": [ "W" ] } ]""")]
    [InlineData("not JSON")]
    [InlineData("")]
    public void RejectsFilesThatAreNotLltExports(string text) =>
        Assert.Throws<ProfileException>(() => LltConverter.Convert(text, "t", [], WindowsKeyboardLayout.Us, []));

    [Theory]
    [InlineData("[]")]
    [InlineData("""[ { "Type": "AudioBounce", "Colors": [], "Keys": [] } ]""")]
    [InlineData("""[ { "Type": "Always", "Colors": [], "Keys": [ 67 ] } ]""")]
    public void RejectsExportsWithNothingToShow(string text) =>
        Assert.Throws<ProfileException>(() => LltConverter.Convert(text, "t", [], WindowsKeyboardLayout.Us, []));
}

public class ImportCommandTests
{
    private static string Fixture => Path.Combine(AppContext.BaseDirectory, "Fixtures", "llt-warzone.json");

    private static (int Code, string Out, string Err) Run(string folder, params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = ImportCommand.RunSafely(args, folder, o, e);
        return (code, o.ToString(), e.ToString());
    }

    [Fact]
    public void WritesAProfileIntoTheProfilesFolder()
    {
        using var dir = new TempFolder();
        var (code, output, _) = Run(dir.Path, Fixture, "--game", "cod.exe", "--name", "Call of Duty: Warzone");

        Assert.Equal(0, code);
        var path = Path.Combine(dir.Path, "llt-warzone.json");
        Assert.Contains(path, output);
        var p = ProfileLoader.Load(path, []);
        Assert.Equal("Call of Duty: Warzone", p.Name);
        Assert.Equal(new[] { "cod" }, p.Games);
        Assert.DoesNotContain("\r", File.ReadAllText(path));
    }

    [Fact]
    public void RefusesToOverwriteWithoutForce()
    {
        using var dir = new TempFolder();
        Assert.Equal(0, Run(dir.Path, Fixture, "--game", "cod.exe").Code);
        var again = Run(dir.Path, Fixture, "--game", "cod.exe");
        Assert.Equal(2, again.Code);
        Assert.Contains("--force", again.Err);
        Assert.Equal(0, Run(dir.Path, Fixture, "--game", "cod.exe", "--force").Code);
    }

    [Theory]
    [InlineData("--game", "cod.exe")]          // no input
    [InlineData("in.json")]                     // no game
    [InlineData("in.json", "--game")]           // missing value
    [InlineData("in.json", "--game", "a", "--layout", "fr")]
    [InlineData("in.json", "--game", "a", "--wat")]
    public void RejectsBadArguments(params string[] args)
    {
        using var dir = new TempFolder();
        var r = Run(dir.Path, args);
        Assert.Equal(2, r.Code);
        Assert.Contains("Usage:", r.Err);
    }
}

public class ExampleProfilesTests
{
    [Fact]
    public void EveryExampleLoadsCleanlyAndHasNoGame()
    {
        Assert.Equal(ExampleProfiles.Idle, ExampleProfiles.Files[0]);
        Assert.True(ExampleProfiles.Files.Count > 1);
        using var dir = new TempFolder();
        foreach (var file in ExampleProfiles.Files)
        {
            var warnings = new List<string>();
            var profile = ProfileLoader.Load(dir.Write(file, ExampleProfiles.Read(file)), warnings);
            Assert.Empty(warnings);
            Assert.True(profile.IsIdleLayout);
        }
    }

    [Fact]
    public void ANewFolderGetsOnlyTheIdleLayout()
    {
        using var dir = new TempFolder();
        var folder = Path.Combine(dir.Path, "profiles");
        Assert.True(ExampleProfiles.CreateFolder(folder));
        Assert.Equal([ExampleProfiles.Idle], Directory.GetFiles(folder).Select(Path.GetFileName));
    }

    [Fact]
    public void AnExistingFolderIsLeftAlone()
    {
        using var dir = new TempFolder(); // empty, as if the examples had been deleted
        Assert.False(ExampleProfiles.CreateFolder(dir.Path));
        Assert.Empty(Directory.GetFiles(dir.Path));
    }
}

public class DriverNoticeTests
{
    [Fact]
    public void ANotInstalledDriverPointsToTheInstallSteps()
    {
        var notice = DriverNotice.For(new DriverStatus(DriverState.NotInstalled));
        Assert.Contains("not installed", notice.Message);
        Assert.Equal(NoticeHelp.Install, notice.Help);
        Assert.EndsWith("INSTALLATION_GUIDE.md#-installation", notice.HelpTarget);
    }

    [Theory]
    [InlineData(10, "code 10", NoticeHelp.NotRunning)]
    [InlineData(22, "turned off", NoticeHelp.NotRunning)]
    [InlineData(28, "code 28", NoticeHelp.Install)]
    [InlineData(52, "code 52", NoticeHelp.NotRunning)]
    public void AProblemCodeIsExplained(int code, string expected, NoticeHelp help)
    {
        var notice = DriverNotice.For(new DriverStatus(DriverState.Problem, code));
        Assert.Contains(expected, notice.Menu);
        Assert.Equal(help, notice.Help);
    }

    [Fact]
    public void ARunningDriverWithNoKeyboardPointsToDynamicLighting()
    {
        var notice = DriverNotice.For(new DriverStatus(DriverState.Running));
        Assert.Equal("ms-settings:personalization-lighting", notice.HelpTarget);
    }

    [Fact]
    public void EveryStateHasItsOwnMessage()
    {
        var notices = new[]
        {
            DriverNotice.For(new DriverStatus(DriverState.NotInstalled)),
            DriverNotice.For(new DriverStatus(DriverState.Missing)),
            DriverNotice.For(new DriverStatus(DriverState.Problem, 10)),
            DriverNotice.For(new DriverStatus(DriverState.Running)),
        };
        Assert.Equal(notices.Length, notices.Select(n => n.Message).Distinct().Count());
        Assert.All(notices, n => Assert.True(n.Menu.Length < 64, n.Menu)); // fits the tray menu
    }
}

public class DriverNoticeExplanationTests
{
    [Theory]
    [InlineData(DriverState.NotInstalled, 0, "The LegionDynamicLighting driver is not installed, so there is no keyboard to light. Install the driver first.")]
    [InlineData(DriverState.Problem, 52, "Windows does not trust the LegionDynamicLighting driver's signature (code 52). Run its uninstaller and then its installer again.")]
    [InlineData(DriverState.Problem, 10, "The LegionDynamicLighting driver is installed but not running (code 10).")]
    [InlineData(DriverState.Problem, 22, "Legion Spectrum Keyboard (LampArray) is turned off in Device Manager. Turn it on again under Human Interface Devices.")]
    [InlineData(DriverState.Running, 0, "The LegionDynamicLighting driver is running, but Dynamic Lighting does not list the keyboard. Check that Dynamic Lighting is on.")]
    public void ThePanelTextLeavesOutClickHere(DriverState state, int code, string expected) =>
        Assert.Equal(expected, DriverNotice.For(new DriverStatus(state, code)).Explanation);
}
