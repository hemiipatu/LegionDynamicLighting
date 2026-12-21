namespace LegionLightingProfiles.Core;

/// <summary>Another program running now that sends the keyboard its own lighting, over what Windows and this app show.</summary>
public sealed record LightingClash(string Program, string Advice)
{
    private const string ToolkitSwitch = "--force-disable-spectrumkb";

    public const string HelpUrl = DriverNotice.GuideUrl + "#step-4-hand-the-keyboard-over";

    /// <summary>The programs in the way, from the names of the processes running.</summary>
    /// <param name="processes">Process names, without .exe.</param>
    /// <param name="toolkitArguments">Reads the lines Lenovo Legion Toolkit's Arguments window saved; only called while it runs.</param>
    public static List<LightingClash> Find(IEnumerable<string> processes, Func<IEnumerable<string>> toolkitArguments)
    {
        var running = processes.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var clashes = new List<LightingClash>();
        // Vantage's service runs all the time and is not counted: only its window is.
        if (running.Contains("LenovoVantage") || running.Contains("Lenovo.Vantage"))
            clashes.Add(new("Lenovo Vantage", "Close it when you are not using it."));
        if (running.Contains("LegionZone") || running.Contains("LZMain") || running.Contains("LZTray"))
            clashes.Add(new("Legion Zone", "Close it when you are not using it."));
        if (running.Contains("Lenovo Legion Toolkit") && !toolkitArguments().Any(a => a.Trim().Equals(ToolkitSwitch, StringComparison.OrdinalIgnoreCase)))
            clashes.Add(new("Lenovo Legion Toolkit", $"Add {ToolkitSwitch} in its Arguments window and restart it."));
        return clashes;
    }
}
