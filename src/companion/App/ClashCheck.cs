using System.Diagnostics;
using LegionLightingProfiles.Core;

namespace LegionLightingProfiles;

/// <summary>Looks for running programs that light the keyboard themselves. It only reads: nothing is closed or changed.</summary>
internal static class ClashCheck
{
    public static List<LightingClash> Find()
    {
        var names = new List<string>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    names.Add(process.ProcessName);
                }
                catch (InvalidOperationException)
                {
                    // It closed.
                }
            }
        }
        return LightingClash.Find(names, ToolkitArguments);
    }

    private static string[] ToolkitArguments()
    {
        try
        {
            return File.ReadAllLines(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LenovoLegionToolkit", "args.txt"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return []; // no arguments were saved
        }
    }
}
