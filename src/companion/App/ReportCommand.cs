using LegionLightingProfiles.Core;
using Microsoft.Win32;

namespace LegionLightingProfiles;

/// <summary>
/// <c>keyboard-report [--out report.txt]</c>, and <b>Report your keyboard</b> in the editor's Settings: gives what
/// the keyboard says about its lights, for testing other laptop models. It works without the driver and only reads:
/// no light, stored profile or setting changes.
/// </summary>
internal static class ReportCommand
{
    public const string Name = "keyboard-report";

    private const string Usage =
        "Usage: keyboard-report [--out <report.txt>]\n" +
        "Saves the laptop model and the lights its keyboard says it has to a text file you can share.\n" +
        "It changes nothing on the keyboard, and does not need the driver or administrator rights.";

    public static int Run(IReadOnlyList<string> args, TextWriter output, TextWriter error)
    {
        var path = Path.Combine(AppFiles.DataFolder, "keyboard-report.txt");
        if (args is ["-h" or "--help" or "/?"])
        {
            output.WriteLine(Usage);
            return 0;
        }
        if (args is ["--out", var given])
            path = Path.GetFullPath(given);
        else if (args.Count > 0)
        {
            error.WriteLine(Usage);
            return 2;
        }

        try
        {
            var report = Read();
            AppFiles.Write(path, report.ToText());
            output.WriteLine(report.Summary());
            output.WriteLine($"Saved the report to {path}");
            return report.KeyMap is null ? 1 : 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"error: {e.Message}");
            return 2;
        }
    }

    /// <summary>Asks the keyboard. One that cannot be read still makes a report, which says why.</summary>
    public static KeyboardReport Read()
    {
        var replies = new List<string>();
        SpectrumKeyMap? map = null;
        string? problem = null;
        try
        {
            using var device = SpectrumDevice.Open(replies);
            if (device is null)
                problem = "No Spectrum per-key RGB keyboard answered";
            else
                map = ReadSettled(device);
        }
        catch (SpectrumException e)
        {
            problem = e.Message;
        }
        return new KeyboardReport(LaptopModel(), SpectrumDevice.Collections(), replies, map, problem);
    }

    /// <summary>The key map once two readings agree: the driver shares the keyboard, so a reply can belong to its request.</summary>
    private static SpectrumKeyMap ReadSettled(SpectrumDevice device)
    {
        var last = device.ReadKeyMap();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var next = device.ReadKeyMap();
            if (next.SameAs(last))
                return next;
            last = next;
        }
        throw new SpectrumException("The keyboard's key map was different each time it was read; close other lighting programs and try again");
    }

    /// <summary>The model name and machine type, such as "Legion 7 16IAX7 (82TD)". The serial number is kept elsewhere and is not read.</summary>
    private static string LaptopModel()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
        string Value(string name) => (key?.GetValue(name) as string)?.Trim() is { Length: > 0 } value ? value.ReplaceLineEndings(" ") : "unknown";
        return $"{Value("SystemVersion")} ({Value("SystemProductName")})";
    }
}
