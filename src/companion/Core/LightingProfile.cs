using System.Text.Json;
using System.Text.Json.Serialization;

namespace LegionLightingProfiles.Core;

/// <summary>A group of keys sharing one colour. Later groups win where they overlap.</summary>
public sealed record KeyGroup(Rgb Colour, IReadOnlyList<string> Names, IReadOnlyList<KeyTarget> Targets);

/// <summary>
/// One lighting layout. A profile with games is used while one of those games is in focus;
/// a profile with no games is the idle layout used the rest of the time.
/// </summary>
public sealed record LightingProfile(
    string Name,
    IReadOnlyList<string> Games,
    int Priority,
    double? Brightness,
    Rgb Base,
    Rgb? Accent,
    IReadOnlyList<KeyGroup> Groups,
    string SourcePath,
    IReadOnlyDictionary<LightingZone, Rgb>? Zones = null,
    IReadOnlyList<LightingEffect>? EffectList = null)
{
    /// <summary>Effects drawn over the fixed colours, in order.</summary>
    public IReadOnlyList<LightingEffect> Effects => EffectList ?? [];

    /// <summary>The colour of a zone: its own, else the accent, else the base.</summary>
    public Rgb ZoneColour(LightingZone zone) =>
        Zones is not null && Zones.TryGetValue(zone, out var c) ? c : Accent ?? Base;

    public bool IsIdleLayout => Games.Count == 0;

    /// <summary>
    /// The process name Windows reports for a game entry: no folder, no ".exe", lower case.
    /// </summary>
    public static string NormaliseGame(string game)
    {
        var name = Path.GetFileName(game.Replace('\\', '/').Trim());
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            name = name[..^4];
        return name.ToLowerInvariant();
    }
}

/// <summary>The JSON shape of a profile file.</summary>
public sealed class ProfileFile
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("games")] public List<string>? Games { get; set; }
    [JsonPropertyName("priority")] public int Priority { get; set; }
    [JsonPropertyName("brightness")] public double? Brightness { get; set; }
    [JsonPropertyName("base")] public string? Base { get; set; }
    [JsonPropertyName("accent")] public string? Accent { get; set; }
    [JsonPropertyName("lightBar")] public string? LightBar { get; set; }
    [JsonPropertyName("vents")] public string? Vents { get; set; }
    [JsonPropertyName("logo")] public string? Logo { get; set; }
    [JsonPropertyName("keys")] public List<ProfileKeyGroup>? Keys { get; set; }
    [JsonPropertyName("effects")] public List<ProfileEffect>? Effects { get; set; }

    public string? ZoneText(LightingZone zone) => zone switch
    {
        LightingZone.LightBar => LightBar,
        LightingZone.Vents => Vents,
        _ => Logo,
    };

    public void SetZoneText(LightingZone zone, string? text)
    {
        switch (zone)
        {
            case LightingZone.LightBar: LightBar = text; break;
            case LightingZone.Vents: Vents = text; break;
            default: Logo = text; break;
        }
    }

    /// <summary>Refuses a file with a null where a group, effect, key or zone should be, which JSON allows.</summary>
    /// <exception cref="ProfileException">It has one.</exception>
    internal void CheckItems(string where)
    {
        void Check<T>(List<T>? items, string field)
        {
            if (items?.FindIndex(x => x is null) is { } i and >= 0)
                throw new ProfileException($"{where}: {field}[{i}] is empty");
        }
        Check(Keys, "keys");
        Check(Effects, "effects");
        for (var i = 0; i < (Keys?.Count ?? 0); i++)
            Check(Keys![i].Keys, $"keys[{i}].keys");
        for (var i = 0; i < (Effects?.Count ?? 0); i++)
        {
            Check(Effects![i].Colours, $"effects[{i}].colours");
            Check(Effects[i].Keys, $"effects[{i}].keys");
            Check(Effects[i].Zones, $"effects[{i}].zones");
        }
    }
}

public sealed class ProfileKeyGroup
{
    /// <summary>A name the editor shows for the group, such as "Movement". The lighting ignores it.</summary>
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("colour")] public string? Colour { get; set; }
    [JsonPropertyName("keys")] public List<string>? Keys { get; set; }

    /// <summary>Kept from being changed in the editor until it is unlocked. The lighting ignores it.</summary>
    [JsonPropertyName("locked")] public bool? Locked { get; set; }
}

