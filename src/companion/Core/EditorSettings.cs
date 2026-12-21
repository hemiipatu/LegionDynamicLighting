using System.Text.Json;
using System.Text.Json.Serialization;

namespace LegionLightingProfiles.Core;

public enum EditorTheme
{
    /// <summary>Light or dark as Windows is.</summary>
    System,
    Light,
    Dark,
}

/// <summary>What the user chose for the editor itself, kept in a file beside the app.</summary>
public sealed record EditorSettings
{
    private const string FileName = "editor-settings.json";
    private const string OldThemeFile = "editor-theme.txt"; // one word, from the earlier editor

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    public EditorTheme Theme { get; init; }

    /// <summary>The Windows layout the keys are drawn and named for; Auto is the one Windows uses now.</summary>
    public WindowsKeyboardLayout Layout { get; init; }

    /// <summary>Asks GitHub once a day whether there is a newer version.</summary>
    public bool CheckForUpdates { get; init; } = true;

    /// <summary>Whether test versions count as updates; null is yes for a test version of the app, no otherwise.</summary>
    public bool? IncludePrereleases { get; init; }

    /// <summary>Backs up the profiles and settings each day they change.</summary>
    public bool BackUpAutomatically { get; init; } = true;

    /// <summary>How many backups to keep; the oldest go.</summary>
    public int CopiesToKeep { get; init; } = Backups.DefaultCopies;

    /// <summary>Where backups go; null for the "backups" folder beside the profiles.</summary>
    public string? BackupFolder { get; init; }

    /// <summary>
    /// The keyboard profile chosen for Windows lighting, or null for none. The driver keeps it in its device's
    /// registry key, which reinstalling or updating the driver clears, so the app offers to set it again.
    /// </summary>
    public int? WindowsProfile { get; init; }

    public bool Prereleases(Version current) => IncludePrereleases ?? UpdateCheck.PrereleasesByDefault(current);

    /// <summary>Reads the saved choices. Without a file, or with one that cannot be read, they are the defaults.</summary>
    public static EditorSettings Load(string folder)
    {
        try
        {
            var path = Path.Combine(folder, FileName);
            if (File.Exists(path))
                return JsonSerializer.Deserialize<EditorSettings>(File.ReadAllText(path), Json) ?? new EditorSettings();
            path = Path.Combine(folder, OldThemeFile);
            if (File.Exists(path) && Enum.TryParse<EditorTheme>(File.ReadAllText(path).Trim(), ignoreCase: true, out var theme) && Enum.IsDefined(theme))
                return new EditorSettings { Theme = theme };
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // The defaults are always usable, and the next change writes the file again.
        }
        return new EditorSettings();
    }

    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder is read-only for this user.</exception>
    public void Save(string folder) =>
        File.WriteAllText(Path.Combine(folder, FileName), JsonSerializer.Serialize(this, Json).ReplaceLineEndings("\n") + "\n");
}
