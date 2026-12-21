using LegionLightingProfiles.Core;

namespace LegionLightingProfiles.Tests;

public class KnownGamesTests
{
    [Fact]
    public void GamesAreNamedAfterTheirSteamFolderThenTheirProductThenTheirProgram()
    {
        var games = KnownGames.Choose(
            [@"D:\Steam\steamapps\common\Call of Duty HQ\cod.exe", @"C:\Games\Two\two.exe", @"C:\Games\zero.exe"],
            [], _ => true, path => path.EndsWith("two.exe") ? " Another Game " : null);
        Assert.Equal([("two.exe", "Another Game"), ("cod.exe", "Call of Duty HQ"), ("zero.exe", "zero")], games);
    }

    [Fact]
    public void GamesGoneListedAlreadyOrNotedTwiceAreLeftOut()
    {
        var games = KnownGames.Choose(
            [null, "", @"C:\a\cod.exe", @"C:\b\COD.exe", @"C:\a\gone.exe", @"C:\a\running.exe", @"C:\a\notes.txt"],
            ["Running"], path => !path.Contains("gone"), _ => "");
        Assert.Equal([("cod.exe", "cod")], games);
    }

    [Fact]
    public void OnlyProgramsThatLightTheKeyboardClash()
    {
        Assert.Empty(LightingClash.Find(["explorer", "LenovoVantageService", "LenovoUtilityService"], () => throw new InvalidOperationException("not running")));
        Assert.Equal(["Lenovo Vantage", "Legion Zone"], LightingClash.Find(["lenovovantage", "LZTray"], () => []).Select(c => c.Program));
    }

    [Fact]
    public void ToolkitClashesUnlessItIsToldToLeaveTheKeyboardAlone()
    {
        Assert.Contains("--force-disable-spectrumkb", Assert.Single(LightingClash.Find(["Lenovo Legion Toolkit"], () => ["--minimized"])).Advice);
        Assert.Empty(LightingClash.Find(["Lenovo Legion Toolkit"], () => ["--minimized", " --Force-Disable-SpectrumKb "]));
    }
}
