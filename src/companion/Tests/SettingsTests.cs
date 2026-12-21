using LegionLightingProfiles.Core;

namespace LegionLightingProfiles.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("settings-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void Put(string file, string text) => File.WriteAllText(Path.Combine(_folder, file), text);

    [Fact]
    public void StartsWithWhatWindowsUses() =>
        Assert.Equal(new EditorSettings { Theme = EditorTheme.System, Layout = WindowsKeyboardLayout.Auto }, EditorSettings.Load(_folder));

    [Fact]
    public void KeepsWhatWasChosen()
    {
        var chosen = new EditorSettings { Theme = EditorTheme.Dark, Layout = WindowsKeyboardLayout.Us };
        chosen.Save(_folder);
        Assert.Equal(chosen, EditorSettings.Load(_folder));
    }

    [Fact]
    public void KeepsTheKeyboardProfileForWindows()
    {
        Assert.Null(EditorSettings.Load(_folder).WindowsProfile);
        new EditorSettings { WindowsProfile = 6 }.Save(_folder);
        Assert.Equal(6, EditorSettings.Load(_folder).WindowsProfile);
        Assert.Contains("\"windowsProfile\": 6", File.ReadAllText(Path.Combine(_folder, "settings.json")), StringComparison.Ordinal);
    }

    [Fact]
    public void MovesWhatEarlierVersionsKeptBesideTheAppIntoData()
    {
        Put("editor-settings.json", """{ "theme": "dark" }""");
        Put("update-check.json", "{}");
        Put("LegionLightingProfiles.log", "a line\n");
        Directory.CreateDirectory(Path.Combine(_folder, "keyboard-backups"));
        Put(Path.Combine("keyboard-backups", "profile-6.json"), "{}");
        Directory.CreateDirectory(Path.Combine(_folder, "data"));
        Put(Path.Combine("data", "update-check.json"), """{ "available": "v9" }"""); // already there: it stays

        Assert.Equal(["editor-settings.json", "LegionLightingProfiles.log", "keyboard-backups"], AppFiles.MoveIntoData(_folder));
        var data = Path.Combine(_folder, "data");
        Assert.Equal(EditorTheme.Dark, EditorSettings.Load(data).Theme);
        Assert.True(File.Exists(Path.Combine(data, "keyboard-backups", "profile-6.json")));
        Assert.Contains("v9", File.ReadAllText(Path.Combine(data, "update-check.json")));
        Assert.True(File.Exists(Path.Combine(_folder, "update-check.json")));
        Assert.False(File.Exists(Path.Combine(_folder, "editor-settings.json")));
        Assert.Empty(AppFiles.MoveIntoData(_folder)); // once
    }

    [Fact]
    public void SavingMakesTheFolderAndLeavesNoTemporaryFile()
    {
        var data = Path.Combine(_folder, "data");
        new EditorSettings { Theme = EditorTheme.Light }.Save(data);
        Assert.Equal(["settings.json"], Directory.GetFiles(data).Select(Path.GetFileName));
        Assert.DoesNotContain("\r", File.ReadAllText(Path.Combine(data, "settings.json")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{ bad")]
    [InlineData("""{ "theme": "purple" }""")]
    [InlineData("""{ "theme": 7 }""")]
    public void IgnoresAFileItCannotRead(string text)
    {
        Put("settings.json", text);
        Assert.Equal(new EditorSettings(), EditorSettings.Load(_folder));
    }
}
