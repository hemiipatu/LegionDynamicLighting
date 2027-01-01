using System.Runtime.InteropServices;
using LegionLightingProfiles.Core;
using LegionLightingProfiles.Editor;

namespace LegionLightingProfiles;

internal static class Program
{
    /// <summary>Set by a second copy started while the app runs, to have the running one open its editor.</summary>
    public const string OpenEditorEvent = @"Local\LegionLightingProfiles.OpenEditor";

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0].Equals(DriverSettings.Command, StringComparison.OrdinalIgnoreCase))
            return DriverSettings.Run(args[1..]); // run as administrator by the editor's Settings
        AppFiles.MoveIntoData(AppFiles.AppFolder); // what earlier versions kept beside the exe
        if (args.Length > 0 && args[0].Equals("import-llt", StringComparison.OrdinalIgnoreCase))
            return RunCommand((output, error) => ImportCommand.RunSafely(args[1..], AppFiles.ProfilesFolder, output, error));
        if (args.Length > 0 && KeyboardCommand.Names.FirstOrDefault(n => n.Equals(args[0], StringComparison.OrdinalIgnoreCase)) is { } command)
            return RunCommand((output, error) => KeyboardCommand.Run(command, args[1..], output, error));
        if (args.Length > 0 && args[0].Equals(ReportCommand.Name, StringComparison.OrdinalIgnoreCase))
            return RunCommand((output, error) => ReportCommand.Run(args[1..], output, error));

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
    private static int RunCommand(Func<TextWriter, TextWriter, int> command)
    {
        AttachConsole(AttachParentProcess);
        var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        var error = new StreamWriter(Console.OpenStandardError()) { AutoFlush = true };
        output.WriteLine();
        return command(output, error);
    }

    private const int AttachParentProcess = -1;

    [DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(int processId);
}
