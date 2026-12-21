using System.Globalization;
using LegionLightingProfiles.Core;

namespace LegionLightingProfiles.Tests;

/// <summary>
/// Runs the app over every keyboard in tests/keyboards: the report its owner sent (.txt) and the lamps the driver
/// makes from it (.lamps, which make -C tests checks against the driver's own code).
/// </summary>
public class KeyboardReportTests
{
    private sealed record Lamp(ushort Code, LampSpot Spot, byte Usage);

    private static string Folder => Path.Combine(AppContext.BaseDirectory, "Keyboards");

    public static TheoryData<string> Keyboards => [.. Directory.GetFiles(Folder, "*.txt").Select(f => Path.GetFileNameWithoutExtension(f)).Order()];

    private static SpectrumKeyMap KeyMap(string keyboard) => KeyboardReport.ParseKeyMap(File.ReadAllText(Path.Combine(Folder, keyboard + ".txt")));

    private static List<Lamp> Lamps(string keyboard) =>
        [.. File.ReadAllLines(Path.Combine(Folder, keyboard + ".lamps")).Where(l => !l.StartsWith('#')).Select(l => l.Split(' ')).Select(f =>
        {
            var usage = byte.Parse(f[4], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            double Metres(string um) => int.Parse(um, CultureInfo.InvariantCulture) / 1e6;
            return new Lamp(ushort.Parse(f[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                new LampSpot(int.Parse(f[0], CultureInfo.InvariantCulture), Metres(f[2]), Metres(f[3]), usage != 0), usage);
        })];

    [Theory, MemberData(nameof(Keyboards))]
    public void NumbersLampsAsTheDriverDoes(string keyboard) =>
        Assert.Equal(Lamps(keyboard).Select(l => l.Code), KeyMap(keyboard).LampCodes());

    /// <summary>The app only has positions from Windows; the codes say which lamps really are the light bar, vents and logo.</summary>
    [Theory, MemberData(nameof(Keyboards))]
    public void FindsTheZonesFromPositions(string keyboard)
    {
        var lamps = Lamps(keyboard);
        var expected = lamps.Where(l => LightingZones.ForSpectrumCode(l.Code) is not null).ToDictionary(l => l.Spot.Index, l => LightingZones.ForSpectrumCode(l.Code)!.Value);
        var found = LightingZones.Classify([.. lamps.Select(l => l.Spot)]);
        Assert.Equal(expected.OrderBy(z => z.Key), found.OrderBy(z => z.Key));
    }

    [Theory, MemberData(nameof(Keyboards))]
    public void KnowsTheSameKeysAsTheDriver(string keyboard)
    {
        var map = KeyMap(keyboard);
        // Known gap: the app has no Japanese layout, so it names these keys as on a UK keyboard.
        ushort[] japanese = map.LampCodes().Contains((ushort)0xAA) ? [0x4C, 0x4D, 0x4E, 0x60, 0xA8, 0xA9, 0xAA, 0xAB] : [];
        Assert.All(Lamps(keyboard).Where(l => l.Code < SpectrumProtocol.FirstZoneCode && !japanese.Contains(l.Code)), l => Assert.Equal(l.Usage, LltConverter.UsageFor(l.Code, map.IsIso)));
    }

    /// <summary>Every example profile makes effects that fit in one of the keyboard's own profiles.</summary>
    [Theory, MemberData(nameof(Keyboards))]
    public void ExampleProfilesFitInTheKeyboard(string keyboard)
    {
        var map = KeyMap(keyboard);
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Examples"), "*.json"))
        {
            var effects = KeyboardLayoutPlanner.Effects(ProfileLoader.Load(file, []), map, WindowsKeyboardLayout.Auto);
            Assert.Equal(SpectrumProtocol.ReportLength, SpectrumProtocol.SetEffectsRequest(1, effects).Length);
        }
    }

    [Fact]
    public void ReportsRoundTrip()
    {
        var map = KeyMap("legion7-16iax7-uk");
        var report = new KeyboardReport("Legion 7 16IAX7 (82TD)", [new LightingCollection(0xC978, 0x1600, 0xFF89, 7, 960)], ["07D1010000000000"], map, null);
        var text = report.ToText();
        Assert.True(KeyboardReport.ParseKeyMap(text).SameAs(map));
        Assert.Contains("\nhid: 048D:C978 version 1600 usage FF89:0007 feature 960\n", text);
        Assert.Equal("121 lights: 102 keys, light bar 10, vents 8, logo 1. Unknown codes: none", report.Summary());
    }

    [Fact]
    public void ReportsNameUnknownCodes()
    {
        var report = new KeyboardReport("x", [], [], new SpectrumKeyMap([[0x01, 0x80, 0xF0, 0x700]], [0, 0, 0, 0]), null);
        Assert.Equal([0xF0, 0x700], report.UnknownCodes().Select(c => (int)c));
        Assert.EndsWith("Unknown codes: 0F0 700", report.Summary());
    }

    [Fact]
    public void ReportsWithoutAKeyMapSayWhy()
    {
        var text = new KeyboardReport("x", [], [], null, "No keyboard answered").ToText();
        Assert.Contains("\nproblem: No keyboard answered\n", text);
        Assert.Throws<FormatException>(() => KeyboardReport.ParseKeyMap(text));
    }

    [Theory]
    [InlineData("row: 001 002\n")]
    [InlineData("row: 001 002\nextra: 000\n")]
    [InlineData("row: 001 zzz\nextra: 000 000\n")]
    public void RefusesBrokenKeyMaps(string text) => Assert.Throws<FormatException>(() => KeyboardReport.ParseKeyMap(text));
}
