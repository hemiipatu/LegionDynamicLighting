using LegionLightingProfiles.Core;

namespace LegionLightingProfiles.Tests;

public class UpdateCheckTests
{
    private const string Releases = """
        [
          { "tag_name": "v0.3.0", "draft": true, "prerelease": false, "html_url": "https://github.com/hemiipatu/LegionDynamicLighting/releases/tag/v0.3.0" },
          { "tag_name": "v0.2.1", "draft": false, "prerelease": true, "html_url": "https://github.com/hemiipatu/LegionDynamicLighting/releases/tag/v0.2.1", "published_at": "2027-01-20T10:00:00Z" },
          { "tag_name": "v0.2.0", "draft": false, "prerelease": false, "html_url": "https://github.com/hemiipatu/LegionDynamicLighting/releases/tag/v0.2.0", "published_at": "2027-01-12T10:00:00Z" },
          { "tag_name": "nightly", "draft": false, "prerelease": true },
          { "tag_name": "v0.1.0", "draft": false, "prerelease": true, "html_url": "https://evil.example/x" }
        ]
        """;

    [Fact]
    public void LeavesOutDraftsAndTagsThatAreNotVersions()
    {
        var releases = UpdateCheck.Parse(Releases);
        Assert.Equal(["v0.2.1", "v0.2.0", "v0.1.0"], releases.Select(r => r.Tag));
        Assert.Equal("https://github.com/hemiipatu/LegionDynamicLighting/releases/tag/v0.1.0", releases[2].Url); // only links to the project's own page
        Assert.Equal(new DateTimeOffset(2027, 1, 12, 10, 0, 0, TimeSpan.Zero), releases[1].Published);
    }

    [Theory]
    [InlineData("0.1.0", true, "v0.2.1")]
    [InlineData("0.1.0", false, "v0.2.0")]
    [InlineData("0.2.0", false, null)]
    [InlineData("0.2.1", true, null)]
    [InlineData("0.2.0.0", true, "v0.2.1")]
    public void FindsTheNewestLaterRelease(string current, bool prereleases, string? expected) =>
        Assert.Equal(expected, UpdateCheck.Newer(UpdateCheck.Parse(Releases), Version.Parse(current), prereleases)?.Tag);

    [Theory]
    [InlineData("v1.2.3", "1.2.3.0")]
    [InlineData("1.2", "1.2.0.0")]
    [InlineData("v0.2.0-beta.1", "0.2.0.0")]
    [InlineData("release", null)]
    [InlineData("", null)]
    public void ReadsVersionsFromTags(string tag, string? expected) =>
        Assert.Equal(expected, UpdateCheck.VersionOf(tag)?.ToString());

    [Fact]
    public void TestVersionsWantTestVersions()
    {
        Assert.True(UpdateCheck.PrereleasesByDefault(new Version(0, 1, 0)));
        Assert.False(UpdateCheck.PrereleasesByDefault(new Version(1, 0, 0)));
        Assert.True(new EditorSettings().Prereleases(new Version(0, 1, 0)));
        Assert.False(new EditorSettings { IncludePrereleases = false }.Prereleases(new Version(0, 1, 0)));
        Assert.True(new EditorSettings().CheckForUpdates);
    }

    [Fact]
    public void ChecksOnceADay()
    {
        var now = new DateTimeOffset(2027, 1, 12, 12, 0, 0, TimeSpan.Zero);
        Assert.True(UpdateCheck.IsDue(null, now));
        Assert.False(UpdateCheck.IsDue(now.AddHours(-23), now));
        Assert.True(UpdateCheck.IsDue(now.AddHours(-24), now));
        Assert.True(UpdateCheck.IsDue(now.AddDays(3), now)); // a clock put back
    }

    [Fact]
    public void RemembersWhatItFound()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var state = UpdateState.Load(folder);
            Assert.Null(state.LastChecked);
            var release = UpdateCheck.Parse(Releases)[1];
            state.Found(release, DateTimeOffset.Now);
            state.Save(folder);
            var again = UpdateState.Load(folder);
            Assert.Equal("v0.2.0", again.Available);
            Assert.Equal("v0.2.0", again.NewerThan(new Version(0, 1, 0))!.Tag);
            Assert.Null(again.NewerThan(new Version(0, 2, 0))); // updated since
            again.Found(null, DateTimeOffset.Now);
            Assert.Null(again.NewerThan(new Version(0, 1, 0)));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void OlderSettingsFilesCheckForUpdates()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "editor-settings.json"), """{ "theme": "dark", "layout": "uk" }""");
            var settings = EditorSettings.Load(folder);
            Assert.Equal(EditorTheme.Dark, settings.Theme);
            Assert.True(settings.CheckForUpdates);
            Assert.Null(settings.IncludePrereleases);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
