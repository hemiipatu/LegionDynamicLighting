using System.Text.Json;
using System.Text.Json.Serialization;

namespace LegionLightingProfiles.Core;

/// <summary>A published release on GitHub.</summary>
public sealed record ReleaseInfo(Version Version, string Tag, bool Prerelease, string Url, DateTimeOffset Published);

/// <summary>
/// Looks for a newer release in the project's public list on GitHub. Nothing about the user or
/// the PC is sent, and nothing is downloaded or installed: it only says that there is one.
/// </summary>
public static class UpdateCheck
{
    public const string ReleasesApi = "https://api.github.com/repos/hemiipatu/LegionDynamicLighting/releases?per_page=30";
    public const string ReleasesPage = "https://github.com/hemiipatu/LegionDynamicLighting/releases";

    /// <summary>
    /// A release link, only if it is one of this project's release pages, as it is opened in the
    /// browser; otherwise the fallback. Saved links are checked again, as the file can be edited.
    /// </summary>
    public static string SafeUrl(string? url, string fallback = ReleasesPage) =>
        url is not null && url.StartsWith(ReleasesPage + "/", StringComparison.Ordinal) && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            ? url : fallback;

    /// <summary>How long after a check the next automatic one is due.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromDays(1);

    /// <summary>Versions before 1.0 are test versions, which want to hear of the next test version.</summary>
    public static bool PrereleasesByDefault(Version current) => current.Major == 0;

    public static bool IsDue(DateTimeOffset? lastChecked, DateTimeOffset now) => lastChecked is not { } last || now - last >= Every || last > now;

    /// <summary>The app's version as people see it: 0.1.0.</summary>
    public static string Show(Version version) => version.Build >= 0 ? $"{version.Major}.{version.Minor}.{version.Build}" : $"{version.Major}.{version.Minor}";

    /// <summary>The releases in GitHub's answer, leaving out drafts and tags that are not a version.</summary>
    /// <exception cref="JsonException">It is not a list of releases.</exception>
    public static List<ReleaseInfo> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            throw new JsonException("Not a list of releases");
        var releases = new List<ReleaseInfo>();
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (r.ValueKind != JsonValueKind.Object || Bool(r, "draft"))
                continue;
            var tag = Text(r, "tag_name");
            if (VersionOf(tag) is not { } version)
                continue;
            var published = r.TryGetProperty("published_at", out var p) && p.ValueKind == JsonValueKind.String && p.TryGetDateTimeOffset(out var at) ? at : DateTimeOffset.MinValue;
            var url = SafeUrl(Text(r, "html_url"), $"{ReleasesPage}/tag/{tag}");
            releases.Add(new ReleaseInfo(version, tag!, Bool(r, "prerelease"), url, published));
        }
        return releases;
    }

    /// <summary>The newest release later than the app, or null if there is none.</summary>
    public static ReleaseInfo? Newer(IEnumerable<ReleaseInfo> releases, Version current, bool prereleases) =>
        releases.Where(r => prereleases || !r.Prerelease)
            .Where(r => r.Version > Normal(current))
            .OrderByDescending(r => r.Version)
            .FirstOrDefault();

    /// <summary>v1.2.3 or 1.2.3, with anything after a hyphen left off; null if it is not one.</summary>
    public static Version? VersionOf(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
            return null;
        var text = tag.Trim().TrimStart('v', 'V');
        var dash = text.IndexOf('-');
        if (dash >= 0)
            text = text[..dash];
        return Version.TryParse(text, out var v) ? Normal(v) : null;
    }

    /// <summary>Asks GitHub. The only thing sent is the app's name and version, in the User-Agent GitHub requires.</summary>
    /// <exception cref="HttpRequestException">GitHub could not be reached or said no.</exception>
    /// <exception cref="TaskCanceledException">It took too long.</exception>
    /// <exception cref="JsonException">The answer was not a list of releases.</exception>
    public static async Task<ReleaseInfo?> CheckAsync(Version current, bool prereleases, CancellationToken cancel = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        using var request = new HttpRequestMessage(HttpMethod.Get, ReleasesApi);
        request.Headers.UserAgent.ParseAdd($"LegionLightingProfiles/{Show(current)}");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await http.SendAsync(request, cancel);
        response.EnsureSuccessStatusCode();
        return Newer(Parse(await response.Content.ReadAsStringAsync(cancel)), current, prereleases);
    }

    // 0.1.0 and 0.1.0.0 are the same version.
    private static Version Normal(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

    private static string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}

/// <summary>What the last check found, kept beside the app for the tray and the editor.</summary>
public sealed class UpdateState
{
    public const string FileName = "update-check.json";

    [JsonPropertyName("lastChecked")] public DateTimeOffset? LastChecked { get; set; }

    /// <summary>The newer release found, or null when the app was up to date.</summary>
    [JsonPropertyName("available")] public string? Available { get; set; }
    [JsonPropertyName("url")] public string? Url { get; set; }
    [JsonPropertyName("published")] public DateTimeOffset? Published { get; set; }

    /// <summary>The version the tray last told the user about, so it says so once.</summary>
    [JsonPropertyName("notified")] public string? Notified { get; set; }

    /// <summary>The release still newer than the app, or null; a later app version makes it out of date.</summary>
    public ReleaseInfo? NewerThan(Version current) =>
        UpdateCheck.VersionOf(Available) is { } v && UpdateCheck.Newer([new ReleaseInfo(v, Available!, false, UpdateCheck.SafeUrl(Url), Published ?? DateTimeOffset.MinValue)], current, true) is { } r ? r : null;

    /// <summary>Notes a check's result.</summary>
    public void Found(ReleaseInfo? release, DateTimeOffset when)
    {
        LastChecked = when;
        Available = release?.Tag;
        Url = release?.Url;
        Published = release?.Published;
    }

    public static UpdateState Load(string folder)
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(Path.Combine(folder, FileName)), UpdateStateJsonContext.Default.UpdateState) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    /// <exception cref="IOException">It could not be written.</exception>
    public void Save(string folder)
    {
        var path = Path.Combine(folder, FileName);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this, UpdateStateJsonContext.Default.UpdateState) + Environment.NewLine);
        File.Move(path + ".tmp", path, overwrite: true);
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(UpdateState))]
internal sealed partial class UpdateStateJsonContext : JsonSerializerContext;
