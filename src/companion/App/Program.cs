using System.Runtime.InteropServices;
using LegionLightingProfiles.Core;

namespace LegionLightingProfiles;

internal static class Program
{
    public static string AppFolder => AppContext.BaseDirectory;
    public static string ProfilesFolder => Path.Combine(AppFolder, "profiles");

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0].Equals("import-llt", StringComparison.OrdinalIgnoreCase))
            return RunCommand(args[1..]);

        using var single = new Mutex(true, @"Local\LegionLightingProfiles", out var first);
        if (!first)
        {
            MessageBox.Show("Legion Lighting Profiles is already running (see the notification area).",
                "Legion Lighting Profiles", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        ApplicationConfiguration.Initialize();
        using var context = new TrayContext();
        Application.Run(context);
        return 0;
    }

    // A WinExe has no console of its own; write to the console it was started from, if any.
    private static int RunCommand(string[] args)
    {
        AttachConsole(AttachParentProcess);
        var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        var error = new StreamWriter(Console.OpenStandardError()) { AutoFlush = true };
        output.WriteLine();
        return ImportCommand.RunSafely(args, ProfilesFolder, output, error);
    }

    private const int AttachParentProcess = -1;

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(int processId);
}
