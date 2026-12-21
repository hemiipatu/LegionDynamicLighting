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
        Assert.Contains("\"windowsProfile\": 6", File.ReadAllText(Path.Combine(_folder, "editor-settings.json")), StringComparison.Ordinal);
    }

    [Fact]
    public void TakesTheThemeOfTheEarlierEditorUntilSomethingIsSaved()
    {
        Put("editor-theme.txt", "light\n");
        Assert.Equal(EditorTheme.Light, EditorSettings.Load(_folder).Theme);
        new EditorSettings { Theme = EditorTheme.Dark }.Save(_folder);
        Assert.Equal(EditorTheme.Dark, EditorSettings.Load(_folder).Theme);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{ bad")]
    [InlineData("""{ "theme": "purple" }""")]
    [InlineData("""{ "theme": 7 }""")]
    public void IgnoresAFileItCannotRead(string text)
    {
        Put("editor-settings.json", text);
        Assert.Equal(new EditorSettings(), EditorSettings.Load(_folder));
    }
}
