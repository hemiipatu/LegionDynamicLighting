using LegionLightingProfiles.Core;

namespace LegionLightingProfiles.Editor;

/// <summary>
/// The prototype's command line. Profiles are found next to the exe, not in BaseDirectory,
/// which for a single-file build is where it unpacked itself.
/// </summary>
internal sealed record Options(string ProfilesFolder, bool Tray, bool HostTest, string? Report, EditorTheme? Theme, string? Select, string? Keys, string? Import)
{
    /// <summary>Where the exe is, and the profiles and settings beside it.</summary>
    public static string AppFolder => Path.GetDirectoryName(Environment.ProcessPath)!;

    public static Options Parse(string[] args)
    {
        string? Value(string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
        return new Options(
            Value("--profiles") ?? Path.Combine(AppFolder, "profiles"),
            args.Contains("--tray"),
            args.Contains("--host-test"),
            Value("--report"),
            Value("--theme") switch { "light" => EditorTheme.Light, "dark" => EditorTheme.Dark, _ => null },
            Value("--select"),
            Value("--keys"),
            Value("--import"));
    }

    /// <summary>Adds a line to the report file, if one was asked for.</summary>
    public void Write(string line)
    {
        if (Report is not null)
            File.AppendAllText(Report, line + Environment.NewLine);
    }
}
