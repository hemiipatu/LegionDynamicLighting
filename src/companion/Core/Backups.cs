using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LegionLightingProfiles.Core;

/// <summary>Why a backup was made.</summary>
public enum BackupReason
{
    Automatic,
    Manual,
    BeforeDelete,
    BeforeRestore,
    Export,
}

/// <summary>What a backup holds, kept in it as manifest.json.</summary>
public sealed class BackupManifest
{
    [JsonPropertyName("created")] public DateTimeOffset Created { get; set; }
    [JsonPropertyName("reason")] public BackupReason Reason { get; set; }

    /// <summary>For BeforeDelete, the profile about to go.</summary>
    [JsonPropertyName("about")] public string? About { get; set; }
    [JsonPropertyName("profiles")] public int Profiles { get; set; }
    [JsonPropertyName("settings")] public bool HasSettings { get; set; }

    /// <summary>A hash of the files, to tell whether anything changed since.</summary>
    [JsonPropertyName("fingerprint")] public string Fingerprint { get; set; } = "";
    [JsonPropertyName("app")] public string? App { get; set; }
}

/// <summary>A backup file and what it holds.</summary>
public sealed record BackupInfo(string Path, BackupManifest Manifest);

/// <summary>
/// Copies of the profiles and the editor's settings, each a .zip file: made each day they change,
/// before a profile is deleted, before a restore, or when asked; the oldest go past a number kept.
/// </summary>
public static class Backups
{
    public const string SettingsFile = AppFiles.SettingsName;
    private const string OldSettingsFile = "editor-settings.json"; // its name in backups made before the data folder
    public const int DefaultCopies = 30, MinCopies = 1, MaxCopies = 365;
    private const string Prefix = "backup-", Manifest = "manifest.json", ProfilesDir = "profiles/";
    private const long MaxEntry = 5 * 1024 * 1024; // far beyond any profile; anything bigger is not one

