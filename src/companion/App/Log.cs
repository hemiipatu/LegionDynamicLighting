namespace LegionLightingProfiles;

/// <summary>A small log file next to the exe, restarted when it passes 1 MB.</summary>
internal static class Log
{
    private static readonly object Gate = new();
    private static readonly string LogPath = Path.Combine(Program.AppFolder, "LegionLightingProfiles.log");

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
