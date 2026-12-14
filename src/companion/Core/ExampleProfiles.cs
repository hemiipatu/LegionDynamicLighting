namespace LegionLightingProfiles.Core;

/// <summary>
/// The profiles built into the app, to start new ones from: an idle layout and some styles.
/// The first time the app runs it writes out the idle layout, so there is something to see.
/// It is not shipped as a file, so a new version unpacked over an old one never replaces it,
/// and the others are not written, as only one profile without a game can be used.
/// </summary>
public static class ExampleProfiles
{
    public const string Idle = "idle.json";

    private const string Prefix = "profiles/";

    /// <summary>Their file names, the idle layout first.</summary>
    public static IReadOnlyList<string> Files { get; } =
        [.. typeof(ExampleProfiles).Assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal))
            .Select(n => n[Prefix.Length..]).OrderBy(n => n != Idle).ThenBy(n => n, StringComparer.Ordinal)];

    public static string Read(string file)
    {
        using var reader = new StreamReader(typeof(ExampleProfiles).Assembly.GetManifestResourceStream(Prefix + file)
            ?? throw new ArgumentException($"No example called {file}"));
        return reader.ReadToEnd();
    }

    /// <summary>Makes the profiles folder with the idle layout in it. One that exists, even empty, is left alone; true if it was made.</summary>
    public static bool CreateFolder(string folder)
    {
        if (Directory.Exists(folder))
            return false;
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, Idle), Read(Idle));
        return true;
    }
}
