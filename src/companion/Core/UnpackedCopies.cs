namespace LegionLightingProfiles.Core;

/// <summary>
/// The single exe unpacks itself into a folder for its own build (…\Temp\.net\LegionLightingProfiles\&lt;build&gt;,
/// about 190 MB) and .NET never removes one, so each update would leave another behind.
/// </summary>
public static class UnpackedCopies
{
    private const string AppName = "LegionLightingProfiles", Going = ".old";

    /// <summary>
    /// Deletes the copies other builds left beside this one's, and returns how many went. Only folders holding this
    /// app are touched, and not ones made in the last hour, which may still be unpacking. One in use stays.
    /// </summary>
    /// <param name="current">The folder this build unpacked itself into (AppContext.BaseDirectory).</param>
    /// <param name="appFolder">Where the exe is: the same folder when nothing was unpacked, and then nothing is deleted.</param>
    /// <param name="now">The time now, in UTC.</param>
    public static int DeleteOld(string current, string appFolder, DateTime now)
    {
        current = Path.TrimEndingDirectorySeparator(Path.GetFullPath(current));
        var parent = Path.GetDirectoryName(current);
        if (parent is null || Path.GetFileName(parent) != AppName || !File.Exists(Path.Combine(current, AppName + ".dll"))
            || string.Equals(current, Path.TrimEndingDirectorySeparator(Path.GetFullPath(appFolder)), StringComparison.OrdinalIgnoreCase))
            return 0;

        var deleted = 0;
        try
        {
            foreach (var folder in new DirectoryInfo(parent).GetDirectories())
            {
                if (string.Equals(folder.FullName, current, StringComparison.OrdinalIgnoreCase) || folder.LinkTarget is not null)
                    continue;
                var going = folder.Name.EndsWith(Going, StringComparison.Ordinal); // from a delete that was cut short
                if (!going && (now - folder.CreationTimeUtc < TimeSpan.FromHours(1) || !File.Exists(Path.Combine(folder.FullName, AppName + ".dll"))))
                    continue;
                try
                {
                    // Windows will not rename a folder with a file open in it, so a copy that is running is left whole.
                    if (!going)
                        folder.MoveTo(folder.FullName + Going);
                    folder.Delete(recursive: true);
                    deleted++;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // In use; a later start tries again.
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Only space is lost.
        }
        return deleted;
    }
}
