namespace LegionLightingProfiles.Core;

/// <summary>Turns the programs Windows has noted as games into a list to choose from.</summary>
public static class KnownGames
{
    /// <summary>
    /// The games to offer, by title: each program once, and none already listed elsewhere.
    /// </summary>
    /// <param name="paths">Full paths of the programs Windows took for games; empty ones and those gone from the disk are left out.</param>
    /// <param name="listed">Programs shown or used already, in any form a profile takes.</param>
    /// <param name="exists">Whether a program is still there.</param>
    /// <param name="productName">The name a program gives itself, if any.</param>
    public static List<(string Program, string Title)> Choose(IEnumerable<string?> paths, IEnumerable<string> listed, Func<string, bool> exists, Func<string, string?> productName)
    {
        var seen = listed.Select(LightingProfile.NormaliseGame).ToHashSet();
        var games = new List<(string Program, string Title)>();
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !exists(path) || !seen.Add(LightingProfile.NormaliseGame(path)))
                continue;
            var parts = path.Split('\\', '/');
            games.Add((parts[^1], SteamFolder(parts) ?? (productName(path)?.Trim() is { Length: > 0 } name ? name : parts[^1][..^4])));
        }
        return [.. games.OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase)];
    }

    // Steam names the folder after the game; the program's own name is often the game engine's.
    private static string? SteamFolder(string[] parts)
    {
        var common = Array.FindIndex(parts, p => p.Equals("common", StringComparison.OrdinalIgnoreCase));
        return common > 0 && common < parts.Length - 2 && parts[common - 1].Equals("steamapps", StringComparison.OrdinalIgnoreCase) ? parts[common + 1] : null;
    }
}
