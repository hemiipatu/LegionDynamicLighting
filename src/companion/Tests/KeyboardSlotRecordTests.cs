using LegionLightingProfiles.Core;

namespace LegionLightingProfiles.Tests;

public class KeyboardSlotRecordTests
{
    private static readonly Rgb Red = new(255, 0, 0), White = new(255, 255, 255);

    [Fact]
    public void NamesEachLampTheWayProfilesDo()
    {
        var record = KeyboardSlotRecord.From(2, "Shooter",
            [SpectrumEffect.Static(White, [0x43, 0x6D]), SpectrumEffect.Static(Red, [0xA8, 0x1F5, 0x5DD])], iso: true, ukLayout: true);
        Assert.Equal(2, record.Slot);
        Assert.Equal("Shooter", record.Name);
        Assert.Null(record.Restored);
        Assert.Equal("#FFFFFF", record.Colours!["W"]);
        Assert.Equal("#FFFFFF", record.Colours["A"]);
        Assert.Equal("#FF0000", record.Colours[KeyNames.CanonicalName(0xDE)!]); // #~ on the UK layout
        Assert.Equal("#FF0000", record.Colours["lightBar"]);
        Assert.Equal("#FF0000", record.Colours["logo"]);
    }

    [Fact]
    public void DrawsAsAProfileWithEverythingElseOff()
    {
        var doc = KeyboardSlotRecord.From(1, "Shooter", [SpectrumEffect.Static(White, [0x43]), SpectrumEffect.Static(Red, [0x3E9])], iso: false, ukLayout: false).ToDocument()!;
        Assert.Equal(White, doc.ColourOf("W"));
        Assert.Equal(Rgb.Black, doc.ColourOf("A"));
        Assert.Equal(Red, doc.ColourOf(LightingZone.Vents));
        Assert.Equal(Rgb.Black, doc.ColourOf(LightingZone.Logo));
    }

    [Fact]
    public void EffectsWithNoMatchHereHaveNoPicture()
    {
        var record = KeyboardSlotRecord.From(3, "Backup", [SpectrumEffect.AuroraSync()], iso: false, ukLayout: false, restored: true);
        Assert.True(record.Restored);
        Assert.Null(record.Colours);
        Assert.Null(record.ToDocument());
    }

    [Fact]
    public void MovingEffectsAreDrawnOverTheKeysTheyCover()
    {
        var doc = KeyboardSlotRecord.From(3, "Waves",
            [SpectrumEffect.Static(White, [0x6D]), new(5, 3, 0, 3, 2, [Red, White], [0x43, 0x1F5, 0x1F6]), new(4, 2, 0, 0, 1, [], [0x65])], iso: false, ukLayout: false).ToDocument()!;
        Assert.Equal(White, doc.ColourOf("A"));
        var (wave, all) = (doc.Effects[0], doc.Effects[1]);
        Assert.Equal(("wave", 2, "left"), (wave.Type, wave.Speed, wave.Direction));
        Assert.Equal(["#FF0000", "#FFFFFF"], wave.Colours!);
        Assert.Equal(["W"], wave.Keys!);
        Assert.Equal(["lightBar"], wave.Zones!);
        Assert.Equal("breathing", all.Type);
        Assert.Null(all.Keys);
    }

    [Fact]
    public void KeepsOneRecordPerSlotInAFile()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            Assert.Empty(KeyboardSlotRecords.Load(folder).Slots);
            KeyboardSlotRecords.Note(folder, KeyboardSlotRecord.From(4, "Racing", [SpectrumEffect.Static(Red, [0x43])], false, false));
            KeyboardSlotRecords.Note(folder, KeyboardSlotRecord.From(1, "Shooter", [SpectrumEffect.Static(White, [0x43])], false, false));
            KeyboardSlotRecords.Note(folder, KeyboardSlotRecord.From(4, "Space", [SpectrumEffect.Static(White, [0x43])], false, false));
            var records = KeyboardSlotRecords.Load(folder);
            Assert.Equal([1, 4], records.Slots.Select(r => r.Slot));
            Assert.Equal("Space", records.For(4)!.Name);
            Assert.Null(records.For(2));
            Assert.DoesNotContain("restored", File.ReadAllText(Path.Combine(folder, KeyboardSlotRecords.FileName)));

            File.WriteAllText(Path.Combine(folder, KeyboardSlotRecords.FileName), "not json");
            Assert.Empty(KeyboardSlotRecords.Load(folder).Slots);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
