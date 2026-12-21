using LegionLightingProfiles.Core;

namespace LegionLightingProfiles;

/// <summary>A small log file in the app's data folder, restarted when it passes 1 MB.</summary>
internal static class Log
{
    private static readonly object Gate = new();
    public static readonly string LogPath = Path.Combine(AppFiles.DataFolder, AppFiles.LogName);

    static Log()
    {
        try
        {
            if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 1_000_000)
                File.Delete(LogPath);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public static void Write(string message)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(AppFiles.DataFolder);
                File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}\n");
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
