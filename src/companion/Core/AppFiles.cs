using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace LegionLightingProfiles.Core;

/// <summary>
/// Where the app keeps things. Beside the exe are the program's own files, which an update replaces, and the
/// profiles and backups; everything else the app writes is in "data", so it is not mixed in with the program.
/// </summary>
public static class AppFiles
{
    public const string ProfilesName = "profiles", DataName = "data";
    public const string SettingsName = "settings.json", LogName = "LegionLightingProfiles.log", KeyboardBackupsName = "keyboard-backups";

    /// <summary>Where the exe is. BaseDirectory is where the single exe unpacked itself.</summary>
    public static string AppFolder => Path.GetDirectoryName(Environment.ProcessPath)!;

    public static string ProfilesFolder => Path.Combine(AppFolder, ProfilesName);
    public static string DataFolder => Path.Combine(AppFolder, DataName);

    /// <summary>What earlier versions kept beside the exe, and what each is called in "data" now.</summary>
    private static readonly (string Old, string New)[] Moved =
    [
        ("editor-settings.json", SettingsName),
        ("update-check.json", "update-check.json"),
        ("keyboard-memory.json", "keyboard-memory.json"),
        (LogName, LogName),
        (KeyboardBackupsName, KeyboardBackupsName),
    ];

    /// <summary>
    /// Moves what earlier versions kept beside the exe into "data", once. Anything already in "data" stays, and
    /// what cannot be moved is left where it is, so this never fails; it returns what it moved.
    /// </summary>
    public static List<string> MoveIntoData(string appFolder)
    {
        var moved = new List<string>();
        var data = Path.Combine(appFolder, DataName);
        foreach (var (old, now) in Moved)
        {
            var from = Path.Combine(appFolder, old);
            var to = Path.Combine(data, now);
            try
            {
                if (File.Exists(from) && !File.Exists(to))
                {
                    Directory.CreateDirectory(data);
                    File.Move(from, to);
                }
                else if (Directory.Exists(from) && !Directory.Exists(to))
                {
                    Directory.CreateDirectory(data);
                    Directory.Move(from, to);
                }
                else
                    continue;
                moved.Add(old);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Open in another program, or the folder is read-only: the app starts afresh in "data" instead.
            }
        }
        return moved;
    }

    /// <summary>Reads a JSON file the app wrote; null if it is missing or cannot be read.</summary>
    internal static T? ReadJson<T>(string path, JsonTypeInfo<T> type) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(path), type);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Writes a file whole or not at all: to a temporary file beside it first, which then replaces it, so a
    /// crash or power cut part way leaves the old file rather than half of the new one. Makes the folder if needed.
    /// </summary>
    /// <exception cref="IOException">It could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder is read-only for this user.</exception>
    public static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, text.ReplaceLineEndings("\n"));
        File.Move(temporary, path, overwrite: true);
    }
}
