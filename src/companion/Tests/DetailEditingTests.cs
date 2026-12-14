using LegionLightingProfiles.Core;
using Xunit;

namespace LegionLightingProfiles.Tests;

public class DetailEditingTests
{
    private static readonly Rgb Red = new(255, 0, 0);

    private static LightingProfile Load(ProfileDocument doc) => doc.ToLightingProfile("test.json");

    [Theory]
    [InlineData("cod.exe", "cod.exe")]
    [InlineData("cod", "cod.exe")]
    [InlineData(@" ""C:\Games\My Game\Game.exe"" ", "Game.exe")]
    public void AddsAGameByItsProgramName(string typed, string saved)
    {
        var doc = new ProfileDocument();
        Assert.True(doc.AddGame(typed));
        Assert.Equal([saved], doc.Games);
        Assert.False(doc.AddGame(saved.ToUpperInvariant())); // already there
        Assert.Single(doc.Games);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(".exe")]
    [InlineData(@"C:\Games\")]
    public void DoesNotAddABlankGame(string typed)
    {
        var doc = new ProfileDocument();
        Assert.False(doc.AddGame(typed));
        Assert.Empty(doc.Games);
    }

    [Fact]
    public void RenamingKeepsAGroupsOwnNameAndAvoidsOthers()
    {
        var doc = new ProfileDocument();
        var a = doc.CreateGroup("Movement", ["W"]);
        var b = doc.CreateGroup("Weapons", ["1"]);
        doc.RenameGroup(a, " Movement ");
        Assert.Equal("Movement", a.Name);
        doc.RenameGroup(b, "movement");
        Assert.Equal("movement 2", b.Name);
    }

    [Fact]
    public void NamesNewProfilesAndTheirFilesApart()
    {
        Assert.Equal("New profile", ProfileDocument.UniqueName(["Warzone"], "New profile"));
        Assert.Equal("New profile 3", ProfileDocument.UniqueName(["new profile", "New profile 2"], "New profile"));

        var folder = Directory.CreateTempSubdirectory("profiles-").FullName;
        try
        {
            Assert.Equal("call-of-duty-warzone.json", Path.GetFileName(ProfileDocument.NewFileName(folder, "Call of Duty: Warzone")));
            File.WriteAllText(Path.Combine(folder, "warzone.json"), "{}");
            Assert.Equal("warzone-2.json", Path.GetFileName(ProfileDocument.NewFileName(folder, "Warzone")));
            Assert.Equal("profile.json", Path.GetFileName(ProfileDocument.NewFileName(folder, "..\\:/")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void ChangingTypeAlwaysLeavesAnEffectThatLoads(EffectKind from, EffectKind to)
    {
        var effect = new ProfileEffect();
        effect.SetKind(from, Red);
        effect.Direction = EffectKinds.HasDirection(from) ? "left" : null;
        effect.SetSpeed(3);
        effect.SetSize(1.2);
        effect.SetKind(to, Red);
        var doc = new ProfileDocument();
        doc.Effects.Add(effect);

        Assert.Equal(to, Assert.Single(Load(doc).Effects).Kind);
        Assert.Equal(EffectKinds.HasSize(to), effect.Size is not null);
        Assert.Equal(EffectKinds.IsAnimated(to), effect.Speed is not null);
    }

    public static TheoryData<EffectKind, EffectKind> Pairs()
    {
        var data = new TheoryData<EffectKind, EffectKind>();
        foreach (var a in EffectKinds.All)
            foreach (var b in EffectKinds.All)
                data.Add(a, b);
        return data;
    }

    [Fact]
    public void NormalSpeedAndSizeAreLeftOutAndOthersStayInRange()
    {
        var e = new ProfileEffect { Type = "wave" };
        e.SetSpeed(1);
        e.SetSize(0.5);
        Assert.Null(e.Speed);
        Assert.Null(e.Size);
        e.SetSpeed(99);
        e.SetSize(0);
        Assert.Equal(5, e.Speed);
        Assert.Equal(0.05, e.Size);
    }

    [Fact]
    public void EveryChoiceOfSpeedAndSizeLoadsAndIncludesTheNormalOne()
    {
        Assert.Contains(LightingEffect.DefaultSpeed, EffectEditing.Speeds);
        Assert.Contains(LightingEffect.DefaultSize, EffectEditing.Sizes);
        var doc = new ProfileDocument();
        foreach (var speed in EffectEditing.Speeds)
        {
            var e = new ProfileEffect { Type = "wave" };
            e.SetSpeed(speed);
            doc.Effects.Add(e);
        }
        foreach (var size in EffectEditing.Sizes)
        {
            var e = new ProfileEffect { Type = "wave" };
            e.SetSize(size);
            doc.Effects.Add(e);
        }
        var loaded = Load(doc).Effects;
        Assert.Equal(EffectEditing.Speeds, loaded.Take(EffectEditing.Speeds.Count).Select(e => e.Speed));
        Assert.Equal(EffectEditing.Sizes, loaded.Skip(EffectEditing.Speeds.Count).Select(e => e.Size));
    }

    [Fact]
    public void OffersWhatAnEffectCanCover()
    {
        var doc = new ProfileDocument();
        doc.CreateGroup("Movement", ["W", "A", "S", "D"]);
        doc.CreateGroup("Empty", []);
        var e = new ProfileEffect { Type = "wave" };
        Assert.Equal("Whole keyboard", doc.Covers(e));
        Assert.Equal(["Whole keyboard", "Group: Movement", "Light bar, vents and logo"], doc.Coverages(e, [], []).Select(c => c.Label));

        var selected = doc.Coverages(e, ["Q"], [LightingZone.Logo])[1];
        Assert.Equal("Selected: 1 key and 1 zone", selected.Label);
        e.Cover(selected);
        Assert.Equal(["Q"], e.Keys);
        Assert.Equal(["logo"], e.Zones);
        Assert.Equal("1 key and 1 zone", doc.Covers(e));
        Assert.Equal("Now: 1 key and 1 zone", doc.Coverages(e, [], [])[^1].Label);

        e.Cover(doc.Coverages(e, [], [])[1]);
        Assert.Equal("Movement", doc.Covers(e));
        e.Keys!.Reverse(); // order does not matter
        Assert.Equal("Movement", doc.Covers(e));
        e.Cover(doc.Coverages(e, [], [])[0]);
        Assert.Null(e.Keys);
        Assert.Null(e.Zones);
    }
}