public sealed class ProfileException(string message) : Exception(message);

[JsonSerializable(typeof(ProfileFile))]
internal sealed partial class ProfileJsonContext : JsonSerializerContext;

public static class ProfileLoader
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        // Source-generated, so profiles load and save the same in trimmed builds.
        TypeInfoResolver = ProfileJsonContext.Default,
    };

    /// <summary>Loads one profile. Unknown key names are skipped and reported in warnings.</summary>
    public static LightingProfile Load(string path, List<string> warnings)
    {
        ProfileFile? file;
        try
        {
            file = JsonSerializer.Deserialize<ProfileFile>(File.ReadAllText(path), JsonOptions);
        }
        catch (JsonException e)
        {
            throw new ProfileException($"{Path.GetFileName(path)}: not valid JSON ({e.Message})");
        }
        if (file is null)
            throw new ProfileException($"{Path.GetFileName(path)}: empty file");
        return FromFile(file, path, warnings);
    }

    public static LightingProfile FromFile(ProfileFile file, string path, List<string> warnings)
    {
        var where = Path.GetFileName(path);
        file.CheckItems(where);
        Rgb ParseColour(string? text, string field)
        {
            if (!Rgb.TryParse(text, out var c))
                throw new ProfileException($"{where}: {field} '{text}' is not a colour (use #RRGGBB, r,g,b or off)");
            return c;
        }

        if (file.Brightness is < 0 or > 1)
            throw new ProfileException($"{where}: brightness must be between 0 and 1");

        var groups = new List<KeyGroup>();
        foreach (var (g, i) in (file.Keys ?? []).Select((g, i) => (g, i)))
        {
            var colour = ParseColour(g.Colour, $"keys[{i}].colour");
            var names = new List<string>();
            var targets = new List<KeyTarget>();
            foreach (var name in g.Keys ?? [])
            {
                if (KeyNames.TryResolve(name, out var t))
                {
                    names.Add(name);
                    targets.Add(t);
                }
                else
                {
                    warnings.Add($"{where}: unknown key '{name}' in keys[{i}], skipped");
                }
            }
            groups.Add(new KeyGroup(colour, names, targets));
        }

        var zones = new Dictionary<LightingZone, Rgb>();
        foreach (var zone in LightingZones.All)
        {
            if (file.ZoneText(zone) is { } text)
                zones[zone] = ParseColour(text, LightingZones.FieldName(zone));
        }

        var effects = (file.Effects ?? []).Select((e, i) => LightingEffect.FromFile(e, $"{where}: effects[{i}]", warnings)).ToList();

        var games = (file.Games ?? [])
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(LightingProfile.NormaliseGame)
            .Distinct()
            .ToList();

        return new LightingProfile(
            string.IsNullOrWhiteSpace(file.Name) ? Path.GetFileNameWithoutExtension(path) : file.Name.Trim(),
            games,
            file.Priority,
            file.Brightness,
            file.Base is null ? Rgb.Black : ParseColour(file.Base, "base"),
            file.Accent is null ? null : ParseColour(file.Accent, "accent"),
            groups,
            path,
            zones.Count == 0 ? null : zones,
            effects.Count == 0 ? null : effects);
    }

    /// <summary>
    /// Loads every *.json in a folder, in file-name order. A file that fails to load is
    /// left out and reported in problems; the rest still load.
    /// </summary>
    public static List<LightingProfile> LoadFolder(string folder, List<string> problems)
    {
        var profiles = new List<LightingProfile>();
        if (!Directory.Exists(folder))
            return profiles;

        foreach (var path in Directory.GetFiles(folder, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                profiles.Add(Load(path, problems));
            }
            catch (Exception e) when (e is ProfileException or IOException or UnauthorizedAccessException)
            {
                problems.Add(e.Message);
            }
        }

        var idle = profiles.Where(p => p.IsIdleLayout).ToList();
        if (idle.Count > 1)
            problems.Add($"Several profiles have no games ({string.Join(", ", idle.Select(p => Path.GetFileName(p.SourcePath)))}); using {Path.GetFileName(idle[0].SourcePath)} as the idle layout");
        return profiles;
    }
}
