using LegionLightingProfiles.Core;

namespace LegionLightingProfiles.Editor;

/// <summary>
/// How the editor is opened: by the tray app, or on its own with a command line for trying things out.
/// Files are found next to the exe, not in BaseDirectory, which is where the single exe unpacked itself.
/// </summary>
internal sealed record Options(string ProfilesFolder, string? Report = null, EditorTheme? Theme = null, string? Select = null, string? Keys = null, string? Import = null)
{
    /// <summary>Where the exe is, and the profiles and settings beside it.</summary>
    public static string AppFolder => Path.GetDirectoryName(Environment.ProcessPath)!;

    public static Options Parse(string[] args, IEditorKeyboardMemory memory)
    {
        string? Value(string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
        return new Options(
            Value("--profiles") ?? Path.Combine(AppFolder, "profiles"),
            Value("--report"),
            Value("--theme") switch { "light" => EditorTheme.Light, "dark" => EditorTheme.Dark, _ => null },
            Value("--select"),
            Value("--keys"),
            Value("--import")) { Memory = memory };
    }

    /// <summary>Where messages go besides the report file, such as the app's log.</summary>
    public Action<string>? Log { get; init; }

    /// <summary>The real keyboard; null for the editor to find it itself.</summary>
    public IEditorKeyboard? Keyboard { get; init; }

    public required IEditorKeyboardMemory Memory { get; init; }

    /// <summary>The tray app's settings; null when the editor runs on its own.</summary>
    public IEditorTray? Tray { get; init; }

    public void Write(string line)
    {
        Log?.Invoke(line);
        if (Report is not null)
            File.AppendAllText(Report, line + Environment.NewLine);
    }
}