    /// <summary>The default folder: "backups" beside the profiles folder.</summary>
    public static string DefaultFolder(string profilesFolder) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(profilesFolder).TrimEnd(Path.DirectorySeparatorChar)) ?? profilesFolder, "backups");

    /// <summary>
    /// The folder to use: the chosen one if it can be written to, otherwise the default, with
    /// fellBack true so the user can be told.
    /// </summary>
    public static (string Folder, bool FellBack) Folder(string profilesFolder, string? chosen)
    {
        if (string.IsNullOrWhiteSpace(chosen))
            return (DefaultFolder(profilesFolder), false);
        try
        {
            Directory.CreateDirectory(chosen);
            var probe = Path.Combine(chosen, $".write-test-{Environment.ProcessId}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return (chosen, false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return (DefaultFolder(profilesFolder), true);
        }
    }

    /// <summary>The files a backup takes: each profile, and the settings if there are any.</summary>
    private static List<(string Name, string Path)> Sources(string profilesFolder, string dataFolder)
    {
        var files = Directory.Exists(profilesFolder)
            ? Directory.GetFiles(profilesFolder, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase).Select(p => (ProfilesDir + Path.GetFileName(p), p)).ToList()
            : [];
        var settings = Path.Combine(dataFolder, SettingsFile);
        if (File.Exists(settings))
            files.Add((SettingsFile, settings));
        return files;
    }

    /// <summary>A hash of the profiles and settings as they are now.</summary>
    public static string Fingerprint(string profilesFolder, string dataFolder)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (name, path) in Sources(profilesFolder, dataFolder))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(name.ToLowerInvariant() + "\n"));
            hash.AppendData(File.ReadAllBytes(path));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    /// <summary>Writes a backup into a folder, or to the file given; returns its path.</summary>
    /// <exception cref="IOException">It could not be written.</exception>
    public static string Create(string profilesFolder, string dataFolder, string folderOrFile, BackupReason reason, string? about = null, string? appVersion = null, DateTimeOffset? now = null)
    {
        var when = now ?? DateTimeOffset.Now;
        var path = reason == BackupReason.Export ? folderOrFile : Path.Combine(folderOrFile, $"{Prefix}{when.ToLocalTime():yyyy-MM-dd-HHmmss}.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        for (var n = 2; reason != BackupReason.Export && File.Exists(path); n++)
            path = Path.Combine(folderOrFile, $"{Prefix}{when.ToLocalTime():yyyy-MM-dd-HHmmss}-{n}.zip");
        var sources = Sources(profilesFolder, dataFolder);
        var manifest = new BackupManifest
        {
            Created = when,
            Reason = reason,
            About = about,
            Profiles = sources.Count(s => s.Name.StartsWith(ProfilesDir, StringComparison.Ordinal)),
            HasSettings = sources.Any(s => s.Name == SettingsFile),
            Fingerprint = Fingerprint(profilesFolder, dataFolder),
            App = appVersion,
        };
        var temp = path + ".tmp";
        try
        {
            // Replaces one left by a backup that was cut short.
            using (var file = new FileStream(temp, FileMode.Create))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
            {
                foreach (var (name, source) in sources)
                    zip.CreateEntryFromFile(source, name, CompressionLevel.Optimal);
                using var writer = new StreamWriter(zip.CreateEntry(Manifest).Open());
                writer.Write(JsonSerializer.Serialize(manifest, BackupJsonContext.Default.BackupManifest));
            }
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(temp);
            }
            catch (Exception d) when (d is IOException or UnauthorizedAccessException)
            {
                // Left behind; the next one to this name replaces it.
            }
            throw;
        }
        return path;
    }

    /// <summary>The backups in a folder, newest first; files that are not backups are left out.</summary>
    public static List<BackupInfo> List(string folder)
    {
        if (!Directory.Exists(folder))
            return [];
        var found = new List<BackupInfo>();
        foreach (var path in Directory.GetFiles(folder, $"{Prefix}*.zip"))
        {
            if (Read(path) is { } manifest)
                found.Add(new BackupInfo(path, manifest));
        }
        return [.. found.OrderByDescending(b => b.Manifest.Created)];
    }

    /// <summary>A backup's manifest, or null if it is not a backup this app made.</summary>
    public static BackupManifest? Read(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            if (zip.GetEntry(Manifest) is not { Length: < MaxEntry } entry)
                return null;
            using var stream = entry.Open();
            return JsonSerializer.Deserialize(stream, BackupJsonContext.Default.BackupManifest);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Deletes the oldest backups past the number to keep; only files named as backups.</summary>
    /// <param name="except">A backup to leave whatever its age, as it is about to be restored.</param>
    public static int Prune(string folder, int keep, string? except = null)
    {
        var removed = 0;
        foreach (var old in List(folder).Skip(Math.Clamp(keep, MinCopies, MaxCopies)))
        {
            if (except is not null && string.Equals(Path.GetFullPath(old.Path), Path.GetFullPath(except), StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                File.Delete(old.Path);
                removed++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Tried again after the next backup.
            }
        }
        return removed;
    }

    /// <summary>
    /// Makes the day's automatic backup if the profiles or settings changed since the newest
    /// backup and none was made today. Returns its path, or null if none was needed.
    /// </summary>
    public static string? Daily(string profilesFolder, string dataFolder, string folder, int keep, string? appVersion = null, DateTimeOffset? now = null)
    {
        var when = now ?? DateTimeOffset.Now;
        var newest = List(folder).FirstOrDefault();
        if (newest is not null && newest.Manifest.Created.ToLocalTime().Date == when.ToLocalTime().Date && newest.Manifest.Reason == BackupReason.Automatic)
            return null;
        if (Sources(profilesFolder, dataFolder).Count == 0)
            return null;
        if (newest is not null && newest.Manifest.Fingerprint == Fingerprint(profilesFolder, dataFolder))
            return null;
        var path = Create(profilesFolder, dataFolder, folder, BackupReason.Automatic, appVersion: appVersion, now: when);
        Prune(folder, keep);
        return path;
    }

    /// <summary>
    /// Puts a backup back: the profiles folder then holds exactly its profiles, and with
    /// settings true its settings replace the editor's. Back up first; this does not.
    /// </summary>
    /// <exception cref="InvalidDataException">It is not a backup this app made.</exception>
    /// <exception cref="IOException">A file could not be written.</exception>
    public static void Restore(string path, string profilesFolder, string dataFolder, bool settings)
    {
        using var zip = ZipFile.OpenRead(path);
        if (zip.GetEntry(Manifest) is null)
            throw new InvalidDataException($"{Path.GetFileName(path)} is not a backup of Legion Lighting Profiles");
        // Only plain file names under profiles/, and the settings file: nothing can be written elsewhere.
        var profiles = zip.Entries.Where(e => e.FullName.StartsWith(ProfilesDir, StringComparison.Ordinal)
            && e.FullName.Length > ProfilesDir.Length && e.FullName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            && e.FullName[ProfilesDir.Length..].IndexOfAny(['/', '\\', ':']) < 0 && e.Name == e.FullName[ProfilesDir.Length..]
            && Path.GetFileName(e.Name) == e.Name && e.Length < MaxEntry).ToList();
        var settingsEntry = (zip.GetEntry(SettingsFile) ?? zip.GetEntry(OldSettingsFile)) is { Length: < MaxEntry } s ? s : null;

        Directory.CreateDirectory(profilesFolder);
        var staging = Path.Combine(profilesFolder, $".restoring-{Environment.ProcessId}");
        Directory.CreateDirectory(staging);
        try
        {
            foreach (var entry in profiles)
                entry.ExtractToFile(Path.Combine(staging, entry.Name), overwrite: true);
            foreach (var current in Directory.GetFiles(profilesFolder, "*.json"))
                File.Delete(current);
            foreach (var file in Directory.GetFiles(staging))
                File.Move(file, Path.Combine(profilesFolder, Path.GetFileName(file)), overwrite: true);
        }
        finally
        {
            Directory.Delete(staging, recursive: true);
        }
        if (settings && settingsEntry is not null)
        {
            var target = Path.Combine(dataFolder, SettingsFile);
            Directory.CreateDirectory(dataFolder);
            settingsEntry.ExtractToFile(target + ".tmp", overwrite: true);
            File.Move(target + ".tmp", target, overwrite: true);
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, UseStringEnumConverter = true)]
[JsonSerializable(typeof(BackupManifest))]
internal sealed partial class BackupJsonContext : JsonSerializerContext;
