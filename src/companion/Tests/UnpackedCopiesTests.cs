using LegionLightingProfiles.Core;

namespace LegionLightingProfiles.Tests;

public sealed class UnpackedCopiesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("unpacked-").FullName;
    private static readonly DateTime Later = DateTime.UtcNow.AddHours(2);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Make(string app, string build, string file = "LegionLightingProfiles.dll")
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, app, build)).FullName;
        File.WriteAllText(Path.Combine(folder, file), "");
        return folder;
    }

    [Fact]
    public void OtherBuildsGoAndThisOneAndOtherFoldersStay()
    {
        var current = Make("LegionLightingProfiles", "now");
        var old = Make("LegionLightingProfiles", "before");
        var cutShort = Make("LegionLightingProfiles", "earlier.old", "left.dll");
        var unknown = Make("LegionLightingProfiles", "notes", "notes.txt");
        var other = Make("AnotherApp", "build");

        Assert.Equal(2, UnpackedCopies.DeleteOld(current + Path.DirectorySeparatorChar, _root, Later));
        Assert.False(Directory.Exists(old));
        Assert.False(Directory.Exists(cutShort));
        Assert.True(File.Exists(Path.Combine(current, "LegionLightingProfiles.dll")));
        Assert.True(Directory.Exists(unknown));
        Assert.True(Directory.Exists(other));
    }

    [Fact]
    public void ACopyThatMayStillBeUnpackingStays()
    {
        var current = Make("LegionLightingProfiles", "now");
        var fresh = Make("LegionLightingProfiles", "fresh");
        Assert.Equal(0, UnpackedCopies.DeleteOld(current, _root, DateTime.UtcNow));
        Assert.True(Directory.Exists(fresh));
    }

    [Fact]
    public void NothingGoesWhenTheAppWasNotUnpacked()
    {
        // Run from its build folder, or put in a folder of its own name beside others.
        var app = Make("LegionLightingProfiles", "v2");
        var beside = Make("LegionLightingProfiles", "v1");
        Assert.Equal(0, UnpackedCopies.DeleteOld(app, app, Later));
        var elsewhere = Make("Release", "net10.0");
        Make("Release", "other");
        Assert.Equal(0, UnpackedCopies.DeleteOld(elsewhere, _root, Later));
        Assert.True(Directory.Exists(beside));
    }
}
