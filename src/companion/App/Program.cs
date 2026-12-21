using System.Runtime.InteropServices;
using LegionLightingProfiles.Core;
using LegionLightingProfiles.Editor;

namespace LegionLightingProfiles;

internal static class Program
{
    /// <summary>Set by a second copy started while the app runs, to have the running one open its editor.</summary>
    public const string OpenEditorEvent = @"Local\LegionLightingProfiles.OpenEditor";

    /// <summary>Where the exe is. BaseDirectory is where the single exe unpacked itself.</summary>
    public static string AppFolder => Path.GetDirectoryName(Environment.ProcessPath)!;
    public static string ProfilesFolder => Path.Combine(AppFolder, "profiles");

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0].Equals(DriverSettings.Command, StringComparison.OrdinalIgnoreCase))
            return DriverSettings.Run(args[1..]); // run as administrator by the editor's Settings
        if (args.Length > 0 && args[0].Equals("import-llt", StringComparison.OrdinalIgnoreCase))
            return RunCommand(args[1..]);
        if (args.Length > 0 && KeyboardCommand.Names.FirstOrDefault(n => n.Equals(args[0], StringComparison.OrdinalIgnoreCase)) is { } command)
            return RunCommand(args[1..], command);

        if (args.Length > 0 && args[0].Equals("edit", StringComparison.OrdinalIgnoreCase))
        {
            EditorHost.RunAlone(args[1..], new EditorKeyboardMemory(null)); // without the tray, for trying the editor out
            return 0;
        }

        using var single = new Mutex(true, @"Local\LegionLightingProfiles", out var first);
        if (!first)
        {
            // The running copy opens its editor instead.
            if (EventWaitHandle.TryOpenExisting(OpenEditorEvent, out var open))
            {
                using (open)
                    open.Set();
                return 0;
            }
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
    private static int RunCommand(string[] args, string? keyboardCommand = null)
    {
        AttachConsole(AttachParentProcess);
        var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        var error = new StreamWriter(Console.OpenStandardError()) { AutoFlush = true };
        output.WriteLine();
        return keyboardCommand is null
            ? ImportCommand.RunSafely(args, ProfilesFolder, output, error)
            : KeyboardCommand.Run(keyboardCommand, args, output, error);
    }

    private const int AttachParentProcess = -1;

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(int processId);
}
