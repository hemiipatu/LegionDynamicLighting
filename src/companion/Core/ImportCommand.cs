using System.Text.Json;

namespace LegionLightingProfiles.Core;

/// <summary>
/// The import-llt command: converts an LLT Spectrum export into a profile file.
/// <code>
/// import-llt &lt;llt.json&gt; --game cod.exe [--game other.exe] [--name "Warzone"]
///            [--layout auto|us|uk] [--out profiles\warzone.json] [--force]
/// </code>
/// </summary>
public static class ImportCommand
{
    public const string Usage =
        "Usage: import-llt <llt-export.json> --game <game.exe> [--game <other.exe>] [--name <name>]\n" +
        "                  [--layout auto|us|uk] [--out <profile.json>] [--force]\n" +
        "Converts a Spectrum profile exported from Lenovo Legion Toolkit (Keyboard page, Export)\n" +
        "into a profile. --game is required: a profile with no games is the idle layout.\n" +
        "--layout is the Windows keyboard layout (auto: UK for ISO keyboards, else US).\n" +
        "Without --out the profile goes to the profiles folder, named after the LLT file.";

    public static int Run(IReadOnlyList<string> args, string profilesFolder, TextWriter output, TextWriter error)
    {
        string? input = null, name = null, outPath = null;
        var games = new List<string>();
        var layout = WindowsKeyboardLayout.Auto;
        var force = false;

        for (var i = 0; i < args.Count; i++)
        {
            string Value()
            {
                if (i + 1 >= args.Count)
                    throw new ArgumentException($"{args[i]} needs a value");
                return args[++i];
            }

            switch (args[i])
            {
                case "--game": games.Add(Value()); break;
                case "--name": name = Value(); break;
                case "--out": outPath = Value(); break;
                case "--force": force = true; break;
                case "--layout": layout = ParseLayout(Value()); break;
                case "-h" or "--help" or "/?":
                    output.WriteLine(Usage);
                    return 0;
                default:
                    if (args[i].StartsWith("--", StringComparison.Ordinal) || input is not null)
                        throw new ArgumentException($"Unexpected argument '{args[i]}'");
                    input = args[i];
                    break;
            }
        }

        if (input is null || games.Count == 0)
            throw new ArgumentException(input is null ? "Give the LLT export to convert" : "Give at least one --game");

        var warnings = new List<string>();
        var profile = LltConverter.Convert(File.ReadAllText(input), name ?? Path.GetFileNameWithoutExtension(input), games, layout, warnings);

        outPath ??= Path.Combine(profilesFolder, Path.GetFileNameWithoutExtension(input).ToLowerInvariant() + ".json");
        if (File.Exists(outPath) && !force)
            throw new ArgumentException($"{outPath} already exists; add --force to replace it");

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        File.WriteAllText(outPath, JsonSerializer.Serialize(profile, ProfileLoader.JsonOptions).ReplaceLineEndings("\n") + "\n");

        foreach (var w in warnings)
            error.WriteLine($"warning: {w}");
        output.WriteLine($"Wrote {outPath}: {profile.Keys!.Sum(g => g.Keys!.Count)} keys in {profile.Keys!.Count} colours, base {profile.Base}" +
                         (profile.Accent is null ? "" : $", accent {profile.Accent}") +
                         (profile.Effects is null ? "" : $", {profile.Effects.Count} effect{(profile.Effects.Count == 1 ? "" : "s")}"));
        return 0;
    }

    /// <summary>Runs the command, turning bad arguments and files into a message and exit code 2.</summary>
    public static int RunSafely(IReadOnlyList<string> args, string profilesFolder, TextWriter output, TextWriter error)
    {
        try
        {
            return Run(args, profilesFolder, output, error);
        }
        catch (Exception e) when (e is ArgumentException or ProfileException or IOException or UnauthorizedAccessException or JsonException)
        {
            error.WriteLine($"error: {e.Message}");
            error.WriteLine();
            error.WriteLine(Usage);
            return 2;
        }
    }

    /// <summary>Reads a --layout option's value, for every command that has one.</summary>
    /// <exception cref="ArgumentException">It is not a layout.</exception>
    public static WindowsKeyboardLayout ParseLayout(string value) =>
        Enum.TryParse<WindowsKeyboardLayout>(value, true, out var layout) && Enum.IsDefined(layout)
            ? layout : throw new ArgumentException($"--layout must be auto, us or uk, not '{value}'");
}
