using LegionLightingProfiles.Core;

namespace LegionLightingProfiles;

/// <summary>
/// The keyboard memory commands:
/// <code>
/// save-keyboard &lt;profile.json&gt; [--slot 1-6] [--layout auto|us|uk]
/// backup-keyboard [--slot 1-6] [--out backup.json]
/// restore-keyboard &lt;backup.json&gt; [--slot 1-6]
/// </code>
/// Without --slot they use the profile the keyboard is showing now.
/// </summary>
internal static class KeyboardCommand
{
    public static readonly string[] Names = ["save-keyboard", "backup-keyboard", "restore-keyboard"];

    public const string Usage =
        "Usage: save-keyboard <profile.json> [--slot 1-6] [--layout auto|us|uk]\n" +
        "       backup-keyboard [--slot 1-6] [--out <backup.json>]\n" +
        "       restore-keyboard <backup.json> [--slot 1-6]\n" +
        "save-keyboard stores a profile's colours and effects in one of the keyboard's own profiles, which the\n" +
        "keyboard shows when this app is not lighting it. It replaces what Lenovo Vantage or Lenovo\n" +
        "Legion Toolkit stored there, after saving a copy in the keyboard-backups folder.\n" +
        "backup-keyboard saves a keyboard profile to a file; restore-keyboard writes one back.\n" +
        "Without --slot, the keyboard profile showing now is used.";

    public static int Run(string command, IReadOnlyList<string> args, TextWriter output, TextWriter error)
    {
        try
        {
            string? input = null, outPath = null;
            int? slot = null;
            var layout = WindowsKeyboardLayout.Auto;
            for (var i = 0; i < args.Count; i++)
            {
                string Value() => i + 1 < args.Count ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
                switch (args[i])
                {
                    case "--slot":
                        var s = Value();
                        slot = int.TryParse(s, out var n) && n is >= SpectrumProtocol.FirstSlot and <= SpectrumProtocol.LastSlot
                            ? n : throw new ArgumentException($"--slot must be {SpectrumProtocol.FirstSlot} to {SpectrumProtocol.LastSlot}, not '{s}'");
                        break;
                    case "--out": outPath = Value(); break;
                    case "--layout":
                        var v = Value();
                        if (!Enum.TryParse(v, true, out layout) || !Enum.IsDefined(layout))
                            throw new ArgumentException($"--layout must be auto, us or uk, not '{v}'");
                        break;
                    case "-h" or "--help" or "/?":
                        output.WriteLine(Usage);
                        return 0;
                    default:
                        if (args[i].StartsWith("--", StringComparison.Ordinal) || input is not null || command == "backup-keyboard")
                            throw new ArgumentException($"Unexpected argument '{args[i]}'");
                        input = args[i];
                        break;
                }
            }
            if (command != "backup-keyboard" && input is null)
                throw new ArgumentException(command == "save-keyboard" ? "Give the profile to save" : "Give the backup to restore");

            int target;
            using (var device = KeyboardMemory.OpenKeyboard())
            {
                target = slot ?? device.CurrentSlot();
                SpectrumProtocol.CheckSlot(target);
                if (command == "backup-keyboard")
                {
                    output.WriteLine($"Saved keyboard profile {target} to {KeyboardMemory.Backup(device, target, outPath)}");
                    return 0;
                }
            }

            if (command == "save-keyboard")
            {
                var warnings = new List<string>();
                var profile = ProfileLoader.Load(input!, warnings);
                foreach (var w in warnings)
                    error.WriteLine($"warning: {w}");
                var result = KeyboardMemory.Save(profile, target, layout);
                foreach (var name in result.Unmatched)
                    error.WriteLine($"warning: '{name}' is not on this keyboard, not saved");
                foreach (var difference in result.Differences)
                    error.WriteLine($"warning: {difference}");
                output.WriteLine($"Saved '{profile.Name}' to keyboard profile {target} ({result.Effects} colour(s) and effect(s)); previous contents in {result.Backup}");
            }
            else
            {
                var backup = KeyboardBackup.FromJson(File.ReadAllText(input!));
                output.WriteLine($"Restored keyboard profile {target}; previous contents in {KeyboardMemory.Restore(backup, target)}");
            }
            return 0;
        }
        catch (Exception e) when (e is ArgumentException or ProfileException or SpectrumException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException or FormatException)
        {
            error.WriteLine($"error: {e.Message}");
            if (e is ArgumentException)
            {
                error.WriteLine();
                error.WriteLine(Usage);
            }
            return 2;
        }
    }
}
